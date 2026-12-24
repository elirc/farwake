import { expect, test, type Page } from '@playwright/test';
import { person, Server } from './server';

// The coach once lay over the reports list, and Tab once walked through all sixty moons. Neither may come back.
const overlaps = (page: Page) => page.evaluate(() => {
  const box = (q: string) => [...document.querySelectorAll(q)].filter((e) => getComputedStyle(e).visibility !== 'hidden').map((e) => ({ q: e.className, r: e.getBoundingClientRect() })).filter((x) => x.r.width && x.r.height);
  const coach = box('.coach')[0];
  return !coach ? ['no coach'] : box('.pane, .site-list, .fw-tools, .fw-dock, .fw-zoom, .rail, .bottom').filter(({ r }) => Math.min(r.right, coach.r.right) - Math.max(r.left, coach.r.left) > 1 && Math.min(r.bottom, coach.r.bottom) - Math.max(r.top, coach.r.top) > 1)
    .map((x) => `${x.q} ${JSON.stringify(x.r)} coach ${JSON.stringify(coach.r)}`);
});

test('the coach covers nothing, keeps its button, and the chart is one tab stop', async ({ browser }, info) => {
  test.setTimeout(120_000);
  const server = new Server(5397);
  await server.start();
  const wrong: string[] = [];
  try {
    const page = await person(browser, server, 'newcomer');
    await page.getByRole('button', { name: 'Start the guided sandbox' }).click();
    await expect(page.locator('.coach')).toBeVisible();
    await page.locator('.coach button', { hasText: 'Stop the clock while I read' }).click();
    await expect(page.locator('.coach button', { hasText: 'Start the clock' })).toBeVisible();
    for (const [w, h] of [[1920, 1000], [1366, 820], [1024, 768], [390, 844]]) {
      await page.setViewportSize({ width: w, height: h });
      const look = async (what: string) => {
        await page.waitForTimeout(250);
        for (const x of await overlaps(page)) wrong.push(`${w} ${what}: ${x}`);
        if (!(await page.locator('.coach button', { hasText: 'Show me' }).isVisible())) wrong.push(`${w} ${what}: no Show me`);
        const wide = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth);
        if (wide > 0) wrong.push(`${w} ${what}: ${wide}px too wide`);
        await page.screenshot({ path: info.outputPath(`${w}-${what}.png`) });
      };
      const clear = async () => { while (await page.locator('.pane .close').count()) await page.locator('.pane .close').first().click(); };
      await clear();
      await look('chart');
      for (const name of ['Empire', 'Arrivals', 'Reports', 'Alliance', 'World', 'Guide', 'Bots']) { await page.locator('.rail').getByRole('button', { name: new RegExp(`^${name}`) }).click(); await look(name); }
      await clear();
      await page.locator('[data-site="M05"]').first().click();
      await look('colony');
      if (w > 760) { await page.keyboard.press('1'); await look('colony and empire'); await page.keyboard.press('3'); await look('colony and reports'); }
      await clear();
      await page.locator('.fw-tools button').first().click();
      await look('list');
      await page.locator('.fw-tools button').last().click();
      await look('list and forecast');
      await page.locator('.fw-tools button').last().click();
      await page.locator('.fw-tools button').first().click();
    }
    await page.setViewportSize({ width: 1366, height: 820 });
    expect(await page.locator('.hit[tabindex="0"]').count()).toBe(1);
    await page.locator('.hit[tabindex="0"]').focus();
    await page.keyboard.press('ArrowRight');
    await expect(page.locator('.hit:focus')).toHaveCount(1);
    await page.keyboard.press('Tab');
    await expect(page.locator('.hit:focus')).toHaveCount(0);
    expect(wrong).toEqual([]);
  } finally { await server.dispose(); }
});
