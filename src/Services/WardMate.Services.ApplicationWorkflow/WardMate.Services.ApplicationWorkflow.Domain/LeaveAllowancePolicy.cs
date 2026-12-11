namespace WardMate.Services.ApplicationWorkflow.Domain;

public sealed class LeaveAllowancePolicy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Year { get; set; }
    public string? WardCode { get; set; }
    public double MaxMonthlyDays { get; set; }
    public double MaxYearlyDays { get; set; }
    public Guid UpdatedBy { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
