namespace WardMate.Services.ApplicationWorkflow.Domain;

public sealed class HolidayLoginNotice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public DateOnly NoticeDate { get; set; }
    public DateTime NotifiedAtUtc { get; set; }
}
