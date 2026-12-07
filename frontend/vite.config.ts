import { defineConfig } from 'vite';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('.', import.meta.url));

// The UI is served by PackWhisper.Server from its wwwroot folder.
export default defineConfig({
  base: './',
  resolve: {
    alias: {
      // Single source of truth for all visible texts (E5): content/i18n/*.json
      '@i18n': fileURLToPath(new URL('../content/i18n', import.meta.url)),
      // Educational texts for the "Bu ne demek?" panel (E1): content/explain/*.json
      '@explain': fileURLToPath(new URL('../content/explain', import.meta.url)),
    },
  },
  server: {
    fs: { allow: [root, fileURLToPath(new URL('../content', import.meta.url))] },
  },
  build: {
    outDir: '../src/PackWhisper.Server/wwwroot',
    emptyOutDir: true,
    sourcemap: false,
  },
  test: {
    environment: 'jsdom',
    include: ['test/**/*.test.ts'],
  },
});
