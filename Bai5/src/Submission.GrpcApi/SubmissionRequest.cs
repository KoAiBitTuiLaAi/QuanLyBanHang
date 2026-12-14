using System.ComponentModel.DataAnnotations;

namespace Submission.GrpcApi;

public sealed record SubmissionRequest
{
    [Range(1, int.MaxValue)] public int AssignmentId { get; init; }
    [Required, StringLength(64, MinimumLength = 1)] public string StudentId { get; init; } = "";
    [Required, StringLength(10000, MinimumLength = 1)] public string AnswerText { get; init; } = "";
}

public sealed record SubmissionResult(int SubmissionId, int Score, string Feedback, string Grader);
