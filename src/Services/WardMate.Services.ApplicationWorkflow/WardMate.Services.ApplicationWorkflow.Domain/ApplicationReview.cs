namespace WardMate.Services.ApplicationWorkflow.Domain;

public sealed class ApplicationVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ApplicationId { get; set; }
    public int VersionNumber { get; set; }
    public Guid SubmittedBy { get; set; }
    public DateTime SubmittedAt { get; set; }
    public string SnapshotData { get; set; } = "{}";
}

public sealed class ApplicationComment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ApplicationId { get; set; }
    public Guid ApplicationVersionId { get; set; }
    public Guid OfficerId { get; set; }
    public string TargetType { get; set; } = "FORM_FIELD";
    public string TargetId { get; set; } = string.Empty;
    public string FieldLabel { get; set; } = string.Empty;
    public string CommentText { get; set; } = string.Empty;
    public string Status { get; set; } = "OPEN";
    // AI-REVIEW-COMMENT-01: OFFICER = cán bộ tự viết; AI_SUGGESTION = cán bộ thêm từ gợi ý AI (cán bộ vẫn là người gửi, chịu trách nhiệm).
    public string Source { get; set; } = CommentSources.Officer;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    // Set together only when the current assignee withdraws an OPEN comment; the text is kept as evidence.
    public Guid? WithdrawnBy { get; set; }
    public DateTime? WithdrawnAt { get; set; }
    public string? WithdrawReason { get; set; }

    public void Withdraw(Guid actor, string reason, DateTime now)
    {
        if (Status != "OPEN") throw new InvalidOperationException("Chỉ rút được nhận xét OPEN.");
        Status = "WITHDRAWN"; WithdrawnBy = actor; WithdrawnAt = UpdatedAt = now; WithdrawReason = reason.Trim();
    }
}

public static class CommentSources
{
    public const string Officer = "OFFICER";
    public const string AiSuggestion = "AI_SUGGESTION";
    public static readonly string[] All = [Officer, AiSuggestion];
}
