// k6 load test: history API under realistic chart-open traffic.
//   k6 run -e BASE_URL=https://staging.api.example.com -e TOKEN=<access token> loadtest/rest-history.js
// Run against STAGING only. Note the gateway's per-user rate limit: use several tokens (TOKENS=a,b,c)
// or raise RateLimiting__PermitsPerMinute in staging while testing raw capacity.
import http from 'k6/http';
import { check, sleep } from 'k6';

const BASE = __ENV.BASE_URL || 'http://localhost:8080';
const TOKENS = (__ENV.TOKENS || __ENV.TOKEN || '').split(',').filter(Boolean);
const SYMBOLS = ['AAPL', 'MSFT', 'NVDA', 'AMZN', 'GOOGL', 'META', 'TSLA', 'SPY'];

export const options = {
  scenarios: {
    chart_opens: {
      executor: 'ramping-arrival-rate',
      startRate: 10,
      timeUnit: '1s',
      preAllocatedVUs: 50,
      maxVUs: 500,
      stages: [
        { target: 100, duration: '2m' },
        { target: 500, duration: '5m' },
        { target: 500, duration: '5m' },
        { target: 0, duration: '1m' },
      ],
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.001'],               // 99.9% availability SLO
    'http_req_duration{name:candles}': ['p(95)<150', 'p(99)<400'],
  },
};

export function setup() {
  if (TOKENS.length > 0) return { tokens: TOKENS };
  // Local development: mint a dev token from the gateway (Development environment only).
  const res = http.post(`${BASE}/dev/token`);
  return { tokens: [res.json('access_token')] };
}

export default function (data) {
  const token = data.tokens[__VU % data.tokens.length];
  const symbol = SYMBOLS[Math.floor(Math.random() * SYMBOLS.length)];
  const res = http.get(`${BASE}/api/v1/candles/${symbol}?limit=500`, {
    headers: { Authorization: `Bearer ${token}` },
    tags: { name: 'candles' },
  });
  check(res, { 'status 200': (r) => r.status === 200 });
  sleep(Math.random());
}
