using System.Collections.Concurrent;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WardMate.Services.DocumentForm.Application.Commands;
using WardMate.Services.DocumentForm.Domain.Entities;
using WardMate.Services.DocumentForm.Infrastructure.Persistence;
using WardMate.SharedKernel.Blob;
using WardMate.SharedKernel.Common;

namespace WardMate.UnitTests.DocumentForm;

public sealed class OfficerAnnotateTransferTests
{
    private sealed class MemoryBlobs : IBlobStorageClient
    {
        public readonly ConcurrentDictionary<string, byte[]> Files = new();

        public async Task<string> UploadAsync(Stream stream, string blobName, string contentType, string? containerName = null, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            Files[blobName] = ms.ToArray();
            return $"https://blob.test/form-templates/{blobName}";
        }

        public Task<Stream?> DownloadAsync(string blobName, string? containerName = null, CancellationToken ct = default) =>
            Task.FromResult<Stream?>(Files.TryGetValue(blobName, out var b) ? new MemoryStream(b) : null);

        public Task DeleteAsync(string blobName, string? containerName = null, CancellationToken ct = default)
        {
            Files.TryRemove(blobName, out _);
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string blobName, string? containerName = null, CancellationToken ct = default) =>
            Task.FromResult(Files.ContainsKey(blobName));

        public Task<string> GenerateSasUrlAsync(string blobName, TimeSpan validFor, string? containerName = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static byte[] ValidDocxBytes()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(new Paragraph(new Run(new Text("Tờ khai đã ghi chú")))));
        }
        return stream.ToArray();
    }

    [Fact]
    public async Task AnnotateDocx_Aborts_and_deletes_orphan_blob_when_assignment_transfers_mid_upload()
    {
        await using var db = new DocumentDbContext(
            new DbContextOptionsBuilder<DocumentDbContext>().UseInMemoryDatabase($"doc_annotate_{Guid.NewGuid():N}").Options);
        var blobs = new MemoryBlobs();
        var submission = new UserSubmission(Guid.NewGuid(), Guid.NewGuid(), "https://blob.test/form-templates/orig.docx", "tk.docx", 123);
        submission.LinkApplication(Guid.NewGuid(), Guid.NewGuid());
        submission.Submit("citizen");
        db.UserSubmissions.Add(submission);
        await db.SaveChangesAsync();

        var originalUrl = submission.BlobUrl;
        var handler = new SaveOfficerAnnotatedDocxCommandHandler(db, blobs, NullLogger<SaveOfficerAnnotatedDocxCommandHandler>.Instance);

        await using var ms = new MemoryStream(ValidDocxBytes());
        var result = await handler.Handle(new SaveOfficerAnnotatedDocxCommand(
            submission.Id,
            ms,
            "annotated.docx",
            ms.Length,
            Guid.NewGuid(),
            "fd1",
            _ => Task.FromResult<Error?>(Error.Forbidden("document.application_forbidden", "Hồ sơ không thuộc người đăng nhập."))), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
        Assert.Equal("document.application_forbidden", result.Error.Code);
        Assert.Empty(blobs.Files);

        var persisted = await db.UserSubmissions.AsNoTracking().SingleAsync(x => x.Id == submission.Id);
        Assert.Equal(originalUrl, persisted.BlobUrl);
    }

    [Fact]
    public async Task AnnotateDocx_Succeeds_when_write_access_remains_valid()
    {
        await using var db = new DocumentDbContext(
            new DbContextOptionsBuilder<DocumentDbContext>().UseInMemoryDatabase($"doc_annotate_ok_{Guid.NewGuid():N}").Options);
        var blobs = new MemoryBlobs();
        var submission = new UserSubmission(Guid.NewGuid(), Guid.NewGuid(), "https://blob.test/form-templates/orig.docx", "tk.docx", 123);
        submission.LinkApplication(Guid.NewGuid(), Guid.NewGuid());
        submission.Submit("citizen");
        db.UserSubmissions.Add(submission);
        await db.SaveChangesAsync();

        var handler = new SaveOfficerAnnotatedDocxCommandHandler(db, blobs, NullLogger<SaveOfficerAnnotatedDocxCommandHandler>.Instance);

        await using var ms = new MemoryStream(ValidDocxBytes());
        var result = await handler.Handle(new SaveOfficerAnnotatedDocxCommand(
            submission.Id,
            ms,
            "annotated.docx",
            ms.Length,
            Guid.NewGuid(),
            "fd2",
            _ => Task.FromResult<Error?>(null)), default);

        Assert.True(result.IsSuccess);
        Assert.Single(blobs.Files);
        var persisted = await db.UserSubmissions.AsNoTracking().SingleAsync(x => x.Id == submission.Id);
        Assert.StartsWith("https://blob.test/form-templates/officer-annotations/", persisted.BlobUrl);
    }
}
