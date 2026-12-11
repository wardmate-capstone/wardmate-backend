namespace WardMate.Services.AIOCR.Application;

public sealed record CccdResult(string? CitizenId, string? FullName, string? DateOfBirth, string? Gender,
    string? Nationality, string? PlaceOfOrigin, string? PlaceOfResidence, string? DateOfExpiry, double ConfidenceScore);
// AI-CITIZEN-PRECHECK-01: IsValid=true chỉ nghĩa là "AI chưa thấy điểm cần xem lại", không phải kết luận hợp lệ. HowToFix là gợi ý
// khắc phục ngắn; Disclaimer luôn có; Cached=true khi trả lại kết quả cũ của cùng tệp (không tốn lượt AI).
public sealed record VerificationResult(bool IsValid, string DocumentTypeDetected, string[] QualityIssues, double Confidence, Guid? ChecklistId = null, string? ExpectedType = null,
    string[]? HowToFix = null, string? Disclaimer = null, bool Cached = false);
// Owner of anonymous chat sessions. A signed-in token never carries this id (sub must be a non-empty GUID).
public static class ChatOwners { public static readonly Guid Guest = Guid.Empty; }
public sealed record ChatInput(string Message, Guid? ConversationId, string WardCode);
// Grounded is true only when the answer was generated from Knowledge Base sources listed in Citations.
// CHAT-QUALITY-01: MessageId để gửi đánh giá; NeedsClarification = chatbot đang hỏi lại để hiểu đúng nhu cầu;
// SuggestedQuestions = câu hỏi tiếp theo (hoặc các lựa chọn trả lời nhanh khi đang hỏi lại) để FE hiện thành nút bấm.
public sealed record ChatResult(Guid ConversationId, string Answer, object[] RelatedProcedures, ChatCitation[]? Citations = null, bool Grounded = false,
    Guid? MessageId = null, bool NeedsClarification = false, string[]? SuggestedQuestions = null);
public sealed record SessionDto(Guid Id, string WardCode, DateTime CreatedAt);
public sealed record MessageDto(Guid Id, string Role, string Content, DateTime CreatedAt, ChatCitation[]? Citations = null,
    bool NeedsClarification = false, string[]? SuggestedQuestions = null, bool? FeedbackHelpful = null);
/// <summary>Kết quả mô hình: nội dung trả lời, có đang hỏi lại không, và gợi ý câu hỏi tiếp theo (đã làm sạch).</summary>
public sealed record AssistantReply(string Answer, bool NeedsClarification, string[] SuggestedQuestions);
// CHAT-FEEDBACK-01: đánh giá câu trả lời của chatbot.
public static class ChatFeedbackReasons
{
    public static readonly string[] All = ["WRONG_INFO", "NOT_WHAT_I_ASKED", "HARD_TO_UNDERSTAND", "MISSING_INFO", "OTHER"];
}
public sealed record ChatFeedbackInput(bool Helpful, string? Reason, string? Comment);
public sealed record ChatFeedbackItem(Guid MessageId, Guid SessionId, string? Question, string Answer, bool Grounded, bool NeedsClarification,
    bool Helpful, string? Reason, string? Comment, DateTime RatedAt);
public sealed record ChatTurn(string Role, string Content);
public sealed record Page<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount);
public sealed class AiFailure(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    // Sent to the client as Retry-After when set (e.g. the AI provider asked to slow down).
    public int? RetryAfterSeconds { get; init; }
}
public interface ICccdExtractionService
{
    Task<CccdResult> Extract(Stream front, Stream? back, CancellationToken ct);
}
public interface IDocumentPreValidationService
{
    // requirement: yêu cầu kèm theo của mục checklist (bản chính/bản sao, số lượng, ghi chú), có thể null.
    Task<VerificationResult> Verify(Stream file, string expectedType, string? requirement, CancellationToken ct);
}
public interface IAssistantModel
{
    Task<AssistantReply> Answer(IReadOnlyList<ChatTurn> history, string wardCode, CancellationToken ct);
    // Sources are numbered [1..n] in the order given; the model must cite them and treat them as data only.
    Task<AssistantReply> AnswerWithSources(IReadOnlyList<ChatTurn> history, string wardCode, IReadOnlyList<KnowledgeHit> sources, CancellationToken ct);
}
public interface IChatService
{
    Task<ChatResult> Complete(Guid userId, ChatInput input, CancellationToken ct);
    Task Feedback(Guid userId, Guid messageId, ChatFeedbackInput input, CancellationToken ct);
    Task<Page<ChatFeedbackItem>> FeedbackList(bool? helpful, int page, int size, CancellationToken ct);
    Task<Page<SessionDto>> Sessions(Guid userId, int page, int size, CancellationToken ct);
    Task<Page<MessageDto>> Messages(Guid userId, Guid sessionId, int page, int size, CancellationToken ct);
}
public interface IAuthorizedDocumentSource
{
    Task<ChecklistDocument> Download(Guid applicationId, Guid documentId, string bearer, CancellationToken ct);
}

// Requirement: yêu cầu kèm theo của mục (bản chính/bản sao, số lượng, ghi chú); IsOwner: người gọi là chủ hồ sơ.
public sealed record ChecklistDocument(byte[] Bytes, Guid ChecklistId, string ExpectedType, string? Requirement = null, bool IsOwner = false);
