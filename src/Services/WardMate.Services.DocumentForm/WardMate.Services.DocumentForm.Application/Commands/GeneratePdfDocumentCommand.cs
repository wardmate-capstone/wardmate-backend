using Microsoft.EntityFrameworkCore;
using WardMate.Services.DocumentForm.Application.DTOs;
using WardMate.Services.DocumentForm.Application.Interfaces;
using WardMate.Services.DocumentForm.Application.Services;
using WardMate.Services.DocumentForm.Domain.Entities;
using WardMate.Services.DocumentForm.Domain.Errors;
using WardMate.Services.DocumentForm.Domain.Models;
using WardMate.SharedKernel.Blob;
using WardMate.SharedKernel.Common;
using WardMate.SharedKernel.CQRS;

using Microsoft.Extensions.Logging;

namespace WardMate.Services.DocumentForm.Application.Commands;


public sealed record GeneratePdfDocumentCommand(
    Guid ApplicationId,
    string DocumentType = "ORIGINAL_SUBMISSION",
    Guid? SubmissionId = null,
    Stream? FileStream = null,
    string? FileName = null,
    string? CreatedBy = null,
    Guid? CallerUserId = null,
    bool IsOfficer = false) : ICommand<GeneratedDocumentDto>;

public sealed class GeneratePdfDocumentCommandHandler
    : ICommandHandler<GeneratePdfDocumentCommand, GeneratedDocumentDto>
{
    private readonly IDocumentDbContext _dbContext;
    private readonly IBlobStorageClient _blobClient;
    private readonly IPdfRenderEngine _pdfRenderEngine;
    private readonly IDocxQrStamper _qrStamper;
    private readonly IApprovedQrService _qrService;
    private readonly ILogger<GeneratePdfDocumentCommandHandler> _logger;

    public GeneratePdfDocumentCommandHandler(
        IDocumentDbContext dbContext,
        IBlobStorageClient blobClient,
        IPdfRenderEngine pdfRenderEngine,
        IDocxQrStamper qrStamper,
        IApprovedQrService qrService,
        ILogger<GeneratePdfDocumentCommandHandler> logger)
    {
        _dbContext = dbContext;
        _blobClient = blobClient;
        _pdfRenderEngine = pdfRenderEngine;
        _qrStamper = qrStamper;
        _qrService = qrService;
        _logger = logger;
    }

    public async Task<Result<GeneratedDocumentDto>> Handle(
        GeneratePdfDocumentCommand request,
        CancellationToken cancellationToken)
    {
        if (request.ApplicationId == Guid.Empty)
        {
            return Error.Validation("document.invalid_application_id", "Application ID cannot be empty.");
        }

        if (!request.SubmissionId.HasValue || request.SubmissionId == Guid.Empty)
            return Error.Validation("document.submission_required", "SubmissionId is required; it is different from ApplicationId.");
        var submission = await _dbContext.UserSubmissions.FirstOrDefaultAsync(s =>
            s.Id == request.SubmissionId && s.ApplicationId == request.ApplicationId && !s.IsDeleted, cancellationToken);
        if (submission is null) return DocumentFormErrors.SubmissionNotFound(request.SubmissionId.Value);
        if (request.FileStream is not null)
            return Error.Validation("document.use_saved_docx", "Save the DOCX to the submission before generating PDF.");

        // 2. Phân quyền và Kiểm tra Trạng thái xác nhận giấy tờ sẵn sàng
        // Nếu người gọi là người dân:
        // - Phải là chủ sở hữu hồ sơ (ApplicantId trùng khớp)
        // - Hồ sơ PHẢI có Status là ReadyForDownload (đã được cán bộ kiểm tra)
        if (!request.IsOfficer)
        {
            if (!request.CallerUserId.HasValue || request.CallerUserId == Guid.Empty || submission.ApplicantId != request.CallerUserId)
            {
                return DocumentFormErrors.SubmissionNotOwnedByApplicant(submission.Id, request.CallerUserId ?? Guid.Empty);
            }

            if (submission.Status != SubmissionStatus.ReadyForDownload)
            {
                return DocumentFormErrors.SubmissionNotReady(submission.Id, submission.Status.ToString());
            }
        }
        if (submission.Status != SubmissionStatus.ReadyForDownload)
            return DocumentFormErrors.SubmissionNotReady(submission.Id, submission.Status.ToString());

        var sanitizedType = string.IsNullOrWhiteSpace(request.DocumentType)
            ? "ORIGINAL_SUBMISSION"
            : request.DocumentType.Trim().ToUpperInvariant();

        await using var generationLock = await _dbContext.AcquirePdfGenerationLockAsync(
            submission.Id,
            sanitizedType,
            cancellationToken);

        // 3. Đảm bảo mã QR tồn tại và nâng cấp QR cũ (/qr-lookup → /pdf-redirect) trước khi tái sử dụng PDF
        var approvedQr = await _dbContext.ApprovedQrs
            .FirstOrDefaultAsync(q => q.ApplicationId == request.ApplicationId, cancellationToken);

        if (approvedQr is null)
        {
            approvedQr = _qrService.Generate(request.ApplicationId, submission.Id);
            _dbContext.ApprovedQrs.Add(approvedQr);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        else if (!approvedQr.QrCodeValue.Contains("/pdf-redirect"))
        {
            // QR cũ trỏ đến /qr-lookup — regenerate để trỏ đến /pdf-redirect
            var newQr = _qrService.Generate(request.ApplicationId, submission.Id);
            approvedQr.Update(newQr.QrCodeValue, newQr.QrImagePng);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        // 4. Tái sử dụng bản PDF còn hợp lệ (tạo sau lần xác nhận sẵn sàng gần nhất và còn tồn tại trên Blob)
        var reviewedAt = submission.ReviewedAt ?? submission.UpdatedAtUtc ?? submission.CreatedAtUtc;
        var existing = await _dbContext.GeneratedDocuments
            .Where(d => d.ApplicationId == request.ApplicationId
                        && d.SubmissionId == submission.Id
                        && d.DocumentType == sanitizedType
                        && !d.IsDeleted
                        && d.CreatedAtUtc >= reviewedAt)
            .OrderByDescending(d => d.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is not null)
        {
            var existingBlobName = ExtractBlobName(existing.PdfBlobUrl);
            if (await _blobClient.ExistsAsync(existingBlobName, ct: cancellationToken))
            {
                await generationLock.CompleteAsync(cancellationToken);
                return ToDto(existing);
            }

            existing.SoftDelete(DateTime.UtcNow);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        Stream? docxStream = null;
        var fileName = request.FileName;

        try
        {
            // 5. Lấy Stream DOCX đã lưu
            if (string.IsNullOrWhiteSpace(submission.BlobUrl))
            {
                return DocumentFormErrors.SubmissionFileNotFound(submission.Id);
            }

            fileName ??= submission.FileName;
            var blobName = ExtractBlobName(submission.BlobUrl);
            docxStream = await _blobClient.DownloadAsync(blobName, ct: cancellationToken);

            if (docxStream is null)
            {
                return DocumentFormErrors.SubmissionFileNotFound(submission.Id);
            }

            fileName = string.IsNullOrWhiteSpace(fileName) ? "submission.docx" : fileName;

            // 6. Strip toàn bộ Word comments khỏi DOCX trước khi render PDF
            // Cán bộ có thể đã thêm comment/ghi chú lên DOCX để hướng dẫn người dân,
            // nhưng file PDF xuất ra cho người dân in phải sạch, không chứa comment nội bộ.
            using var cleanDocxStream = DocxCommentStripper.Strip(docxStream);

            // 7. Chuyển đổi DOCX sạch (không dán mã QR vào nội dung văn bản) sang PDF bằng Render Engine
            Stream pdfStream;
            try
            {
                pdfStream = await _pdfRenderEngine.RenderDocxToPdfAsync(cleanDocxStream, fileName, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Gotenberg PDF conversion failed for ApplicationId: {ApplicationId}, SubmissionId: {SubmissionId}, File: {FileName}. Error: {Message}",
                    request.ApplicationId, request.SubmissionId, fileName, ex.Message);
                return DocumentFormErrors.PdfRenderFailed("Dịch vụ chuyển đổi chưa sẵn sàng. Vui lòng thử lại.");
            }

            using var renderedPdf = pdfStream;

            // 8. Upload file PDF kết xuất lên Azure Blob Storage
            var blobPath = $"generated-documents/{request.ApplicationId}/{sanitizedType.ToLowerInvariant()}_{Guid.NewGuid():N}.pdf";

            string pdfBlobUrl;
            try
            {
                pdfBlobUrl = await _blobClient.UploadAsync(
                    pdfStream,
                    blobPath,
                    "application/pdf",
                    ct: cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Azure Blob upload failed for ApplicationId: {ApplicationId}, Path: {BlobPath}. Error: {Message}",
                    request.ApplicationId, blobPath, ex.Message);
                return DocumentFormErrors.BlobUploadFailed(ex.Message);
            }

            // 9. Lưu bản ghi GeneratedDocument vào DB và commit transaction/lock
            // Each result has its own immutable record; one form must not overwrite another form's PDF.
            var generatedDocument = new GeneratedDocument(request.ApplicationId, sanitizedType, pdfBlobUrl, request.CreatedBy, request.SubmissionId);
            _dbContext.GeneratedDocuments.Add(generatedDocument);

            await _dbContext.SaveChangesAsync(cancellationToken);
            await generationLock.CompleteAsync(cancellationToken);

            return ToDto(generatedDocument);
        }
        finally
        {
            if (docxStream is not null && docxStream != request.FileStream)
            {
                await docxStream.DisposeAsync();
            }
        }
    }

    private static GeneratedDocumentDto ToDto(GeneratedDocument doc) => new()
    {
        Id = doc.Id,
        ApplicationId = doc.ApplicationId,
        SubmissionId = doc.SubmissionId,
        DocumentType = doc.DocumentType,
        PdfBlobUrl = doc.PdfBlobUrl,
        CreatedAtUtc = doc.CreatedAtUtc
    };

    private static string ExtractBlobName(string blobUrl)
    {
        var uri = new Uri(blobUrl);
        var path = uri.AbsolutePath.TrimStart('/');
        if (path.StartsWith("devstoreaccount1/", StringComparison.OrdinalIgnoreCase))
        {
            path = path["devstoreaccount1/".Length..];
        }
        var firstSlashIndex = path.IndexOf('/');
        return Uri.UnescapeDataString(firstSlashIndex >= 0 ? path[(firstSlashIndex + 1)..] : path);
    }
}
