-- Run in the Workflow database (public schema; shared PostgreSQL with DocumentForm) before deploying the updated Workflow image.
-- Idempotent script for 20261201151433_AllowMultipleSpecialistConsultations (STAFFING-01 allow multiple active consultations per specialist).
START TRANSACTION;

DO $EF$
BEGIN
    IF to_regclass('public."__EFMigrationsHistory"') IS NULL OR to_regclass('public.application_consultations') IS NULL THEN
        RAISE EXCEPTION 'Workflow migration history or application_consultations table missing.';
    END IF;
END $EF$;

DO $migrate$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261201151433_AllowMultipleSpecialistConsultations') THEN

        -- Replace partial unique index on (application_id, specialist_id) with non-unique index
        DROP INDEX IF EXISTS ix_application_consultations_application_id_specialist_id;

        CREATE INDEX IF NOT EXISTS ix_application_consultations_application_id_specialist_id
            ON application_consultations (application_id, specialist_id);

        INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
        VALUES ('20261201151433_AllowMultipleSpecialistConsultations', '8.0.11')
        ON CONFLICT (migration_id) DO NOTHING;

    END IF;
END $migrate$;

COMMIT;
