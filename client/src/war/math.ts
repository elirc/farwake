import type { Counts, Rules } from '../core/types';

// The published combat formula (CONTRACTS.md section 7), worked again in the browser from ship counts so a reader can check the server.
// It explains a result that already happened. It never decides one.

export interface Force { fleetId?: string; ownerId?: string; before: Counts; lost: Counts; after: Counts }
export interface Battle { arrivingWins: boolean; arrivingPower: number; holdingPower: number; guardPercent: number; ratioPermille: number; lossPermille: number; arriving: Force[]; holding: Force[] }
export interface Term { ship: string; n: number; each: number; sum: number }
export interface Loss { ship: string; n: number; exact: number; lost: number; shares: number[]; /** How many fleets had this ship. */ from: number }
export interface Replay {
  strike: Term[]; guard: Term[]; strikeRaw: number; guardRaw: number;
  /** Hundredths, like the stored report. */
  arrivingPower: number; holdingPower: number; arrivingWins: boolean; ratio: number; squared: number; losses: Loss[];
}

export const shipOrder = ['raider', 'interceptor', 'anchor', 'hauler', 'scout'];
export const inOrder = (c: Counts) => Object.entries(c).filter(([, n]) => n > 0).sort(([a], [b]) => shipOrder.indexOf(a) - shipOrder.indexOf(b));
export function pool(forces: Pick<Force, 'before'>[]): Counts {
  const out: Counts = {};
  for (const f of forces) for (const [k, n] of Object.entries(f.before)) out[k] = (out[k] ?? 0) + n;
  return out;
}
/** Garrison first, then the lower fleet number: how the server breaks ties. */
const byFleet = (a = '', b = '') => a.length - b.length || (a < b ? -1 : a > b ? 1 : 0);

export function replay(arriving: Pick<Force, 'before' | 'fleetId'>[], holding: Pick<Force, 'before' | 'fleetId'>[], guardPercent: number, rules: Rules): Replay {
  const terms = (side: Pick<Force, 'before'>[], stat: 'strike' | 'guard'): Term[] => inOrder(pool(side)).map(([ship, n]) => ({ ship, n, each: rules.ships[ship][stat], sum: n * rules.ships[ship][stat] }));
  const strike = terms(arriving, 'strike'), guard = terms(holding, 'guard');
  const strikeRaw = strike.reduce((t, x) => t + x.sum, 0), guardRaw = guard.reduce((t, x) => t + x.sum, 0);
  const arrivingPower = strikeRaw * 100, holdingPower = guardRaw * (100 + guardPercent);
  const arrivingWins = arrivingPower > holdingPower;
  const [w, l, side] = arrivingWins ? [arrivingPower, holdingPower, arriving] : [holdingPower, arrivingPower, holding];
  const W = BigInt(w) ** 2n, L = BigInt(l) ** 2n;
  const losses = inOrder(pool(side)).map(([ship, n]): Loss => {
    const lost = w === 0 ? 0 : Number((2n * BigInt(n) * L + W) / (2n * W));
    const own = side.map((f) => f.before[ship] ?? 0), shares = own.map((x) => Math.floor((x * lost) / n));
    const spare = lost - shares.reduce((a, b) => a + b, 0);
    own.map((x, i) => ({ i, rest: (x * lost) % n })).sort((a, b) => b.rest - a.rest || byFleet(side[a.i].fleetId, side[b.i].fleetId)).slice(0, spare).forEach((x) => { shares[x.i]++; });
    return { ship, n, exact: w === 0 ? 0 : n * (l / w) ** 2, lost, shares, from: own.filter((x) => x > 0).length };
  });
  return { strike, guard, strikeRaw, guardRaw, arrivingPower, holdingPower, arrivingWins, ratio: w === 0 ? 0 : l / w, squared: w === 0 ? 0 : (l / w) ** 2, losses };
}

/** Anything the replay and the stored report disagree about, in words. Empty means they match. */
export function disagreements(b: Battle, r: Replay): string[] {
  const out: string[] = [];
  if (b.arrivingPower !== r.arrivingPower) out.push(`stored strike ${b.arrivingPower / 100}, worked out here ${r.arrivingPower / 100}`);
  if (b.holdingPower !== r.holdingPower) out.push(`stored guard ${b.holdingPower / 100}, worked out here ${r.holdingPower / 100}`);
  if (b.arrivingWins !== r.arrivingWins) out.push('the winner differs');
  const winners = r.arrivingWins ? b.arriving : b.holding, losers = r.arrivingWins ? b.holding : b.arriving;
  if (r.losses.some((l) => winners.some((f, i) => (f.lost[l.ship] ?? 0) !== l.shares[i]))) out.push("the winner's losses differ");
  if (losers.some((f) => Object.entries(f.before).some(([k, n]) => (f.lost[k] ?? 0) !== n))) out.push("the loser's losses differ");
  return out;
}

export interface Turn { ownerId: string; ships: Counts; part: number; rest: number; against: number }
/** Allies without whom the battle would have gone the other way, with the sum that shows it. */
export function decisive(b: Battle, leadId: string | undefined, rules: Rules): Turn[] {
  const side = b.arrivingWins ? b.arriving : b.holding, stat = b.arrivingWins ? 'strike' : 'guard';
  const power = b.arrivingWins ? b.arrivingPower : b.holdingPower, against = b.arrivingWins ? b.holdingPower : b.arrivingPower, bonus = b.arrivingWins ? 100 : 100 + b.guardPercent;
  return [...new Set(side.map((f) => f.ownerId))].filter((id): id is string => !!id && id !== leadId).map((ownerId) => {
    const ships = pool(side.filter((f) => f.ownerId === ownerId));
    const part = Object.entries(ships).reduce((t, [k, n]) => t + n * rules.ships[k][stat], 0) * bonus;
    return { ownerId, ships, part: part / 100, rest: (power - part) / 100, against: against / 100 };
  }).filter((t) => (b.arrivingWins ? t.rest <= t.against : t.rest < t.against));
}
