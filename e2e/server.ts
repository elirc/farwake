import { spawn, type ChildProcess } from 'node:child_process';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { expect, type Browser, type Page } from '@playwright/test';

/** Run ./stage.sh e2e first: the tests use that copy, so they never block a build. */
const stage = resolve(import.meta.dirname, '../.stage', process.env.FARWAKE_STAGE ?? 'e2e');

/** The real server process over a real file. kill() is a hard kill: no graceful shutdown, like a power cut. */
export class Server {
  readonly dir = mkdtempSync(join(tmpdir(), 'farwake-e2e-'));
  private child: ChildProcess | null = null;
  constructor(readonly port: number) {}
  get url() { return `http://localhost:${this.port}`; }

  async start() {
    this.child = spawn('dotnet', [join(stage, 'Farwake.Server.dll'), `--contentRoot=${stage}`, `--Urls=${this.url}`, `--Farwake:DataDir=${this.dir}`, '--Farwake:RateLimitFactor=100'],
      { cwd: stage, stdio: ['ignore', 'ignore', 'inherit'] });
    let dead = false;
    this.child.on('exit', () => { dead = true; });
    for (let i = 0; i < 240; i++) {
      if (dead) throw new Error(`The server exited. Is port ${this.port} in use?`);
      if (await fetch(`${this.url}/healthz`).then((r) => r.ok, () => false)) return;
      await new Promise((r) => setTimeout(r, 250));
    }
    throw new Error('The server did not start.');
  }
  async kill() {
    const c = this.child;
    this.child = null;
    if (!c || c.exitCode !== null) return;
    await new Promise<void>((done) => { c.on('exit', () => done()); c.kill('SIGKILL'); });
  }
  async dispose() { await this.kill(); rmSync(this.dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); }
}

/** A separate browser context: separate cookies, so genuinely a separate person. */
export async function person(browser: Browser, server: Server, name: string): Promise<Page> {
  const page = await (await browser.newContext({ baseURL: server.url })).newPage();
  page.on('pageerror', (e) => { throw e; });
  await page.goto('/');
  await page.getByLabel('Name').fill(name);
  await page.getByLabel(/Password/).fill('a long test phrase');
  await page.getByRole('button', { name: 'Create account' }).click();
  await expect(page.getByRole('heading', { name: 'Found an ordinary world' })).toBeVisible({ timeout: 60_000 });
  return page;
}

/** Reads the player's own authorised snapshot. For assertions and for choosing targets, never for giving orders. */
export async function snapshot(page: Page): Promise<any> {
  const id = page.url().match(/\/w\/(\w+)/)![1];
  return page.evaluate((id) => fetch(`/api/worlds/${id}/snapshot`).then((r) => r.json()), id);
}
export const siteOf = (snap: any, id: string) => snap.view.sites.find((s: any) => s.id === id);
