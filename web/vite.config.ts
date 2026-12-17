import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';

// API/WebSocket origins the page may connect to (CSP). Local default; CI and Docker override it.
process.env.VITE_CONNECT_SRC ??= 'http://localhost:8080 ws://localhost:8080';

export default defineConfig({
  // GitHub Pages serves project sites from /<repo>/; local and Docker builds use '/'.
  base: process.env.VITE_BASE_PATH ?? '/',
  plugins: [react()],
  server: { port: 5173, strictPort: true },
  build: {
    sourcemap: 'hidden', // upload to your error tracker; never serve publicly
    target: 'es2022',
  },
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
});
