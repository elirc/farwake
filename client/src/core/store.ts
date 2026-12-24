import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr';
import { batch, computed, effect, signal } from '@preact/signals';
import { ApiError, get, post } from './api';
import type { CommandResult, Counts, Mission, PlayerView, Rules, Side, Site, Snapshot, View } from './types';

// ---- Session and world ----
export const user = signal<string | null | undefined>(undefined);
export const worldId = signal<string | null>(null);
export const snapshot = signal<Snapshot | null>(null);
export const rules = signal<Rules | null>(null);
export const link = signal<'connecting' | 'live' | 'lost'>('connecting');
export const view = computed<View | null>(() => snapshot.value?.view ?? null);
export const sites = computed(() => new Map<string, Site>((view.value?.sites ?? []).map((s) => [s.id, s])));
export const players = computed(() => new Map<string, PlayerView>((view.value?.players ?? []).map((p) => [p.id, p])));
export const myColonies = computed(() => (view.value?.sites ?? []).filter((s) => s.access === 'own'));

// ---- Clock. A hint for drawing; the server settles every order at its own time. ----
let receivedAt = 0;
export function worldNow(): number {
  const s = snapshot.value;
  if (!s) return 0;
  return s.view.nowMs + (s.paused ? 0 : (performance.now() - receivedAt) * s.speed);
}
/** Re-renders readers once a second. Read `now.value` in anything that shows a countdown. */
export const now = signal(0);
setInterval(() => { now.value = worldNow(); }, 1000);
/** Real time at which a world instant happens, for showing local and UTC times. */
export function wallOf(worldMs: number): Date {
  const s = snapshot.value!;
  return new Date(s.serverMs + (worldMs - s.view.nowMs) / s.speed);
}

// ---- What the player is looking at ----
export type Drawer = 'empire' | 'arrivals' | 'reports' | 'alliance' | 'world' | 'help' | 'bots' | null;
export interface OrderDraft { originId?: string; targetId: string; mission?: Mission; side?: Side; sosId?: string; ships?: Counts }
export const selected = signal<string | null>(null);
export const drawer = signal<Drawer>(null);
export const draft = signal<OrderDraft | null>(null);
export const openReport = signal<string | null>(null);
/** World time shown on the chart when forecasting; null means the real present. */
export const forecastAt = signal<number | null>(null);
/** The colony whose stock is in the resource bar and which orders leave from by default. */
export const activeColony = signal<string | null>(null);

export function select(siteId: string | null) {
  selected.value = siteId;
  if (siteId && sites.value.get(siteId)?.access === 'own') activeColony.value = siteId;
}
export function compose(d: OrderDraft) { forecastAt.value = null; draft.value = d; }

// ---- Toasts, also announced to screen readers ----
export interface Toast { id: number; text: string; tone: 'good' | 'bad' | 'plain' }
export const toasts = signal<Toast[]>([]);
let toastId = 0;
export function toast(text: string, tone: Toast['tone'] = 'plain') {
  const t = { id: ++toastId, text, tone };
  toasts.value = [...toasts.value.slice(-2), t];
  setTimeout(() => { toasts.value = toasts.value.filter((x) => x !== t); }, tone === 'bad' ? 9000 : 5000);
}

// ---- Talking to the world ----
/** The bot whose seat the host is playing. Null in one's own seat. */
export const acting = signal<string | null>(null);
/** One world seen from one seat. Anything fetched or remembered for a player belongs to this. */
export const chair = computed(() => (worldId.value ? worldId.value + (acting.value ? `/${acting.value}` : '') : null));
export const worldPath = (rest: string) => `/api/worlds/${worldId.value}${rest}${acting.value ? `${rest.includes('?') ? '&' : '?'}as=${encodeURIComponent(acting.value)}` : ''}`;

/** Kept for this tab, so that a reload does not leave a bot standing still with nobody at the helm. */
const chairKey = () => `farwake.acting.${worldId.value}`;
function remember(botId: string | null) {
  try { if (botId) sessionStorage.setItem(chairKey(), botId); else sessionStorage.removeItem(chairKey()); } catch { /* it lasts until the reload */ }
}

/** Moves to a bot's seat, or back to one's own. What was open belonged to the other seat. */
export async function sitIn(botId: string | null) {
  remember(botId);
  batch(() => { acting.value = botId; selected.value = draft.value = openReport.value = forecastAt.value = activeColony.value = drawer.value = null; });
  await refresh();
}

/** Which edition of the rules is loaded. The first snapshot of a world always fetches them. */
let rulesRevision = -1;
let loading: Promise<void> | null = null;
let again = false;
export function refresh(): Promise<void> {
  if (loading) { again = true; return loading; }
  loading = (async () => {
    do {
      again = false;
      const id = worldId.value, seat = chair.value;
      if (!id) return;
      try {
        const next = await get<Snapshot>(worldPath('/snapshot'));
        if (chair.value !== seat) { again = true; continue; }
        if (snapshot.value?.worldId === id && next.view.me.id === snapshot.value.view.me.id && next.view.version < snapshot.value.view.version) return;
        const arrived = performance.now();
        let changed: Rules | null = null;
        if (next.view.rulesRevision !== rulesRevision) {
          changed = await get<Rules>(worldPath('/rules'));
          if (chair.value !== seat) { again = true; continue; }
        }
        receivedAt = arrived;
        rulesRevision = next.view.rulesRevision;
        batch(() => { if (changed) rules.value = changed; snapshot.value = next; });
        now.value = worldNow();
        if (link.value !== 'live' && subscribed && hub?.state === HubConnectionState.Connected) link.value = 'live';
        const active = activeColony.value && next.view.sites.find((s) => s.id === activeColony.value)?.access === 'own';
        if (!active) activeColony.value = next.view.sites.find((s) => s.access === 'own' && s.id === next.view.me.homeId)?.id ?? next.view.sites.find((s) => s.access === 'own')?.id ?? null;
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) { user.value = null; return; }
        if (e instanceof ApiError && e.code === 'not_a_bot') { remember(null); acting.value = null; again = true; toast('That bot is gone. You are back in your own seat.'); continue; }
        if (e instanceof ApiError && e.status === 404) { leaveWorld(); shutOut.value = id; return; }
        link.value = 'lost';
        return;
      }
    } while (again);
  })().finally(() => { loading = null; });
  return loading;
}

/** A crowd of bots in a fast sandbox changes the world many times a second. Nobody can read that, and the server limits how often it is asked. */
let lastAsked = 0, waiting: ReturnType<typeof setTimeout> | undefined;
function refreshSoon() {
  waiting ??= setTimeout(() => { waiting = undefined; lastAsked = Date.now(); void refresh(); }, Math.max(0, lastAsked + 300 - Date.now()));
}
/** Changes when the world has, at most every second and a half. For lists that are fetched apart from the snapshot. */
export const beat = signal('');
let lastBeat = 0, nextBeat: ReturnType<typeof setTimeout> | undefined;
effect(() => {
  void view.value?.version; void chair.value;
  nextBeat ??= setTimeout(() => { nextBeat = undefined; lastBeat = Date.now(); beat.value = `${chair.peek()}/${view.peek()?.version}`; }, Math.max(0, lastBeat + 1500 - Date.now()));
});

/** The world this person was looking at when it stopped being theirs to see. App takes them back to their list. */
export const shutOut = signal<string | null>(null);

let hub: HubConnection | null = null;
/** A connection is only live once the server has agreed to send this world's changes over it. */
let subscribed = false;
export async function enterWorld(id: string) {
  leaveWorld();
  worldId.value = id;
  try { acting.value = sessionStorage.getItem(chairKey()); } catch { /* one's own seat, then */ }
  link.value = 'connecting';
  await refresh();
  const h = new HubConnectionBuilder().withUrl('/hub').configureLogging(LogLevel.None)
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (c) => Math.min(15_000, 500 * 2 ** c.previousRetryCount) }).build();
  hub = h;
  subscribed = false;
  const watch = async () => { await h.invoke('Watch', id); if (hub !== h) return; subscribed = true; link.value = 'live'; await refresh(); };
  const rewatch = async () => {
    if (hub !== h || h.state !== HubConnectionState.Connected) return; // a dropped line comes back through onreconnected
    try { await watch(); } catch { if (hub !== h) return; link.value = 'lost'; setTimeout(() => { void rewatch(); }, 3000); }
  };
  h.on('changed', refreshSoon);
  h.onreconnecting(() => { if (hub === h) { subscribed = false; link.value = 'lost'; } });
  h.onreconnected(() => { void rewatch(); });
  const start = async () => {
    if (hub !== h) return;
    try { await h.start(); } catch { if (hub === h) { link.value = 'lost'; setTimeout(() => { void start(); }, 3000); } return; }
    await rewatch();
  };
  void start();
}

export function leaveWorld() {
  const old = hub;
  hub = null;
  void old?.stop();
  rulesRevision = -1;
  acting.value = worldId.value = snapshot.value = rules.value = selected.value = drawer.value = draft.value = openReport.value = forecastAt.value = activeColony.value = null;
}

/** Without a live link the snapshot still catches up, and it also refreshes when a tab wakes. */
setInterval(() => { if (worldId.value && link.value === 'lost') void refresh(); }, 5000);
document.addEventListener('visibilitychange', () => { if (!document.hidden && worldId.value) void refresh(); });

/**
 * Sends one order. A lost reply is retried with the same order number, so it can never be carried out twice.
 * Refusals are shown as toasts and returned; they are not exceptions.
 */
export async function order<T = unknown>(type: string, payload: unknown = {}, quiet = false): Promise<CommandResult<T>> {
  const path = worldPath('/commands'); // the same seat on every attempt
  const body = { commandId: crypto.randomUUID?.() ?? `c-${Date.now()}-${Math.random().toString(36).slice(2)}`, type, payload };
  for (let attempt = 0; ; attempt++) {
    try {
      const r = await post<CommandResult<T>>(path, body);
      if (!quiet) toast(r.message, 'good');
      await refresh();
      return r;
    } catch (e) {
      const err = e as ApiError;
      if (err.code === 'offline' && attempt < 3) { await new Promise((r) => setTimeout(r, 800 * (attempt + 1))); continue; }
      if (!quiet) toast(err.message, 'bad');
      void refresh();
      return { ok: false, code: err.code ?? 'error', message: err.message };
    }
  }
}
