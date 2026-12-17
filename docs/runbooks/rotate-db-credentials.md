# Rotating database credentials

The services use `marketintel_writer` (aggregation) and `marketintel_reader` (gateway). Passwords live in Secrets Manager at `marketintel/<env>/timescale`.

1. Generate a new password and update **both** places in the secret: the `*_password` field and the matching `*_connection_string`.
   ```bash
   aws secretsmanager get-secret-value --secret-id marketintel/prod/timescale --query SecretString --output text > /tmp/s.json
   # edit /tmp/s.json, then:
   aws secretsmanager put-secret-value --secret-id marketintel/prod/timescale --secret-string file:///tmp/s.json && shred -u /tmp/s.json
   ```
2. Apply the new password in the database, as an admin, in a session with logging disabled:
   ```sql
   SET log_statement = 'none';
   ALTER ROLE marketintel_writer WITH PASSWORD '<new>';
   ```
3. Force External Secrets to sync, then restart:
   ```bash
   kubectl -n marketintel annotate externalsecret marketintel force-sync=$(date +%s) --overwrite
   kubectl -n marketintel rollout restart deploy/aggregation deploy/gateway
   ```
4. Existing connections keep working until they recycle; the restart makes the switch deterministic.

If a leak is suspected, also rotate the admin password in the Timescale console and review `pg_stat_activity` for unknown clients.
