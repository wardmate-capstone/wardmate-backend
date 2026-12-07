using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using WardMate.Services.DocumentForm.Application.Interfaces;
using WardMate.Services.DocumentForm.Domain.Entities;

namespace WardMate.Services.DocumentForm.Infrastructure.Persistence;

public sealed class DocumentDbContext : DbContext, IDocumentDbContext
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> InProcessGenerationLocks = new();

    public DocumentDbContext(DbContextOptions<DocumentDbContext> options)
        : base(options)
    {
    }

    public DbSet<FormTemplate> FormTemplates => Set<FormTemplate>();
    public DbSet<FormTemplateVersion> FormTemplateVersions => Set<FormTemplateVersion>();
    public DbSet<ApplicationForm> ApplicationForms => Set<ApplicationForm>();
    public DbSet<SupportingDocument> SupportingDocuments => Set<SupportingDocument>();
    public DbSet<GeneratedDocument> GeneratedDocuments => Set<GeneratedDocument>();
    public DbSet<UserSubmission> UserSubmissions => Set<UserSubmission>();
    public DbSet<ApprovedQr> ApprovedQrs => Set<ApprovedQr>();
    public DbSet<SubmissionFileVersion> SubmissionFileVersions => Set<SubmissionFileVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("uuid-ossp");
        modelBuilder.HasDefaultSchema("document");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DocumentDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }

    public async Task<IPdfGenerationLock> AcquirePdfGenerationLockAsync(
        Guid submissionId,
        string documentType,
        CancellationToken cancellationToken = default)
    {
        var lockKey = $"pdf-gen:{submissionId:N}:{documentType}";
        if (Database.IsRelational())
        {
            var tx = await Database.BeginTransactionAsync(cancellationToken);
            try
            {
                await Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 401))",
                    cancellationToken);
                return new RelationalPdfGenerationLock(tx);
            }
            catch
            {
                await tx.DisposeAsync();
                throw;
            }
        }

        var semaphore = InProcessGenerationLocks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken);
        return new InProcessPdfGenerationLock(semaphore);
    }

    private sealed class RelationalPdfGenerationLock(IDbContextTransaction tx) : IPdfGenerationLock
    {
        private bool _completed;

        public async Task CompleteAsync(CancellationToken cancellationToken = default)
        {
            if (_completed) return;
            await tx.CommitAsync(cancellationToken);
            _completed = true;
        }

        public ValueTask DisposeAsync() => tx.DisposeAsync();
    }

    private sealed class InProcessPdfGenerationLock(SemaphoreSlim semaphore) : IPdfGenerationLock
    {
        private int _released;

        public Task CompleteAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                semaphore.Release();
            }
            return ValueTask.CompletedTask;
        }
    }
}
