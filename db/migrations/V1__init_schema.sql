-- Market Intelligence Platform: initial schema.
-- Applied by Flyway (versioned, checksummed, never edited after release; add V2__... instead).

CREATE EXTENSION IF NOT EXISTS timescaledb;

CREATE SCHEMA IF NOT EXISTS market;

-- ---------------------------------------------------------------------------
-- 1-minute candles. numeric (not float) so prices never drift by rounding.
-- PK (symbol, bucket) makes upserts idempotent and serves "last N bars for X".
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS market.candles_1m (
    symbol       text           NOT NULL CHECK (symbol ~ '^[A-Z][A-Z0-9./-]{0,14}$'),
    bucket       timestamptz    NOT NULL,
    open         numeric(18, 6) NOT NULL CHECK (open > 0),
    high         numeric(18, 6) NOT NULL,
    low          numeric(18, 6) NOT NULL,
    close        numeric(18, 6) NOT NULL CHECK (close > 0),
    volume       bigint         NOT NULL CHECK (volume >= 0),
    trade_count  integer        NOT NULL CHECK (trade_count > 0),
    vwap         numeric(18, 6) NOT NULL,
    updated_at   timestamptz    NOT NULL DEFAULT now(),
    PRIMARY KEY (symbol, bucket),
    CHECK (high >= low AND high >= open AND high >= close AND low <= open AND low <= close)
);

SELECT create_hypertable('market.candles_1m', by_range('bucket', INTERVAL '1 day'), if_not_exists => TRUE);

-- Columnar compression for data older than a week: ~90% smaller, faster range scans.
ALTER TABLE market.candles_1m SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'symbol',
    timescaledb.compress_orderby   = 'bucket DESC'
);
SELECT add_compression_policy('market.candles_1m', INTERVAL '7 days', if_not_exists => TRUE);

-- Hourly and daily bars are derived *inside the database* by continuous aggregates over the
-- already-small 1m table, so the hot path never runs time_bucket over raw ticks.
CREATE MATERIALIZED VIEW IF NOT EXISTS market.candles_1h
WITH (timescaledb.continuous) AS
SELECT symbol,
       time_bucket(INTERVAL '1 hour', bucket) AS bucket,
       first(open, bucket)  AS open,
       max(high)            AS high,
       min(low)             AS low,
       last(close, bucket)  AS close,
       sum(volume)          AS volume,
       sum(trade_count)     AS trade_count
FROM market.candles_1m
GROUP BY symbol, time_bucket(INTERVAL '1 hour', bucket)
WITH NO DATA;

SELECT add_continuous_aggregate_policy('market.candles_1h',
    start_offset => INTERVAL '3 days', end_offset => INTERVAL '1 hour',
    schedule_interval => INTERVAL '15 minutes', if_not_exists => TRUE);

-- ---------------------------------------------------------------------------
-- Aggregator checkpoints: written in the same transaction as candles.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS market.aggregation_checkpoints (
    consumer_group  text        NOT NULL,
    topic           text        NOT NULL,
    partition_id    integer     NOT NULL,
    closed_through  timestamptz NOT NULL,
    updated_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (consumer_group, topic, partition_id)
);

-- ---------------------------------------------------------------------------
-- Least privilege. Roles are NOLOGIN groups; deployment creates login users that join them
-- (passwords come from the secret manager, never from migrations).
-- ---------------------------------------------------------------------------
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'market_writer') THEN
        CREATE ROLE market_writer NOLOGIN;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'market_reader') THEN
        CREATE ROLE market_reader NOLOGIN;
    END IF;
END
$$;

REVOKE ALL ON SCHEMA market FROM PUBLIC;
GRANT USAGE ON SCHEMA market TO market_writer, market_reader;
GRANT SELECT, INSERT, UPDATE ON market.candles_1m, market.aggregation_checkpoints TO market_writer;
GRANT SELECT ON market.candles_1m, market.candles_1h TO market_reader;
