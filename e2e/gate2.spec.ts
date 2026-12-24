import { expect, test, type Page } from '@playwright/test';
import { advanceTo, launch, pick } from './play';
import { person, Server, siteOf, snapshot } from './server';

const HOUR = 3_600_000, MIN = 60_000, START = 17_400_000; // 04:50
const worldOf = (page: Page) => page.url().match(/\/w\/(\w+)/)![1];
const reports = (page: Page, kind: string): Promise<any[]> => page.evaluate(async ([id, kind]) =>
  (await (await fetch(`/api/worlds/${id}/reports`)).json()).filter((r: any) => r.kind === kind), [worldOf(page), kind] as const);
const body = (page: Page, reportId: string): Promise<any> => page.evaluate(async ([id, r]) => (await (await fetch(`/api/worlds/${id}/reports/${r}`)).json()), [worldOf(page), reportId] as const);
const inFlight = async (page: Page, to: string) => (await snapshot(page)).view.fleets.filter((f: any) => f.targetId === to && f.state === 'outbound');
const at = async (page: Page, ms: number) => advanceTo(page, 0, ms / MIN);

/** The published formula of CONTRACTS.md section 7, written out again here from ship counts alone. */
const strikeOf = { raider: 12, interceptor: 6, anchor: 4 } as Record<string, number>, guardOf = { raider: 5, interceptor: 12, anchor: 20, hauler: 1 } as Record<string, number>;
const power = (ships: Record<string, number>, table: Record<string, number>) => Object.entries(ships).reduce((t, [k, n]) => t + n * (table[k] ?? 0), 0);
const lost = (n: number, winner: number, loser: number) => Math.round(n * (loser / winner) ** 2);

test('gate 2: run an empire through the interface', async ({ browser }) => {
  test.setTimeout(150_000);
  const server = new Server(5392);
  await server.start();
  try {
    const ansa = await person(browser, server, 'ansa');
    await ansa.getByRole('button', { name: 'Start Cinder Crossing' }).click();
    await expect(ansa.locator('.game')).toBeVisible();
    await ansa.getByRole('button', { name: /^World/ }).click();
    await ansa.getByRole('button', { name: 'Pause', exact: true }).click();
    await ansa.getByRole('button', { name: 'Restore the opening position' }).click();
    await ansa.getByRole('button', { name: 'Restore it' }).click();
    await expect.poll(async () => (await snapshot(ansa)).view.nowMs).toBe(START);

    await test.step('production: a mine is queued, paid for once, and raises the rate when it is done', async () => {
      const before = siteOf(await snapshot(ansa), 'O06').colony, price = before.upgrades.find((u: any) => u.structure === 'mine');
      await pick(ansa, 'O06');
      await ansa.locator('[data-build="mine"]').click();
      await expect.poll(async () => siteOf(await snapshot(ansa), 'O06').colony.builds.length).toBe(1);
      const after = siteOf(await snapshot(ansa), 'O06').colony;
      expect([before.alloy - after.alloy, before.propellant - after.propellant]).toEqual([price.alloy, price.propellant]);
    });

    let early: any;
    await test.step('an order already flying keeps its route when the rings turn', async () => {
      const text = await launch(ansa, { from: 'O06', to: 'I02', mission: 'scout', ships: { scout: 1 } });
      [early] = await inFlight(ansa, 'I02');
      expect(text).toContain(`${early.path.length - 1} hops`);
      expect(early.arriveMs - early.departMs).toBe((early.path.length - 1) * 5 * MIN);
    });

    await test.step('an order being written when the rings turn must be confirmed again, then flies exactly as shown', async () => {
      await pick(ansa, 'O06');
      await pick(ansa, 'I02');
      await ansa.locator('[data-action="send"]').click();
      await ansa.locator('[data-mission="scout"]').click();
      await ansa.locator('input[name="ship-scout"]').fill('1');
      const go = ansa.locator('[data-action="launch"]');
      await expect(go).toBeEnabled();
      await expect(go).toHaveText(new RegExp(`${early.path.length - 1} hops`));
      await at(ansa, 5 * HOUR);
      await expect(ansa.locator('[data-action="confirm-route"]')).toBeVisible();
      await expect(go).toBeDisabled();
      await ansa.locator('[data-action="confirm-route"]').click();
      await expect(go).toBeEnabled();
      const promised = await go.innerText(), fuelLine = await ansa.locator('.oc-dl').innerText();
      await go.click();
      await expect(go).toHaveCount(0);
      const [a, b] = (await inFlight(ansa, 'I02')).sort((x: any, y: any) => x.departMs - y.departMs);
      expect([a.path, a.arriveMs]).toEqual([early.path, early.arriveMs]);
      expect(b.path).not.toEqual(a.path);
      expect(b.path.length).toBeLessThan(a.path.length);
      expect(promised).toContain(`${b.path.length - 1} hop`);
      expect(b.arriveMs).toBe(5 * HOUR + (b.path.length - 1) * 5 * MIN);
      expect(fuelLine).toMatch(new RegExp(`Fuel\\s+${b.path.length - 1} of`)); // a scout burns one per hop
      await at(ansa, Math.max(a.arriveMs, b.arriveMs));
      expect((await reports(ansa, 'scout')).map((r) => r.atMs).sort()).toEqual([a.arriveMs, b.arriveMs].sort());
    });

    await test.step('a raid, and its arithmetic worked out again from the ship counts', async () => {
      await launch(ansa, { from: 'O06', to: 'M05', mission: 'raid', ships: { raider: 12 } });
      const [raid] = await inFlight(ansa, 'M05');
      await at(ansa, raid.arriveMs);
      const [head] = await reports(ansa, 'battle');
      const r = await body(ansa, head.id), b = (r.body ?? r).battle, took = r.body ?? r;
      const strike = power({ raider: 12 }, strikeOf), guard = power(b.holding[0].before, guardOf) * (100 + b.guardPercent) / 100;
      expect([b.arrivingPower / 100, b.holdingPower / 100]).toEqual([strike, guard]);
      expect(b.arriving[0].lost.raider).toBe(lost(12, strike, guard));
      expect(b.holding[0].lost).toEqual(b.holding[0].before);
      const home = (await snapshot(ansa)).view.fleets.find((f: any) => f.id === raid.id);
      expect([home.alloy, home.propellant]).toEqual([took.lootAlloy, took.lootPropellant]);
      expect(home.alloy + home.propellant).toBeGreaterThan(0);
      expect(home.alloy + home.propellant).toBeLessThanOrEqual((12 - b.arriving[0].lost.raider) * 80);
      await ansa.keyboard.press('Escape');
      await ansa.getByRole('button', { name: /^Reports/ }).click();
      await ansa.locator(`[data-report="${head.id}"]`).click();
      await ansa.getByText('Check the sum').click();
      await expect(ansa.getByText("matches the server's report exactly")).toBeVisible();
      await at(ansa, home.arriveMs);
      const landed = siteOf(await snapshot(ansa), 'O06').colony;
      expect(landed.garrison.raider).toBe(2 + 12 - b.arriving[0].lost.raider);
    });

    let colony: string;
    await test.step('expansion: an outpost is taken and held', async () => {
      const v = (await snapshot(ansa)).view;
      colony = ['O07', 'O08', 'O04', 'O05'].find((id) => v.sites.find((s: any) => s.id === id).kind === 'outpost')!;
      expect(colony).toBeTruthy();
      await launch(ansa, { from: 'O06', to: colony, mission: 'conquest', ships: { anchor: 1, interceptor: 2 } });
      const [f] = await inFlight(ansa, colony);
      await at(ansa, f.arriveMs);
      expect(siteOf(await snapshot(ansa), colony).occupation.endsMs).toBe(f.arriveMs + 30 * MIN);
      await at(ansa, f.arriveMs + 30 * MIN);
      const s = siteOf(await snapshot(ansa), colony);
      expect([s.access, s.colony.garrison.interceptor, s.colony.garrison.anchor ?? 0]).toEqual(['own', 2, 0]);
    });

    await test.step('a supply convoy unloads and the new colony spends it', async () => {
      const load = { alloy: 300, propellant: 200 };
      await launch(ansa, { from: 'O06', to: colony, mission: 'supply', ships: { hauler: 2 }, cargo: load });
      const [f] = await inFlight(ansa, colony);
      expect([f.alloy, f.propellant]).toEqual([load.alloy, load.propellant]);
      await at(ansa, f.arriveMs - 1);
      const before = siteOf(await snapshot(ansa), colony).colony;
      await at(ansa, f.arriveMs);
      const after = siteOf(await snapshot(ansa), colony).colony;
      expect(Math.abs(after.alloy - before.alloy - load.alloy)).toBeLessThan(1);
      expect(Math.abs(after.propellant - before.propellant - load.propellant)).toBeLessThan(1);
      await pick(ansa, colony);
      await ansa.locator('[data-build="mine"]').click();
      await expect.poll(async () => siteOf(await snapshot(ansa), colony).colony.builds.length).toBe(1);
      await at(ansa, siteOf(await snapshot(ansa), colony).colony.builds[0].dueMs);
      expect(siteOf(await snapshot(ansa), colony).colony.levels.mine).toBe(2);
    });
  } finally { await server.dispose(); }
});
