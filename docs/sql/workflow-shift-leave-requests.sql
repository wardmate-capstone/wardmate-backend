START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    ALTER TABLE officer_shift_change_requests ALTER COLUMN ward_code TYPE character varying(50);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    ALTER TABLE officer_shift_change_requests ALTER COLUMN status TYPE character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    ALTER TABLE officer_shift_change_requests ALTER COLUMN reason TYPE character varying(2000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    ALTER TABLE officer_shift_change_requests ALTER COLUMN decision_reason TYPE character varying(2000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    ALTER TABLE officer_shift_change_requests ADD created_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    ALTER TABLE officer_shift_change_requests ADD leave_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    CREATE INDEX ix_officer_shift_change_requests_leave_id ON officer_shift_change_requests (leave_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    ALTER TABLE officer_shift_change_requests ADD CONSTRAINT fk_officer_shift_change_requests_leaves_leave_id FOREIGN KEY (leave_id) REFERENCES officer_leaves (id) ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261206171124_ShiftLeaveRequestsUpdate') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261206171124_ShiftLeaveRequestsUpdate', '8.0.11');
    END IF;
END $EF$;
COMMIT;

