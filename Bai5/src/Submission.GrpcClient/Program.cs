using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EduSubmit.Grpc;
using Grpc.Core;
using Grpc.Net.Client;

AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
const string gradingUrl = "http://localhost:5101";
using var channel = GrpcChannel.ForAddress(gradingUrl);
var grading = new GradingService.GradingServiceClient(channel);
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

var request = new GradeSubmissionRequest
{
    SubmissionId = Random.Shared.Next(1001, int.MaxValue), AssignmentId = 1,
    StudentId = "SV001",
    AnswerText = "gRPC dùng hợp đồng protobuf để sinh client stub và server stub có kiểu dữ liệu rõ ràng."
};
var reply = await grading.GradeSubmissionAsync(request, deadline: DateTime.UtcNow.AddSeconds(3));
Console.WriteLine($"gRPC trực tiếp: id={reply.SubmissionId}, điểm={reply.Score}, người chấm={reply.Grader}");

var history = await grading.GetSubmissionHistoryAsync(new HistoryRequest { StudentId = request.StudentId },
    deadline: DateTime.UtcNow.AddSeconds(3));
Console.WriteLine($"BT1 GetSubmissionHistory: {history.Records.Count} bản ghi cho {request.StudentId}");

Console.WriteLine("BT2 WatchSubmissions: đang nghe bài nộp mới (tối đa 2 giây).");
using (var watchCts = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
using (var watch = grading.WatchSubmissions(new WatchRequest { StudentId = request.StudentId }, cancellationToken: watchCts.Token))
{
    _ = Task.Run(async () =>
    {
        await Task.Delay(250);
        try
        {
            await grading.GradeSubmissionAsync(new GradeSubmissionRequest
            {
                SubmissionId = Random.Shared.Next(1001, int.MaxValue), AssignmentId = 1,
                StudentId = request.StudentId, AnswerText = "Bài nộp mẫu cho luồng chấm bài."
            }, deadline: DateTime.UtcNow.AddSeconds(3));
        }
        catch (RpcException) { }
    });
    try
    {
        await foreach (var record in watch.ResponseStream.ReadAllAsync(watchCts.Token))
            Console.WriteLine($"  stream: bài {record.SubmissionId}, điểm {record.Score}");
    }
    catch (OperationCanceledException) { Console.WriteLine("  stream đã đóng khi bị huỷ."); }
    catch (RpcException exception) when (exception.StatusCode == StatusCode.Cancelled) { Console.WriteLine("  stream đã đóng khi bị huỷ."); }
}

var jsonPayload = JsonSerializer.Serialize(new
{
    submissionId = request.SubmissionId, assignmentId = request.AssignmentId,
    studentId = request.StudentId, answerText = request.AnswerText
});
// A gRPC message adds a five-byte length-prefixed frame around the Protobuf payload.
var protobufBytes = request.CalculateSize() + 5;
var jsonBytes = Encoding.UTF8.GetByteCount(jsonPayload);
Console.WriteLine($"Kích thước request: JSON {jsonBytes} byte; Protobuf {protobufBytes} byte ({(double)protobufBytes / jsonBytes:P0} của JSON).");

Console.WriteLine("Đo 100 lần tuần tự trên cùng máy.");
var restTimer = Stopwatch.StartNew();
for (var i = 0; i < 100; i++)
{
    using var response = await http.PostAsJsonAsync("http://localhost:5000/api/grading", new
    {
        assignmentId = 1, studentId = "BENCH", answerText = request.AnswerText
    });
    response.EnsureSuccessStatusCode();
}
restTimer.Stop();
var grpcTimer = Stopwatch.StartNew();
for (var i = 0; i < 100; i++)
{
    await grading.GradeSubmissionAsync(new GradeSubmissionRequest
    {
        SubmissionId = Random.Shared.Next(1001, int.MaxValue), AssignmentId = 1,
        StudentId = "BENCH", AnswerText = request.AnswerText
    }, deadline: DateTime.UtcNow.AddSeconds(3));
}
grpcTimer.Stop();
Console.WriteLine($"REST/JSON: {restTimer.Elapsed.TotalMilliseconds:F1} ms; gRPC/Protobuf: {grpcTimer.Elapsed.TotalMilliseconds:F1} ms.");
Console.WriteLine("Không thể kết luận giao thức nào nhanh hơn từ một lần chạy cục bộ.");

await RunFailureChecksAsync(http);

static async Task RunFailureChecksAsync(HttpClient http)
{
    Console.WriteLine("Phá thử REST:");
    using (var missing = await http.PostAsJsonAsync("http://localhost:5000/api/submissions",
        new { assignmentId = 1, studentId = "SV001", answerText = " " }))
        Console.WriteLine($"  thiếu answerText: {(int)missing.StatusCode} {missing.StatusCode} (mong đợi 400)");
    using (var wrongMethod = await http.GetAsync("http://localhost:5000/api/submissions"))
        Console.WriteLine($"  GET vào route POST: {(int)wrongMethod.StatusCode} {wrongMethod.StatusCode} (mong đợi 405)");
    using (var malformed = await http.SendAsync(new HttpRequestMessage(HttpMethod.Post, "http://localhost:5000/api/submissions")
    {
        Content = new StringContent("{bad json", Encoding.UTF8, "application/json")
    }))
        Console.WriteLine($"  JSON sai định dạng: {(int)malformed.StatusCode} {malformed.StatusCode} (mong đợi 400)");
    using var http1 = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
    try
    {
        using var response = await http1.GetAsync("http://localhost:5101");
        Console.WriteLine($"  mở cổng gRPC bằng HTTP/1.1: {(int)response.StatusCode} (mong đợi lỗi giao thức)");
    }
    catch (HttpRequestException) { Console.WriteLine("  mở cổng gRPC bằng HTTP/1.1: bị từ chối (cổng chỉ nhận HTTP/2)"); }
}
