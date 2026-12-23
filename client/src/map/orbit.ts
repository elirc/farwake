// Drawing helpers for the rings. The server decides every route; this only says where to put things on the plate,
// and how far apart two moons would be, for sorting and for describing a forecast.
import { rules, view } from '../core/store';
import type { Site } from '../core/types';

export const SLOTS = 20;
export const RADII = [330, 560, 790];
export const EDGE = 880;
export const ringNames = ['Inner', 'Middle', 'Outer'];
export const bridgeNames = ['North', 'East', 'South', 'West'];

/** Slots ring r has turned at t, not wrapped, so a sweep always goes the right way round. */
export const turnedAt = (ring: number, t: number) => {
  const o = view.value!.orbit;
  return o.offsets[ring] + rules.value!.ringStride * Math.floor(t / o.periodsMs[ring]);
};
export const mod = (n: number) => ((n % SLOTS) + SLOTS) % SLOTS;
export const slotAt = (s: Site, t: number) => mod(s.index + turnedAt(s.ring, t));
/** Slot 0 is north and slots run clockwise. */
export const polar = (slot: number, r: number) => { const a = (slot / SLOTS) * 2 * Math.PI; return { x: Math.sin(a) * r, y: -Math.cos(a) * r }; };

const letters = ['I', 'M', 'O'];
const id = (n: number) => letters[Math.floor(n / SLOTS)] + String(n % SLOTS).padStart(2, '0');
const node = (s: string) => letters.indexOf(s[0]) * SLOTS + Number(s.slice(1));
let cache = { key: '', map: new Map<string, number>() };

/** Hops from one site to every other with the rings as they stand at t. */
export function hopsFrom(from: string, t: number): Map<string, number> {
  const turned = [0, 1, 2].map((r) => mod(turnedAt(r, t))), key = `${from}:${turned}`;
  if (cache.key === key) return cache.map;
  const dist = new Map<number, number>([[node(from), 0]]), queue = [node(from)];
  for (const at of queue) {
    const ring = Math.floor(at / SLOTS), i = at % SLOTS, slot = mod(i + turned[ring]);
    const near = [ring * SLOTS + mod(i + 1), ring * SLOTS + mod(i - 1)];
    if (slot % 5 === 0) for (const r of [ring - 1, ring + 1]) if (r >= 0 && r < 3) near.push(r * SLOTS + mod(slot - turned[r]));
    for (const x of near) if (!dist.has(x)) { dist.set(x, dist.get(at)! + 1); queue.push(x); }
  }
  cache = { key, map: new Map([...dist].map(([n, d]) => [id(n), d])) };
  return cache.map;
}

export interface Turn { at: number; rings: number[] }
/** Every ring turn in (from, to]. Rings that turn together are one entry. */
export function turnsBetween(from: number, to: number): Turn[] {
  const at = new Map<number, number[]>();
  view.value!.orbit.periodsMs.forEach((p, r) => {
    for (let t = (Math.floor(from / p) + 1) * p; t <= to; t += p) at.set(t, [...(at.get(t) ?? []), r]);
  });
  return [...at].map(([t, rings]) => ({ at: t, rings })).sort((a, b) => a.at - b.at);
}
export const turnText = (rings: number[]) => (rings.length === 3 ? 'All rings turn' : `${rings.map((r) => ringNames[r]).join(' and ')} ${rings.length > 1 ? 'rings turn' : 'ring turns'}`);
