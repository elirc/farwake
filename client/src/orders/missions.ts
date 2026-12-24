// Which orders make sense for a target, and why the others do not. A courtesy to the player: the server has the last word.
import { num, playerName, total } from '../core/format';
import { myColonies, players, view } from '../core/store';
import type { Counts, Mission, Side, Site } from '../core/types';
import { rules } from '../core/store';
import { relationTo } from '../map/glyphs';

export const missions: Mission[] = ['scout', 'raid', 'conquest', 'reinforce', 'supply'];
export const missionBlurb: Record<Mission, string> = {
  scout: 'Photograph the place and come home.', raid: 'Win the battle, fill the holds, come home.', conquest: 'Win with an anchor alive and begin an occupation.',
  reinforce: 'Station ships there to fight alongside whoever holds it.', supply: 'Deliver alloy and propellant, then ride home.',
};

export function canDo(m: Mission, s: Site): { why?: string } {
  const v = view.value!, o = s.occupation, friendly = s.access !== 'none', friendHolds = !!o && relationTo(o.occupierId) !== 'foe', owner = s.ownerId ? players.value.get(s.ownerId) : undefined;
  if (s.kind === 'berth') return { why: 'this berth is sealed until its captain joins.' };
  if (m === 'scout') return friendly ? { why: s.access === 'own' ? 'you already see your own colony.' : 'your ally already shows you this colony.' } : {};
  if (m === 'reinforce') return friendly || friendHolds ? {} : { why: 'only for your side\'s colonies and occupations.' };
  if (m === 'supply') return !friendly ? { why: 'convoys only land at your own and allied colonies.' } : o ? { why: 'a convoy cannot land while the orbit is occupied.' } : {};
  if (friendly) return { why: s.access === 'own' ? 'this is your own colony.' : `${playerName(s.ownerId)} is your ally.` };
  if (friendHolds) return { why: `${relationTo(o!.occupierId) === 'own' ? 'you' : playerName(o!.occupierId)} already ${relationTo(o!.occupierId) === 'own' ? 'hold' : 'holds'} this orbit. Reinforce it instead.` };
  if (m === 'raid' && s.kind === 'outpost') return { why: 'there is nothing to take from an outpost.' };
  if (owner?.protected) return { why: `${owner.name} is under newcomer protection.` };
  if (m === 'raid') return {};
  if (s.lastColony) return { why: `this is ${playerName(s.ownerId)}'s last colony.` };
  if (v.me.commandUsed >= v.me.commandCapacity) return { why: 'your command capacity is full. Raise a command spire first.' };
  if (!myColonies.value.some((c) => c.colony?.garrison.anchor)) return { why: 'you have no anchor ship in port. A level 2 shipyard builds them.' };
  return {};
}
export function sensible(s: Site): { mission: Mission; side: Side } {
  if (s.occupation && relationTo(s.occupation.occupierId) !== 'foe') return { mission: 'reinforce', side: 'occupier' };
  return { mission: s.access !== 'none' ? 'reinforce' : (['conquest', 'raid', 'scout'] as Mission[]).find((m) => !canDo(m, s).why) ?? 'scout', side: 'owner' };
}

/** What an order still needs before it is worth asking the server about, or null. */
export function missing(m: Mission, c: Counts, cargo: { alloy: number; propellant: number }, origin: Site): string | null {
  if (!total(c)) return 'Choose ships to see the route, the fuel and the time.';
  if (m === 'conquest' && !c.anchor) return 'Conquest needs an anchor. Add one to see the route.';
  if (m === 'raid' && !strikeOf(c)) return 'This fleet cannot fight. Add raiders or interceptors.';
  if (m !== 'supply') return null;
  const load = cargo.alloy + cargo.propellant, hold = Object.entries(c).reduce((n, [k, x]) => n + (rules.value!.ships[k]?.hold ?? 0) * x, 0);
  if (!hold) return 'These ships carry nothing. Add haulers or raiders.';
  if (!load) return 'Load some cargo to see the route, the fuel and the time.';
  if (load > hold) return `These ships can carry ${num(hold)}. Take less, or send more haulers.`;
  for (const k of ['alloy', 'propellant'] as const) if (cargo[k] > origin.colony![k]) return `${origin.name} has only ${num(origin.colony![k])} ${k}.`;
  return null;
}

export const strikeOf = (c: Counts) => Object.entries(c).reduce((n, [k, x]) => n + (rules.value!.ships[k]?.strike ?? 0) * x, 0);
/** Expected losses for the winner by the published battle rule (CONTRACTS.md section 7), for one fleet fighting alone. */
export function winnerLosses(c: Counts, win: number, lose: number): Counts {
  const out: Counts = {};
  for (const [k, n] of Object.entries(c)) { const lost = win ? Math.floor((2 * n * lose * lose + win * win) / (2 * win * win)) : 0; if (lost) out[k] = lost; }
  return out;
}
