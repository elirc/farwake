import { signal } from '@preact/signals';
import { useEffect, useRef, useState } from 'preact/hooks';
import { get } from '../core/api';
import { ago, playerName, siteName, span } from '../core/format';
import { acting, draft, drawer, now, openReport, order, select, snapshot, view, worldPath } from '../core/store';
import type { Notice, Site, View } from '../core/types';
import './guide.css';

const MINUTE = 60_000;
interface Line { key: string; text: string; at?: number; until?: number; siteId?: string; reportId?: string }
interface Summary { worldId: string; since: number; through: number; urgent: Line[]; groups: { title: string; lines: Line[] }[] }

/** Set while there is something to read. The coach waits until it is put away. */
export const away = signal<Summary | null>(null);
const tucked = signal(false);

/** Long enough to have missed something: half an hour of the world, and at least three real minutes in a fast sandbox. */
const longAway = (sinceMs: number, nowMs: number, speed: number) => nowMs - sinceMs >= 30 * MINUTE && (nowMs - sinceMs) / speed >= 3 * MINUTE;

export function AwaySummary() {
  const id = acting.value ? undefined : snapshot.value?.worldId; // a bot is not told what it missed
  useEffect(() => {
    if (!id) return;
    let live = true, busy = false;
    away.value = null; tucked.value = false;
    const markSeen = () => { const v = view.peek(); if (v && !away.peek() && !busy && !document.hidden) void order('seen', { throughMs: v.nowMs }, true); };
    const check = async () => {
      const snap = snapshot.peek();
      if (!snap || document.hidden || away.peek() || busy) return;
      if (!longAway(snap.view.me.seenMs, Math.max(snap.view.nowMs, now.peek()), snap.speed)) { markSeen(); return; }
      busy = true;
      try {
        const notices = await get<Notice[]>(worldPath('/notices'));
        const fresh = snapshot.peek();
        if (!live || fresh?.worldId !== id) return;
        const found = summarise(fresh.view, notices, fresh.view.me.seenMs, id);
        if (found) away.value = found;
      } catch { /* The next visit will show it: nothing was marked as seen. */ return; } finally { busy = false; }
      if (!away.peek()) markSeen();
    };
    void check();
    // Being here counts as having seen it, so a reload in the middle of play stays quiet.
    const timer = setInterval(markSeen, 2 * MINUTE);
    const onShow = () => { if (!document.hidden) setTimeout(() => void check(), 600); };
    document.addEventListener('visibilitychange', onShow);
    return () => { live = false; clearInterval(timer); document.removeEventListener('visibilitychange', onShow); away.value = null; };
  }, [id]);

  const a = away.value;
  if (!a || a.worldId !== id) return null;
  if (tucked.value) return <button class="away-tab" onClick={() => { tucked.value = false; }}>Back to what you missed</button>;
  return <Panel a={a} />;
}

async function putAway(a: Summary) {
  away.value = null; tucked.value = false;
  await order('seen', { throughMs: a.through }, true);
}

function Panel({ a }: { a: Summary }) {
  const ref = useRef<HTMLElement>(null), [all, setAll] = useState(false);
  useEffect(() => { ref.current?.focus({ preventScroll: true }); }, []);
  const follow = (l: Line) => {
    tucked.value = true; draft.value = null;
    if (l.reportId) openReport.value = l.reportId;
    if (l.siteId) { if (!l.reportId) drawer.value = null; select(l.siteId); }
  };
  const row = (l: Line) => (
    <li key={l.key}>
      {l.siteId || l.reportId ? <button class="link" onClick={() => follow(l)}>{l.text}</button> : <span>{l.text}</span>}
      {l.until != null ? <time>{l.until > now.value ? `in ${span(l.until - now.value)}` : 'now'}</time> : l.at != null && <time>{ago(now.value - l.at)}</time>}
    </li>
  );
  return (
    <section class="away" ref={ref} tabIndex={-1} role="dialog" aria-label="While you were away" onKeyDown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); void putAway(a); } }}>
      <header><h2>While you were away</h2><p class="dim">The last {span(a.through - a.since).replace(/ \d+ s$/, '')} of the world, newest first.</p></header>
      <div class="body">
        <section class={a.urgent.length ? 'urgent' : ''}><h3>{a.urgent.length ? 'Needs you now' : 'Nothing needs you urgently'}</h3>{a.urgent.length > 0 && <ul>{a.urgent.map(row)}</ul>}</section>
        {a.groups.map((g) => { const few = all ? g.lines : g.lines.slice(0, 5); return <section key={g.title}><h3>{g.title}</h3><ul>{few.map(row)}</ul>{few.length < g.lines.length && <button class="link dim" onClick={() => setAll(true)}>and {g.lines.length - few.length} more</button>}</section>; })}
      </div>
      <footer><button class="primary" onClick={() => void putAway(a)}>Done</button></footer>
    </section>
  );
}

const count = (n: number, one: string, many = `${one}s`) => `${n} ${n === 1 ? one : many}`;
const join = (xs: string[]) => (xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} and ${xs[xs.length - 1]}`);

/** What needs an answer comes from the colony as it stands now. What happened comes from the notices. */
export function summarise(v: View, all: Notice[], since: number, worldId: string): Summary | null {
  const notices = all.filter((n) => n.atMs > since && n.atMs <= v.nowMs);
  if (!notices.length) return null;
  return { worldId, since, through: v.nowMs, urgent: urgent(v), groups: history(notices) };
}

function urgent(v: View): Line[] {
  const lines: Line[] = [], me = v.me.id, own = v.sites.filter((s) => s.access === 'own');
  for (const s of v.sites) {
    const o = s.occupation;
    if (!o || (s.access === 'none' && o.occupierId !== me)) continue;
    const mine = o.occupierId === me, what = o.contestedUntilMs != null ? `${s.name} is contested: one battle decides it` : mine ? `Your occupation of ${s.name} completes` : `${s.access === 'own' ? 'Your' : `${playerName(s.ownerId)}'s`} ${s.name} falls to ${playerName(o.occupierId)} unless it is relieved`;
    lines.push({ key: `o${s.id}`, text: what, until: o.contestedUntilMs ?? o.endsMs, siteId: s.id });
  }
  const by = new Map<string, number[]>();
  for (const t of v.threats) by.set(t.targetId, [...(by.get(t.targetId) ?? []), t.arriveMs]);
  for (const [id, at] of by) lines.push({ key: `t${id}`, text: `${at.length === 1 ? 'Unknown ships are' : `${at.length} unknown fleets are`} heading for ${siteName(id)}`, until: Math.min(...at), siteId: id });
  for (const x of v.alliance?.sos ?? []) if (x.byId !== me) lines.push({ key: `s${x.id}`, text: `${playerName(x.byId)} asks for help at ${siteName(x.siteId)}`, until: x.deadlineMs, siteId: x.siteId });
  lines.sort((a, b) => (a.until ?? 0) - (b.until ?? 0));
  const free = own.filter((s) => s.colony && !s.occupation), full = (s: Site) => s.colony!.alloy >= s.colony!.cap - 1 || s.colony!.propellant >= s.colony!.cap - 1;
  const wasting = free.filter(full), idle = free.filter((s) => !full(s) && !s.colony!.builds.length && !s.colony!.yard.length);
  if (wasting.length) lines.push({ key: 'full', text: `Stores are full and overflowing at ${join(wasting.map((s) => s.name))}`, siteId: wasting[0].id });
  if (idle.length) lines.push({ key: 'idle', text: `Nothing is being built at ${join(idle.map((s) => s.name))}`, siteId: idle[0].id });
  return lines;
}

const TERRITORY = ['captured', 'lost', 'occupied', 'ally-occupied', 'occupation-ended', 'withdrew', 'last-colony'], WAR = ['battle', 'contested', 'contest-join', 'occupier-support', 'scout-lost', 'scout-caught', 'turned', 'diverted', 'threat'];
const PEOPLE = ['invite', 'joined', 'left', 'kicked', 'answered', 'sos', 'pledge', 'relays', 'victory', 'protection'];

function history(notices: Notice[]) {
  const groups: { title: string; lines: Line[] }[] = [];
  const add = (title: string, lines: Line[]) => { if (lines.length) groups.push({ title, lines: lines.sort((a, b) => (b.at ?? 0) - (a.at ?? 0)) }); };
  const as = (n: Notice): Line => ({ key: `n${n.id}`, text: n.text.length > 130 ? n.text.match(n.kind === 'battle' ? /^.*?\. .*?\.(?= |$)/ : /^.*?\.(?= |$)/)?.[0] ?? n.text : n.text, at: n.atMs, siteId: n.siteId, reportId: n.reportId });
  /** Repeated notices about one place become one line. */
  const collapse = (kinds: string[], say: (list: Notice[], place: string) => string): Line[] => {
    const by = new Map<string, Notice[]>();
    for (const n of notices) if (kinds.includes(n.kind)) by.set(n.siteId ?? '', [...(by.get(n.siteId ?? '') ?? []), n]);
    return [...by].map(([id, list]) => ({ key: `${kinds[0]}${id}`, text: list.length === 1 ? list[0].text : say(list, siteName(id)), at: Math.max(...list.map((n) => n.atMs)), siteId: id || undefined, reportId: list.length === 1 ? list[0].reportId : undefined }));
  };
  // The notice says "they arrive in 15 minutes", which is no longer true. Told afresh, in the past.
  const sightings = collapse(['threat'], (l, p) => `${l.length} unknown fleets were sighted heading for ${p}`)
    .map((l) => ({ ...l, text: /^\d/.test(l.text) ? l.text : `Unknown ships were sighted heading for ${siteName(l.siteId ?? '')}` }));
  // The same battle can be told twice, once as a battle and once as an occupation. The report link is on the first.
  add('Territory', notices.filter((n) => TERRITORY.includes(n.kind)).map(as));
  add('Battles and scares', [...notices.filter((n) => WAR.includes(n.kind) && n.kind !== 'threat').map(as), ...sightings]);
  add('Finished and landed', [
    ...collapse(['built'], (l, p) => `${count(l.length, 'structure')} finished at ${p}: ${join([...new Set(l.map((n) => n.text.match(/^(.+? level \d+)/)?.[1] ?? '').filter(Boolean))].slice(0, 4))}`),
    ...collapse(['ships'], (l, p) => `${count(l.length, 'ship order')} finished at ${p}`),
    ...collapse(['home'], (l, p) => `${count(l.length, 'fleet')} came home to ${p}`),
    ...collapse(['supply'], (l, p) => `${count(l.length, 'convoy')} landed at ${p}`),
    ...collapse(['reinforced'], (l, p) => `${count(l.length, 'reinforcement')} arrived at ${p}`),
    ...collapse(['scout'], (l, p) => `${p} was photographed ${l.length} times`),
    ...collapse(['unrest'], (_, p) => `${p} is back to full output`),
  ]);
  const known = new Set([...TERRITORY, ...WAR, 'built', 'ships', 'home', 'supply', 'reinforced', 'scout', 'unrest']);
  add('People', notices.filter((n) => PEOPLE.includes(n.kind) || !known.has(n.kind)).map(as));
  return groups;
}
