import { useEffect, useLayoutEffect, useRef, useState } from 'preact/hooks';
import { span } from '../core/format';
import { activeColony, draft, drawer, forecastAt, now, rules, select, selected, view } from '../core/store';
import type { Fleet, Site, Threat } from '../core/types';
import { Icon } from '../ui/bits';
import { ChartEngine } from './engine';
import { captain, occupationProgress, spoken } from './describe';
import { ForecastDock } from './ForecastDock';
import { leadShip, OwnerShape, relationOf, relationTo, ShipShape, SiteShape, TraitShape } from './glyphs';
import { Plate, bridgeLabels } from './Plate';
import { SiteList } from './SiteList';
import { hopsAway, listMode, pointedFleet, preview, scrubbing } from './state';
import './map.css';

/** Teeth all the way round: a contested orbit looks torn, not merely a different colour. */
const torn = Array.from({ length: 48 }, (_, i) => { const a = (i / 48) * 2 * Math.PI, r = i % 2 ? 24 : 29; return `${i ? 'L' : 'M'}${(Math.sin(a) * r).toFixed(1)} ${(-Math.cos(a) * r).toFixed(1)}`; }).join('') + 'Z';

function OrbitMark({ site }: { site: Site }) {
  const o = site.occupation!, rel = relationTo(o.occupierId), contested = o.contestedUntilMs != null;
  const done = occupationProgress(o, now.value) * 100;
  return (
    <g class={`occ live g-${rel} ${contested ? 'contested' : ''}`}>
      {contested ? <path class="occ-torn" d={torn} /> : (
        <>
          <circle class="occ-track" r="26" /><circle class="occ-run" r="26" pathLength={100} stroke-dasharray={`${done.toFixed(2)} 100`} transform="rotate(-90)" />
          <path class="occ-claw" d="M-14-26L-19.5-19.5L-26-14M14-26L19.5-19.5L26-14M-14 26L-19.5 19.5L-26 14M14 26L19.5 19.5L26 14" />
        </>
      )}
      <g transform="translate(-21 -21) scale(.86)"><circle class="occ-seat" r="12.5" /><OwnerShape playerId={o.occupierId} /></g>
    </g>
  );
}

function Moon({ site, support }: { site: Site; support: number }) {
  const v = view.value!, sos = v.alliance?.sos.some((x) => x.siteId === site.id), rally = v.alliance?.rally?.siteId === site.id, ping = v.alliance?.pings.some((x) => x.siteId === site.id);
  return (
    <g data-m={site.id} class={`moon ${selected.value === site.id ? 'picked' : ''}`}>
      {selected.value === site.id && <path class="reticle" d="M-34-22V-34H-22M34-22V-34H22M-34 22V34H-22M34 22V34H22" />}
      {site.occupation && <OrbitMark site={site} />}
      <SiteShape site={site} />
      {site.kind !== 'berth' && <g class="trait-mark" transform={site.kind === 'outpost' ? 'translate(13 -12)' : 'translate(18 -15)'}><circle r="8.6" /><g transform="scale(.92)"><TraitShape trait={site.trait} /></g></g>}
      {support > 0 && <g class="support-mark live" transform="translate(-18 16)"><path d="M-7-7H7V1Q6.5 5.5 0 8Q-6.5 5.5-7 1Z" /><path class="tick" d="M-3-1L-.6 2L3.6-3.6" /></g>}
      {sos ? <g class="call sos live" transform="translate(0 -36)"><path d="M0-9L9.5 7.5H-9.5Z" /><path class="bang" d="M0-3V2M0 5V5.2" /></g>
        : rally || ping ? <g class={`call live ${rally ? 'rally' : ''}`} transform="translate(-3 -38)"><path d="M0 12V-6L11-1.5L0 3" /></g> : null}
    </g>
  );
}

function OrbitClock({ site }: { site: Site }) {
  const o = site.occupation!;
  return <text class="owner clock live" y="14">{o.contestedUntilMs != null ? `contested ${span(o.contestedUntilMs - now.value)}` : o.endsMs != null ? `${o.resting ? 'resting, ' : ''}${span(o.endsMs - now.value)} left` : 'occupied'}</text>;
}
const ownerLine = (s: Site) => (s.occupation ? '88 h 88 m left' : s.access === 'own' ? '' : s.ownerId ? captain(s.ownerId) : s.relay ? 'relay' : '');

function Label({ site }: { site: Site }) {
  const owner = ownerLine(site), rel = relationOf(site);
  return (
    <g data-l={site.id} class={`label l-${rel} ${wide(site) ? 'big' : ''} ${site.kind === 'berth' ? 'faint' : ''}`}>
      <g>
        <text class="name">{site.name}</text>
        {site.occupation ? <OrbitClock site={site} /> : owner && <text class="owner" y="14">{owner}</text>}
        <text class="trait" y={owner ? 29 : 15}>{rules.value!.traits[site.trait]?.label}</text>
      </g>
    </g>
  );
}
const wide = (s: Site) => s.access !== 'none' || !!s.ownerId || s.relay || !!s.occupation;
const rank = (s: Site, home: string, threatened: Set<string>) =>
  s.id === selected.value ? 100 : s.id === home ? 96 : s.access === 'own' ? 94 : s.occupation || threatened.has(s.id) ? 92 : s.access === 'ally' ? 80 : s.ownerId ? 76 : s.relay ? 72 : s.kind === 'settlement' ? 40 : s.kind === 'outpost' ? 30 : 20;

const Left = ({ to }: { to: number }) => <>{to > now.value ? span(to - now.value) : 'arriving'}</>;

function FleetMark({ fleet: f }: { fleet: Fleet }) {
  const rel = relationTo(f.ownerId);
  return (
    <g data-e={`fleet-${f.id}`} class={`fleet f-${rel} ${f.state} ${pointedFleet.value === f.id ? 'pointed' : ''}`} onClick={() => { pointedFleet.value = f.id; drawer.value = 'arrivals'; }}>
      <g><circle class="hull" r="12" /><g transform={f.state === 'returning' ? 'scale(.8)' : 'scale(.92)'}><ShipShape ship={leadShip(f.ships)} /></g></g>
      <text class="eta"><Left to={f.arriveMs} /></text>
    </g>
  );
}
function ThreatMark({ threat: t }: { threat: Threat }) {
  return (
    <g data-e={`fleet-${t.fleetId}`} class={`threat-mark ${pointedFleet.value === t.fleetId ? 'pointed' : ''}`} onClick={() => select(t.targetId)}>
      {t.originId ? <g><path class="wedge" d="M15 0L-8-11.5L-3.5 0L-8 11.5Z" /><path class="echo" d="M-12-10.5L-8 0L-12 10.5M-17-8.5L-13.8 0L-17 8.5" /></g>
        // No course is known, so none is drawn: a signal over the moon, pointing nowhere.
        : <g><path class="wedge" d="M0-13L13 0L0 13L-13 0Z" /><path class="query" d="M-3.4-3.2A3.5 3.5 0 1 1 1.4 .2Q0 .9 0 2.6M0 5.6V6" /></g>}
      <text class="eta"><Left to={t.arriveMs} /></text>
    </g>
  );
}

export function StarChart() {
  const v = view.value!, r = rules.value!;
  const box = useRef<HTMLDivElement>(null), engine = useRef<ChartEngine | null>(null);
  const [focus, setFocus] = useState<string | null>(null);
  const future = forecastAt.value != null, moving = v.fleets.filter((f) => ['outbound', 'returning', 'adrift'].includes(f.state));
  const threatened = new Set(v.threats.map((t) => t.targetId));
  const support = new Map<string, number>();
  for (const f of v.fleets) if (f.state === 'support' || f.state === 'relief') support.set(f.targetId, (support.get(f.targetId) ?? 0) + 1);
  const home = activeColony.value ?? v.me.homeId, stop = selected.value ?? focus ?? home, hops = hopsAway.value;

  useLayoutEffect(() => {
    const e = engine.current = new ChartEngine(box.current!);
    return () => { e.destroy(); engine.current = null; };
  }, []);
  // After every render: hand the engine the new facts and the new elements.
  useLayoutEffect(() => {
    const e = engine.current!;
    e.scrub = scrubbing.value;
    e.bind({
      sites: v.sites.map((s) => ({ id: s.id, ring: s.ring, index: s.index, name: s.name, owner: ownerLine(s), trait: r.traits[s.trait]?.label ?? '', wide: wide(s), rank: rank(s, home, threatened), picked: s.id === selected.value })),
      fleets: moving, threats: v.threats, route: future ? null : preview.value, home, k0: innerWidth <= 760 ? 0.62 : 0.82,
    });
  });
  // Panels open in the same commit, so wait a frame before measuring what they cover.
  useEffect(() => { const s = selected.value; if (!s) return; const f = requestAnimationFrame(() => engine.current?.settleOn([s])); return () => cancelAnimationFrame(f); }, [selected.value]);
  const routeKey = preview.value?.join();
  useEffect(() => { if (!routeKey) return; const f = requestAnimationFrame(() => engine.current?.settleOn(routeKey.split(','))); return () => cancelAnimationFrame(f); }, [routeKey]);

  // A forecast moves every moon, so keep the two the player cares about in sight once they settle.
  const lastAt = useRef<number | null>(null);
  useEffect(() => { if (lastAt.current !== forecastAt.value) engine.current?.settleOn([home, selected.value ?? home]); lastAt.current = forecastAt.value; }, [forecastAt.value]);
  // Composing an order is about the present: put the scrubber away.
  useEffect(() => { if (draft.value) scrubbing.value = false; }, [draft.value]);

  const onKey = (e: KeyboardEvent, id: string) => {
    const dir = ({ ArrowUp: [0, -1], ArrowDown: [0, 1], ArrowLeft: [-1, 0], ArrowRight: [1, 0] } as Record<string, [number, number]>)[e.key];
    if (dir) {
      e.preventDefault();
      const next = engine.current!.neighbour(id, ...dir);
      if (next) { setFocus(next); box.current!.querySelector<SVGGElement>(`[data-site="${next}"]`)?.focus({ preventScroll: true }); engine.current!.reveal(next); }
    } else if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); select(id); }
    else if (e.key === '+' || e.key === '=') engine.current!.zoomBy(1.35);
    else if (e.key === '-') engine.current!.zoomBy(1 / 1.35);
    else if (e.key === 'Home') { e.preventDefault(); goHome(); }
  };
  const goHome = () => { setFocus(home); engine.current!.centreOn(home, Math.max(engine.current!.k, innerWidth <= 760 ? 0.62 : 0.82)); };

  return (
    <div class={`starchart ${future ? 'forecast' : ''} ${listMode.value ? 'as-list' : ''}`}>
      <div class="sky" ref={box}>
        {/* Separate sheets, so moving fleets and ticking clocks never repaint the engraving beneath them. */}
        <svg class="sheet" aria-hidden="true">
          <Plate hours={r.ringPeriodsHours} />
          <g class="bridge-names" aria-hidden="true">{bridgeLabels.map((b) => <g key={b.key} data-bridge data-slot={b.slot} data-r={b.r}><text text-anchor={b.slot % 10 === 0 ? 'start' : 'middle'}>{b.text}</text></g>)}</g>
          <g class="routes live" aria-hidden="true">
            {moving.map((f) => <path key={f.id} data-e={`path-${f.id}`} class={`fpath p-${relationTo(f.ownerId)} ${f.state} ${pointedFleet.value === f.id ? 'pointed' : ''}`} />)}
            {v.threats.filter((t) => t.originId).map((t) => <path key={t.fleetId} data-e={`path-${t.fleetId}`} class="fpath p-threat" />)}
            <path data-e="route-a" class="route-a" /><path data-e="route-b" class="route-b" />
          </g>
        </svg>
        <svg class="sheet over" aria-hidden="true">
          <g>{v.sites.map((s) => <Moon key={s.id} site={s} support={support.get(s.id) ?? 0} />)}</g>
          <g class="labels">{v.sites.map((s) => <Label key={s.id} site={s} />)}</g>
        </svg>
        <svg class="sheet over" aria-hidden="true"><g class="fleets live">{moving.map((f) => <FleetMark key={f.id} fleet={f} />)}{v.threats.map((t) => <ThreatMark key={t.fleetId} threat={t} />)}</g></svg>
        <svg class="sheet over" role="group" aria-label="Orbital chart. Arrow keys move between moons, Enter opens one, plus and minus zoom, Home returns to your colony.">
          {v.sites.map((s) => (
            <g key={s.id} data-m={s.id} data-hit="1" data-site={s.id} class="hit" role="button" tabIndex={s.id === stop ? 0 : -1} aria-pressed={selected.value === s.id}
              aria-label={spoken(s, hops.get(s.id), activeColony.value)} onClick={() => select(s.id)} onKeyDown={(e) => onKey(e, s.id)} onFocus={() => setFocus(s.id)}><circle r="23" /></g>
          ))}
        </svg>
      </div>
      {future && <div class="fw-frame" aria-hidden="true" />}
      {listMode.value && <SiteList />}
      <div class="fw-tools">
        <button aria-pressed={listMode.value} onClick={() => { listMode.value = !listMode.value; }}><Icon name={listMode.value ? 'world' : 'list'} size={20} /><span>{listMode.value ? 'Chart' : 'List'}</span></button>
        <button aria-pressed={scrubbing.value} aria-expanded={scrubbing.value} onClick={() => { scrubbing.value = !scrubbing.value; if (!scrubbing.value) forecastAt.value = null; }}><Icon name="clock" size={20} /><span>Look ahead</span></button>
      </div>
      {!listMode.value && (
        <div class="fw-zoom">
          <button aria-label="Zoom in" onClick={() => engine.current!.zoomBy(1.45)}><Icon name="plus" size={20} /></button>
          <button aria-label="Zoom out" onClick={() => engine.current!.zoomBy(1 / 1.45)}><Icon name="minus" size={20} /></button>
          <button aria-label="Centre on home" title="Centre on home" onClick={goHome}><Icon name="home" size={20} /></button>
        </div>
      )}
      {(scrubbing.value || future) && <ForecastDock />}
    </div>
  );
}
