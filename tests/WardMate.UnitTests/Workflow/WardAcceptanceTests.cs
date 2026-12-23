using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;

namespace WardMate.UnitTests.Workflow;

// WARD-LIFECYCLE-01: phường ngừng nhận không tạo/nộp lần đầu được; đếm hồ sơ còn lại cho IAM.
public sealed class WardAcceptanceTests
{
    private static readonly Guid Citizen = Guid.NewGuid();

    private static WorkflowHandlers Handlers(ApplicationRecord a, string? status, bool down = false) =>
        new(new Store(a), new Catalog(), TimeProvider.System, new Directory(status, down), new ReviewDeadlinePolicy());
    private static ApplicationRecord Draft(string status = ApplicationStates.Draft) =>
        new() { UserId = Citizen, WardCode = "W01", Status = status, ProcedureTitle = "Thủ tục", FormData = "{}", ApplicationCode = "HS-1" };

    [Theory]
    [InlineData("NOT_ACCEPTING", 409, "ward.not_accepting")]
    [InlineData("INACTIVE", 409, "ward.inactive")]
    [InlineData(null, 400, "application.invalid_ward")]
    public async Task Create_and_first_submit_are_blocked(string? ward, int status, string code)
    {
        var a = Draft();
        var created = await Handlers(a, ward).Handle(new CreateApplicationCommand(Citizen,
            new CreateApplicationInput(Guid.NewGuid(), JsonSerializer.SerializeToElement(new { }), null, "W01")), default);
        var submitted = await Handlers(a, ward).Handle(new SubmitApplicationCommand(Citizen, a.Id), default);
        Assert.Equal((status, code), (created.Error!.Status, created.Error.Code));
        Assert.Equal((status, code), (submitted.Error!.Status, submitted.Error.Code));
        Assert.Equal(ApplicationStates.Draft, a.Status);
    }

    [Fact]
    public async Task Active_ward_accepts_first_submit()
    {
        var a = Draft();
        Assert.Null((await Handlers(a, "ACTIVE").Handle(new SubmitApplicationCommand(Citizen, a.Id), default)).Error);
        Assert.Equal(ApplicationStates.Submitted, a.Status);
    }

    [Fact]
    public async Task Iam_failure_keeps_the_draft()
    {
        var a = Draft();
        var error = (await Handlers(a, "ACTIVE", down: true).Handle(new SubmitApplicationCommand(Citizen, a.Id), default)).Error!;
        Assert.Equal((503, "application.iam_unavailable"), (error.Status, error.Code));
        Assert.Equal(ApplicationStates.Draft, a.Status);
    }

    [Theory]
    [InlineData("""[{"code":"W01","name":"Phường 1","status":"NOT_ACCEPTING"}]""", "NOT_ACCEPTING")]
    [InlineData("""[{"code":"W01","name":"Phường 1"}]""", "ACTIVE")]   // IAM bản cũ
    [InlineData("[]", null)]
    public async Task Directory_reads_status_of_all_wards(string body, string? expected)
    {
        var handler = new Http(body);
        var directory = new WorkflowDirectory(new HttpClient(handler) { BaseAddress = new Uri("http://iam/") });
        Assert.Equal(expected, await directory.WardStatus("W01", default));
        Assert.Equal(expected is null ? null : "Phường 1", await directory.WardName("W01", default));
        Assert.Equal("?includeInactive=true", handler.Query);
    }

    [Fact]
    public async Task Counts_split_open_and_ready_for_one_ward()
    {
        await using var db = new WorkflowDbContext(new DbContextOptionsBuilder<WorkflowDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        foreach (var s in new[] { "DRAFT", "SUBMITTED", "UNDER_REVIEW", "NEED_REVISION", "NEED_REVISION", "DOCUMENTS_READY", "OFFICIALLY_RECEIVED", "CANCELLED" })
            db.Applications.Add(Draft(s));
        var other = Draft("SUBMITTED"); other.WardCode = "W02"; db.Applications.Add(other);
        await db.SaveChangesAsync();
        var source = new WorkflowAnalyticsSource(db, TimeProvider.System);
        Assert.Equal(new WardApplicationCounts(4, 1), await source.WardCounts("W01", default));
        Assert.Equal(new WardApplicationCounts(0, 0), await source.WardCounts("W03", default));
    }

    private sealed class Http(string body) : HttpMessageHandler
    {
        public string? Query;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Query = request.RequestUri!.Query;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }
    private sealed class Store(ApplicationRecord a) : IApplicationStore
    {
        public Task Add(ApplicationRecord application, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> NextCode(DateTime now, CancellationToken ct) => Task.FromResult("HS-1");
        public Task<ApplicationRecord?> Get(Guid userId, Guid id, CancellationToken ct) => Task.FromResult<ApplicationRecord?>(a);
        public Task<ApplicationPage> List(Guid userId, int page, int pageSize, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkflowResult<ApplicationDto>> WithLock(Guid userId, Guid id, Func<ApplicationRecord, Task<WorkflowResult<ApplicationDto>>> operation, CancellationToken ct) => operation(a);
    }
    private sealed class Catalog : IProcedureCatalogClient
    {
        public Task<WorkflowResult<ProcedureSnapshot>> Get(Guid procedureId, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Directory(string? status, bool down) : IWorkflowDirectory
    {
        public Task<string?> WardStatus(string code, CancellationToken ct) => down ? throw new HttpRequestException("down") : Task.FromResult(status);
        public Task<WorkflowAccess?> Access(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<OfficerTarget?> Officer(Guid id, string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> WardName(string code, CancellationToken ct) => throw new NotSupportedException();
    }
}
