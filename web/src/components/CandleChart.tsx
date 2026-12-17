import { useEffect, useRef } from 'react';
import {
  CandlestickSeries,
  ColorType,
  HistogramSeries,
  createChart,
  type IChartApi,
  type ISeriesApi,
  type UTCTimestamp,
} from 'lightweight-charts';
import { fetchCandles } from '../api/client';
import { applyCandle, applyTrade, candleToBar, intervalSeconds, type IntervalCode } from '../lib/candles';
import type { Bar } from '../lib/types';
import { marketStream } from '../realtime/marketStream';

const UP = '#26a69a';
const DOWN = '#ef5350';

interface Props {
  symbol: string;
  interval: IntervalCode;
  onLastPrice?: (price: number, change: number) => void;
}

/**
 * Candlestick + volume chart for one symbol. History comes from REST once; afterwards the chart is
 * driven purely by WebSocket pushes (no polling). Updates go through series.update() — O(1) per tick.
 */
export function CandleChart({ symbol, interval, onLastPrice }: Props) {
  const containerRef = useRef<HTMLDivElement>(null);
  const lastBar = useRef<Bar | undefined>(undefined);
  const firstOpen = useRef<number | undefined>(undefined);
  const onLastPriceRef = useRef(onLastPrice);
  onLastPriceRef.current = onLastPrice;

  useEffect(() => {
    const el = containerRef.current;
    if (!el) return;

    const chart: IChartApi = createChart(el, {
      autoSize: true,
      layout: { background: { type: ColorType.Solid, color: 'transparent' }, textColor: '#9aa4b2', fontFamily: 'Inter, system-ui, sans-serif' },
      grid: { vertLines: { color: '#1c2430' }, horzLines: { color: '#1c2430' } },
      rightPriceScale: { borderColor: '#2a3442' },
      timeScale: { borderColor: '#2a3442', timeVisible: interval !== '1d', secondsVisible: false },
      crosshair: { mode: 1 },
    });
    const candles: ISeriesApi<'Candlestick'> = chart.addSeries(CandlestickSeries, {
      upColor: UP, downColor: DOWN, borderVisible: false, wickUpColor: UP, wickDownColor: DOWN,
    });
    const volume: ISeriesApi<'Histogram'> = chart.addSeries(HistogramSeries, {
      priceScaleId: '', priceFormat: { type: 'volume' },
    });
    volume.priceScale().applyOptions({ scaleMargins: { top: 0.8, bottom: 0 } });

    const render = (bar: Bar) => {
      const time = bar.time as UTCTimestamp;
      candles.update({ time, open: bar.open, high: bar.high, low: bar.low, close: bar.close });
      volume.update({ time, value: bar.volume, color: bar.close >= bar.open ? `${UP}66` : `${DOWN}66` });
      lastBar.current = bar;
      if (firstOpen.current !== undefined) onLastPriceRef.current?.(bar.close, bar.close - firstOpen.current);
    };

    const abort = new AbortController();
    let disposed = false;

    const seconds = intervalSeconds(interval);

    fetchCandles(symbol, interval, 500, abort.signal)
      .then((rows) => {
        if (disposed) return;
        const bars = rows.map(candleToBar);
        candles.setData(bars.map((b) => ({ time: b.time as UTCTimestamp, open: b.open, high: b.high, low: b.low, close: b.close })));
        volume.setData(bars.map((b) => ({ time: b.time as UTCTimestamp, value: b.volume, color: b.close >= b.open ? `${UP}66` : `${DOWN}66` })));
        lastBar.current = bars.at(-1);
        firstOpen.current = bars[0]?.open;
        chart.timeScale().fitContent();
      })
      .catch((e: unknown) => { if (!abort.signal.aborted) console.error(e); });

    const offTrade = marketStream.onTrade((t) => {
      if (t.s !== symbol) return;
      firstOpen.current ??= t.p;
      const next = applyTrade(lastBar.current, t, seconds);
      if (next) render(next);
    });
    // 1m charts take closed candles directly. Higher timeframes re-read their last two bars from the
    // server when a minute closes: authoritative OHLCV (incl. volume) and new daily bars, no client drift.
    let refreshing = false;
    const offCandle = marketStream.onCandle((c) => {
      if (c.s !== symbol) return;
      if (c.iv === seconds) {
        const next = applyCandle(lastBar.current, c);
        if (next) render(next);
        return;
      }
      if (refreshing) return;
      refreshing = true;
      fetchCandles(symbol, interval, 2, abort.signal)
        .then((rows) => {
          if (disposed) return;
          for (const bar of rows.map(candleToBar)) {
            if (!lastBar.current || bar.time >= lastBar.current.time) render(bar);
          }
        })
        .catch(() => { /* next minute retries */ })
        .finally(() => { refreshing = false; });
    });
    void marketStream.subscribe(symbol);

    return () => {
      disposed = true;
      abort.abort();
      offTrade();
      offCandle();
      void marketStream.unsubscribe(symbol);
      chart.remove();
      lastBar.current = undefined;
      firstOpen.current = undefined;
    };
  }, [symbol, interval]);

  return <div ref={containerRef} className="chart" role="img" aria-label={`${symbol} ${interval} candlestick chart`} />;
}
