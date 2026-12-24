import { expect, test } from '@playwright/test';
import { advanceTo, clock, invite, join, launch, pick, restore } from './play';
import { person, Server, siteOf, snapshot } from './server';

test('help sent from the planner carries its ships; a removed captain and a closed world lead somewhere', async ({ browser }, info) => {
  const server = new Server(5398);
  await server.start();
  try {
    const ansa = await person(browser, server, 'ansa');
    await ansa.getByRole('button', { name: 'Start Cinder Crossing' }).click();
    await clock(ansa, 'pause');
    await restore(ansa); // however long the page took to open
    await expect.poll(async () => (await snapshot(ansa)).view.nowMs).toBe(17_400_000);
    const link = await invite(ansa, 'Brel');
    await expect(ansa.getByText(/^Unused link/)).toHaveCount(1);
    const brel = await person(browser, server, 'brel');
    await join(brel, link);
    await expect(ansa.getByText(/^Unused link/)).toHaveCount(0); // nobody reopened the panel

    await launch(ansa, { from: 'O06', to: 'M05', mission: 'conquest', ships: { raider: 10, interceptor: 6, anchor: 1 } });
    await advanceTo(ansa, 5, 25);
    await expect.poll(async () => !!siteOf(await snapshot(ansa), 'M05').occupation).toBe(true);
    const r = await ansa.evaluate(async () => {
      const id = location.pathname.split('/').pop(), { csrf } = await (await fetch('/api/session')).json();
      return (await fetch(`/api/worlds/${id}/commands`, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Farwake-Csrf': csrf }, body: JSON.stringify({ commandId: crypto.randomUUID(), type: 'sos.raise', payload: { siteId: 'M05', note: 'Help' } }) })).json();
    });
    expect(r.ok, JSON.stringify(r)).toBe(true);
    await brel.getByRole('button', { name: /^Alliance/ }).click();
    await brel.locator('[data-action="send-help"]').first().click();
    await expect(brel.locator('[data-action="launch"]')).toBeEnabled();
    expect(Number(await brel.locator('input[name="ship-interceptor"]').inputValue())).toBeGreaterThan(0);
    await brel.screenshot({ path: info.outputPath('planner.png') });
    await brel.keyboard.press('Escape');

    if (!(await ansa.locator('section[aria-label="World"]').isVisible())) await ansa.getByRole('button', { name: /^World/ }).click();
    await ansa.getByRole('button', { name: 'Remove Brel' }).click();
    await ansa.getByRole('button', { name: 'Yes, remove Brel' }).click();
    await expect(brel.getByRole('heading', { name: 'Found an ordinary world' })).toBeVisible();
    await expect(brel.getByText('You are no longer in that world')).toBeVisible();
    const again = await invite(ansa, 'Brel'); // offered at once
    await join(brel, again);
    await pick(brel, 'I01');

    await ansa.getByRole('button', { name: 'Close this world' }).click();
    await ansa.getByRole('button', { name: 'Close it' }).click();
    await expect(brel.getByRole('heading', { name: 'Found an ordinary world' })).toBeVisible();
    await brel.getByText('Closed worlds (1)').click();
    await expect(brel.getByText('since its host closed it')).toBeVisible();
    await expect(brel.getByRole('button', { name: 'Reopen' })).toHaveCount(0);
    await ansa.getByText('Closed worlds (1)').click();
    await ansa.getByRole('button', { name: 'Reopen' }).click();
    await expect(ansa.locator('.game')).toBeVisible();
    await brel.reload();
    await brel.getByRole('button', { name: 'Enter' }).click();
    await expect(brel.locator('.game')).toBeVisible();
  } finally { await server.dispose(); }
});
