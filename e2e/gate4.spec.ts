import { expect, test } from '@playwright/test';
import { clock, pick } from './play';
import { person, Server, siteOf, snapshot } from './server';

test('gate 4: a lost reply, a dropped connection and a stranger', async ({ browser }) => {
  test.setTimeout(120_000);
  const server = new Server(5394);
  await server.start();
  try {
    const ansa = await person(browser, server, 'ansa');
    await ansa.getByRole('button', { name: 'Start Cinder Crossing' }).click();
    await expect(ansa.locator('.game')).toBeVisible();
    await clock(ansa, 'pause');
    const home = async () => siteOf(await snapshot(ansa), 'O06').colony;

    await test.step('the server acts but its answer never arrives: the browser asks again and pays once', async () => {
      const before = await home(), price = before.upgrades.find((u: any) => u.structure === 'mine');
      const ids: string[] = [];
      await ansa.route('**/commands', async (r) => {
        ids.push(r.request().postDataJSON().commandId);
        if (ids.length > 1) return r.continue();
        await r.fetch(); // carried out
        await r.abort(); // but the answer is lost
      });
      await pick(ansa, 'O06');
      await ansa.locator('[data-build="mine"]').click();
      await expect(ansa.getByText(/Mine level \d+ queued/).first()).toBeVisible();
      await ansa.unroute('**/commands');
      expect(ids.length).toBe(2);
      expect(ids[1]).toBe(ids[0]);
      const after = await home();
      expect(after.builds).toHaveLength(1);
      expect(before.alloy - after.alloy).toBe(price.alloy);
    });

    await test.step('without a connection the player is told, nothing is half done, and it recovers by itself', async () => {
      const url = ansa.url();
      await ansa.context().setOffline(true);
      await ansa.locator('[data-build="depot"]').click();
      await expect(ansa.locator('.lost')).toBeVisible({ timeout: 15_000 });
      await ansa.context().setOffline(false);
      await expect(ansa.locator('.lost')).toHaveCount(0, { timeout: 30_000 });
      expect(ansa.url()).toBe(url);
      expect((await home()).builds).toHaveLength(1);
      await ansa.locator('[data-build="depot"]').click();
      await expect.poll(async () => (await home()).builds.length).toBe(2);
    });

    await test.step("a stranger with the world's address gets nothing", async () => {
      const eve = await person(browser, server, 'eve'), path = new URL(ansa.url()).pathname;
      const seen: string[] = [];
      eve.on('response', async (r) => { if (r.url().includes('/api/worlds/')) seen.push(await r.text().catch(() => '')); });
      await eve.goto(path);
      await expect(eve.getByRole('heading', { name: 'Found an ordinary world' })).toBeVisible();
      await expect(eve.locator('.game')).toHaveCount(0);
      expect(seen.join()).not.toContain('Anselm');
    });
  } finally { await server.dispose(); }
});
