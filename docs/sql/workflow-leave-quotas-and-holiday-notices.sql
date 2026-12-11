START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211154622_AddLeaveQuotasAndHolidayLoginNotices') THEN
    CREATE TABLE holiday_login_notices (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        notice_date date NOT NULL,
        notified_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT pk_holiday_login_notices PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211154622_AddLeaveQuotasAndHolidayLoginNotices') THEN
    CREATE TABLE leave_allowance_policies (
        id uuid NOT NULL,
        year integer NOT NULL,
        ward_code character varying(50),
        max_monthly_days double precision NOT NULL,
        max_yearly_days double precision NOT NULL,
        updated_by uuid NOT NULL,
        updated_by_name character varying(255),
        updated_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT pk_leave_allowance_policies PRIMARY KEY (id),
        CONSTRAINT ck_leave_allowance_bounds CHECK (max_monthly_days >= 0 AND max_monthly_days <= 31 AND max_yearly_days >= max_monthly_days AND max_yearly_days <= 366),
        CONSTRAINT ck_leave_allowance_year CHECK (year BETWEEN 2000 AND 2100)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211154622_AddLeaveQuotasAndHolidayLoginNotices') THEN
    CREATE UNIQUE INDEX ux_holiday_login_notices_user_date ON holiday_login_notices (user_id, notice_date);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211154622_AddLeaveQuotasAndHolidayLoginNotices') THEN
    CREATE UNIQUE INDEX ux_leave_allowance_global_year ON leave_allowance_policies (year) WHERE ward_code IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211154622_AddLeaveQuotasAndHolidayLoginNotices') THEN
    CREATE UNIQUE INDEX ux_leave_allowance_ward_year ON leave_allowance_policies (year, ward_code) WHERE ward_code IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211154622_AddLeaveQuotasAndHolidayLoginNotices') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261211154622_AddLeaveQuotasAndHolidayLoginNotices', '8.0.11');
    END IF;
END $EF$;
COMMIT;

