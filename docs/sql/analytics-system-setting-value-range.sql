START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM analytics."__AnalyticsMigrationsHistory" WHERE "MigrationId" = '20261216022637_SystemSettingValueRange') THEN
    ALTER TABLE analytics.system_settings DROP CONSTRAINT ck_system_setting_value;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM analytics."__AnalyticsMigrationsHistory" WHERE "MigrationId" = '20261216022637_SystemSettingValueRange') THEN
    ALTER TABLE analytics.system_settings ADD CONSTRAINT ck_system_setting_value CHECK ("Value" BETWEEN -1 AND 1000000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM analytics."__AnalyticsMigrationsHistory" WHERE "MigrationId" = '20261216022637_SystemSettingValueRange') THEN
    INSERT INTO analytics."__AnalyticsMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261216022637_SystemSettingValueRange', '8.0.11');
    END IF;
END $EF$;
COMMIT;

