import { defineConfig } from 'vite';

// The server serves the build from its own wwwroot, so there is one origin and no CORS.
export default defineConfig({
  oxc: { jsx: { runtime: 'automatic', importSource: 'preact' } },
  build: { outDir: '../src/Farwake.Server/wwwroot', emptyOutDir: true, target: 'es2022' },
  server: { port: 5281, proxy: { '/api': 'http://localhost:5280', '/hub': { target: 'http://localhost:5280', ws: true } } },
});
