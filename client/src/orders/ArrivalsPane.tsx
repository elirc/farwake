import type { ComponentChildren } from 'preact';
import { missionNames, num, playerName, ships, siteName } from '../core/format';
import { drawer, select, view } from '../core/store';
import type { Fleet, Threat } from '../core/types';
import { At } from '../map/clock';
import { leadShip, relationTo, ShipGlyph } from '../map/glyphs';
import { pointedFleet } from '../map/state';
import { Countdown, Pane, SiteLink } from '../ui/bits';
import { Recall } from './Recall';
import './orders.css';

const moving = (f: Fleet) => f.state === 'outbound' || f.state === 'returning' || f.state === 'adrift';
const point = (id: string | null) => ({ onMouseEnter: () => { pointedFleet.value = id; }, onMouseLeave: () => { pointedFleet.value = null; } });

export function ArrivalsPane() {
  const v = view.value!, by = (a: Fleet, b: Fleet) => a.arriveMs - b.arriveMs, me = v.me.id;
  const mine = v.fleets.filter((f) => f.ownerId === me).sort(by), allied = v.fleets.filter((f) => f.ownerId !== me).sort(by);
  const threats = [...v.threats].sort((a, b) => a.arriveMs - b.arriveMs);
  const groups: [string, ComponentChildren[]][] = [
    ['Incoming, not friendly', threats.map((t) => <ThreatRow key={t.fleetId} t={t} />)],
    ['Your fleets under way', mine.filter((f) => f.state === 'outbound').map((f) => <Row key={f.id} f={f} />)],
    ['Coming home', mine.filter((f) => f.state === 'returning' || f.state === 'adrift').map((f) => <Row key={f.id} f={f} />)],
    ['Your ships on station', mine.filter((f) => !moving(f)).map((f) => <Row key={f.id} f={f} />)],
    ['Allied fleets', allied.map((f) => <Row key={f.id} f={f} />)],
  ];
  const any = groups.some(([, x]) => x.length);
  return (
    <Pane title="Arrivals" label="Arrivals" side="left" onClose={() => { drawer.value = null; pointedFleet.value = null; }}>
      <div class="arr">
        {!any && <p>No fleets are moving. Choose a moon on the chart and send one, and it will be listed here with its landing time.</p>}
        {groups.filter(([, x]) => x.length).map(([name, rows]) => <section key={name}><h3>{name} <span class="mono dim">{rows.length}</span></h3>{rows}</section>)}
      </div>
    </Pane>
  );
}

function Row({ f }: { f: Fleet }) {
  const own = f.ownerId === view.value!.me.id, port = f.state === 'returning' || f.state === 'adrift' ? f.originId : f.targetId;
  const what = f.state === 'returning' ? <>Home to <SiteLink id={port} /></> : f.state === 'adrift' ? <>Waiting in deep space for a port</> : f.state === 'occupying' ? <>Occupying <SiteLink id={port} /></> : f.state === 'relief' ? <>Contesting <SiteLink id={port} /></> : f.state === 'support' ? <>Stationed at <SiteLink id={port} /></>
    : <>{f.mission === 'reinforce' && f.side === 'occupier' ? 'Reinforce the occupation of' : f.mission === 'conquest' ? 'Conquest of' : f.mission === 'supply' ? 'Supplies for' : missionNames[f.mission]} <SiteLink id={port} /></>;
  return (
    <div class={`arr-row ${relationTo(f.ownerId)} ${pointedFleet.value === f.id ? 'on' : ''}`} data-fleet={f.id} {...point(f.id)}>
      <span class="arr-glyph"><ShipGlyph ship={leadShip(f.ships)} size={26} /></span>
      <div>
        <p class="arr-what">{what}</p>
        <p class="arr-who">{!own && `${playerName(f.ownerId)}: `}{ships(f.ships)}{f.alloy + f.propellant > 0 && `, carrying ${num(f.alloy)} alloy and ${num(f.propellant)} propellant`}</p>
        {moving(f) && <p class="dim">{f.state === 'adrift' ? 'Tries again' : 'Lands'} <At at={f.arriveMs} />{f.state === 'outbound' && `, from ${siteName(f.originId)}`}{f.sosId && ', answering a call for help'}</p>}
      </div>
      <div class="arr-end">{moving(f) && <strong><Countdown to={f.arriveMs} /></strong>}<Recall fleet={f} /></div>
    </div>
  );
}

function ThreatRow({ t }: { t: Threat }) {
  return (
    <div class={`arr-row threat ${pointedFleet.value === t.fleetId ? 'on' : ''}`} data-fleet={t.fleetId} {...point(t.fleetId)}>
      <svg class="arr-glyph" width="26" height="26" viewBox="-13 -13 26 26" aria-hidden="true"><path d="M10 0L-8-9L-4 0L-8 9Z" fill="currentColor" /></svg>
      <div>
        <p class="arr-what">{t.mission ? `${missionNames[t.mission]} on` : 'Unknown ships to'} <SiteLink id={t.targetId} /></p>
        <p class="arr-who">{[t.originId && `from ${siteName(t.originId)}`, t.size].filter(Boolean).join(', ') || 'Origin and size unknown'}</p>
        <p class="dim">Lands <At at={t.arriveMs} /></p>
      </div>
      <div class="arr-end"><strong><Countdown to={t.arriveMs} /></strong><button onClick={() => select(t.targetId)}>Look</button></div>
    </div>
  );
}
