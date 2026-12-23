import { expect, test, type Page } from '@playwright/test';
import { advanceTo, buildShip, clock, invite, join, launch, pick } from './play';
import { person, Server, siteOf, snapshot } from './server';

const reports = (page: Page, kind: string) => page.evaluate(async ([id, kind]) =>
  (await (await fetch(`/api/worlds/${id}/reports`)).json()).filter((r: any) => r.kind === kind).length, [page.url().match(/\/w\/(\w+)/)![1], kind] as const);

/** A's invasion and C's relief, given through the interface, identical in both runs. */
async function opening(ansa: Page, corvane: Page) {
  const text = await launch(ansa, { from: 'O06', to: 'M05', mission: 'conquest', ships: { raider: 10, interceptor: 6, anchor: 1 } });
  expect(text).toMatch(/2 hops/);
  await advanceTo(ansa, 5, 25);
  await expect.poll(async () => siteOf(await snapshot(corvane), 'M05').occupation?.occupierId).toBeTruthy();
  await launch(corvane, { from: 'M09', to: 'M05', mission: 'reinforce', ships: { raider: 14 } });
}

test('gate 3: an ally five minutes early changes history, across a power cut', async ({ browser }) => {
  test.setTimeout(240_000);
  const server = new Server(5393);
  await server.start();
  try {
    const ansa = await person(browser, server, 'ansa');
    await ansa.getByRole('button', { name: 'Start Cinder Crossing' }).click();
    await clock(ansa, 'pause');
    const [toBrel, toCorvane] = [await invite(ansa, 'Brel'), await invite(ansa, 'Corvane')];
    const brel = await person(browser, server, 'brel');
    await join(brel, toBrel);
    const corvane = await person(browser, server, 'corvane');
    await join(corvane, toCorvane);
    // The clock ran for a few seconds before the pause. Return to exactly 04:50.
    await ansa.getByRole('button', { name: 'Restore the opening position' }).click();
    await ansa.getByRole('button', { name: 'Restore it' }).click();
    await expect.poll(async () => (await snapshot(ansa)).view.nowMs).toBe(17_400_000);
    const [a, b, c] = [(await snapshot(ansa)).view.me.id, (await snapshot(brel)).view.me.id, (await snapshot(corvane)).view.me.id];
    expect(new Set([a, b, c]).size).toBe(3);

    await test.step('run 1: C relieves its colony and the occupation breaks', async () => {
      await opening(ansa, corvane);
      await advanceTo(ansa, 6, 5);
      const m05 = siteOf(await snapshot(corvane), 'M05');
      expect(m05.occupation).toBeUndefined();
      expect([m05.ownerId, m05.colony.garrison.raider]).toEqual([c, 7]);
      await advanceTo(ansa, 9, 20);
      expect(siteOf(await snapshot(ansa), 'M05').ownerId).toBe(c);
      expect(await reports(ansa, 'transfer')).toBe(0);
    });

    await test.step('restore the same fixture', async () => {
      await ansa.getByRole('button', { name: 'Restore the opening position' }).click();
      await ansa.getByRole('button', { name: 'Restore it' }).click();
      await expect.poll(async () => (await snapshot(ansa)).view.nowMs).toBe(17_400_000);
    });

    // C leaves an old tab open on M05 and it stops hearing from the server.
    const stale = await corvane.context().newPage();
    await stale.goto(corvane.url());
    await pick(stale, 'M05');
    await expect(stale.locator('[data-build="mine"]')).toBeEnabled();
    await stale.route('**/snapshot', (r) => r.abort());

    await test.step('run 2: the same orders, plus B through the turned bridge', async () => {
      await opening(ansa, corvane);
      await advanceTo(ansa, 5, 50);
      await expect.poll(async () => (await snapshot(brel)).view.orbit.laneKey).toBe('1.0.0');
      const text = await launch(brel, { from: 'I01', to: 'M05', mission: 'reinforce', side: 'occupier', ships: { interceptor: 12 } });
      expect(text).toMatch(/1 hop\b/);
      await advanceTo(ansa, 6, 5);
      const occ = siteOf(await snapshot(ansa), 'M05').occupation;
      expect(occ.forces.find((f: any) => f.ownerId === a).ships).toEqual({ anchor: 1, interceptor: 3, raider: 5 });
      expect(occ.forces.find((f: any) => f.ownerId === b).ships).toEqual({ interceptor: 7 });
      await advanceTo(ansa, 7, 30);
    });

    await test.step('power cut half-way through, then the takeover completes once', async () => {
      await server.kill();
      await expect(ansa.getByText('Connection lost')).toBeVisible({ timeout: 20_000 });
      await server.start();
      await expect(ansa.getByText('Connection lost')).toHaveCount(0, { timeout: 30_000 });
      expect((await snapshot(ansa)).view.nowMs).toBe(7.5 * 3_600_000);
      await advanceTo(ansa, 9, 20);
      const m05 = siteOf(await snapshot(ansa), 'M05');
      expect([m05.ownerId, m05.access]).toEqual([a, 'own']);
      for (const p of [ansa, brel, corvane]) expect(await reports(p, 'transfer')).toBe(1);
      expect((await snapshot(brel)).view.fleets.filter((f: any) => f.ownerId === b && f.state === 'support' && f.ships.interceptor === 7)).toHaveLength(1);
    });

    await test.step("C's stale tab cannot spend at M05, and C still has a home to play from", async () => {
      await stale.locator('[data-build="mine"]').click();
      await expect(stale.getByText('is not your colony')).toBeVisible();
      expect(siteOf(await snapshot(corvane), 'M05').colony).toBeUndefined();
      expect(siteOf(await snapshot(corvane), 'M09').access).toBe('own');
      await buildShip(corvane, 'M09', 'scout');
      await expect.poll(async () => siteOf(await snapshot(corvane), 'M09').colony.yard.length).toBe(1);
    });

    await test.step('A builds at the captured shipyard and launches from it to a third site', async () => {
      await buildShip(ansa, 'M05', 'scout');
      await expect.poll(async () => siteOf(await snapshot(ansa), 'M05').colony.yard.length).toBe(1);
      await advanceTo(ansa, 9, 40);
      expect(siteOf(await snapshot(ansa), 'M05').colony.garrison.scout).toBe(1);
      await launch(ansa, { from: 'M05', to: 'M04', mission: 'scout', ships: { scout: 1 } });
      const f = (await snapshot(ansa)).view.fleets.find((x: any) => x.originId === 'M05');
      expect([f.targetId, f.state]).toEqual(['M04', 'outbound']);
      await advanceTo(ansa, 9, 50);
      expect(await reports(ansa, 'scout')).toBe(1);
    });
  } finally { await server.dispose(); }
});
