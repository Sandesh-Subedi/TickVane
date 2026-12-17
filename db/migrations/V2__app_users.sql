-- Login users for the services, members of the least-privilege roles from V1.
-- Passwords are Flyway placeholders supplied at deploy time from the secret manager
-- (FLYWAY_PLACEHOLDERS_WRITER_PASSWORD / FLYWAY_PLACEHOLDERS_READER_PASSWORD); they are never committed.
-- Rotation is a separate, audited procedure: see docs/runbooks/rotate-db-credentials.md.

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'tickvane_writer') THEN
        CREATE ROLE tickvane_writer LOGIN IN ROLE market_writer;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'tickvane_reader') THEN
        CREATE ROLE tickvane_reader LOGIN IN ROLE market_reader;
    END IF;
END
$$;

ALTER ROLE tickvane_writer WITH LOGIN PASSWORD '${writer_password}';
ALTER ROLE tickvane_reader WITH LOGIN PASSWORD '${reader_password}';

-- Defence in depth: application users can never create objects or escalate.
ALTER ROLE tickvane_writer NOSUPERUSER NOCREATEDB NOCREATEROLE CONNECTION LIMIT 100;
ALTER ROLE tickvane_reader NOSUPERUSER NOCREATEDB NOCREATEROLE CONNECTION LIMIT 200;
