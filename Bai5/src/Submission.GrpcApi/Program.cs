using System.Security.Cryptography;
using EduSubmit.Grpc;
using Grpc.Core;
using Microsoft.AspNetCore.Mvc;
using Submission.GrpcApi;

AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
var builder = WebApplication.CreateBuilder(args);
var gradingUrl = builder.Configuration["GradingUrl"] ?? "http://localhost:5101";
if (!Uri.TryCreate(gradingUrl, UriKind.Absolute, out var gradingUri)
    || gradingUri.Scheme is not ("http" or "https"))
    throw new InvalidOperationException("GradingUrl must be an absolute HTTP or HTTPS URL.");

builder.Services.AddGrpcClient<GradingService.GradingServiceClient>(options => options.Address = gradingUri);
var app = builder.Build();

app.MapGet("/", () => Results.Ok(new { message = "Submission.GrpcApi đang chạy. POST /api/submissions để nộp bài." }));

app.MapPost("/api/submissions", async (SubmissionRequest request, GradingService.GradingServiceClient grading, HttpContext context) =>
{
    var validationErrors = new Dictionary<string, string[]>();
    if (request.AssignmentId <= 0) validationErrors["assignmentId"] = ["assignmentId phải lớn hơn 0."];
    if (string.IsNullOrWhiteSpace(request.StudentId) || request.StudentId.Trim().Length > 64)
        validationErrors["studentId"] = ["studentId là bắt buộc và tối đa 64 ký tự."];
    if (string.IsNullOrWhiteSpace(request.AnswerText) || request.AnswerText.Length > 10000)
        validationErrors["answerText"] = ["answerText là bắt buộc và tối đa 10000 ký tự."];
    if (validationErrors.Count > 0) return Results.ValidationProblem(validationErrors);
    var studentId = request.StudentId.Trim();

    var submissionId = RandomNumberGenerator.GetInt32(1001, int.MaxValue);
    try
    {
        var reply = await grading.GradeSubmissionAsync(new GradeSubmissionRequest
        {
            SubmissionId = submissionId, AssignmentId = request.AssignmentId,
            StudentId = studentId, AnswerText = request.AnswerText
        }, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: context.RequestAborted);
        return Results.Ok(new SubmissionResult(reply.SubmissionId, reply.Score, reply.Feedback, reply.Grader));
    }
    catch (RpcException exception) when (exception.StatusCode is StatusCode.DeadlineExceeded or StatusCode.Unavailable or StatusCode.Cancelled)
    {
        return Results.Problem("Dịch vụ chấm bài đang bận hoặc không khả dụng. Vui lòng thử lại.", statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["code"] = exception.StatusCode.ToString() });
    }
    catch (RpcException exception) when (exception.StatusCode == StatusCode.InvalidArgument)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["request"] = [exception.Status.Detail] });
    }
    catch (RpcException)
    {
        return Results.Problem("Không thể hoàn tất việc chấm bài.", statusCode: StatusCodes.Status502BadGateway);
    }
}).WithName("SubmitAssignment");

app.MapPost("/api/grading", (SubmissionRequest request) =>
{
    var errors = new Dictionary<string, string[]>();
    if (request.AssignmentId <= 0) errors["assignmentId"] = ["assignmentId phải lớn hơn 0."];
    if (string.IsNullOrWhiteSpace(request.StudentId) || request.StudentId.Trim().Length > 64)
        errors["studentId"] = ["studentId là bắt buộc và tối đa 64 ký tự."];
    if (string.IsNullOrWhiteSpace(request.AnswerText) || request.AnswerText.Length > 10000)
        errors["answerText"] = ["answerText là bắt buộc và tối đa 10000 ký tự."];
    if (errors.Count > 0) return Results.ValidationProblem(errors);

    var normalized = request.AnswerText.Trim();
    var score = normalized.Length switch { >= 80 => 10, >= 40 => 8, >= 12 => 6, _ => 3 };
    var feedback = score >= 8
        ? "Bài nộp có câu trả lời rõ ràng, đủ ý."
        : score == 6 ? "Bài nộp có ý chính nhưng cần bổ sung." : "Bài nộp cần được giải thích thêm.";
    return Results.Ok(new SubmissionResult(
        RandomNumberGenerator.GetInt32(1001, int.MaxValue), score, feedback, "Submission.GrpcApi (REST benchmark)"));
}).WithName("GradeSubmissionRestBenchmark");

app.MapGet("/api/submissions/history", async (string studentId, [FromQuery] bool? stream,
    GradingService.GradingServiceClient grading, HttpContext context) =>
{
    if (string.IsNullOrWhiteSpace(studentId) || studentId.Length > 64)
        return Results.BadRequest(new { message = "studentId là bắt buộc và tối đa 64 ký tự." });
    try
    {
        if (stream != true)
        {
            var reply = await grading.GetSubmissionHistoryAsync(new HistoryRequest { StudentId = studentId.Trim() },
                deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: context.RequestAborted);
            return Results.Ok(reply.Records.Select(ToResponse));
        }
        context.Response.ContentType = "application/x-ndjson; charset=utf-8";
        using var call = grading.WatchSubmissions(new WatchRequest { StudentId = studentId.Trim() },
            cancellationToken: context.RequestAborted);
        await foreach (var record in call.ResponseStream.ReadAllAsync(context.RequestAborted))
        {
            await context.Response.WriteAsJsonAsync(ToResponse(record), context.RequestAborted);
            await context.Response.WriteAsync("\n", context.RequestAborted);
            await context.Response.Body.FlushAsync(context.RequestAborted);
        }
        return Results.Empty;
    }
    catch (RpcException exception) when (exception.StatusCode is StatusCode.DeadlineExceeded or StatusCode.Unavailable or StatusCode.Cancelled)
    {
        if (context.Response.HasStarted) return Results.Empty;
        return Results.Problem("Dịch vụ chấm bài đang bận hoặc không khả dụng.", statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.Run();

static object ToResponse(GradeRecord record) => new
{
    submissionId = record.SubmissionId, assignmentId = record.AssignmentId,
    studentId = record.StudentId, score = record.Score, feedback = record.Feedback,
    gradedAtUtc = record.GradedAtUtc
};
