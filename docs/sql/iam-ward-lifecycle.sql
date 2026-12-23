-- WARD-LIFECYCLE-1223. Chỉ chạy trên database IAM, trước khi deploy image IAM mới. Chạy lại được nhiều lần.
-- Gồm 20261223151921_WardLifecycle (trạng thái phường, phường cũ thành ACTIVE) và
-- 20261223152021_ManagerCancelPermission (quyền workflow.manager.cancel, chỉ gán MANAGER).
-- Image IAM cũ vẫn chạy bình thường với các cột này, nên quay lại image cũ không cần gỡ cột.
-- Không thay bằng AutoMigrate hay "dotnet ef database update" trên DB thật: DB đó còn thiếu
-- 20261102100000_TransactionalAuditSourceIamDbContext (AUDIT-RELAY-1223) và sẽ bị áp dụng kèm.
START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261223151921_WardLifecycle') THEN
    ALTER TABLE wards ADD status character varying(20) NOT NULL DEFAULT 'ACTIVE';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261223151921_WardLifecycle') THEN
    ALTER TABLE wards ADD status_changed_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261223151921_WardLifecycle') THEN
    ALTER TABLE wards ADD CONSTRAINT ck_wards_status CHECK (status IN ('ACTIVE', 'NOT_ACCEPTING', 'INACTIVE'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261223151921_WardLifecycle') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261223151921_WardLifecycle', '8.0.11');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261223152021_ManagerCancelPermission') THEN
    DO $cancel$
    BEGIN
      PERFORM pg_advisory_xact_lock(1464680777);
      LOCK TABLE permissions IN SHARE ROW EXCLUSIVE MODE;
      PERFORM setval(pg_get_serial_sequence('permissions','id'), GREATEST(COALESCE((SELECT MAX(id) FROM permissions),1), (SELECT last_value FROM permissions_id_seq)), true);
      INSERT INTO permissions(permission_code,permission_name,module)
      VALUES ('workflow.manager.cancel','Đóng hồ sơ tiền kiểm của phường','ApplicationWorkflow')
      ON CONFLICT(permission_code) DO NOTHING;
      INSERT INTO role_permissions(role_id,permission_id)
      SELECT r.id,p.id FROM roles r CROSS JOIN permissions p
      WHERE r.role_name='MANAGER' AND p.permission_code='workflow.manager.cancel'
      ON CONFLICT(role_id,permission_id) DO NOTHING;
    END $cancel$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261223152021_ManagerCancelPermission') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261223152021_ManagerCancelPermission', '8.0.11');
    END IF;
END $EF$;
COMMIT;

