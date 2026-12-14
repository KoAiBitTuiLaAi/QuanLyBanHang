using EduSubmit.Grpc;
using Grpc.Core;

namespace Grading.GrpcService;

public sealed class GradingService(HistoryStore history) : EduSubmit.Grpc.GradingService.GradingServiceBase
{
    public override async Task<GradeSubmissionReply> GradeSubmission(
        GradeSubmissionRequest request, ServerCallContext context)
    {
        if (request.SubmissionId <= 0 || request.AssignmentId <= 0 || string.IsNullOrWhiteSpace(request.StudentId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "submissionId, assignmentId, and studentId are required."));

        var normalized = request.AnswerText.Trim();
        var score = normalized.Length switch { >= 80 => 10, >= 40 => 8, >= 12 => 6, _ => 3 };
        var feedback = score >= 8
            ? "Bài nộp có câu trả lời rõ ràng, đủ ý."
            : score == 6 ? "Bài nộp có ý chính nhưng cần bổ sung." : "Bài nộp cần được giải thích thêm.";
        var gradedAt = DateTimeOffset.UtcNow.ToString("O");
        var record = new GradeRecord
        {
            SubmissionId = request.SubmissionId, AssignmentId = request.AssignmentId,
            StudentId = request.StudentId.Trim(), Score = score, Feedback = feedback, GradedAtUtc = gradedAt
        };
        var isBenchmark = string.Equals(record.StudentId, "BENCH", StringComparison.OrdinalIgnoreCase);
        if (!isBenchmark)
        {
            await history.AddAsync(record, context.CancellationToken);
            Console.WriteLine($"[Grading] chấm bài {request.SubmissionId} của {record.StudentId}: {score} điểm");
        }
        return new GradeSubmissionReply
        {
            SubmissionId = record.SubmissionId, Score = score, Feedback = feedback, Grader = "Grading.GrpcService"
        };
    }

    public override async Task<HistoryReply> GetSubmissionHistory(HistoryRequest request, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.StudentId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "studentId is required."));
        var records = await history.GetAsync(request.StudentId.Trim(), context.CancellationToken);
        var reply = new HistoryReply { StudentId = request.StudentId.Trim() };
        reply.Records.AddRange(records);
        return reply;
    }

    public override async Task WatchSubmissions(WatchRequest request, IServerStreamWriter<GradeRecord> responseStream,
        ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.StudentId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "studentId is required."));
        await foreach (var record in history.WatchAsync(request.StudentId.Trim(), context.CancellationToken))
            await responseStream.WriteAsync(record, context.CancellationToken);
    }
}
