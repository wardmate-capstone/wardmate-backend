using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.SharedKernel.Blob;
using WardMate.UnitTests.Support;

namespace WardMate.UnitTests.Workflow;

public sealed class OfficerLeaveScheduleValidationTests
{
    private static readonly Guid OfficerId = Guid.NewGuid();
    private static readonly Guid OtherOfficerId = Guid.NewGuid();
    private static readonly ReviewActor Manager = new(Guid.NewGuid(), IsOfficer: false, WardCode: "W01", IsManager: true, FullName: "Lãnh đạo");
    private static readonly ReviewActor Officer = new(OfficerId, IsOfficer: true, WardCode: "W01", IsManager: false, FullName: "Cán bộ A");

    private sealed class EmptyDirectory : IDispatchDirectory
    {
        public Task<DispatchOfficer[]> Officers(string token, CancellationToken ct) => Task.FromResult<DispatchOfficer[]>([]);
    }

    private sealed class MemoryBlobClient : IBlobStorageClient
    {
        public readonly Dictionary<string, byte[]> Storage = new();

        public Task<string> UploadAsync(Stream content, string blobName, string contentType, string? containerName = null, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            Storage[blobName] = ms.ToArray();
            return Task.FromResult($"https://fake.blob/{blobName}");
        }

        public Task<Stream?> DownloadAsync(string blobName, string? containerName = null, CancellationToken ct = default)
            => Task.FromResult<Stream?>(Storage.TryGetValue(blobName, out var bytes) ? new MemoryStream(bytes) : null);

        public Task DeleteAsync(string blobName, string? containerName = null, CancellationToken ct = default)
        {
            Storage.Remove(blobName);
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string blobName, string? containerName = null, CancellationToken ct = default)
            => Task.FromResult(Storage.ContainsKey(blobName));

        public Task<string> GenerateSasUrlAsync(string blobName, TimeSpan validFor, string? containerName = null, CancellationToken ct = default)
            => Task.FromResult($"https://fake.blob/{blobName}?sas=true");
    }

    private static WorkflowDbContext CreateDb() => new(
        new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase("LeaveScheduleCheck_" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static DateTimeOffset Vn(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(7));

    private static byte[] CreateValidDocx()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var contentTypes = zip.CreateEntry("[Content_Types].xml");
            using (var stream = contentTypes.Open())
                stream.Write(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>"));

            var rels = zip.CreateEntry("_rels/.rels");
            using (var stream = rels.Open())
                stream.Write(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>"));

            var doc = zip.CreateEntry("word/document.xml");
            using (var stream = doc.Open())
                stream.Write(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Đơn xin nghỉ</w:t></w:r></w:p></w:body></w:document>"));
        }
        return ms.ToArray();
    }

    private static IConfiguration ConfigWithWordRequired(bool requireWord) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WorkSchedule:SharedLeaveTemplate:RequireWord"] = requireWord ? "true" : "false"
            })
            .Build();

    [Fact]
    public async Task RequestLeave_rejects_unscheduled_or_cancelled_shift_days_and_wrong_time_window()
    {
        using var db = CreateDb();
        db.Shifts.AddRange(
            new OfficerShift
            {
                OfficerId = OfficerId, WardCode = "W01", Version = 1,
                StartsAtUtc = Vn(2026, 12, 10, 13, 0).UtcDateTime,
                EndsAtUtc = Vn(2026, 12, 10, 17, 0).UtcDateTime
            },
            new OfficerShift
            {
                OfficerId = OfficerId, WardCode = "W01", Version = 1,
                StartsAtUtc = Vn(2026, 12, 11, 8, 0).UtcDateTime,
                EndsAtUtc = Vn(2026, 12, 11, 17, 0).UtcDateTime,
                CancelledAtUtc = Vn(2026, 12, 8, 9, 0).UtcDateTime
            },
            new OfficerShift
            {
                OfficerId = OtherOfficerId, WardCode = "W01", Version = 1,
                StartsAtUtc = Vn(2026, 12, 12, 8, 0).UtcDateTime,
                EndsAtUtc = Vn(2026, 12, 12, 17, 0).UtcDateTime
            });
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 12, 9, 8, 0));
        var service = new StaffingService(db, new EmptyDirectory(), clock, ConfigWithWordRequired(false));

        // 1. Morning of Dec 10 when only afternoon shift exists
        var morningOnly = await service.RequestLeave(Officer, new(Vn(2026, 12, 10, 8, 0), Vn(2026, 12, 10, 12, 0), "Nghỉ sáng"), default);
        Assert.NotNull(morningOnly.Error);
        Assert.Equal(400, morningOnly.Error.Status);
        Assert.Equal("staffing.no_scheduled_shift", morningOnly.Error.Code);
        Assert.Contains("10/12/2026", morningOnly.Error.Message);

        // 2. Cancelled shift day (Dec 11)
        var cancelledDay = await service.RequestLeave(Officer, new(Vn(2026, 12, 11, 8, 0), Vn(2026, 12, 11, 17, 0), "Nghỉ ngày hủy ca"), default);
        Assert.NotNull(cancelledDay.Error);
        Assert.Equal(400, cancelledDay.Error.Status);
        Assert.Equal("staffing.no_scheduled_shift", cancelledDay.Error.Code);
        Assert.Contains("11/12/2026", cancelledDay.Error.Message);

        // 3. Multi-day spanning scheduled Dec 10 and unscheduled Dec 12 (shift belongs to another officer)
        var spanningMissing = await service.RequestLeave(Officer, new(Vn(2026, 12, 10, 13, 0), Vn(2026, 12, 12, 17, 0), "Nghỉ dài ngày"), default);
        Assert.NotNull(spanningMissing.Error);
        Assert.Equal(400, spanningMissing.Error.Status);
        Assert.Equal("staffing.no_scheduled_shift", spanningMissing.Error.Code);
        Assert.Contains("11/12/2026", spanningMissing.Error.Message);
    }

    [Fact]
    public async Task RequestLeave_succeeds_when_every_local_day_has_an_active_scheduled_shift()
    {
        using var db = CreateDb();
        db.Shifts.AddRange(
            new OfficerShift
            {
                OfficerId = OfficerId, WardCode = "W01", Version = 1,
                StartsAtUtc = Vn(2026, 12, 10, 8, 0).UtcDateTime,
                EndsAtUtc = Vn(2026, 12, 10, 17, 0).UtcDateTime
            },
            new OfficerShift
            {
                OfficerId = OfficerId, WardCode = "W01", Version = 1,
                StartsAtUtc = Vn(2026, 12, 11, 8, 0).UtcDateTime,
                EndsAtUtc = Vn(2026, 12, 11, 17, 0).UtcDateTime
            });
        await db.SaveChangesAsync();

        var clock = new MutableTime(Vn(2026, 12, 9, 8, 0));
        var service = new StaffingService(db, new EmptyDirectory(), clock, ConfigWithWordRequired(false));

        var created = await service.RequestLeave(Officer, new(Vn(2026, 12, 10, 0, 0), Vn(2026, 12, 12, 0, 0), "Nghỉ phép 2 ngày có lịch"), default);
        Assert.Null(created.Error);
        Assert.NotNull(created.Value);
        Assert.Equal("PENDING", created.Value.Status);
    }

    [Fact]
    public async Task LeaveDraft_Create_Edit_and_Submit_enforce_scheduled_shifts()
    {
        using var db = CreateDb();
        var blobClient = new MemoryBlobClient();
        var clock = new MutableTime(Vn(2026, 12, 9, 8, 0));
        var config = ConfigWithWordRequired(true);
        var drafts = new LeaveDraftService(db, config, clock, blobClient);

        var docxBytes = CreateValidDocx();
        using var tplStream = new MemoryStream(docxBytes);
        var uploadedTpl = await drafts.UploadTemplate(Manager, tplStream, "mau.docx", default);
        Assert.Null(uploadedTpl.Error);
        var templateId = uploadedTpl.Value!.Id;

        var shiftDay1 = new OfficerShift
        {
            OfficerId = OfficerId, WardCode = "W01", Version = 1,
            StartsAtUtc = Vn(2026, 12, 14, 8, 0).UtcDateTime,
            EndsAtUtc = Vn(2026, 12, 14, 17, 0).UtcDateTime
        };
        db.Shifts.Add(shiftDay1);
        await db.SaveChangesAsync();

        // Create on unscheduled day Dec 15 -> 400 leave.no_scheduled_shift
        var unscheduledCreate = await drafts.Create(Officer, new(Vn(2026, 12, 15, 8, 0), Vn(2026, 12, 15, 17, 0), "Chưa có lịch", templateId), Guid.NewGuid(), default);
        Assert.NotNull(unscheduledCreate.Error);
        Assert.Equal(400, unscheduledCreate.Error.Status);
        Assert.Equal("leave.no_scheduled_shift", unscheduledCreate.Error.Code);

        // Create on scheduled day Dec 14 -> succeeds
        var scheduledCreate = await drafts.Create(Officer, new(Vn(2026, 12, 14, 8, 0), Vn(2026, 12, 14, 17, 0), "Có lịch ngày 14", templateId), Guid.NewGuid(), default);
        Assert.Null(scheduledCreate.Error);
        var draft = scheduledCreate.Value!;

        // Edit to unscheduled day Dec 15 -> 400 leave.no_scheduled_shift
        var badEdit = await drafts.Edit(Officer, draft.Id, new(Vn(2026, 12, 15, 8, 0), Vn(2026, 12, 15, 17, 0), "Đổi sang ngày chưa có lịch", draft.Version), default);
        Assert.NotNull(badEdit.Error);
        Assert.Equal(400, badEdit.Error.Status);
        Assert.Equal("leave.no_scheduled_shift", badEdit.Error.Code);

        // Upload edited Word doc for scheduled day Dec 14
        using var wordStream = new MemoryStream(docxBytes);
        var savedWord = await drafts.Upload(Officer, draft.Id, draft.Version, draft.MetadataVersion, wordStream, "don-14.docx", default);
        Assert.Null(savedWord.Error);
        var revised = savedWord.Value!;

        // Cancel shift before Submit -> Submit must reject with 400 leave.no_scheduled_shift
        shiftDay1.CancelledAtUtc = Vn(2026, 12, 9, 10, 0).UtcDateTime;
        await db.SaveChangesAsync();

        var rejectedSubmit = await drafts.Submit(Officer, revised.Id, new(revised.Version, revised.DocumentRevisionId!.Value, revised.MetadataVersion), Guid.NewGuid(), default);
        Assert.NotNull(rejectedSubmit.Error);
        Assert.Equal(400, rejectedSubmit.Error.Status);
        Assert.Equal("leave.no_scheduled_shift", rejectedSubmit.Error.Code);
    }
}
