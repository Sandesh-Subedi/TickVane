import type { Bar, CandleDto, TradeDto } from './types';

export const toEpochSeconds = (iso: string): number => Math.floor(Date.parse(iso) / 1000);

export const candleToBar = (c: CandleDto): Bar => ({
  time: toEpochSeconds(c.t),
  open: c.o,
  high: c.h,
  low: c.l,
  close: c.c,
  volume: c.v,
});

/**
 * Folds a live trade into the forming bar. Pure: returns the bar to render, or null when the trade
 * belongs to a bar that has already been finalized (late), so the chart never moves backwards.
 */
export function applyTrade(last: Bar | undefined, trade: TradeDto, intervalSeconds = 60): Bar | null {
  const ts = toEpochSeconds(trade.t);
  if (!Number.isFinite(ts) || !(trade.p > 0)) return null;

  // Daily bars follow the exchange's trading day (New York), which a UTC floor can't reproduce, so
  // trades only update the current day's bar; a new day's bar arrives from the server.
  if (intervalSeconds >= 86_400) {
    if (!last || ts < last.time || ts >= last.time + intervalSeconds) return null;
    return foldInto(last, trade);
  }

  const bucket = ts - (ts % intervalSeconds);
  if (!last || bucket > last.time) {
    return { time: bucket, open: trade.p, high: trade.p, low: trade.p, close: trade.p, volume: trade.v };
  }
  if (bucket < last.time) return null;
  return foldInto(last, trade);
}

const foldInto = (last: Bar, trade: TradeDto): Bar => ({
  ...last,
  high: Math.max(last.high, trade.p),
  low: Math.min(last.low, trade.p),
  close: trade.p,
  volume: last.volume + trade.v,
});

export const INTERVALS = [
  { code: '1m', seconds: 60 },
  { code: '5m', seconds: 300 },
  { code: '15m', seconds: 900 },
  { code: '1h', seconds: 3600 },
  { code: '1d', seconds: 86_400 },
] as const;

export type IntervalCode = (typeof INTERVALS)[number]['code'];

export const intervalSeconds = (code: IntervalCode): number =>
  INTERVALS.find((i) => i.code === code)?.seconds ?? 60;

/**
 * Applies an authoritative closed candle from the server. It replaces any provisional bar for the
 * same bucket (built from coalesced trades), correcting drift. Older-than-last is ignored for the
 * streaming update path (history fetch handles gaps).
 */
export function applyCandle(last: Bar | undefined, candle: CandleDto): Bar | null {
  const bar = candleToBar(candle);
  if (last && bar.time < last.time) return null;
  return bar;
}
