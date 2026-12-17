#!/usr/bin/env bash
# LOCAL DEVELOPMENT ONLY. Creates login users for the services, mapped to the least-privilege roles
# that the Flyway migration defines. In AWS these users are created by Terraform with passwords
# pulled from Secrets Manager.
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<-SQL
  CREATE ROLE market_writer NOLOGIN;
  CREATE ROLE market_reader NOLOGIN;
  CREATE USER marketintel_writer WITH PASSWORD '${WRITER_PASSWORD}' IN ROLE market_writer;
  CREATE USER marketintel_reader WITH PASSWORD '${READER_PASSWORD}' IN ROLE market_reader;
SQL
