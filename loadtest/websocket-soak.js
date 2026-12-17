// k6 WebSocket soak: many concurrent dashboard users, each subscribed to a few symbols.
// Speaks the SignalR JSON protocol directly (records end with the 0x1e separator).
//   k6 run -e BASE_URL=https://staging.api.example.com -e TOKEN=<token> -e USERS=20000 loadtest/websocket-soak.js
// Use this to find the per-pod connection capacity, then set the HPA and the
// GatewayConnectionsNearCapacity alert from the result.
import ws from 'k6/ws';
import http from 'k6/http';
import { check } from 'k6';
import { Counter, Trend } from 'k6/metrics';

const BASE = __ENV.BASE_URL || 'http://localhost:8080';
const WS_BASE = BASE.replace(/^http/, 'ws');
const USERS = parseInt(__ENV.USERS || '1000', 10);
const HOLD = __ENV.HOLD || '10m';
const RS = '\x1e';
const SYMBOLS = ['AAPL', 'MSFT', 'NVDA', 'AMZN', 'GOOGL', 'META', 'TSLA', 'SPY'];

const frames = new Counter('signalr_frames');
const subscribeLatency = new Trend('signalr_subscribe_ms', true);

export const options = {
  scenarios: {
    soak: {
      executor: 'ramping-vus',
      startVUs: 0,
      stages: [
        { target: USERS, duration: '5m' }, // ramp slowly: mirrors reconnect jitter after a deploy
        { target: USERS, duration: HOLD },
        { target: 0, duration: '2m' },
      ],
      gracefulRampDown: '30s',
    },
  },
  thresholds: {
    ws_connecting: ['p(95)<1000'],
    signalr_subscribe_ms: ['p(95)<500'],
    checks: ['rate>0.999'],
  },
};

export function setup() {
  if (__ENV.TOKEN) return { token: __ENV.TOKEN };
  return { token: http.post(`${BASE}/dev/token`).json('access_token') };
}

export default function (data) {
  const url = `${WS_BASE}/hubs/market?access_token=${encodeURIComponent(data.token)}`;
  const picks = [0, 1, 2].map(() => SYMBOLS[Math.floor(Math.random() * SYMBOLS.length)]);

  const res = ws.connect(url, null, (socket) => {
    let sentAt = 0;
    socket.on('open', () => {
      socket.send(JSON.stringify({ protocol: 'json', version: 1 }) + RS);
    });
    socket.on('message', (msg) => {
      for (const part of msg.split(RS)) {
        if (!part) continue;
        const m = JSON.parse(part);
        if (Object.keys(m).length === 0) {
          // Handshake OK -> subscribe.
          sentAt = Date.now();
          socket.send(JSON.stringify({ type: 1, invocationId: '1', target: 'Subscribe', arguments: [picks] }) + RS);
        } else if (m.type === 3 && m.invocationId === '1') {
          subscribeLatency.add(Date.now() - sentAt);
          check(m, { 'subscribe accepted': (x) => !x.error });
        } else if (m.type === 1) {
          frames.add(1); // Candle / Trades push
        } else if (m.type === 6) {
          socket.send(JSON.stringify({ type: 6 }) + RS); // ping -> pong
        }
      }
    });
    socket.setTimeout(() => socket.close(), 60_000 + Math.random() * 60_000);
  });
  check(res, { 'upgraded (101)': (r) => r && r.status === 101 });
}
