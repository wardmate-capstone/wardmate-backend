using Microsoft.EntityFrameworkCore;
using WardMate.Services.DocumentForm.Domain.Entities;

namespace WardMate.Services.DocumentForm.Application.Interfaces;

/// <summary>
/// Abstraction interface cho Document & Form DbContext.
/// </summary>
public interface IDocumentDbContext
{
    DbSet<FormTemplate> FormTemplates { get; }
    DbSet<FormTemplateVersion> FormTemplateVersions { get; }
    DbSet<ApplicationForm> ApplicationForms { get; }
    DbSet<SupportingDocument> SupportingDocuments { get; }
    DbSet<GeneratedDocument> GeneratedDocuments { get; }
    DbSet<UserSubmission> UserSubmissions { get; }
    DbSet<ApprovedQr> ApprovedQrs { get; }
    DbSet<SubmissionFileVersion> SubmissionFileVersions { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Khóa theo cặp (submissionId, documentType) để tuần tự hóa kiểm tra và kết xuất PDF,
    /// tránh 2 request song song tạo trùng bản PDF.
    /// </summary>
    Task<IPdfGenerationLock> AcquirePdfGenerationLockAsync(
        Guid submissionId,
        string documentType,
        CancellationToken cancellationToken = default);
}

public interface IPdfGenerationLock : IAsyncDisposable
{
    Task CompleteAsync(CancellationToken cancellationToken = default);
}
