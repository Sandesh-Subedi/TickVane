import { describe, expect, it } from 'vitest';
import { applyCandle, applyTrade } from './candles';
import type { Bar } from './types';

const bar = (time: number, o: number, h: number, l: number, c: number, v = 100): Bar => ({
  time, open: o, high: h, low: l, close: c, volume: v,
});

describe('applyTrade', () => {
  it('starts a new bar on the first trade', () => {
    expect(applyTrade(undefined, { s: 'AAPL', p: 10, v: 5, t: '2026-01-02T15:30:42Z' }))
      .toEqual(bar(Date.parse('2026-01-02T15:30:00Z') / 1000, 10, 10, 10, 10, 5));
  });

  it('updates high, low, close and volume within the same bucket', () => {
    const t0 = Date.parse('2026-01-02T15:30:00Z') / 1000;
    const next = applyTrade(bar(t0, 10, 11, 9, 10), { s: 'AAPL', p: 12, v: 7, t: '2026-01-02T15:30:59Z' });
    expect(next).toEqual(bar(t0, 10, 12, 9, 12, 107));
  });

  it('opens a new bar when the minute rolls over', () => {
    const t0 = Date.parse('2026-01-02T15:30:00Z') / 1000;
    const next = applyTrade(bar(t0, 10, 11, 9, 10), { s: 'AAPL', p: 13, v: 1, t: '2026-01-02T15:31:00Z' });
    expect(next?.time).toBe(t0 + 60);
    expect(next?.open).toBe(13);
  });

  it('ignores trades for already-finalized bars', () => {
    const t0 = Date.parse('2026-01-02T15:31:00Z') / 1000;
    expect(applyTrade(bar(t0, 10, 11, 9, 10), { s: 'AAPL', p: 99, v: 1, t: '2026-01-02T15:30:30Z' })).toBeNull();
  });

  it('rejects malformed trades', () => {
    expect(applyTrade(undefined, { s: 'AAPL', p: 0, v: 1, t: '2026-01-02T15:30:30Z' })).toBeNull();
    expect(applyTrade(undefined, { s: 'AAPL', p: 1, v: 1, t: 'not-a-date' })).toBeNull();
  });
});

describe('applyTrade on higher timeframes', () => {
  it('folds trades into 5-minute buckets', () => {
    const t0 = Date.parse('2026-01-02T15:30:00Z') / 1000;
    const next = applyTrade(bar(t0, 10, 11, 9, 10), { s: 'AAPL', p: 12, v: 1, t: '2026-01-02T15:34:59Z' }, 300);
    expect(next?.time).toBe(t0);
    expect(next?.close).toBe(12);
    const rolled = applyTrade(bar(t0, 10, 11, 9, 10), { s: 'AAPL', p: 12, v: 1, t: '2026-01-02T15:35:00Z' }, 300);
    expect(rolled?.time).toBe(t0 + 300);
  });

  it('only updates the current daily bar and never invents a new trading day', () => {
    const dayStart = Date.parse('2026-01-02T05:00:00Z') / 1000; // midnight New York
    const inDay = applyTrade(bar(dayStart, 10, 11, 9, 10), { s: 'AAPL', p: 15, v: 1, t: '2026-01-02T20:00:00Z' }, 86_400);
    expect(inDay?.high).toBe(15);
    expect(applyTrade(bar(dayStart, 10, 11, 9, 10), { s: 'AAPL', p: 15, v: 1, t: '2026-01-03T15:00:00Z' }, 86_400)).toBeNull();
    expect(applyTrade(undefined, { s: 'AAPL', p: 15, v: 1, t: '2026-01-03T15:00:00Z' }, 86_400)).toBeNull();
  });
});

describe('applyCandle', () => {
  it('replaces the provisional bar for the same bucket', () => {
    const t0 = Date.parse('2026-01-02T15:30:00Z') / 1000;
    const final = applyCandle(bar(t0, 10, 12, 9, 12), {
      s: 'AAPL', t: '2026-01-02T15:30:00Z', iv: 60, o: 10, h: 12.5, l: 9, c: 11, v: 500, n: 20, vw: 10.9,
    });
    expect(final).toEqual(bar(t0, 10, 12.5, 9, 11, 500));
  });

  it('ignores candles older than the last bar', () => {
    const t0 = Date.parse('2026-01-02T15:31:00Z') / 1000;
    expect(applyCandle(bar(t0, 1, 1, 1, 1), {
      s: 'AAPL', t: '2026-01-02T15:30:00Z', iv: 60, o: 1, h: 1, l: 1, c: 1, v: 1, n: 1, vw: 1,
    })).toBeNull();
  });
});
