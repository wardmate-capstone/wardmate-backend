-- DocumentForm PDF Deduplication (2026-12-05):
-- Soft-delete duplicate active rows in document.generated_documents per (submission_id, document_type),
-- keeping only the newest row (highest created_at, then id).
-- Safe & idempotent: rows with submission_id IS NULL (such as COMBINED_APPLICATION) and already-deleted rows are untouched.
-- Run in the DocumentForm database (wardmate-db).

-- =====================================================================================
-- Optional preview before running (lists duplicate rows and blob URLs that would be soft-deleted):
--   WITH ranked AS (
--       SELECT id, application_id, submission_id, document_type, pdf_blob_url, created_at,
--              ROW_NUMBER() OVER (PARTITION BY submission_id, document_type ORDER BY created_at DESC, id DESC) AS rn
--       FROM document.generated_documents
--       WHERE submission_id IS NOT NULL AND is_deleted = FALSE
--   )
--   SELECT id, application_id, submission_id, document_type, pdf_blob_url, created_at
--   FROM ranked
--   WHERE rn > 1
--   ORDER BY submission_id, document_type, created_at DESC;
-- =====================================================================================

START TRANSACTION;

DO $check$
BEGIN
    IF to_regclass('document.generated_documents') IS NULL THEN
        RAISE EXCEPTION 'Table document.generated_documents not found. Verify you are connected to the DocumentForm database (wardmate-db).';
    END IF;
END $check$;

WITH ranked AS (
    SELECT id,
           ROW_NUMBER() OVER (
               PARTITION BY submission_id, document_type
               ORDER BY created_at DESC, id DESC
           ) AS rn
    FROM document.generated_documents
    WHERE submission_id IS NOT NULL
      AND is_deleted = FALSE
)
UPDATE document.generated_documents g
SET is_deleted = TRUE,
    deleted_at = COALESCE(g.deleted_at, NOW()),
    updated_at = NOW(),
    updated_by = 'DEDUP_CLEANUP_20261205'
FROM ranked r
WHERE g.id = r.id
  AND r.rn > 1
  AND g.is_deleted = FALSE;

COMMIT;
