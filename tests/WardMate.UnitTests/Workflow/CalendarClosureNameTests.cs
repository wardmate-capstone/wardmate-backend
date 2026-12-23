using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Infrastructure;

namespace WardMate.UnitTests.Workflow;

public sealed class CalendarClosureNameTests
{
    private sealed class FakeDirectory(string? wardName) : IWorkflowDirectory
    {
        public Task<WorkflowAccess?> Access(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> WardStatus(string code, CancellationToken ct) => Task.FromResult<string?>("ACTIVE");
        public Task<string?> WardName(string code, CancellationToken ct) => Task.FromResult(wardName);
        public Task<OfficerTarget?> Officer(Guid id, string token, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
    }

    private static WorkflowDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase($"closures_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new WorkflowDbContext(options);
    }

    [Fact]
    public async Task Create_cancel_and_list_preserve_trimmed_actor_names_and_map_blank_to_null()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var targetDate = DateOnly.FromDateTime(now.AddHours(7)).AddDays(5);
        await using var db = CreateInMemoryDb();
        var service = new CalendarClosureService(db, new FakeDirectory("Phường 01"), new FixedClock(now));
        var creator = new CalendarActor(Guid.NewGuid(), "WARD_01", true, true, false, "  Nguyễn Văn Quản Lý  ");
        var canceller = new CalendarActor(Guid.NewGuid(), "WARD_01", true, true, false, "  Trần Thị Hủy  ");

        var created = await service.Create(creator, new ClosureInput(targetDate, "Nghỉ lễ nội bộ"), national: false, default);
        Assert.Null(created.Error);
        Assert.Equal("Nguyễn Văn Quản Lý", created.Value!.Closure.CreatedByName);
        Assert.Equal("Phường 01", created.Value.Closure.WardName);

        var cancelled = await service.Cancel(canceller, created.Value.Closure.Id, new ClosureCancelInput("Mở làm lại"), default);
        Assert.Null(cancelled.Error);
        Assert.Equal("Trần Thị Hủy", cancelled.Value!.Closure.CancelledByName);

        var blankActor = new CalendarActor(Guid.NewGuid(), "WARD_01", true, true, false, "   ");
        var second = await service.Create(blankActor, new ClosureInput(targetDate.AddDays(1), "Ngày nghỉ khác"), national: false, default);
        Assert.Null(second.Error);
        Assert.Null(second.Value!.Closure.CreatedByName);

        var list = await service.List(creator, targetDate, targetDate.AddDays(2), default);
        Assert.Null(list.Error);
        Assert.Equal(2, list.Value!.Length);
        Assert.Equal("Nguyễn Văn Quản Lý", list.Value[0].CreatedByName);
        Assert.Equal("Trần Thị Hủy", list.Value[0].CancelledByName);
        Assert.Null(list.Value[1].CreatedByName);
    }
}
