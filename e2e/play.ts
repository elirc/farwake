import { expect, type Page } from '@playwright/test';

// How a person gives orders. The data-* hooks are part of the UI contract in CONTRACTS.md section 19.
export async function pick(page: Page, siteId: string) {
  await page.keyboard.press('Escape');
  await page.locator(`[data-site="${siteId}"]`).first().click();
  await expect(page.locator('.pane.right')).toBeVisible();
}
export async function buildShip(page: Page, siteId: string, ship: string) {
  await pick(page, siteId);
  await page.locator(`[data-ship="${ship}"]`).click();
}
/** Opens the target, composes the order, checks the quote is shown and launches. Returns the text of the composer before launch. */
export async function launch(page: Page, o: { from: string; to: string; mission: string; side?: 'owner' | 'occupier'; ships: Record<string, number>; cargo?: { alloy: number; propellant: number } }) {
  await pick(page, o.from); // makes it the active origin
  await pick(page, o.to);
  await page.locator('[data-action="send"]').click();
  await page.locator(`[data-mission="${o.mission}"]`).click();
  if (o.side) await page.locator(`[data-side="${o.side}"]`).click();
  for (const [ship, n] of Object.entries(o.ships)) await page.locator(`input[name="ship-${ship}"]`).fill(String(n));
  if (o.cargo) for (const [k, n] of Object.entries(o.cargo)) await page.locator(`input[name="cargo-${k}"]`).fill(String(n));
  const go = page.locator('[data-action="launch"]');
  await expect(go).toBeEnabled();
  const text = await page.locator('.pane.right').innerText();
  await go.click();
  await expect(go).toHaveCount(0);
  return text;
}
async function openWorldPane(page: Page) {
  if (!(await page.locator('section[aria-label="World"]').isVisible())) await page.getByRole('button', { name: /^World/ }).click();
}
export async function clock(page: Page, action: 'next' | 'hour' | 'pause' | 'resume') {
  await openWorldPane(page);
  await page.getByRole('button', { name: { next: 'To next event', hour: 'Skip an hour', pause: 'Pause', resume: 'Resume' }[action], exact: true }).click();
}
/** Puts a hand-made sandbox back to its opening moment, as the host can. */
export async function restore(page: Page) {
  await openWorldPane(page);
  await page.getByRole('button', { name: 'Restore the opening position' }).click();
  await page.getByRole('button', { name: 'Restore it' }).click();
}
/** Invites someone into a named seat through the World panel and returns the link's path. */
export async function invite(page: Page, seat: string) {
  await openWorldPane(page);
  await page.getByRole('button', { name: `Invite someone to play ${seat}` }).click();
  const box = page.getByLabel(/Works once/);
  await expect(box).toHaveValue(/\/join\//);
  return new URL(await box.inputValue()).pathname;
}
export async function join(page: Page, path: string) {
  await page.goto(path);
  await page.getByRole('button', { name: 'Take your seat' }).click();
  await expect(page.locator('.game')).toBeVisible();
}
/** Moves a paused sandbox to an exact world time with the host's own clock control. Orders are never given this way. */
export async function advanceTo(host: Page, hour: number, minute: number) {
  const id = host.url().match(/\/w\/(\w+)/)![1];
  await host.evaluate(async ([id, target]) => {
    const now = (await (await fetch(`/api/worlds/${id}/snapshot`)).json()).view.nowMs;
    const { csrf } = await (await fetch('/api/session')).json();
    if (target < now) throw new Error(`Already past ${target}: ${now}`);
    const r = await fetch(`/api/worlds/${id}/clock`, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Farwake-Csrf': csrf }, body: JSON.stringify({ action: 'skip', ms: target - now }) });
    if (!r.ok) throw new Error(await r.text());
  }, [id, Math.round((hour * 60 + minute) * 60_000)] as const);
}
