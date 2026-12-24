import { defineConfig } from '@playwright/test';

/** On a machine busy with other work, FARWAKE_SLOW=4 waits four times as long. What is checked stays the same. */
const slow = Number(process.env.FARWAKE_SLOW ?? 1);

/** Each spec starts its own server on its own port and data folder, so nothing here touches a real world. */
export default defineConfig({
  testDir: '.', timeout: 90_000 * slow, workers: 1, retries: 0, reporter: [['list']],
  expect: { timeout: 10_000 * slow },
  use: { actionTimeout: 10_000 * slow, viewport: { width: 1366, height: 820 }, screenshot: 'only-on-failure', trace: 'off' },
  outputDir: 'test-results',
});
