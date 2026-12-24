import { expect, test, type Page } from '@playwright/test';
import { clock } from './play';
import { person, Server, snapshot } from './server';

let notes: string[] = [];
const show = async (page: Page, name: string) => {
  const pane = page.locator(`section[aria-label="${name}"]`);
  if (!(await pane.isVisible())) await page.locator('.rail').getByRole('button', { name: new RegExp(`^${name}`) }).click();
  await expect(pane).toBeVisible();
  return pane;
};
const strike = (page: Page) => page.evaluate(async () => (await (await fetch(`/api/worlds/${location.pathname.split('/').pop()}/rules`)).json()).ships.raider.strike as number);

test('a host changes the speed, the numbers of the world, and what bots build and how fast', async ({ browser }, info) => {
  test.setTimeout(600_000);
  const server = new Server(5400);
  await server.start();
  try {
    const page = await person(browser, server, 'ansa'), errors: string[] = [];
    page.on('pageerror', (e) => errors.push(e.message));
    const said = (notes = [] as string[]), note = (x: string) => said.push(`${new Date().toISOString().slice(14, 23)} ${x}`);
    page.on('response', (r) => { if (r.status() >= 400) note(`${r.status()} ${r.url()}`); });
    page.on('requestfailed', (r) => note(`${r.failure()?.errorText} ${r.method()} ${r.url()}`));
    page.on('websocket', (w) => { note('socket opened'); w.on('close', () => note('socket closed')); w.on('socketerror', (e) => note(`socket error ${e}`)); });
    await page.exposeFunction('farwakeNote', note);
    await page.evaluate(() => new MutationObserver(() => { const now = !!document.querySelector('.lost'), w = window as any; if (now !== w.wasLost) { w.wasLost = now; w.farwakeNote(now ? 'LOST shown' : 'lost gone'); } }).observe(document.body, { childList: true, subtree: true }));
    await page.getByLabel('Bots to begin with').fill('2');
    await page.getByRole('button', { name: 'Open a proving ground' }).click();
    await clock(page, 'pause');
    const start = (await snapshot(page)).view, home = start.sites.find((s: { id: string }) => s.id === start.me.homeId)!;

    // Any speed, not only the listed ones.
    let pane = await show(page, 'World');
    await pane.getByLabel(/Or exactly this many times faster/).fill('333');
    await pane.getByRole('button', { name: 'Set speed' }).click();
    await expect.poll(async () => (await snapshot(page)).speed).toBe(333);

    // The world's numbers.
    await pane.getByText('Change them', { exact: true }).click();
    await pane.locator('input[name="production"]').fill('300');
    await pane.locator('select[name="tune-ship"]').selectOption('raider');
    await pane.locator('input[name="ship-stat-strike"]').fill('77');
    await pane.locator('input[name="ship-stat-hold"]').fill(''); // left empty: as it was
    await pane.getByRole('button', { name: 'Apply', exact: true }).click();
    await expect(pane.getByText(/Changed by the host: production 300%, raider strike 77\./)).toBeVisible();
    await expect.poll(() => strike(page)).toBe(77);
    expect((await snapshot(page)).view.sites.find((s: { id: string }) => s.id === home.id)!.colony!.alloyRate).toBe(home.colony!.alloyRate * 3);
    await expect(pane.locator('input[name="ship-stat-strike"]')).toHaveValue('77'); // the form stays open and shows what is set
    await pane.locator('input[name="production"]').scrollIntoViewIfNeeded();
    await page.screenshot({ path: info.outputPath('numbers.png') });

    // How fast bots build, and what.
    pane = await show(page, 'Bots');
    await pane.getByText('Building, for every bot').click();
    const every = pane.locator('details.building').first();
    await every.getByLabel(/Build speed/).fill('500');
    await every.getByRole('button', { name: 'Set', exact: true }).click();
    await expect(every.locator('summary')).toContainText('500% speed');
    const card = pane.locator('[data-bot]').first();
    await card.locator('summary').first().click();
    const own = card.locator('details.building');
    await own.locator('summary').click();
    await expect(own.locator('summary')).toContainText('500% speed');
    await own.locator('select[name="wish-hauler"]').selectOption('high');
    await expect(every.locator('select[name="wish-hauler"]')).toHaveValue(''); // the two bots now differ
    // It pays the normal price, so give it something to pay with.
    const at = await own.locator('select[name="at"]').inputValue();
    await pane.locator('select[name="grant-to"]').selectOption(at);
    await pane.locator('input[name="alloy"]').fill('2000');
    await pane.locator('input[name="propellant"]').fill('2000');
    await pane.getByRole('button', { name: 'Give', exact: true }).click();
    await own.locator('select[name="what"]').selectOption('hauler');
    await own.getByLabel('How many ships').fill('2');
    await own.getByRole('button', { name: 'Order it' }).click();
    await expect(own.getByRole('button', { name: 'Order it' })).toBeEnabled();
    await expect(card.getByText(/2 haulers ordered/).or(page.getByText(/2 haulers ordered/)).first()).toBeVisible();
    const id = await card.getAttribute('data-bot');
    const seen = await page.evaluate(async (id) => (await (await fetch(`/api/worlds/${location.pathname.split('/').pop()}/snapshot?as=${id}`)).json()).view, id);
    const yard = seen.sites.find((s: { id: string }) => s.id === seen.me.homeId).colony.yard;
    expect(yard.some((q: { ship: string }) => q.ship === 'hauler')).toBe(true);
    await own.scrollIntoViewIfNeeded();
    await page.screenshot({ path: info.outputPath('building.png') });

    // Levels, at a colony of my own.
    await pane.locator('select[name="grant-to"]').selectOption(home.id);
    await pane.locator('input[name="shipyard"]').fill('9');
    await pane.getByRole('button', { name: 'Set levels' }).click();
    await expect.poll(async () => (await snapshot(page)).view.sites.find((s: { id: string }) => s.id === home.id)!.colony!.levels.shipyard).toBe(9);

    // On a phone nothing is cut off.
    await page.setViewportSize({ width: 390, height: 844 });
    for (const name of ['Bots', 'World']) {
      pane = await show(page, name);
      expect(await pane.locator('.body').evaluate((e) => e.scrollWidth <= e.clientWidth), name).toBe(true);
      await pane.locator('details.building, details.numbers').first().scrollIntoViewIfNeeded();
      await page.screenshot({ path: info.outputPath(`phone-${name.toLowerCase()}.png`) });
    }
    await pane.getByRole('button', { name: 'Back to normal' }).click();
    await expect(pane.getByText('As the rules have them.')).toBeVisible();
    await expect.poll(() => strike(page)).not.toBe(77);
    expect(errors).toEqual([]);
    said.push('done');
  } finally { console.log(notes.join('\n')); await server.dispose(); }
});
