using System.Collections.Concurrent;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WardMate.Services.DocumentForm.Application.Commands;
using WardMate.Services.DocumentForm.Application.Interfaces;
using WardMate.Services.DocumentForm.Domain.Entities;
using WardMate.Services.DocumentForm.Infrastructure.Persistence;
using WardMate.SharedKernel.Blob;

namespace WardMate.UnitTests.DocumentForm;

public sealed class GeneratePdfDeduplicationTests
{
    private sealed class FakeBlobs : IBlobStorageClient
    {
        public readonly ConcurrentDictionary<string, byte[]> Files = new();
        public int UploadCount => _uploadCount;
        private int _uploadCount;

        public async Task<string> UploadAsync(Stream stream, string blobName, string contentType, string? containerName = null, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _uploadCount);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            Files[blobName] = ms.ToArray();
            return $"https://blob.test/wardmate-files/{blobName}";
        }

        public Task<Stream?> DownloadAsync(string blobName, string? containerName = null, CancellationToken ct = default)
            => Task.FromResult<Stream?>(Files.TryGetValue(blobName, out var bytes) ? new MemoryStream(bytes) : null);

        public Task DeleteAsync(string blobName, string? containerName = null, CancellationToken ct = default)
        {
            Files.TryRemove(blobName, out _);
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string blobName, string? containerName = null, CancellationToken ct = default)
            => Task.FromResult(Files.ContainsKey(blobName));

        public Task<string> GenerateSasUrlAsync(string blobName, TimeSpan validFor, string? containerName = null, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class CountingRenderEngine(int delayMs = 0) : IPdfRenderEngine
    {
        private int _renderCount;
        public int RenderCount => _renderCount;

        public async Task<Stream> RenderDocxToPdfAsync(Stream docxStream, string fileName, CancellationToken cancellationToken = default)
        {
            if (delayMs > 0) await Task.Delay(delayMs, cancellationToken);
            Interlocked.Increment(ref _renderCount);
            return new MemoryStream("%PDF-1.4 mock"u8.ToArray());
        }

        public Task<Stream> MergePdfsAsync(IReadOnlyList<(Stream Stream, string FileName)> pdfStreams, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeQrStamper : IDocxQrStamper
    {
        public Stream StampQr(Stream docxStream, byte[] qrImagePng) => throw new NotSupportedException();
    }

    private sealed class FakeQrService : IApprovedQrService
    {
        public ApprovedQr Generate(Guid applicationId, Guid? submissionId = null)
            => new(applicationId, submissionId, $"https://wardmate.test/api/v1/public/applications/{applicationId}/pdf-redirect", [1, 2, 3]);
    }

    private static byte[] ValidDocxBytes()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(new Paragraph(new Run(new Text("Tờ khai mẫu")))));
        }
        return stream.ToArray();
    }

    private static DocumentDbContext CreateDb(string dbName) =>
        new(new DbContextOptionsBuilder<DocumentDbContext>().UseInMemoryDatabase(dbName).Options);

    private static (Guid ApplicationId, Guid ApplicantId, UserSubmission Submission) SeedReadySubmission(
        DocumentDbContext db,
        FakeBlobs blobs,
        Guid? applicationId = null)
    {
        var appId = applicationId ?? Guid.NewGuid();
        var applicantId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var checklistId = Guid.NewGuid();
        var docxBlobName = $"submissions/{Guid.NewGuid():N}.docx";
        blobs.Files[docxBlobName] = ValidDocxBytes();

        var submission = new UserSubmission(
            templateId,
            applicantId,
            $"https://blob.test/wardmate-files/{docxBlobName}",
            "TK1-TS.docx",
            blobs.Files[docxBlobName].Length);
        submission.LinkApplication(appId, checklistId);
        submission.Submit("citizen");
        submission.ConfirmReadiness(Guid.NewGuid(), "officer");
        db.UserSubmissions.Add(submission);
        db.SaveChanges();
        return (appId, applicantId, submission);
    }

    private static GeneratePdfDocumentCommandHandler CreateHandler(
        DocumentDbContext db,
        FakeBlobs blobs,
        CountingRenderEngine engine) =>
        new(db, blobs, engine, new FakeQrStamper(), new FakeQrService(), NullLogger<GeneratePdfDocumentCommandHandler>.Instance);

    [Fact]
    public async Task Calling_generate_pdf_twice_renders_once_and_returns_same_record()
    {
        var dbName = $"pdf_dedup_{Guid.NewGuid():N}";
        await using var db = CreateDb(dbName);
        var blobs = new FakeBlobs();
        var engine = new CountingRenderEngine();
        var (appId, applicantId, submission) = SeedReadySubmission(db, blobs);
        var handler = CreateHandler(db, blobs, engine);

        var first = await handler.Handle(new GeneratePdfDocumentCommand(
            appId, "ORIGINAL_SUBMISSION", submission.Id, CallerUserId: applicantId), default);
        var second = await handler.Handle(new GeneratePdfDocumentCommand(
            appId, " original_submission ", submission.Id, CallerUserId: applicantId), default);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value.Id, second.Value.Id);
        Assert.Equal(first.Value.PdfBlobUrl, second.Value.PdfBlobUrl);
        Assert.Equal(first.Value.CreatedAtUtc, second.Value.CreatedAtUtc);
        Assert.Equal(1, engine.RenderCount);
        Assert.Equal(1, blobs.UploadCount);
        Assert.Equal(1, await db.GeneratedDocuments.CountAsync(d => d.SubmissionId == submission.Id && !d.IsDeleted));
    }

    [Fact]
    public async Task Existing_pdf_still_upgrades_legacy_qr_without_re_rendering()
    {
        var dbName = $"pdf_qr_{Guid.NewGuid():N}";
        await using var db = CreateDb(dbName);
        var blobs = new FakeBlobs();
        var engine = new CountingRenderEngine();
        var (appId, applicantId, submission) = SeedReadySubmission(db, blobs);

        // Seed legacy /qr-lookup QR and an existing up-to-date PDF
        db.ApprovedQrs.Add(new ApprovedQr(appId, submission.Id, $"https://wardmate.test/api/v1/public/qr-lookup?applicationId={appId}", [9, 9]));
        var existingBlob = $"generated-documents/{appId}/original_submission_{Guid.NewGuid():N}.pdf";
        blobs.Files[existingBlob] = "%PDF-1.4 cached"u8.ToArray();
        var cachedDoc = new GeneratedDocument(appId, "ORIGINAL_SUBMISSION", $"https://blob.test/wardmate-files/{existingBlob}", "citizen", submission.Id);
        cachedDoc.SetCreated(submission.ReviewedAt!.Value.AddSeconds(1));
        db.GeneratedDocuments.Add(cachedDoc);
        await db.SaveChangesAsync();

        var handler = CreateHandler(db, blobs, engine);
        var res = await handler.Handle(new GeneratePdfDocumentCommand(
            appId, "ORIGINAL_SUBMISSION", submission.Id, CallerUserId: applicantId), default);

        Assert.True(res.IsSuccess);
        Assert.Equal(cachedDoc.Id, res.Value.Id);
        Assert.Equal(0, engine.RenderCount);
        Assert.Equal(0, blobs.UploadCount);
        var qr = await db.ApprovedQrs.SingleAsync(q => q.ApplicationId == appId);
        Assert.Contains("/pdf-redirect", qr.QrCodeValue);
    }

    [Fact]
    public async Task Reconfirming_submission_after_revision_creates_new_pdf_version()
    {
        var dbName = $"pdf_rev_{Guid.NewGuid():N}";
        await using var db = CreateDb(dbName);
        var blobs = new FakeBlobs();
        var engine = new CountingRenderEngine();
        var (appId, applicantId, submission) = SeedReadySubmission(db, blobs);

        // Simulate an older PDF created before the latest officer confirmation
        var oldBlob = $"generated-documents/{appId}/original_submission_old.pdf";
        blobs.Files[oldBlob] = "%PDF-1.4 old"u8.ToArray();
        var oldDoc = new GeneratedDocument(appId, "ORIGINAL_SUBMISSION", $"https://blob.test/wardmate-files/{oldBlob}", "citizen", submission.Id);
        oldDoc.SetCreated(submission.ReviewedAt!.Value.AddMinutes(-5));
        db.GeneratedDocuments.Add(oldDoc);
        await db.SaveChangesAsync();

        var handler = CreateHandler(db, blobs, engine);
        var regenerated = await handler.Handle(new GeneratePdfDocumentCommand(
            appId, "ORIGINAL_SUBMISSION", submission.Id, CallerUserId: applicantId), default);

        Assert.True(regenerated.IsSuccess);
        Assert.NotEqual(oldDoc.Id, regenerated.Value.Id);
        Assert.Equal(1, engine.RenderCount);
        Assert.Equal(1, blobs.UploadCount);
    }

    [Fact]
    public async Task Missing_blob_for_cached_pdf_triggers_re_render_and_soft_deletes_stale_row()
    {
        var dbName = $"pdf_missing_blob_{Guid.NewGuid():N}";
        await using var db = CreateDb(dbName);
        var blobs = new FakeBlobs();
        var engine = new CountingRenderEngine();
        var (appId, applicantId, submission) = SeedReadySubmission(db, blobs);

        var missingDoc = new GeneratedDocument(
            appId,
            "ORIGINAL_SUBMISSION",
            $"https://blob.test/wardmate-files/generated-documents/{appId}/lost.pdf",
            "citizen",
            submission.Id);
        missingDoc.SetCreated(submission.ReviewedAt!.Value.AddSeconds(1));
        db.GeneratedDocuments.Add(missingDoc);
        await db.SaveChangesAsync();

        var handler = CreateHandler(db, blobs, engine);
        var result = await handler.Handle(new GeneratePdfDocumentCommand(
            appId, "ORIGINAL_SUBMISSION", submission.Id, CallerUserId: applicantId), default);

        Assert.True(result.IsSuccess);
        Assert.NotEqual(missingDoc.Id, result.Value.Id);
        Assert.Equal(1, engine.RenderCount);
        Assert.Equal(1, blobs.UploadCount);
        var reloadedMissing = await db.GeneratedDocuments.SingleAsync(d => d.Id == missingDoc.Id);
        Assert.True(reloadedMissing.IsDeleted);
    }

    [Fact]
    public async Task Concurrent_requests_for_same_submission_render_and_store_only_once()
    {
        var dbName = $"pdf_concurrent_{Guid.NewGuid():N}";
        var blobs = new FakeBlobs();
        var engine = new CountingRenderEngine(delayMs: 80);

        Guid appId, applicantId, submissionId;
        await using (var seedDb = CreateDb(dbName))
        {
            var seeded = SeedReadySubmission(seedDb, blobs);
            appId = seeded.ApplicationId;
            applicantId = seeded.ApplicantId;
            submissionId = seeded.Submission.Id;
        }

        await using var db1 = CreateDb(dbName);
        await using var db2 = CreateDb(dbName);
        var h1 = CreateHandler(db1, blobs, engine);
        var h2 = CreateHandler(db2, blobs, engine);

        var results = await Task.WhenAll(
            h1.Handle(new GeneratePdfDocumentCommand(appId, "ORIGINAL_SUBMISSION", submissionId, CallerUserId: applicantId), default),
            h2.Handle(new GeneratePdfDocumentCommand(appId, "ORIGINAL_SUBMISSION", submissionId, CallerUserId: applicantId), default));

        Assert.All(results, r => Assert.True(r.IsSuccess));
        Assert.Equal(results[0].Value.Id, results[1].Value.Id);
        Assert.Equal(results[0].Value.PdfBlobUrl, results[1].Value.PdfBlobUrl);
        Assert.Equal(1, engine.RenderCount);
        Assert.Equal(1, blobs.UploadCount);

        await using var verifyDb = CreateDb(dbName);
        Assert.Equal(1, await verifyDb.GeneratedDocuments.CountAsync(d => d.SubmissionId == submissionId && !d.IsDeleted));
    }

    [Fact]
    public async Task Different_document_type_or_submission_in_same_application_still_generates_own_pdf()
    {
        var dbName = $"pdf_distinct_{Guid.NewGuid():N}";
        await using var db = CreateDb(dbName);
        var blobs = new FakeBlobs();
        var engine = new CountingRenderEngine();
        var (appId, applicantId, s1) = SeedReadySubmission(db, blobs);
        var docx2 = $"submissions/{Guid.NewGuid():N}.docx";
        blobs.Files[docx2] = ValidDocxBytes();
        var s2 = new UserSubmission(Guid.NewGuid(), applicantId, $"https://blob.test/wardmate-files/{docx2}", "TK2.docx", blobs.Files[docx2].Length);
        s2.LinkApplication(appId, Guid.NewGuid());
        s2.Submit("citizen");
        s2.ConfirmReadiness(Guid.NewGuid(), "officer");
        db.UserSubmissions.Add(s2);
        await db.SaveChangesAsync();

        var handler = CreateHandler(db, blobs, engine);
        var r1 = await handler.Handle(new GeneratePdfDocumentCommand(appId, "ORIGINAL_SUBMISSION", s1.Id, CallerUserId: applicantId), default);
        var r2 = await handler.Handle(new GeneratePdfDocumentCommand(appId, "CUSTOM_TYPE", s1.Id, CallerUserId: applicantId), default);
        var r3 = await handler.Handle(new GeneratePdfDocumentCommand(appId, "ORIGINAL_SUBMISSION", s2.Id, CallerUserId: applicantId), default);

        Assert.True(r1.IsSuccess && r2.IsSuccess && r3.IsSuccess);
        Assert.Equal(3, new[] { r1.Value.Id, r2.Value.Id, r3.Value.Id }.Distinct().Count());
        Assert.Equal(3, engine.RenderCount);
    }
}
