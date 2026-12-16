using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.UnitTests.Support;

/// <summary>Giả lập kiểm tra ca làm: mặc định cán bộ đang trong ca và không ai đang nghỉ.</summary>
public sealed class FakeShiftGuard(params string[] blockers) : IOfficerShiftGuard
{
    public static readonly FakeShiftGuard OnShift = new();
    public List<Guid> Checked { get; } = [];
    /// <summary>Cán bộ phụ trách được coi là đang nghỉ đã duyệt (WF-ASSIGN-RESUBMIT-01).</summary>
    public Guid? OnLeave { get; init; }
    public Task<string[]> ClaimBlockers(Guid officerId, string wardCode, CancellationToken ct)
    {
        Checked.Add(officerId);
        return Task.FromResult(blockers);
    }
    public Task<Guid?> AssigneeOnLeave(Guid applicationId, CancellationToken ct) => Task.FromResult(OnLeave);
}
