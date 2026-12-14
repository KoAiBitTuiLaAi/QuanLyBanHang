using Microsoft.Data.Sqlite;
using System.Threading.Channels;

namespace Grading.GrpcService;

public sealed class HistoryStore
{
    private readonly string _connectionString;
    private readonly object _subscribersLock = new();
    private readonly Dictionary<string, List<Channel<EduSubmit.Grpc.GradeRecord>>> _subscribers = new(StringComparer.OrdinalIgnoreCase);

    public HistoryStore(IConfiguration configuration, IHostEnvironment environment)
    {
        var configuredPath = configuration["SUBMISSION_DB_PATH"]
            ?? configuration["SubmissionDbPath"]
            ?? Path.Combine(environment.ContentRootPath, "..", "..", "data", "submissions.db");
        var fullPath = Path.GetFullPath(configuredPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = fullPath }.ToString();
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS submission_history (
              submission_id INTEGER PRIMARY KEY,
              assignment_id INTEGER NOT NULL,
              student_id TEXT NOT NULL,
              score INTEGER NOT NULL,
              feedback TEXT NOT NULL,
              graded_at_utc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_submission_history_student_time
              ON submission_history(student_id, graded_at_utc);
            """;
        command.ExecuteNonQuery();
    }

    public async Task AddAsync(EduSubmit.Grpc.GradeRecord record, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO submission_history
              (submission_id, assignment_id, student_id, score, feedback, graded_at_utc)
            VALUES ($submissionId, $assignmentId, $studentId, $score, $feedback, $gradedAtUtc)
            ON CONFLICT(submission_id) DO UPDATE SET
              assignment_id=excluded.assignment_id, student_id=excluded.student_id,
              score=excluded.score, feedback=excluded.feedback, graded_at_utc=excluded.graded_at_utc;
            """;
        command.Parameters.AddWithValue("$submissionId", record.SubmissionId);
        command.Parameters.AddWithValue("$assignmentId", record.AssignmentId);
        command.Parameters.AddWithValue("$studentId", record.StudentId);
        command.Parameters.AddWithValue("$score", record.Score);
        command.Parameters.AddWithValue("$feedback", record.Feedback);
        command.Parameters.AddWithValue("$gradedAtUtc", record.GradedAtUtc);
        await command.ExecuteNonQueryAsync(cancellationToken);

        lock (_subscribersLock)
        {
            if (_subscribers.TryGetValue(record.StudentId, out var channels))
                foreach (var channel in channels.ToArray()) channel.Writer.TryWrite(record.Clone());
        }
    }

    public async Task<IReadOnlyList<EduSubmit.Grpc.GradeRecord>> GetAsync(string studentId, CancellationToken cancellationToken)
    {
        var results = new List<EduSubmit.Grpc.GradeRecord>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT submission_id, assignment_id, student_id, score, feedback, graded_at_utc
            FROM submission_history WHERE student_id = $studentId ORDER BY graded_at_utc, submission_id;
            """;
        command.Parameters.AddWithValue("$studentId", studentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            results.Add(new EduSubmit.Grpc.GradeRecord
            {
                SubmissionId = reader.GetInt32(0), AssignmentId = reader.GetInt32(1),
                StudentId = reader.GetString(2), Score = reader.GetInt32(3),
                Feedback = reader.GetString(4), GradedAtUtc = reader.GetString(5)
            });
        return results;
    }

    public async IAsyncEnumerable<EduSubmit.Grpc.GradeRecord> WatchAsync(
        string studentId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<EduSubmit.Grpc.GradeRecord>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        lock (_subscribersLock)
        {
            if (!_subscribers.TryGetValue(studentId, out var channels))
                _subscribers[studentId] = channels = new();
            channels.Add(channel);
        }
        try
        {
            await foreach (var record in channel.Reader.ReadAllAsync(cancellationToken)) yield return record;
        }
        finally
        {
            lock (_subscribersLock)
            {
                if (_subscribers.TryGetValue(studentId, out var channels))
                {
                    channels.Remove(channel);
                    if (channels.Count == 0) _subscribers.Remove(studentId);
                }
            }
            channel.Writer.TryComplete();
        }
    }
}
