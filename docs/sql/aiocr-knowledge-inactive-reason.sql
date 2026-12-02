START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261202011051_KnowledgeInactiveReason') THEN
    ALTER TABLE knowledge_documents ADD inactive_reason character varying(40);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261202011051_KnowledgeInactiveReason') THEN
    UPDATE knowledge_documents SET inactive_reason = CASE WHEN source_type = 'PROCEDURE' THEN 'PROCEDURE_UNPUBLISHED' ELSE 'MANUAL' END WHERE NOT is_active AND inactive_reason IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261202011051_KnowledgeInactiveReason') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261202011051_KnowledgeInactiveReason', '8.0.11');
    END IF;
END $EF$;
COMMIT;

