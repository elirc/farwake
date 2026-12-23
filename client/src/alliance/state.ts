import { computed, effect, signal } from '@preact/signals';
import { view, worldId } from '../core/store';
import type { Fleet, Sos, View } from '../core/types';

/** Why an SOS is open. The server sets the deadline; this only says which of the things on show it came from. */
export type Cause = 'incoming' | 'occupied' | 'contested' | 'holding';
export function causeOf(s: Sos, v: View): Cause {
  const o = v.sites.find((x) => x.id === s.siteId)?.occupation;
  if (o?.contestedUntilMs != null && o.contestedUntilMs === s.deadlineMs) return 'contested';
  if (s.side === 'owner') return o ? 'occupied' : 'incoming';
  return v.threats.some((t) => t.targetId === s.siteId && t.arriveMs === s.deadlineMs) ? 'incoming' : 'holding';
}
/** At an occupied orbit an incoming relief lands ahead of the occupier's friends, so a tie is too late there. */
export const inTime = (marginMs: number, before: boolean) => (before ? marginMs > 0 : marginMs >= 0);

/** Fleets on their way to this call, and those already standing there for the caller. */
export const launchedFor = (s: Sos, v: View) => v.fleets.filter((f) => f.targetId === s.siteId && f.state === 'outbound' && f.mission === 'reinforce' && f.side === s.side);
export const standingFor = (s: Sos, v: View) => v.fleets.filter((f) => f.targetId === s.siteId && f.ownerId !== s.byId && (s.side === 'occupier' ? f.state === 'occupying' : f.state === 'support' || f.state === 'relief'));
const answered = (s: Sos, v: View) => {
  const mine = (f: Fleet) => f.ownerId === v.me.id;
  return s.byId === v.me.id || s.pledges.some((p) => p.playerId === v.me.id) || launchedFor(s, v).some(mine) || standingFor(s, v).some(mine);
};
export const unanswered = computed(() => { const v = view.value; return v?.alliance?.sos.filter((s) => !answered(s, v)) ?? []; });

/** The SOS opened from a button elsewhere, so the pane shows it unfolded. */
export const openSos = signal<string | null>(null);

// ---- Unread lines. Remembered in this browser only; line numbers only ever rise. ----
const serial = (id: string) => Number(id.slice(1)) || 0;
const readUpTo = signal(0);
const slot = computed(() => { const v = view.value; return v?.alliance && worldId.value ? `farwake.read.${worldId.value}.${v.me.id}.${v.alliance.id}` : null; });
effect(() => {
  const k = slot.value;
  let n = 0;
  try { n = Number(k && localStorage.getItem(k)) || 0; } catch { /* storage can be switched off */ }
  readUpTo.value = n;
});
export const isUnread = (l: { id: string; byId?: string }, upTo: number) => !!l.byId && l.byId !== view.value?.me.id && serial(l.id) > upTo;
export const readMark = () => readUpTo.peek();
export function markRead() {
  const last = view.peek()?.alliance?.channel.at(-1);
  if (!last || !slot.peek() || serial(last.id) <= readUpTo.peek()) return;
  readUpTo.value = serial(last.id);
  try { localStorage.setItem(slot.peek()!, String(serial(last.id))); } catch { /* as above */ }
}
export const unread = computed(() => view.value?.alliance?.channel.filter((l) => isUnread(l, readUpTo.value)).length ?? 0);

/** Calls I have not answered, lines I have not read, invitations I have not decided. */
export const allianceBadge = computed(() => unanswered.value.length + unread.value + (view.value?.allianceInvites.length ?? 0));
