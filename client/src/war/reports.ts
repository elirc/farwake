import { computed, effect, signal } from '@preact/signals';
import { get } from '../core/api';
import { drawer, openReport, view, worldId, worldPath } from '../core/store';
import type { Notice, ReportHead } from '../core/types';

/** Report heads for the world on screen, newest first, and the server's one-line verdict on each where it sent one. */
export const heads = signal<ReportHead[] | null>(null);
export const verdicts = signal<Map<string, string>>(new Map());
export const failed = signal(false);
/** Number of the newest report this player has opened here. Kept per world in this browser. */
export const lastRead = signal(0);

export const numberOf = (id: string) => Number(id.replace(/\D/g, '')) || 0;
export const isNew = (r: ReportHead) => numberOf(r.id) > lastRead.value;
export const reportsBadge = computed(() => (heads.value ?? []).filter(isNew).length);

const key = () => `farwake.reports.${worldId.value}`;
export function markRead(id: string) {
  const n = numberOf(id);
  if (n <= lastRead.value) return;
  lastRead.value = n;
  try { localStorage.setItem(key(), String(n)); } catch { /* private browsing: the badge lasts until reload */ }
}

// ---- Fetching. At once while the list is on screen; at most every ten seconds when only the badge needs it. ----
export const watching = signal(false);
let loading = false, again = false, last = 0, timer: ReturnType<typeof setTimeout> | undefined;
async function load() {
  clearTimeout(timer); timer = undefined;
  if (loading) { again = true; return; }
  loading = true;
  const id = worldId.peek();
  try {
    if (!id) return;
    last = Date.now();
    const list = await get<ReportHead[]>(worldPath('/reports'));
    const fresh = list.some((r) => r.kind !== 'scout-lost' && !verdicts.peek().has(r.id));
    const notices = watching.peek() && fresh ? await get<Notice[]>(worldPath('/notices')) : [];
    if (worldId.peek() !== id) return;
    // Reports are numbered in the order things happened, which settles two in the same instant.
    heads.value = list.sort((a, b) => b.atMs - a.atMs || numberOf(b.id) - numberOf(a.id));
    failed.value = false;
    if (notices.length) {
      const m = new Map(verdicts.peek());
      for (const n of notices) if (n.reportId && !m.has(n.reportId)) m.set(n.reportId, n.text);
      verdicts.value = m;
    }
  } catch { if (worldId.peek() === id) failed.value = true; }
  finally { loading = false; if (again) { again = false; void load(); } }
}
export const reload = () => void load();

effect(() => {
  const id = worldId.value;
  heads.value = null; verdicts.value = new Map(); failed.value = false; last = 0;
  let n = 0;
  try { n = id ? Number(localStorage.getItem(key())) || 0 : 0; } catch { /* as above */ }
  lastRead.value = n;
});
const version = computed(() => (view.value ? `${worldId.value}/${view.value.version}` : null));
effect(() => {
  if (!version.value) return;
  if (watching.value) { void load(); return; }
  const wait = last + 10_000 - Date.now();
  if (wait <= 0) void load(); else timer ??= setTimeout(() => void load(), wait);
});
// Something elsewhere asked for a report: show the pane it lives in.
effect(() => { if (openReport.value) drawer.value = 'reports'; });
