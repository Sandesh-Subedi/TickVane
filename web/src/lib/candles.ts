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

  const bucket = ts - (ts % intervalSeconds);
  if (!last || bucket > last.time) {
    return { time: bucket, open: trade.p, high: trade.p, low: trade.p, close: trade.p, volume: trade.v };
  }
  if (bucket < last.time) return null;

  return {
    ...last,
    high: Math.max(last.high, trade.p),
    low: Math.min(last.low, trade.p),
    close: trade.p,
    volume: last.volume + trade.v,
  };
}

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
