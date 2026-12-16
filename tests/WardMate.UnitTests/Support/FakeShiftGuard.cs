using WardMate.Services.ApplicationWorkflow.Application;

namespace WardMate.UnitTests.Support;

/// <summary>Giả lập kiểm tra ca làm: mặc định cán bộ đang trong ca.</summary>
public sealed class FakeShiftGuard(params string[] blockers) : IOfficerShiftGuard
{
    public static readonly FakeShiftGuard OnShift = new();
    public List<Guid> Checked { get; } = [];
    public Task<string[]> ClaimBlockers(Guid officerId, string wardCode, CancellationToken ct)
    {
        Checked.Add(officerId);
        return Task.FromResult(blockers);
    }
}
