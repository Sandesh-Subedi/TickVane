/** Wire shapes. Short keys mirror MarketIntel.Contracts to keep frames small. */
export interface CandleDto {
  s: string;
  t: string; // ISO-8601 bucket start (UTC)
  iv: number;
  o: number;
  h: number;
  l: number;
  c: number;
  v: number;
  n: number;
  vw: number;
}

export interface TradeDto {
  s: string;
  p: number;
  v: number; // volume accumulated since the previous push
  t: string;
}

/** Chart-ready bar; time is UTC seconds. */
export interface Bar {
  time: number;
  open: number;
  high: number;
  low: number;
  close: number;
  volume: number;
}

export type ConnectionState = 'connecting' | 'live' | 'reconnecting' | 'offline';
