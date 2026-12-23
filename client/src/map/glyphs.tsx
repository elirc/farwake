// Every object on the plate has its own silhouette, so ownership and purpose read without colour.
// The *Shape components draw at the origin inside an existing SVG; the *Glyph ones wrap them for use in panels.
import type { ComponentChildren } from 'preact';
import { players, view } from '../core/store';
import type { Counts, Site } from '../core/types';
import './glyphs.css';

export type Relation = 'own' | 'ally' | 'foe' | 'neutral';
export const relationOf = (s: Site): Relation => (s.access !== 'none' ? s.access : s.ownerId ? 'foe' : 'neutral');
export function relationTo(playerId?: string | null): Relation {
  const v = view.value;
  if (!v || !playerId) return 'neutral';
  if (playerId === v.me.id) return 'own';
  return v.me.allianceId && players.value.get(playerId)?.allianceId === v.me.allianceId ? 'ally' : 'foe';
}

// ---- Emblems: one simple charge per captain ----
const charges = [
  'M-4 2.6L0-2.8L4 2.6', 'M0-4V4M-4 0H4', 'M2-4A4.4 4.4 0 1 0 2 4A5.4 5.4 0 0 1 2-4Z', 'M-4-2H4M-4 2H4', 'M-3.2-3.2L3.2 3.2M3.2-3.2L-3.2 3.2',
  'M0-4V4M-3.5-2L3.5 2M3.5-2L-3.5 2', 'M0-2.8A2.8 2.8 0 1 0 0 2.8A2.8 2.8 0 1 0 0-2.8Z', 'M-4-3H4L0 4Z', 'M-4 0Q-2-4 0 0T4 0', 'M-3-3.6H3L-3 3.6H3Z', 'M-2-4V4M2-4V4', 'M0-4L4 0L0 4L-4 0Z',
];
const solid = new Set([2, 6, 7]);
export function Charge({ index }: { index: number }) {
  const n = index % charges.length;
  return <><path class={solid.has(n) ? 'g-charge g-solid' : 'g-charge'} d={charges[n]} />{index >= charges.length && <path class="g-charge" d="M-2.5 5.6H2.5" />}</>;
}
/** Round for you, a shield for allies, a lozenge for everyone else, an empty ring for independents. */
export function OwnerShape({ playerId }: { playerId?: string | null }) {
  const rel = relationTo(playerId), p = playerId ? players.value.get(playerId) : undefined;
  if (!p) return <g class="g g-neutral"><circle class="g-frame" r="5.5" stroke-dasharray="3 2.2" /></g>;
  return (
    <g class={`g g-${rel}`}>
      <path class="g-frame" d={rel === 'own' ? 'M0-8.4A8.4 8.4 0 1 0 0 8.4A8.4 8.4 0 1 0 0-8.4Z' : rel === 'ally' ? 'M-7.4-7.6H7.4V1Q7 6.6 0 9.4Q-7 6.6-7.4 1Z' : 'M0-10.6L10.6 0L0 10.6L-10.6 0Z'} />
      <Charge index={p.colour} />
    </g>
  );
}

// ---- Moons ----
const n1 = (x: number) => x.toFixed(1);
/** Engraver's hatching on the shadowed limb. */
function hatch(r: number, step = 2.3) {
  let d = '';
  for (let y = -r + step * 0.7; y < r; y += step) {
    const edge = Math.sqrt(r * r - y * y);
    d += `M${n1(edge * 0.28 + 1)} ${n1(y)}H${n1(edge - 0.4)}`;
  }
  return d;
}
const hatches: Record<number, string> = {};
const Hatch = ({ r }: { r: number }) => <path class="g-hatch" transform="rotate(38)" d={hatches[r] ??= hatch(r)} />;

/** The body of a site: silhouette by kind and by whose it is. Fits inside a 22-unit radius. */
export function SiteShape({ site }: { site: Site }) {
  const rel = relationOf(site), owner = site.ownerId ? players.value.get(site.ownerId) : undefined;
  let body: ComponentChildren;
  if (site.kind === 'berth') body = <><circle class="g-body" r="9" stroke-dasharray="4.2 2.8" /><path class="g-line" d="M-5-5L5 5M5-5L-5 5" /><rect class="g-mask" x="-4" y="-4" width="8" height="8" rx="1.5" /><circle class="g-dot" cy="-.8" r="1.4" /><path class="g-line" d="M0 0V2.6" /></>;
  else if (site.relay) body = (
    <>
      <path class="g-thin" d="M-8.4-15.8A5.6 5.6 0 0 1-8.4-22M8.4-15.8A5.6 5.6 0 0 0 8.4-22M-12-13.6A10 10 0 0 1-12-24M12-13.6A10 10 0 0 0 12-24" />
      <path class="g-line" d="M-5-10L0-22L5-10M-3.2-14.4H3.2" /><circle class="g-dot" cy="-21.6" r="2.2" />
      <circle class="g-thin" r="16.5" stroke-dasharray="21.5 4.4" transform="rotate(-78)" />
      <circle class="g-body" r="11.5" /><Hatch r={11.5} />
    </>
  );
  else if (site.kind === 'outpost') body = <><circle class="g-body g-bare" r="7.5" /><Hatch r={7.5} /><circle class="g-thin" cx="-2.6" cy="-1.6" r="1.7" /><circle class="g-thin" cx="-.6" cy="3.2" r="1" /></>;
  else if (rel === 'neutral') body = <><path class="g-body" d="M-7.6-7V-11.5H-4.4V-8.6M-2.8-9.5V-12A2.8 2.8 0 0 1 2.8-12V-9.5M4.6-8.8V-13.4H7.4V-6.6" /><circle class="g-body" r="10.5" /><Hatch r={10.5} /><path class="g-dot" d="M-6-1h2v2h-2zM-2.4 3h2v2h-2zM-1.6-4h2v2h-2z" /></>;
  else if (rel === 'foe') body = <><path class="g-body g-spikes" d="M0-19L4.2-12.6L9.5-16.4L10-8.8L16.4-9.5L12.6-4.2L19 0L12.6 4.2L16.4 9.5L10 8.8L9.5 16.4L4.2 12.6L0 19L-4.2 12.6L-9.5 16.4L-10 8.8L-16.4 9.5L-12.6 4.2L-19 0L-12.6-4.2L-16.4-9.5L-10-8.8L-9.5-16.4L-4.2-12.6Z" /><circle class="g-core" r="11" /></>;
  else if (rel === 'ally') body = <><path class="g-line" d="M-10.5-14.5A18 18 0 0 0-10.5 14.5M10.5-14.5A18 18 0 0 1 10.5 14.5" /><circle class="g-body" r="12.5" /><Hatch r={12.5} /></>;
  else body = <><circle class="g-line" r="17.5" /><path class="g-dot" d="M-2.6-17L0-23L2.6-17ZM17-2.6L23 0L17 2.6ZM2.6 17L0 23L-2.6 17ZM-17 2.6L-23 0L-17-2.6Z" /><circle class="g-body" r="13" /><Hatch r={13} /></>;
  return <g class={`g g-site g-${rel} g-k-${site.relay ? 'relay' : site.kind}`}>{body}{owner && <g class="g-emblem" transform="scale(1.12)"><Charge index={owner.colour} /></g>}</g>;
}

const traitPaths: Record<string, string> = {
  hearth: 'M0-5.5C4-2 4.5 0 4.5 1.6A4.5 4 0 0 1-4.5 1.6C-4.5-.4-2.4-.8-2.2-3.2C-1-2.4-.4-1.6 0-5.5Z',
  vein: 'M-5.5 3.5L-2-1L.4 1.6L5.5-4.5M1.6-4.5H5.5V-.6',
  seep: 'M0-5.5C3 -1.6 4 .2 4 1.8A4 4 0 0 1-4 1.8C-4 .2-3-1.6 0-5.5Z',
  slipways: 'M-5.5 4L-1.5-4.5M5.5 4L1.5-4.5M-4.2 1.4H4.2M-3-1.6H3',
  vaults: 'M-5-4.5H5V4.5H-5ZM-5 0H5M0 0V4.5',
  lens: 'M-6 0Q0-6 6 0Q0 6-6 0ZM0-1.7A1.7 1.7 0 1 0 0 1.7A1.7 1.7 0 1 0 0-1.7Z',
  bastion: 'M-5.5 4.5V-4.5H-2.8V-2H-1.3V-4.5H1.3V-2H2.8V-4.5H5.5V4.5Z',
  slingshot: 'M-5.4 4.4A7 7 0 0 1 3.6-3.4M-.4-5L4.4-3.8L3.4 1',
};
export const TraitShape = ({ trait }: { trait: string }) => <path class="g-trait" d={traitPaths[trait] ?? ''} />;

// ---- Ships, nose to the right ----
export function ShipShape({ ship }: { ship: string }) {
  switch (ship) {
    case 'scout': return <g class="g-ship g-open"><path d="M10 0L-5-4.4L-1.8 0L-5 4.4Z" /><path d="M-6 0H-10" /></g>;
    case 'interceptor': return <g class="g-ship"><path d="M9 0Q3-3-3.5-10L-1.5 0L-3.5 10Q3 3 9 0Z" /></g>;
    case 'raider': return <g class="g-ship"><path d="M11-6.4L-8-4.4L-4.4 0L-8 4.4L11 6.4L2 0Z" /></g>;
    case 'hauler': return <g class="g-ship"><path d="M-11-4.6H-5V4.6H-11ZM-3.8-4.6H2.2V4.6H-3.8ZM3.4-3.4L10 0L3.4 3.4Z" /></g>;
    case 'anchor': return <g class="g-ship g-open g-heavy"><circle cx="8" r="2.6" /><path d="M5.4 0H-7M3-4.6V4.6M-2-9.6Q-12 0-2 9.6M-2-9.6L-5.6-8.6M-2 9.6L-5.6 8.6" /></g>;
    default: return <g class="g-ship"><circle r="4" /></g>;
  }
}
/** The ship that says what a mixed fleet is for. */
export const leadShip = (c: Counts) => ['anchor', 'hauler', 'raider', 'interceptor', 'scout'].find((k) => c[k]) ?? 'scout';

// ---- Wrapped for panels ----
const Svg = ({ size, r, children, cls = '' }: { size: number; r: number; children: ComponentChildren; cls?: string }) => (
  <svg class={`glyph ${cls}`} width={size} height={size} viewBox={`${-r} ${-r} ${2 * r} ${2 * r}`} aria-hidden="true">{children}</svg>
);
export const SiteGlyph = ({ site, size = 40 }: { site: Site; size?: number }) => <Svg size={size} r={25}><SiteShape site={site} /></Svg>;
export const ShipGlyph = ({ ship, size = 24 }: { ship: string; size?: number }) => <Svg size={size} r={12.5}><ShipShape ship={ship} /></Svg>;
export const OwnerMark = ({ playerId, size = 20 }: { playerId?: string | null; size?: number }) => <Svg size={size} r={12}><OwnerShape playerId={playerId} /></Svg>;
export const TraitGlyph = ({ trait, size = 18 }: { trait: string; size?: number }) => <Svg size={size} r={7.5}><TraitShape trait={trait} /></Svg>;
