import { expect, test } from '@playwright/test';
import { buildShip, clock, invite, join, launch } from './play';
import { person, Server, siteOf, snapshot } from './server';

test('gate 1: two people, one persisted world, build, launch, watch, own', async ({ browser }) => {
  const server = new Server(5391);
  await server.start();
  try {
    const ansa = await person(browser, server, 'ansa');
    await ansa.getByRole('button', { name: 'Start Cinder Crossing' }).click();
    await expect(ansa.locator('.game')).toBeVisible();
    await clock(ansa, 'pause');
    const link = await invite(ansa, 'Brel');
    const brel = await person(browser, server, 'brel');
    await join(brel, link);

    await buildShip(ansa, 'O06', 'scout');
    await expect.poll(async () => siteOf(await snapshot(ansa), 'O06').colony.yard.length).toBe(1);

    const snap = await snapshot(ansa);
    const near = ['O07', 'O05', 'O08', 'O04', 'O09', 'O03', 'O10', 'O02'].find((id) => siteOf(snap, id).kind === 'outpost')!;
    await launch(ansa, { from: 'O06', to: near, mission: 'conquest', ships: { anchor: 1, interceptor: 2 } });

    // An ally's browser shows the fleet without reloading; it is authorised to see it.
    await expect.poll(async () => (await snapshot(brel)).view.fleets.length).toBe(1);
    await brel.getByRole('button', { name: /^Arrivals/ }).click();
    await expect(brel.locator('.pane.left [data-fleet]')).toHaveCount(1);

    for (let i = 0; i < 12 && siteOf(await snapshot(ansa), near).ownerId !== snap.view.me.id; i++) await clock(ansa, 'next');
    await brel.reload();
    await expect(brel.locator('.game')).toBeVisible();
    expect(siteOf(await snapshot(brel), near).ownerId).toBe(snap.view.me.id);
    await server.kill();
    await server.start();
    await brel.reload();
    await expect(brel.locator('.game')).toBeVisible();
    expect(siteOf(await snapshot(brel), near).ownerId).toBe(snap.view.me.id);
  } finally { await server.dispose(); }
});
