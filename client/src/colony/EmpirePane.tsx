import './colony.css';
import { signal } from '@preact/signals';
import { useState } from 'preact/hooks';
import { num, playerName, ships as shipText, shipNames, span, structureNames } from '../core/format';
import { activeColony, compose, drawer, myColonies, now, rules, select, sites, view } from '../core/store';
import type { Site } from '../core/types';
import { SiteGlyph } from '../map/glyphs';
import { ringNames } from '../map/orbit';
import { Pane, SiteLink } from '../ui/bits';
import { StockGlyph } from './glyphs';
import { SosButton } from '../alliance/AlliancePane';
import { levelsOf, needsOf, rough, slowed, structureMs, type Need } from './stock';

const query = signal('');
const rank = (n: Need[]) => (n.some((x) => x.tone === 'foe') ? 0 : n.some((x) => x.tone === 'threat') ? 1 : 2);

export function EmpirePane() {
  const v = view.value!, me = v.me, all = myColonies.value, q = query.value.trim().toLowerCase();
  const rows = all
    .filter((s) => !q || `${s.name} ${s.id} ${rules.value!.traits[s.trait]?.label}`.toLowerCase().includes(q))
    .map((s) => ({ s, needs: needsOf(s) }))
    .sort((a, b) => rank(a.needs) - rank(b.needs) || b.needs.length - a.needs.length || a.s.name.localeCompare(b.s.name));
  const waiting = rows.filter((r) => r.needs.length), calm = rows.filter((r) => !r.needs.length);
  const taking = v.sites.filter((s) => s.occupation?.occupierId === me.id);
  const rate = (k: 'alloyRate' | 'propellantRate') => num(all.reduce((t, s) => t + s.colony![k], 0));
  return (
    <Pane title="Empire" label="Empire" side="left" tall onClose={() => { drawer.value = null; }}>
      <div class="empire">
        <p class="empire-sum">
          <span><b>{all.length}</b> {all.length === 1 ? 'colony' : 'colonies'}</span>
          <span><b>{me.commandUsed}</b> of <b>{me.commandCapacity}</b> command</span>
          <span title="Every ship you own or have ordered needs a mooring; an anchor needs five. Shipyards provide them."><b>{num(me.mooringsUsed)}</b> of <b>{num(me.moorings)}</b> moorings</span>
          <span><b>{rate('alloyRate')}</b> alloy/h</span><span><b>{rate('propellantRate')}</b> propellant/h</span>
          {me.fuelPercent > 100 && <span>fuel costs <b>+{me.fuelPercent - 100}%</b></span>}
        </p>
        {all.length > 1 && <label><span class="sr">Find a colony by name, place or trait</span><input type="search" placeholder="Find a colony by name, place or trait" value={query.value} onInput={(e) => { query.value = e.currentTarget.value; }} /></label>}
        {!rows.length && <p class="dim">No colony matches “{query.value}”. <button class="link" onClick={() => { query.value = ''; }}>Show all</button></p>}
        <Group title="Needs orders" rows={waiting} />
        <Group title="Working" rows={calm} />
        {taking.length > 0 && (
          <section>
            <h3>Being taken by you</h3>
            {taking.map((s) => <p class="taking" key={s.id}><SiteLink id={s.id} /><span>{s.occupation!.contestedUntilMs != null ? <>contested, decided in <time>{span(s.occupation!.contestedUntilMs - now.value)}</time></> : s.occupation!.endsMs != null ? <>yours in <time>{span(s.occupation!.endsMs - now.value)}</time></> : 'clock stopped'}</span></p>)}
          </section>
        )}
        {all.length === 1 && taking.length === 0 && <p class="dim">You can command {me.commandCapacity} colonies. Take the next one with an anchor: an empty outpost needs {rules.value!.occupationMinutes.outpost} minutes in orbit, a rival's colony {rules.value!.occupationMinutes.player / 60} hours.</p>}
      </div>
    </Pane>
  );
}

function Group({ title, rows }: { title: string; rows: { s: Site; needs: Need[] }[] }) {
  if (!rows.length) return null;
  return (
    <section>
      <h3>{title} <span class="dim mono">{rows.length}</span></h3>
      <div class="empire-head" aria-hidden="true"><span>Colony</span><span>Stores</span><span>Work</span><span>Guard</span></div>
      <ul class="empire-rows">{rows.map((r) => <Row key={r.s.id} {...r} />)}</ul>
    </section>
  );
}

function Row({ s, needs }: { s: Site; needs: Need[] }) {
  const c = s.colony!, active = activeColony.value === s.id, slow = slowed(s), [sending, setSending] = useState(false);
  const b = c.builds[0], y = c.yard[0], frozen = !!s.occupation;
  const others = targets(s);
  return (
    <li class={active ? 'active' : ''} data-colony={s.id}>
      <button class="who" aria-pressed={active} onClick={() => select(s.id)}>
        <SiteGlyph site={s} size={34} />
        <span><strong>{s.name}</strong><small class="dim">{ringNames[s.ring]} ring, {rules.value!.traits[s.trait]?.label.toLowerCase()}{active && <span class="sr">, active</span>}</small></span>
      </button>
      <div class="cell stock">
        {levelsOf(c).map((l) => (
          <span key={l.kind} class={`meter ${l.full ? 'full' : ''}`}>
            <StockGlyph kind={l.kind} size={15} /><span class="sr">{l.kind} </span>
            <span class="mono"><b>{num(l.have)}</b><span class="dim">/{num(l.cap)}</span></span>
            <small class={l.full ? 'threat' : 'dim'}>{l.full ? 'full' : l.fullInMs != null ? <time>{rough(l.fullInMs)}</time> : ''}</small>
            <i class="fill" aria-hidden="true"><i style={{ width: `${Math.min(100, (l.have / l.cap) * 100)}%` }} /></i>
          </span>
        ))}
        {slow && <small class="threat">{slow.share}: {slow.why}</small>}
      </div>
      <div class="cell work">
        <Work idle="Nothing building" what={b && `${structureNames[b.structure]} ${b.toLevel}`} due={b?.dueMs} left={b?.remainingMs ?? 0} whole={b ? Math.max(b.remainingMs, structureMs(c, b.structure, b.toLevel)) : 1} more={c.builds.length - 1} frozen={frozen} />
        <Work idle="Yard idle" what={y && `${y.count} ${shipNames[y.ship]?.[y.count === 1 ? 0 : 1]}`} due={y?.dueMs} left={y?.remainingMs ?? 0} whole={c.ships?.find((x) => x.ship === y?.ship)?.ms ?? 1} more={c.yard.length - 1} frozen={frozen} />
      </div>
      <div class="cell guard" title={shipText(c.garrison)}><b class={c.guard === 0 ? 'threat' : ''}>{num(c.guard)}</b><small class="dim slim">guard</small></div>
      <div class="foot">
        <ul class="needs">{needs.map((n) => <li key={n.text} class={n.tone === 'plain' ? '' : n.tone}>{n.text}</li>)}</ul>
        {needs.some((n) => n.tone === 'foe' || n.help) && <SosButton siteId={s.id} />}
        {others.length > 0 && !frozen && <button class="quiet send" aria-expanded={sending} onClick={() => setSending(!sending)}>Send supplies</button>}
      </div>
      {sending && !frozen && <Send from={s} to={others} done={() => setSending(false)} />}
    </li>
  );
}

function Work({ idle, what, due, left, whole, more, frozen }: { idle: string; what?: string; due?: number; left: number; whole: number; more: number; frozen: boolean }) {
  if (!what) return <span class="job idle">{idle}</span>;
  const t = due != null ? due - now.value : left;
  return <span class="job"><span>{what}{more > 0 && <span class="dim"> +{more}</span>}</span><small class={frozen ? 'foe' : 'dim'}>{frozen ? 'frozen' : <time>{span(t)}</time>}</small><i class="fill" aria-hidden="true"><i style={{ width: `${Math.max(0, Math.min(100, 100 - (t / Math.max(whole, left)) * 100))}%` }} /></i></span>;
}

/** Where a convoy may go: any other open colony of yours or an ally's. Your emptiest first. */
const targets = (from: Site) => [...sites.value.values()].filter((s) => s.id !== from.id && s.access !== 'none' && s.colony && !s.occupation)
  .sort((a, b) => Number(a.access === 'ally') - Number(b.access === 'ally') || a.colony!.alloy / a.colony!.cap - b.colony!.alloy / b.colony!.cap);

function Send({ from, to, done }: { from: Site; to: Site[]; done: () => void }) {
  const [id, setId] = useState(to[0].id);
  const haulers = from.colony!.garrison.hauler ?? 0, target = to.find((s) => s.id === id) ?? to[0];
  return (
    <form class="send-to" onSubmit={(e) => { e.preventDefault(); done(); compose({ originId: from.id, targetId: target.id, mission: 'supply' }); }}>
      <label><span>From {from.name} to</span>
        <select value={target.id} onChange={(e) => setId(e.currentTarget.value)}>
          {to.map((s) => { const [a, p] = levelsOf(s.colony!); return <option key={s.id} value={s.id}>{s.name}{s.access === 'ally' ? ` (${playerName(s.ownerId)})` : ''}: {num(a.have)} alloy, {num(p.have)} propellant of {num(a.cap)}</option>; })}
        </select>
      </label>
      <button class="primary">Load the convoy</button>
      {!haulers && <p class="threat">No haulers at {from.name}. Raiders can carry a little; build a hauler for {num(rules.value!.ships.hauler.hold)} a trip.</p>}
    </form>
  );
}
