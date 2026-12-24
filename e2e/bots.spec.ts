import { expect, test, type Page } from '@playwright/test';
import { clock, launch } from './play';
import { person, Server, snapshot } from './server';

const openBots = async (page: Page) => { if (!(await page.locator('section[aria-label="Bots"]').isVisible())) await page.getByRole('button', { name: 'Bots', exact: true }).click(); await expect(page.locator('section[aria-label="Bots"]')).toBeVisible(); };

test('a host fills a proving ground with bots, commands them and plays one of their seats', async ({ browser }, info) => {
  test.setTimeout(600_000);
  const server = new Server(5399), trouble: string[] = [];
  await server.start();
  try {
    const page = await person(browser, server, 'ansa');
    page.on('response', (r) => { if (r.status() >= 400) trouble.push(`${r.status()} ${r.url()}`); });
    page.on('requestfailed', (r) => trouble.push(`${r.failure()?.errorText} ${r.url()}`));
    page.on('console', (m) => { if (m.type() === 'error') trouble.push(m.text()); });
    await page.getByLabel('Bots to begin with').fill('2');
    await page.getByRole('button', { name: 'Open a proving ground' }).click();
    await clock(page, 'pause');
    const me = (await snapshot(page)).view.me;
    await openBots(page);
    await expect(page.locator('[data-bot]')).toHaveCount(2);
    await expect(page.locator('.lost'), trouble.join('\n')).toHaveCount(0);
    await expect(page.getByLabel('Starting strength')).toHaveValue('settled');

    // One by name.
    await page.getByLabel(/^Name/).fill('Rook');
    await page.getByLabel('Plays like').first().selectOption('raider');
    await page.getByRole('button', { name: 'Add bot', exact: true }).click();
    const rook = page.locator('[data-bot]').filter({ hasText: 'Rook' });
    await expect(rook).toHaveCount(1);
    // Several at once.
    await page.getByLabel('How many', { exact: true }).fill('3');
    await page.getByRole('button', { name: 'Add 3 bots' }).click();
    await expect(page.locator('[data-bot]')).toHaveCount(6);

    // Told to attack me: a warning shows on my own chart when my sensors see it.
    await page.getByRole('button', { name: 'Autopilots off' }).click();
    await expect(page.getByRole('button', { name: 'Autopilots off' })).toHaveCount(0);
    await rook.locator('summary').first().click();
    await page.locator('select[name="aim"]').selectOption(me.homeId);
    await rook.getByRole('button', { name: 'Raid', exact: true }).click();
    await expect(rook.locator('summary').first()).toContainText('1 out');
    await expect(page.locator('.lost'), trouble.join('\n')).toHaveCount(0);
    await rook.getByRole('button', { name: 'Conquer', exact: true }).click(); // a last colony is safe, and the reason is said
    await expect(page.getByText(/last colony\. It can be raided/).first()).toBeVisible();
    await page.screenshot({ path: info.outputPath('panel.png') });

    // In its seat I see its secrets and not my own.
    await rook.getByRole('button', { name: 'Play this seat' }).click();
    const bar = page.getByRole('complementary', { name: "Playing a bot's seat" });
    await expect(bar).toContainText('Rook');
    await page.reload(); // still in the bot's seat, so it is not left standing with nobody at the helm
    await expect(bar).toContainText('Rook');
    const id = (await rookId(page));
    const seen = await page.evaluate(async (id) => (await (await fetch(`/api/worlds/${location.pathname.split('/').pop()}/snapshot?as=${id}`)).json()).view, id);
    const next = seen.sites.find((s: { kind: string; ownerId?: string }) => s.kind === 'settlement' && !s.ownerId).id;
    await launch(page, { from: seen.me.homeId, to: next, mission: 'scout', ships: { scout: 1 } });
    await page.screenshot({ path: info.outputPath('acting.png') });
    await bar.getByRole('button', { name: 'Back to my seat' }).click();
    await expect(bar).toHaveCount(0);
    await expect(rook.locator('summary').first()).toContainText('2 out');
    await expect(rook.locator('summary').first()).toContainText('looks in');
    expect((await snapshot(page)).view.me.id).toBe(me.id);

    // An ally made of a bot.
    await page.getByRole('button', { name: /^Alliance/ }).click();
    await page.getByLabel(/name/i).first().fill('Test Pact');
    await page.getByLabel(/tag/i).first().fill('TST');
    await page.getByRole('button', { name: /Found/ }).click();
    await openBots(page);
    const other = page.locator('[data-bot]').filter({ hasNotText: 'Rook' }).first();
    await other.locator('summary').first().click();
    await other.getByRole('button', { name: 'Bring into Test Pact' }).click();
    await expect(other.locator('summary').first()).toContainText('[TST]');
    await other.getByLabel('Say in the alliance channel').fill('Ready when you are');
    await other.getByRole('button', { name: 'Say', exact: true }).click();
    await expect(other.getByText('Say in the alliance channel')).toBeVisible();

    // Supplies, then a bot sent home for good.
    await page.locator('select[name="grant-to"]').selectOption(me.homeId);
    await page.locator('input[name="raider"]').fill('40');
    const before = await raiders(page, me.homeId);
    await page.getByRole('button', { name: 'Give', exact: true }).click();
    await expect.poll(() => raiders(page, me.homeId)).toBe(before + 40);
    await rook.locator('summary').first().click(); // the card was rebuilt when I came back
    await rook.getByRole('button', { name: 'Send away' }).click();
    await rook.getByRole('button', { name: 'Yes, send away' }).click();
    await expect(rook).toHaveCount(0);

    // On a phone nothing is cut off and the bar covers nothing that is needed.
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(page.locator('section[aria-label="Bots"]')).toBeVisible();
    expect(await page.locator('section[aria-label="Bots"] .body').evaluate((e) => e.scrollWidth <= e.clientWidth)).toBe(true);
    await page.screenshot({ path: info.outputPath('phone.png') });
    await other.getByRole('button', { name: 'Play this seat' }).click();
    await expect(bar).toBeVisible();
    await page.getByRole('button', { name: /^Empire/ }).click();
    const [strip, pane] = [await bar.boundingBox(), await page.locator('.pane.left').boundingBox()];
    expect(pane!.y).toBeGreaterThanOrEqual(strip!.y + strip!.height - 1);
    await page.screenshot({ path: info.outputPath('phone-acting.png') });
    await bar.getByRole('button', { name: 'Back, autopilot off' }).click();
    await expect(page.locator('section[aria-label="Bots"]')).toBeVisible();
  } finally { if (trouble.length) console.log(trouble.join('\n')); await server.dispose(); }
});

async function rookId(page: Page) { return (await snapshot(page)).view.players.find((p: { name: string }) => p.name === 'Rook')!.id; }
async function raiders(page: Page, site: string) { return (await snapshot(page)).view.sites.find((s: { id: string }) => s.id === site)!.colony!.garrison.raider ?? 0; }
