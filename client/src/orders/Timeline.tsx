import { useLayoutEffect, useRef, useState } from 'preact/hooks';
import { missionNames, playerName, siteName, span } from '../core/format';
import { drawer, forecastAt, now, select, view } from '../core/store';
import { clockTime } from '../map/clock';
import { leadShip, relationTo, ShipShape } from '../map/glyphs';
import { ringNames, turnsBetween } from '../map/orbit';
import { pointedFleet, scrubbing } from '../map/state';
import './orders.css';

const HOUR = 3_600_000, DAY = 24 * HOUR;
/** The near future gets most of the room: the axis is a square root, and its marks say so. */
const place = (ms: number) => Math.sqrt(Math.min(1, Math.max(0, ms / DAY)));
const marks: [number, string][] = [[0.25, '15 m'], [1, '1 h'], [3, '3 h'], [6, '6 h'], [12, '12 h'], [24, '24 h']];

interface Item { at: number; kind: 'fleet' | 'threat' | 'turn' | 'takeover' | 'contest'; tone: string; ship?: string; say: string; short: string; go: () => void }

export function Timeline() {
  const v = view.value!, t = now.value || v.nowMs, ref = useRef<HTMLDivElement>(null), [w, setW] = useState(0);
  useLayoutEffect(() => {
    const ro = new ResizeObserver(() => setW(ref.current?.clientWidth ?? 0));
    if (ref.current) { ro.observe(ref.current); setW(ref.current.clientWidth); }
    return () => ro.disconnect();
  }, []);

  const items: Item[] = [];
  for (const f of v.fleets) if (f.state === 'outbound' || f.state === 'returning') {
    const own = f.ownerId === v.me.id, home = f.state === 'returning', at = siteName(home ? f.originId : f.targetId);
    items.push({ at: f.arriveMs, kind: 'fleet', tone: relationTo(f.ownerId), ship: leadShip(f.ships), short: home ? `Home, ${at}` : `${missionNames[f.mission]}, ${at}`, say: `${own ? 'Your' : `${playerName(f.ownerId)}'s`} ${home ? 'fleet is home at' : `${missionNames[f.mission].toLowerCase()} fleet lands at`} ${at}`, go: () => { drawer.value = 'arrivals'; pointedFleet.value = f.id; } });
  }
  for (const x of v.threats) items.push({ at: x.arriveMs, kind: 'threat', tone: 'threat', short: `Threat, ${siteName(x.targetId)}`, say: `Unknown fleet lands at ${siteName(x.targetId)}`, go: () => select(x.targetId) });
  for (const s of v.sites) {
    const o = s.occupation;
    if (o?.contestedUntilMs != null) items.push({ at: o.contestedUntilMs, kind: 'contest', tone: 'threat', short: `Battle, ${s.name}`, say: `Contested battle decided at ${s.name}`, go: () => select(s.id) });
    else if (o?.endsMs != null) items.push({ at: o.endsMs, kind: 'takeover', tone: relationTo(o.occupierId), short: `Takeover, ${s.name}`, say: `${o.occupierId === v.me.id ? 'you take' : `${playerName(o.occupierId)} takes`} ${s.name}`, go: () => select(s.id) });
  }
  for (const x of turnsBetween(t, t + DAY)) items.push({ at: x.at, kind: 'turn', tone: 'turn', short: `${x.rings.map((r) => ringNames[r]).join(', ')} turn`, say: `${x.rings.map((r) => ringNames[r]).join(' and ')} ring turns`, go: () => { drawer.value = null; scrubbing.value = true; forecastAt.value = x.at; } });
  const due = items.filter((i) => i.at > t && i.at <= t + DAY).sort((a, b) => a.at - b.at);

  // Things that would sit on top of each other share one mark.
  // Fleets and battles are placed first with their names; turns of the rings fill the room that is left.
  type Group = { x: number; items: Item[]; text: number };
  const gather = (list: Item[]) => list.reduce<Group[]>((all, i) => {
    const x = place(i.at - t) * w, last = all[all.length - 1];
    if (last && x - last.x < 38) last.items.push(i); else all.push({ x, items: [i], text: 0 });
    return all;
  }, []);
  const name = (list: Group[], all: Group[]) => { if (w > 560) for (const g of list) { const room = Math.min(...all.filter((o) => o.x > g.x).map((o) => o.x), w + 20) - g.x - 42; if (room > 74) g.text = Math.min(room, 210, 14 + 7 * Math.max(...g.items.map((i) => i.short.length))); } };
  const events = gather(due.filter((i) => i.kind !== 'turn'));
  name(events, events);
  const turns = gather(due.filter((i) => i.kind === 'turn')).filter((g) => !events.some((e) => g.x > e.x - 38 && g.x < e.x + 38 + e.text));
  name(turns, [...events, ...turns]);
  const groups = [...events, ...turns].sort((a, b) => a.x - b.x);
  const next = due.find((i) => i.kind !== 'turn') ?? due[0];
  return (
    <section class="tl" aria-label="What happens next">
      <p class="tl-next">{next ? <>Next: {next.say} in <time>{span(next.at - t)}</time></> : 'Nothing is due in the next 24 hours'}</p>
      <div class="tl-axis" ref={ref}>
        <span class="tl-now">now</span>
        {marks.map(([h, name]) => <span key={h} class="tl-mark" style={{ left: `${place(h * HOUR) * 100}%` }}>{name}</span>)}
        {w > 0 && groups.map((g) => {
          const lead = g.items.find((i) => i.tone === 'threat') ?? g.items.find((i) => i.kind !== 'turn') ?? g.items[0];
          const say = g.items.map((i) => `${i.say}, ${clockTime(i.at)}, in ${span(i.at - t)}`).join('. ');
          return (
            <button key={`${lead.kind}${lead.at}${lead.short}`} class={`tl-item ${lead.tone} k-${lead.kind}`} style={{ left: `${Math.min(g.x, w - 16)}px` }} title={say.replaceAll('. ', '.\n')} aria-label={say} onClick={lead.go}>
              <svg width="26" height="26" viewBox="-14 -14 28 28" aria-hidden="true">
                {lead.kind === 'fleet' ? <><circle r="12.5" class="tl-disc" /><ShipShape ship={lead.ship!} /></>
                  : lead.kind === 'threat' ? <path d="M0 11L-11-8L0-4L11-8Z" class="tl-solid" />
                  : lead.kind === 'turn' ? <path d="M-8.5 4A9.4 9.4 0 1 1 4 8.5M4 8.5L9 5.5M4 8.5L6.5 13" class="tl-open" />
                  : lead.kind === 'contest' ? <path d="M-9-9L9 9M9-9L-9 9M-9 4L-4 9M9 4L4 9" class="tl-open" />
                  : <><circle r="11" class="tl-open" stroke-dasharray="52 18" transform="rotate(-90)" /><circle r="4.5" class="tl-solid" /></>}
              </svg>
              {g.items.length > 1 && <b class="tl-count">{g.items.length}</b>}
              {g.text > 0 && <span class="tl-text" style={{ maxWidth: `${g.text}px` }}>{lead.short}<small>{span(lead.at - t)}</small></span>}
            </button>
          );
        })}
      </div>
    </section>
  );
}
