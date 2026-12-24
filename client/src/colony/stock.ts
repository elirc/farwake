import { localTime, num, playerName, span } from '../core/format';
import { now, rules, snapshot, view } from '../core/store';
import type { Colony, Counts, Rules, Site, Upgrade, YardOption } from '../core/types';

// Display arithmetic only. The snapshot is a moment; these carry it forward to the present so a player sees what the server would answer now.

const HOUR = 3_600_000;
export type Kind = 'alloy' | 'propellant';
export const kinds: Kind[] = ['alloy', 'propellant'];
export interface Level { kind: Kind; have: number; cap: number; rate: number; full: boolean; fullInMs: number | null }

/** The world's own balance has more in it than the shared type lists. */
interface Balance extends Rules {
  maxShipBatch: number; occupationProductionPercent: number; unrestProductionPercent: number; timeGrowthPermille: number;
  structures: Record<string, { minutes: number }>; traits: Record<string, Rules['traits'][string] & { guardPercent?: number }>;
}
export const balance = () => rules.value as Balance;

export function levelOf(c: Colony, kind: Kind): Level {
  const rate = kind === 'alloy' ? c.alloyRate : c.propellantRate;
  const hours = Math.max(0, now.value - (snapshot.value?.view.nowMs ?? 0)) / HOUR;
  const have = Math.min(c.cap, c[kind] + rate * hours);
  const full = have >= c.cap;
  return { kind, have, cap: c.cap, rate, full, fullInMs: full ? 0 : rate > 0 ? ((c.cap - have) / rate) * HOUR : null };
}
export const levelsOf = (c: Colony) => kinds.map((k) => levelOf(c, k));

/** "Half rate: occupied", or null when everything runs. */
export function slowed(s: Site): { share: string; why: string } | null {
  const b = balance(), occupied = !!s.occupation, unrest = s.colony?.unrestUntilMs != null;
  if (!occupied && !unrest) return null;
  const pct = (occupied ? b.occupationProductionPercent : 100) * (unrest ? b.unrestProductionPercent : 100) / 100;
  return { share: pct === 50 ? 'Half rate' : pct === 25 ? 'Quarter rate' : `${pct}% rate`, why: [occupied && 'occupied', unrest && 'unrest'].filter(Boolean).join(' and ') };
}

export interface Block { text: string; /** World ms until stock alone clears it. */ waitMs?: number }
/** Works out the shortfall again from the stock as it stands this second. Reasons that time does not cure come from the server unchanged. */
export function blockOf(c: Colony, o: Pick<Upgrade | YardOption, 'alloy' | 'propellant' | 'blocked'>, count = 1): Block | null {
  if (o.blocked && !/^(Needs \d|Costs more)/.test(o.blocked)) return { text: o.blocked };
  const cost = { alloy: o.alloy * count, propellant: o.propellant * count };
  if (Math.max(cost.alloy, cost.propellant) > c.cap) return { text: count > 1 ? 'More than this depot can hold at once' : 'Costs more than this depot can hold. Raise the depot first.' };
  const short: string[] = [];
  let waitMs = 0;
  for (const k of kinds) {
    const l = levelOf(c, k), gap = cost[k] - Math.floor(l.have);
    if (gap <= 0) continue;
    short.push(`${num(gap)} ${k}`);
    waitMs = Math.max(waitMs, l.rate > 0 ? ((cost[k] - l.have) / l.rate) * HOUR : Infinity);
  }
  return short.length ? { text: `Short of ${short.join(' and ')}`, waitMs } : null;
}
export const affordable = (c: Colony, o: YardOption) =>
  Math.max(0, Math.min(balance().maxShipBatch, o.room, ...kinds.filter((k) => o[k] > 0).map((k) => Math.floor(Math.floor(levelOf(c, k).have) / o[k]))));

export const sumOf = (c: Counts, stat: 'strike' | 'guard' | 'hold') => Object.entries(c).reduce((t, [k, n]) => t + n * (rules.value!.ships[k]?.[stat] ?? 0), 0);

/** Whole length of a build, for its progress line. A build that was frozen resumes with less, so never show less than is left. */
export function structureMs(c: Colony, structure: string, toLevel: number): number {
  const b = balance();
  return Math.round((b.structures[structure]?.minutes ?? 0) * 60 * (b.timeGrowthPermille / 1000) ** Math.max(0, toLevel - 2)) * 1000 * 100 / c.buildSpeed;
}

const DAY = 24 * HOUR;
/** Sandbox time jumps about, so sandboxes show the world's own clock. Ordinary worlds show the player's. */
export function stamp(ms: number): string {
  if (!view.value?.sandbox) return localTime(ms);
  const t = Math.floor(ms / 60_000), p = (n: number) => String(n).padStart(2, '0');
  return `Day ${Math.floor(ms / DAY) + 1}, ${p(Math.floor(t / 60) % 24)}:${p(t % 60)}`;
}
/** 45 min, 7 h 40 m. For figures that should not flicker every second. */
export const rough = (ms: number) => (ms < 60_000 ? 'under a minute' : ms < HOUR ? `${Math.ceil(ms / 60_000)} min` : span(Math.ceil(ms / 60_000) * 60_000));
/** 4 h, 45 min, 1 h 05 min. For lengths of time that are whole minutes by nature. */
export const length = (ms: number) => { const m = Math.round(ms / 60_000), h = Math.floor(m / 60), r = m % 60; return !h ? `${m} min` : r ? `${h} h ${String(r).padStart(2, '0')} min` : `${h} h`; };
export const minutes = (m: number) => (m % 60 === 0 ? `${m / 60} ${m === 60 ? 'hour' : 'hours'}` : `${m} minutes`);

// ---- What needs a decision ----
export interface Need { text: string; tone: 'foe' | 'threat' | 'plain'; /** Allies could do something about it. */ help?: boolean }
export function needsOf(s: Site): Need[] {
  const c = s.colony, out: Need[] = [];
  if (!c) return out;
  const o = s.occupation;
  if (o) out.push({ tone: 'foe', text: `Occupied by ${playerName(o.occupierId)}. ${o.contestedUntilMs != null ? `Contested, decided in ${span(o.contestedUntilMs - now.value)}` : o.endsMs != null ? `Lost in ${span(o.endsMs - now.value)} unless relieved` : 'Clock paused'}` });
  const threats = view.value!.threats.filter((t) => t.targetId === s.id && t.arriveMs > now.value);
  if (threats.length) out.push({ tone: 'threat', help: true, text: `${threats.length === 1 ? 'Hostile fleet' : `${threats.length} hostile fleets, first`} in ${span(threats[0].arriveMs - now.value)}` });
  const full = levelsOf(c).filter((l) => l.full);
  if (full.length) out.push({ tone: 'threat', text: full.length === 2 ? 'Both stores full. All production is being lost' : `${full[0].kind === 'alloy' ? 'Alloy' : 'Propellant'} store full. Losing ${num(full[0].rate)} an hour` });
  if (!o) {
    const idle = [!c.builds.length && c.upgrades?.some((u) => !blockOf(c, u)) && 'construction', !c.yard.length && c.ships?.some((y) => !blockOf(c, y)) && 'shipyard'].filter(Boolean);
    if (idle.length) out.push({ tone: 'plain', text: `Idle with stock to spend: ${idle.join(' and ')}` });
  }
  return out;
}
