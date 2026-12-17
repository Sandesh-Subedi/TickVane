import {
  HttpTransportType,
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { API_BASE, getAccessToken } from '../api/auth';
import type { CandleDto, ConnectionState, TradeDto } from '../lib/types';

type Listener<T> = (value: T) => void;

/**
 * One shared WebSocket per tab. Tracks desired subscriptions and re-applies them after automatic
 * reconnects, so a network blip is invisible to the UI apart from the status badge.
 */
export class MarketStream {
  private readonly connection: HubConnection;
  private readonly symbols = new Set<string>();
  private readonly candleListeners = new Set<Listener<CandleDto>>();
  private readonly tradeListeners = new Set<Listener<TradeDto>>();
  private readonly stateListeners = new Set<Listener<ConnectionState>>();

  constructor() {
    this.connection = new HubConnectionBuilder()
      .withUrl(`${API_BASE}/hubs/market`, {
        accessTokenFactory: getAccessToken,
        transport: HttpTransportType.WebSockets,
        skipNegotiation: true,
      })
      .withAutomaticReconnect({
        // Exponential backoff with jitter, capped at 30s, retrying forever.
        nextRetryDelayInMilliseconds: (ctx) =>
          Math.min(30_000, 500 * 2 ** ctx.previousRetryCount) * (0.5 + Math.random() / 2),
      })
      .configureLogging(LogLevel.Warning)
      .build();

    this.connection.on('Candle', (c: CandleDto) => this.candleListeners.forEach((l) => l(c)));
    this.connection.on('Trades', (ts: TradeDto[]) => ts.forEach((t) => this.tradeListeners.forEach((l) => l(t))));
    this.connection.onreconnecting(() => this.emitState('reconnecting'));
    this.connection.onreconnected(async () => {
      await this.resubscribe();
      this.emitState('live');
    });
    this.connection.onclose(() => this.emitState('offline'));
  }

  async start(): Promise<void> {
    if (this.connection.state !== HubConnectionState.Disconnected) return;
    this.emitState('connecting');
    try {
      await this.connection.start();
      await this.resubscribe();
      this.emitState('live');
    } catch (err) {
      this.emitState('offline');
      throw err;
    }
  }

  async subscribe(symbol: string): Promise<void> {
    this.symbols.add(symbol);
    if (this.connection.state === HubConnectionState.Connected) {
      await this.connection.invoke('Subscribe', [symbol]);
    }
  }

  async unsubscribe(symbol: string): Promise<void> {
    this.symbols.delete(symbol);
    if (this.connection.state === HubConnectionState.Connected) {
      await this.connection.invoke('Unsubscribe', [symbol]);
    }
  }

  onCandle(l: Listener<CandleDto>) { this.candleListeners.add(l); return () => this.candleListeners.delete(l); }
  onTrade(l: Listener<TradeDto>) { this.tradeListeners.add(l); return () => this.tradeListeners.delete(l); }
  onState(l: Listener<ConnectionState>) { this.stateListeners.add(l); return () => this.stateListeners.delete(l); }

  private async resubscribe() {
    if (this.symbols.size > 0) await this.connection.invoke('Subscribe', [...this.symbols]);
  }

  private emitState(s: ConnectionState) { this.stateListeners.forEach((l) => l(s)); }
}

export const marketStream = new MarketStream();
