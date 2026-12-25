import { defineConfig } from 'vite';
import { aceRallyWsHubPlugin } from './src/network/WsHubPlugin';

export default defineConfig({
  base: './',
  plugins: [aceRallyWsHubPlugin()],
  server: {
    host: '0.0.0.0',
    port: 5173
  },
  preview: {
    host: '0.0.0.0',
    port: 4173
  },
  build: {
    outDir: 'dist',
    assetsDir: 'assets',
    sourcemap: false,
    target: 'es2022'
  }
});
