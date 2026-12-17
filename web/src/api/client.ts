import { API_BASE, getAccessToken } from './auth';
import type { CandleDto } from '../lib/types';

async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const token = await getAccessToken();
  const init: RequestInit = { headers: { Authorization: `Bearer ${token}`, Accept: 'application/json' } };
  if (signal) init.signal = signal;
  const res = await fetch(`${API_BASE}${path}`, init);
  if (!res.ok) throw new Error(`GET ${path} failed: ${res.status}`);
  return (await res.json()) as T;
}

export const fetchSymbols = (signal?: AbortSignal) => getJson<string[]>('/api/v1/symbols', signal);

export const fetchCandles = (symbol: string, interval: string, limit = 500, signal?: AbortSignal) =>
  getJson<CandleDto[]>(
    `/api/v1/candles/${encodeURIComponent(symbol)}?interval=${encodeURIComponent(interval)}&limit=${limit}`,
    signal,
  );
