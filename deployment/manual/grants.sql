-- Applied once, after both schemas exist. The migration role retains ownership.
BEGIN;
CREATE ROLE devshield_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
    NOREPLICATION NOBYPASSRLS PASSWORD :'verifier';
GRANT CONNECT ON DATABASE devshield TO devshield_runtime;
GRANT USAGE ON SCHEMA public, hangfire TO devshield_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public, hangfire TO devshield_runtime;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public, hangfire TO devshield_runtime;
REVOKE INSERT, UPDATE, DELETE ON TABLE public."__EFMigrationsHistory" FROM devshield_runtime;
DO $$
BEGIN
    IF has_database_privilege('devshield_runtime', current_database(), 'CREATE')
       OR has_schema_privilege('devshield_runtime', 'public', 'CREATE')
       OR has_schema_privilege('devshield_runtime', 'hangfire', 'CREATE')
       OR has_table_privilege('devshield_runtime', 'public."__EFMigrationsHistory"', 'UPDATE') THEN
        RAISE EXCEPTION 'Unexpected inherited privileges. Review grants.';
    END IF;
END $$;
COMMIT;
