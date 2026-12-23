import { playerName, siteName } from '../core/format';
import { players, view } from '../core/store';
import type { Occupation, Site } from '../core/types';
import { relationOf } from './glyphs';
import { ringNames } from './orbit';

export function kindText(s: Site): string {
  const rel = relationOf(s);
  if (s.kind === 'berth') return 'Sealed berth';
  const base = s.relay ? 'relay' : s.kind === 'outpost' ? 'outpost' : rel === 'neutral' ? 'settlement' : 'colony';
  return rel === 'own' ? `Your ${base}` : rel === 'ally' ? `Allied ${base}` : rel === 'foe' ? `Rival ${base}` : base[0].toUpperCase() + base.slice(1);
}
/** Name with alliance tag. */
export const captain = (id?: string | null) => { const t = id && players.value.get(id)?.allianceTag; return playerName(id) + (t ? ` [${t}]` : ''); };

/** How far an occupation has run at t. The server says how far it had run at the last snapshot. */
export function occupationProgress(o: Occupation, t: number): number {
  const since = o.runningSinceMs != null && !o.resting ? Math.max(0, t - view.value!.nowMs) : 0;
  return Math.min(1, (o.elapsedMs + since) / Math.max(1, o.requiredMs));
}

export function spoken(s: Site, hops: number | undefined, from: string | null): string {
  const v = view.value!, parts = [s.name, kindText(s)];
  if (s.ownerId && s.access !== 'own') parts.push(`held by ${captain(s.ownerId)}`);
  parts.push(`${ringNames[s.ring]} ring`);
  if (from && from !== s.id && hops != null) parts.push(`${hops} ${hops === 1 ? 'hop' : 'hops'} from ${siteName(from)}`);
  if (s.occupation) parts.push(s.occupation.contestedUntilMs != null ? `contested, occupied by ${captain(s.occupation.occupierId)}` : `occupied by ${captain(s.occupation.occupierId)}`);
  const n = v.threats.filter((t) => t.targetId === s.id).length;
  if (n) parts.push(`${n} unknown ${n === 1 ? 'fleet' : 'fleets'} incoming`);
  if (v.alliance?.sos.some((x) => x.siteId === s.id)) parts.push('allies asked for help here');
  return parts.join(', ');
}
