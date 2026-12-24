import { expect, test, type Page } from '@playwright/test';
import { advanceTo } from './play';
import { person, Server, siteOf, snapshot } from './server';

const MIN = 60_000;
const coach = (page: Page) => page.locator('.coach');
const heading = (page: Page) => page.locator('.coach h3').first();
const showMe = (page: Page) => page.locator('.coach button', { hasText: 'Show me' }).click();
const step = (page: Page, k: number) => expect(page.locator('.coach header .mono')).toHaveText(new RegExp(`^${k}/`), { timeout: 15_000 });
const closePanes = async (page: Page) => { while (await page.locator('.pane .close').count()) await page.locator('.pane .close').first().click(); };
async function go(page: Page) {
  const fresh = page.locator('[data-action="confirm-route"]'), launch = page.locator('[data-action="launch"]');
  if (await fresh.count()) await fresh.click();
  await expect(launch).toBeEnabled();
  await launch.click();
  await expect(launch).toHaveCount(0);
}
const skipTo = async (page: Page, ms: number) => { if (ms > (await snapshot(page)).view.nowMs) await advanceTo(page, 0, ms / MIN).catch((e) => { if (!/Already past/.test(String(e))) throw e; }); };

for (const [name, viewport] of [['desktop', { width: 1366, height: 820 }], ['phone', { width: 390, height: 844 }]] as const)
  test(`guided session on a ${name}: capture a defended colony and launch from it by following the coach`, async ({ browser }) => {
    test.setTimeout(180_000);
    const server = new Server(name === 'phone' ? 5396 : 5395);
    await server.start();
    try {
      const page = await person(browser, server, 'newcomer');
      await page.setViewportSize(viewport);
      await page.getByRole('button', { name: 'Start the guided sandbox' }).click();
      await step(page, 1);
      const began = (await snapshot(page)).view.nowMs;
      await page.locator('[data-site="M05"]').first().click();
      await step(page, 2);
      await page.locator('[data-build="mine"]').click();
      await step(page, 3);
      await closePanes(page);
      await showMe(page);
      await go(page);
      const scout = (await snapshot(page)).view.fleets[0];
      await skipTo(page, scout.arriveMs);
      await expect(heading(page)).toHaveText(/^Read what/);
      await closePanes(page);
      await showMe(page);
      await step(page, 5);
      await closePanes(page);
      await showMe(page);
      await page.locator('.coach button', { hasText: 'Back to now' }).click();
      await step(page, 6);
      await closePanes(page);
      const asks = await heading(page).innerText();
      await showMe(page);
      for (const [, n, ship] of asks.matchAll(/(\d+) (raider|interceptor|anchor)/g)) await page.locator(`input[name="ship-${ship}"]`).fill(n);
      await go(page);
      await step(page, 7);
      const claim = (await snapshot(page)).view.fleets.find((f: any) => f.mission === 'conquest');
      await skipTo(page, claim.arriveMs);
      await expect(heading(page)).toHaveText(/You hold the orbit/, { timeout: 15_000 });
      await closePanes(page);
      const more = (await heading(page).innerText()).match(/Send (\d+) more/)![1];
      await showMe(page);
      await page.locator('input[name="ship-interceptor"]').fill(more);
      await go(page);
      await step(page, 8);
      await closePanes(page);
      await expect(coach(page)).toContainText('read the battle report', { timeout: 15_000 });
      await showMe(page);
      await expect(page.locator('.battle')).toBeVisible();
      await closePanes(page);
      const ends = siteOf(await snapshot(page), claim.targetId).occupation.endsMs;
      // The rival's relief really comes. Watch it land before going on to the end.
      let relief = 0; // kept from the look that found it: the sandbox runs on, and by a second look it may have landed
      await expect.poll(async () => { const v = (await snapshot(page)).view; await skipTo(page, Math.min(ends, v.nowMs + 15 * MIN)); relief = v.threats.find((t: any) => t.targetId === claim.targetId)?.arriveMs ?? 0; return relief > 0; }, { timeout: 60_000 }).toBe(true);
      await skipTo(page, relief);
      for (let i = 0; i < 4 && siteOf(await snapshot(page), claim.targetId).access !== 'own'; i++) {
        const o = siteOf(await snapshot(page), claim.targetId).occupation;
        expect(o, 'the occupation must survive the relief').toBeTruthy();
        await skipTo(page, o.endsMs ?? o.contestedUntilMs);
      }
      expect(siteOf(await snapshot(page), claim.targetId).access).toBe('own');
      // The coach passes over "open it" when the colony is open already.
      await expect(page.locator('.coach header .mono')).toHaveText(/^(9|10)\//);
      await closePanes(page);
      await showMe(page);
      await step(page, 10);
      await page.locator('[data-ship="scout"]').click();
      await step(page, 11);
      await closePanes(page);
      const yard = siteOf(await snapshot(page), claim.targetId).colony.yard[0];
      if (yard?.dueMs) await skipTo(page, yard.dueMs);
      await showMe(page);
      await expect(page.locator('.oc-ship input').first()).toBeVisible();
      if ((await page.locator('.oc-ship input').first().inputValue()) === '0') await page.locator('.oc-ship .all').first().click();
      await go(page);
      await expect(page.getByText('You have played the whole loop')).toBeVisible();
      const v = (await snapshot(page)).view;
      expect(v.fleets.some((f: any) => f.originId === claim.targetId && f.ownerId === v.me.id)).toBe(true);
      // At the sandbox's sixty-fold speed the world time spent is what a clock on the wall would show.
      const minutes = (v.nowMs - began) / 60 / MIN;
      console.log(`${name}: ${minutes.toFixed(1)} real minutes at normal sandbox speed, reading time apart`);
      expect(minutes).toBeLessThan(12);
      const wide = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth);
      expect(wide).toBeLessThanOrEqual(0);
    } finally { await server.dispose(); }
  });
