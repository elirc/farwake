import { defineConfig } from '@playwright/test';

/** Each spec starts its own server on its own port and data folder, so nothing here touches a real world. */
export default defineConfig({
  testDir: '.', timeout: 90_000, workers: 1, retries: 0, reporter: [['list']],
  expect: { timeout: 10_000 },
  use: { actionTimeout: 10_000, viewport: { width: 1366, height: 820 }, screenshot: 'only-on-failure', trace: 'off' },
  outputDir: 'test-results',
});
