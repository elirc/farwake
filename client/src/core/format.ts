import { now, players, sites, view, wallOf } from './store';
import type { Counts } from './types';

export const shipNames: Record<string, [string, string]> = {
  scout: ['scout', 'scouts'], interceptor: ['interceptor', 'interceptors'], raider: ['raider', 'raiders'], hauler: ['hauler', 'haulers'], anchor: ['anchor', 'anchors'],
};
export const structureNames: Record<string, string> = { mine: 'Mine', refinery: 'Refinery', depot: 'Depot', shipyard: 'Shipyard', sensor: 'Sensor array', spire: 'Command spire' };
export const missionNames: Record<string, string> = { scout: 'Scout', raid: 'Raid', conquest: 'Conquest', reinforce: 'Reinforce', supply: 'Supply' };

export const ships = (c: Counts) => Object.entries(c).map(([k, n]) => `${n} ${shipNames[k]?.[n === 1 ? 0 : 1] ?? k}`).join(', ') || 'no ships';
export const total = (c: Counts) => Object.values(c).reduce((a, b) => a + b, 0);
export const num = (n: number) => Math.floor(n).toLocaleString('en');
export const siteName = (id?: string | null) => (id && sites.value.get(id)?.name) || 'deep space';
export const playerName = (id?: string | null) => (id ? players.value.get(id)?.name ?? 'Unknown' : 'Independent');

/** 3 h 05 m, 12 m 09 s, 8 s. World time. */
export function span(ms: number): string {
  const s = Math.max(0, Math.ceil(ms / 1000)), h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), p = (n: number) => String(n).padStart(2, '0');
  if (h >= 48) return `${Math.floor(h / 24)} d ${h % 24} h`;
  return h ? `${h} h ${p(m)} m` : m ? `${m} m ${p(s % 60)} s` : `${s} s`;
}
const hm = (d: Date, utc: boolean) => d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: utc ? 'UTC' : undefined });
const DAY = 86_400_000, two = (n: number) => String(n).padStart(2, '0');
/** A moment by the world's own clock. An ordinary world runs on real time, so that is the player's local time. A sandbox runs on the clock in the top bar, and real time would only mislead. */
export const localTime = (worldMs: number) => {
  if (view.value?.sandbox) {
    const m = Math.floor(worldMs / 60_000), day = Math.floor(worldMs / DAY), today = Math.floor((now.value || view.value.nowMs) / DAY);
    return `${day === today ? '' : `Day ${day + 1}, `}${two(Math.floor(m / 60) % 24)}:${two(m % 60)}`;
  }
  const d = wallOf(worldMs), today = new Date().toDateString() === d.toDateString();
  return (today ? '' : d.toLocaleDateString('en-GB', { weekday: 'short' }) + ' ') + hm(d, false);
};
/** The same moment in UTC, for two people to agree on. Empty in a sandbox, where everybody shares one clock already. */
export const utcTime = (worldMs: number) => (view.value?.sandbox ? '' : hm(wallOf(worldMs), true) + ' UTC');
export const ago = (ms: number) => (ms < 60_000 ? 'just now' : `${span(ms).replace(/ \d+ s$/, '')} ago`);
