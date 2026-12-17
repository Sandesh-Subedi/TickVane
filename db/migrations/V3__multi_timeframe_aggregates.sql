-- Higher timeframes as continuous aggregates over the 1-minute table (hierarchical for daily).
-- Real-time aggregation (materialized_only = false) unions not-yet-materialized 1m rows, so the
-- newest bar is always current without waiting for a refresh policy.
-- VWAP rolls up exactly: sum(vwap * volume) / sum(volume).

-- 1h is recreated to add vwap and real-time mode (no production data existed before this migration).
DROP MATERIALIZED VIEW IF EXISTS market.candles_1h;

CREATE MATERIALIZED VIEW market.candles_5m
WITH (timescaledb.continuous, timescaledb.materialized_only = false) AS
SELECT symbol,
       time_bucket(INTERVAL '5 minutes', bucket) AS bucket,
       first(open, bucket) AS open, max(high) AS high, min(low) AS low, last(close, bucket) AS close,
       sum(volume) AS volume, sum(trade_count) AS trade_count,
       round(sum(vwap * volume) / nullif(sum(volume), 0), 6) AS vwap
FROM market.candles_1m
GROUP BY symbol, time_bucket(INTERVAL '5 minutes', bucket)
WITH NO DATA;

CREATE MATERIALIZED VIEW market.candles_15m
WITH (timescaledb.continuous, timescaledb.materialized_only = false) AS
SELECT symbol,
       time_bucket(INTERVAL '15 minutes', bucket) AS bucket,
       first(open, bucket) AS open, max(high) AS high, min(low) AS low, last(close, bucket) AS close,
       sum(volume) AS volume, sum(trade_count) AS trade_count,
       round(sum(vwap * volume) / nullif(sum(volume), 0), 6) AS vwap
FROM market.candles_1m
GROUP BY symbol, time_bucket(INTERVAL '15 minutes', bucket)
WITH NO DATA;

CREATE MATERIALIZED VIEW market.candles_1h
WITH (timescaledb.continuous, timescaledb.materialized_only = false) AS
SELECT symbol,
       time_bucket(INTERVAL '1 hour', bucket) AS bucket,
       first(open, bucket) AS open, max(high) AS high, min(low) AS low, last(close, bucket) AS close,
       sum(volume) AS volume, sum(trade_count) AS trade_count,
       round(sum(vwap * volume) / nullif(sum(volume), 0), 6) AS vwap
FROM market.candles_1m
GROUP BY symbol, time_bucket(INTERVAL '1 hour', bucket)
WITH NO DATA;

-- Daily bars follow the US equity trading day (America/New_York), built from hourly bars.
CREATE MATERIALIZED VIEW market.candles_1d
WITH (timescaledb.continuous, timescaledb.materialized_only = false) AS
SELECT symbol,
       time_bucket(INTERVAL '1 day', bucket, 'America/New_York') AS bucket,
       first(open, bucket) AS open, max(high) AS high, min(low) AS low, last(close, bucket) AS close,
       sum(volume) AS volume, sum(trade_count) AS trade_count,
       round(sum(vwap * volume) / nullif(sum(volume), 0), 6) AS vwap
FROM market.candles_1h
GROUP BY symbol, time_bucket(INTERVAL '1 day', bucket, 'America/New_York')
WITH NO DATA;

SELECT add_continuous_aggregate_policy('market.candles_5m',
    start_offset => INTERVAL '1 day', end_offset => INTERVAL '5 minutes', schedule_interval => INTERVAL '1 minute');
SELECT add_continuous_aggregate_policy('market.candles_15m',
    start_offset => INTERVAL '2 days', end_offset => INTERVAL '15 minutes', schedule_interval => INTERVAL '5 minutes');
SELECT add_continuous_aggregate_policy('market.candles_1h',
    start_offset => INTERVAL '3 days', end_offset => INTERVAL '1 hour', schedule_interval => INTERVAL '15 minutes');
SELECT add_continuous_aggregate_policy('market.candles_1d',
    start_offset => INTERVAL '10 days', end_offset => INTERVAL '1 day', schedule_interval => INTERVAL '1 hour');

GRANT SELECT ON market.candles_5m, market.candles_15m, market.candles_1h, market.candles_1d TO market_reader;
