-- Runbook Calendar Closures (2026-12-01): fill missing snapshot display names on calendar_closures
-- (created_by_name, cancelled_by_name, ward_name) for rows created before 20261108142645_DisplayNameSnapshots
-- or when the actor profile lacked a display name.
-- Database-per-service: Workflow never queries the IAM database directly, so an operator runs this in two steps.
-- Idempotent: only NULL or blank snapshot values are updated; existing historical snapshots are preserved.
-- Note: deleted IAM accounts are not present in STEP 1 output and keep NULL; the current IAM name may differ from
-- the historical name at the time the closure was declared.

-- =====================================================================================
-- STEP 1 — run in the **IAM** database. Copy every row of the "stmt" column into STEP 2.
-- Do not save the generated output in the repository or in chat (contains account names).
-- =====================================================================================
SELECT format(
    'UPDATE calendar_closures SET created_by_name = %L WHERE created_by = %L::uuid AND (created_by_name IS NULL OR btrim(created_by_name) = '''');',
    left(COALESCE(NULLIF(btrim(p.full_name), ''), u.username), 255), u.id) AS stmt
FROM users u
LEFT JOIN user_profiles p ON p.user_id = u.id
UNION ALL
SELECT format(
    'UPDATE calendar_closures SET cancelled_by_name = %L WHERE cancelled_by = %L::uuid AND (cancelled_by_name IS NULL OR btrim(cancelled_by_name) = '''');',
    left(COALESCE(NULLIF(btrim(p.full_name), ''), u.username), 255), u.id) AS stmt
FROM users u
LEFT JOIN user_profiles p ON p.user_id = u.id
UNION ALL
SELECT format(
    'UPDATE calendar_closures SET ward_name = %L WHERE ward_code = %L AND (ward_name IS NULL OR btrim(ward_name) = '''');',
    left(btrim(w.name), 255), w.code) AS stmt
FROM wards w
WHERE w.name IS NOT NULL AND btrim(w.name) <> '';

-- =====================================================================================
-- STEP 2 — run in the **Workflow** database inside one transaction:
--   BEGIN;
--   <paste every statement produced by STEP 1>
--   COMMIT;
-- Check afterwards (expect only rows created/cancelled by deleted accounts to remain NULL):
--   SELECT count(*) FILTER (WHERE created_by_name IS NULL OR btrim(created_by_name) = '') AS missing_created_by_name,
--          count(*) FILTER (WHERE cancelled_by IS NOT NULL AND (cancelled_by_name IS NULL OR btrim(cancelled_by_name) = '')) AS missing_cancelled_by_name
--   FROM calendar_closures;
-- =====================================================================================
