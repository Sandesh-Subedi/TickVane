import { useEffect, useState } from 'react';
import { fetchSymbols } from './api/client';
import { CandleChart } from './components/CandleChart';
import { INTERVALS, type IntervalCode } from './lib/candles';
import type { ConnectionState } from './lib/types';
import { marketStream } from './realtime/marketStream';

const STATE_LABEL: Record<ConnectionState, string> = {
  connecting: 'Connecting',
  live: 'Live',
  reconnecting: 'Reconnecting',
  offline: 'Offline',
};

export function App() {
  const [symbols, setSymbols] = useState<string[]>([]);
  const [selected, setSelected] = useState<string>('AAPL');
  const [interval, setTimeframe] = useState<IntervalCode>('1m');
  const [state, setState] = useState<ConnectionState>('connecting');
  const [quote, setQuote] = useState<{ price: number; change: number } | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const off = marketStream.onState(setState);
    marketStream.start().catch((e: unknown) => setError(e instanceof Error ? e.message : String(e)));
    const abort = new AbortController();
    fetchSymbols(abort.signal)
      .then((s) => { setSymbols(s); if (s.length && !s.includes(selected)) setSelected(s[0]!); })
      .catch((e: unknown) => { if (!abort.signal.aborted) setError(e instanceof Error ? e.message : String(e)); });
    return () => { off(); abort.abort(); };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => setQuote(null), [selected, interval]);

  const up = (quote?.change ?? 0) >= 0;

  return (
    <div className="shell">
      <header className="topbar">
        <div className="brand"><span className="brand-mark" aria-hidden>▲</span> Market Intelligence</div>
        <span className={`status status-${state}`} role="status" aria-live="polite">
          <span className="dot" aria-hidden /> {STATE_LABEL[state]}
        </span>
      </header>

      <nav className="watchlist" aria-label="Watchlist">
        {symbols.map((s) => (
          <button key={s} className={s === selected ? 'sym active' : 'sym'} onClick={() => setSelected(s)} aria-pressed={s === selected}>
            {s}
          </button>
        ))}
      </nav>

      <main className="panel">
        <div className="panel-head">
          <h1>{selected}</h1>
          <div className="intervals" role="group" aria-label="Timeframe">
            {INTERVALS.map((i) => (
              <button
                key={i.code}
                className={i.code === interval ? 'iv active' : 'iv'}
                aria-pressed={i.code === interval}
                onClick={() => setTimeframe(i.code)}
              >
                {i.code}
              </button>
            ))}
          </div>
          {quote && (
            <span className={up ? 'price up' : 'price down'}>
              {quote.price.toFixed(2)}
              <small>{up ? '+' : ''}{quote.change.toFixed(2)}</small>
            </span>
          )}
        </div>
        {error && <div className="error" role="alert">{error}</div>}
        <CandleChart key={`${selected}-${interval}`} symbol={selected} interval={interval} onLastPrice={(price, change) => setQuote({ price, change })} />
      </main>

      <footer className="foot">
        Market data provided by your configured vendor. Charts by <a href="https://www.tradingview.com/" target="_blank" rel="noopener noreferrer">TradingView</a> Lightweight Charts™.
      </footer>
    </div>
  );
}
