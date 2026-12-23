using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using WardMate.Services.IAM.Application.Accounts;
using WardMate.Services.IAM.Application.Common;
using WardMate.Services.IAM.Application.Rbac;
using WardMate.Services.IAM.Domain;
using WardMate.Services.IAM.Domain.Entities;
using WardMate.Services.IAM.Infrastructure.Persistence;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Iam;

// WARD-LIFECYCLE-01: đổi tên, ngừng hoạt động phường theo 2 bước.
public sealed class WardLifecycleTests
{
    private static readonly Guid Admin = Guid.NewGuid();
    private readonly IamDbContext db = new(new DbContextOptionsBuilder<IamDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Rbac rbac;
    private readonly Counter counter = new();
    private readonly Ward ward = new() { Code = "TEST_C", Name = "Phường Thử" };
    private readonly WardAdministration wards;

    public WardLifecycleTests()
    {
        rbac = new Rbac(db);
        db.Wards.AddRange(ward, new Ward { Code = "W02", Name = "Phường Đông" });
        db.SaveChanges();
        wards = new(db, rbac, counter, new MutableTime(new DateTimeOffset(2026, 12, 23, 3, 0, 0, TimeSpan.Zero)));
    }

    private Ward Current() => db.Wards.AsNoTracking().Single(w => w.Id == ward.Id);

    private void AddUser(string role, bool active = true)
    {
        var entity = db.Roles.SingleOrDefault(r => r.RoleName == role) ?? db.Roles.Add(new Role { RoleName = role }).Entity;
        var name = Guid.NewGuid().ToString("N");
        var user = new User { Username = name, Email = name + "@example.test", WardId = ward.Id, IsActive = active };
        user.UserRoles.Add(new UserRole { UserId = user.Id, Role = entity });
        db.Users.Add(user);
        db.SaveChanges();
    }

    [Fact]
    public async Task Rename_changes_only_the_name_and_audits_old_and_new()
    {
        var result = await wards.Rename(Admin, ward.Id, "  Phường Mới ", default);
        Assert.Equal(("TEST_C", "Phường Mới", "ACTIVE"), (result.Value!.Code, result.Value.Name, result.Value.Status));
        var (action, details) = Assert.Single(rbac.Entries);
        Assert.Equal("WARD_UPDATED", action);
        Assert.Contains("previousName", details);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Rename_rejects_empty_name(string? name) =>
        Assert.Equal("ward.invalid_name", (await wards.Rename(Admin, ward.Id, name, default)).Error!.Code);

    [Fact]
    public async Task Rename_limits_length_and_rejects_another_wards_name_ignoring_case()
    {
        Assert.Equal("ward.invalid_name", (await wards.Rename(Admin, ward.Id, new string('a', 256), default)).Error!.Code);
        Assert.Equal("ward.name_taken", (await wards.Rename(Admin, ward.Id, "PHƯỜNG ĐÔNG", default)).Error!.Code);
        Assert.Null((await wards.Rename(Admin, ward.Id, "PHƯỜNG THỬ", default)).Error);
        Assert.Equal("ward.not_found", (await wards.Rename(Admin, Guid.NewGuid(), "Tên khác", default)).Error!.Code);
    }

    [Fact]
    public async Task Active_ward_cannot_be_deactivated_directly()
    {
        Assert.Equal("ward.invalid_status", (await wards.Deactivate(Admin, ward.Id, default)).Error!.Code);
        Assert.Equal("ACTIVE", Current().Status);
    }

    [Fact]
    public async Task Stop_accepting_is_idempotent_and_audited_once()
    {
        Assert.Equal("NOT_ACCEPTING", (await wards.StopAccepting(Admin, ward.Id, default)).Value!.Status);
        Assert.NotNull((await wards.StopAccepting(Admin, ward.Id, default)).Value!.StatusChangedAtUtc);
        Assert.Equal("WARD_STOPPED_ACCEPTING", Assert.Single(rbac.Entries).Action);
    }

    [Fact]
    public async Task Deactivate_reports_what_is_left_and_keeps_status()
    {
        await wards.StopAccepting(Admin, ward.Id, default);
        AddUser(RoleNames.FrontDeskOfficer); AddUser(RoleNames.Manager);
        AddUser(RoleNames.FrontDeskOfficer, active: false);   // đã khóa: không tính
        AddUser(RoleNames.RegisteredCitizen);                 // công dân: không tính
        counter.Result = new(4, 1);

        var error = (await wards.Deactivate(Admin, ward.Id, default)).Error!;
        Assert.Equal(("ward.not_empty", ErrorKind.Conflict), (error.Code, error.Kind));
        Assert.Equal(2, error.Extensions!["activeStaffCount"]);
        Assert.Equal(4, error.Extensions["openApplicationCount"]);
        Assert.Equal(1, error.Extensions["documentsReadyCount"]);
        Assert.Equal("NOT_ACCEPTING", Current().Status);

        var check = (await wards.DeactivationCheck(Admin, ward.Id, default)).Value!;
        Assert.Equal((2, 4, 1, false), (check.ActiveStaffCount, check.OpenApplicationCount, check.DocumentsReadyCount, check.CanDeactivate));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public async Task Either_leftover_blocks_deactivation(int staff, int open)
    {
        await wards.StopAccepting(Admin, ward.Id, default);
        for (var i = 0; i < staff; i++) AddUser(RoleNames.FrontDeskOfficer);
        counter.Result = new(open, 0);
        Assert.Equal("ward.not_empty", (await wards.Deactivate(Admin, ward.Id, default)).Error!.Code);
    }

    [Fact]
    public async Task Documents_ready_does_not_block_and_is_returned()
    {
        await wards.StopAccepting(Admin, ward.Id, default);
        counter.Result = new(0, 3);
        var result = (await wards.Deactivate(Admin, ward.Id, default)).Value!;
        Assert.Equal(("INACTIVE", 3), (result.Status, result.DocumentsReadyCount));
        Assert.Equal("TEST_C", counter.LastWard);
        Assert.Equal("ward.invalid_status", (await wards.StopAccepting(Admin, ward.Id, default)).Error!.Code);
    }

    [Fact]
    public async Task Unknown_counts_never_deactivate()
    {
        await wards.StopAccepting(Admin, ward.Id, default);
        counter.Result = null;
        var error = (await wards.Deactivate(Admin, ward.Id, default)).Error!;
        Assert.Equal(("ward.workflow_unavailable", ErrorKind.ServiceUnavailable), (error.Code, error.Kind));
        Assert.Equal("NOT_ACCEPTING", Current().Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reactivate_works_from_both_states(bool inactive)
    {
        await wards.StopAccepting(Admin, ward.Id, default);
        if (inactive) await wards.Deactivate(Admin, ward.Id, default);
        Assert.Equal("ACTIVE", (await wards.Reactivate(Admin, ward.Id, default)).Value!.Status);
        Assert.Equal("WARD_REACTIVATED", rbac.Entries[^1].Action);
    }

    [Fact]
    public async Task Only_administrators_may_change_wards()
    {
        rbac.Administrator = false;
        Assert.Equal(ErrorKind.Forbidden, (await wards.Rename(Admin, ward.Id, "Tên khác", default)).Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, (await wards.StopAccepting(Admin, ward.Id, default)).Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, (await wards.Deactivate(Admin, ward.Id, default)).Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, (await wards.DeactivationCheck(Admin, ward.Id, default)).Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, (await wards.Reactivate(Admin, ward.Id, default)).Error!.Kind);
    }

    [Fact]
    public async Task Accounts_cannot_be_assigned_to_or_created_in_an_inactive_ward()
    {
        AddUser(RoleNames.RegisteredCitizen);
        var user = db.Users.Single();
        user.WardId = null;
        db.Wards.Single(w => w.Id == ward.Id).Status = WardStatuses.Inactive;
        db.SaveChanges();
        var staff = new StaffAdministration(db, new ManagementScope(db, rbac), rbac, null!, TimeProvider.System);
        Assert.Equal("ward.inactive", (await staff.AssignWard(Admin, user.Id, ward.Id, default)).Error!.Code);
        Assert.Equal("ward.inactive", (await staff.CreateManager(Admin,
            new("lanhdao1", "ld@example.test", "không-dùng", "Lãnh đạo", ward.Id), default)).Error!.Code);
        Assert.Equal("iam.ward_exists", (await staff.CreateWard(Admin, "test_c", "Tên khác", default)).Error!.Code);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"openApplicationCount":4,"documentsReadyCount":1}""", true)]
    [InlineData(HttpStatusCode.OK, """{"documentsReadyCount":1}""", false)]   // thiếu trường không được hiểu là 0
    [InlineData(HttpStatusCode.Unauthorized, "{}", false)]
    public async Task Counter_reads_workflow_and_rejects_incomplete_answers(HttpStatusCode status, string body, bool valid)
    {
        var handler = new Handler(status, body);
        var client = new WardApplicationCounter(new HttpClient(handler), Config("http://workflow:8080/"));
        if (!valid) { await Assert.ThrowsAsync<HttpRequestException>(() => client.Count("TEST_C", default)); return; }
        Assert.Equal(new WardApplicationCounts(4, 1), await client.Count("TEST_C", default));
        Assert.Equal("/internal/wards/TEST_C/application-counts", handler.Path);
        Assert.True(handler.HasKey);
    }

    [Fact]
    public async Task Counter_fails_closed_when_not_configured() =>
        await Assert.ThrowsAsync<HttpRequestException>(() => new WardApplicationCounter(new HttpClient(new Handler(HttpStatusCode.OK, "{}")), Config(null)).Count("TEST_C", default));

    private static IConfiguration Config(string? url) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Workflow:BaseUrl"] = url, ["Analytics:ServiceKey"] = new string('k', 32) }).Build();

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Path; public bool HasKey;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Path = request.RequestUri!.AbsolutePath; HasKey = request.Headers.Contains("X-Analytics-Key");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Counter : IWardApplicationCounter
    {
        public WardApplicationCounts? Result = new(0, 0);
        public string? LastWard;
        public Task<WardApplicationCounts> Count(string wardCode, CancellationToken ct)
        {
            LastWard = wardCode;
            return Result is null ? throw new HttpRequestException("down") : Task.FromResult(Result);
        }
    }

    // InMemory không có khóa advisory của PostgreSQL; giữ đúng phần lưu khi thành công, bỏ khi lỗi.
    private sealed class Rbac(IamDbContext db) : IRbacStore
    {
        public bool Administrator = true;
        public List<(string Action, string Details)> Entries { get; } = [];
        public async Task<Result<T>> Exclusive<T>(Func<Task<Result<T>>> operation, CancellationToken ct)
        {
            db.ChangeTracker.Clear();
            var result = await operation();
            if (result.IsSuccess) await db.SaveChangesAsync(ct); else db.ChangeTracker.Clear();
            return result;
        }
        public Task<bool> IsAdministrator(Guid userId, CancellationToken ct) => Task.FromResult(Administrator);
        public Task<bool> HasPermission(Guid userId, string permission, CancellationToken ct) => Task.FromResult(true);
        public void Audit(Guid actorId, string action, Guid? userId, int? roleId, int? permissionId, string details) => Entries.Add((action, details));
        public Task<bool> IsLastActiveAdministrator(Guid userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<Role?> FindRole(int id, CancellationToken ct) => throw new NotSupportedException();
        public Task<Permission?> FindPermission(int id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> UserExists(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RoleIsAssigned(int id, CancellationToken ct) => throw new NotSupportedException();
        public Task<UserRole?> FindAssignment(Guid userId, int roleId, CancellationToken ct) => throw new NotSupportedException();
        public Task<RbacPage<RoleDto>> ListRoles(int page, int pageSize, CancellationToken ct) => throw new NotSupportedException();
        public Task<PermissionDto[]> ListPermissions(CancellationToken ct) => throw new NotSupportedException();
        public Task<RoleDto[]> UserRoles(Guid userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<RbacPage<AuditDto>> ListAudit(int page, int pageSize, CancellationToken ct) => throw new NotSupportedException();
        public void AddRole(Role role) => throw new NotSupportedException();
        public void DeleteRole(Role role) => throw new NotSupportedException();
        public void AddAssignment(UserRole assignment) => throw new NotSupportedException();
        public void DeleteAssignment(UserRole assignment) => throw new NotSupportedException();
        public void DeletePermission(RolePermission permission) => throw new NotSupportedException();
        public Task Save(CancellationToken ct) => throw new NotSupportedException();
    }
}
