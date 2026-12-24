import type { ComponentChildren } from 'preact';
import { ago, num, playerName, ships, siteName, span, structureNames, total } from '../core/format';
import { activeColony, compose, drawer, forecastAt, myColonies, now, order, players, rules, select, selected, sites, view } from '../core/store';
import type { Fleet, Mission, Side, Site } from '../core/types';
import { ColonyPanel } from '../colony/ColonyPanel';
import { Countdown, Pane, SiteLink } from '../ui/bits';
import { canDo } from '../orders/missions';
import { Recall } from '../orders/Recall';
import { At } from './clock';
import { captain, kindText, occupationProgress } from './describe';
import { leadShip, OwnerMark, relationTo, ShipGlyph, SiteGlyph, TraitGlyph } from './glyphs';
import { ringNames } from './orbit';
import { hopsAway } from './state';
import './inspector.css';

export function Inspector() {
  const s = sites.value.get(selected.value ?? '');
  if (!s) return null;
  const v = view.value!, trait = rules.value!.traits[s.trait], from = activeColony.value, hops = hopsAway.value.get(s.id), at = forecastAt.value;
  const owner = s.ownerId ? players.value.get(s.ownerId) : undefined;
  return (
    <Pane title={s.name} label={s.name} side="right" onClose={() => select(null)}>
      <div class="insp">
        <div class="insp-head">
          <SiteGlyph site={s} size={64} />
          <div>
            <p class="insp-kind">{kindText(s)}, {ringNames[s.ring].toLowerCase()} ring</p>
            {owner && s.access !== 'own' && <p class="insp-owner"><OwnerMark playerId={s.ownerId} /> {captain(s.ownerId)}{(owner.rival || owner.bot) && <span class="dim"> {owner.bot ? 'bot' : 'server-run'}</span>}</p>}
            {from && from !== s.id && hops != null && <p class="dim">{hops} {hops === 1 ? 'hop' : 'hops'} from {siteName(from)}{at == null ? ' now' : <strong class="threat"> in the forecast</strong>}</p>}
            {s.kind !== 'berth' && trait && <p class="insp-trait"><TraitGlyph trait={s.trait} /> {trait.label}: {trait.blurb.replace(/^[A-Z](?=[a-z])/, (c) => c.toLowerCase())}</p>}
          </div>
        </div>
        <Standing site={s} />
        {s.occupation && <Occupied site={s} />}
        <Threats site={s} />
        <Presence site={s} />
        {s.occupation && <Actions site={s} />}
        {s.access === 'none' && s.kind !== 'berth' && (s.intel || !s.occupation?.forces) && <Photograph site={s} />}
        {!s.occupation && <Actions site={s} />}
        {s.colony && <><hr /><ColonyPanel site={s} /></>}
        {s.access === 'ally' && <p class="dim">You see this live because {playerName(s.ownerId)} is your ally. {playerName(s.ownerId)} gives the orders here.</p>}
        {v.alliance?.pings.filter((p) => p.siteId === s.id).map((p) => <p key={p.id} class="ally">{playerName(p.byId)} marked this {ago(now.value - p.atMs)}: {p.note || p.kind}</p>)}
      </div>
    </Pane>
  );
}

/** Facts that change what may be done here: relay, protection, last colony, rest hours, grace. */
function Standing({ site: s }: { site: Site }) {
  const v = view.value!, r = rules.value!, lines: ComponentChildren[] = [], owner = s.ownerId ? players.value.get(s.ownerId) : undefined;
  if (s.relay) lines.push(<>One of the three relays. Whoever holds all three for {r.victoryHours} hours, alone or as an alliance, wins.</>);
  if (s.kind === 'berth') lines.push(<>Held for a captain who has not joined yet. Nobody can send a fleet here until they do.</>);
  if (owner?.protected && s.access === 'none') lines.push(<>{owner.name} is under newcomer protection. No raids or conquests, but you may scout.</>);
  if (s.lastColony && s.access === 'none') lines.push(<>This is {owner?.name}'s last colony. It can be raided, never taken.</>);
  if (s.lastColony && s.access === 'own') lines.push(<>Your last colony outside the relays can be raided but never taken from you.</>);
  if (v.restWindows && owner?.restStartHour != null && s.access !== 'own') {
    const d = new Date(); d.setUTCHours(owner.restStartHour, 0, 0, 0);
    const e = new Date(+d + r.restHours * 3_600_000), hm = (x: Date) => x.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
    lines.push(<>{owner.name} rests from {hm(d)} to {hm(e)} your time. An occupation makes no progress in those hours.</>);
  }
  return lines.length ? <ul class="insp-facts">{lines.map((l, i) => <li key={i}>{l}</li>)}</ul> : null;
}

function Occupied({ site: s }: { site: Site }) {
  const o = s.occupation!, t = now.value, rel = relationTo(o.occupierId), friend = rel === 'own' || rel === 'ally', p = occupationProgress(o, t);
  const contested = o.contestedUntilMs != null, need = span(o.requiredMs).replace(' 00 m', '').replace(' 00 s', '');
  const mine = o.forces?.filter((f) => f.ownerId === view.value!.me.id) ?? [], me = view.value!.me.id;
  return (
    <section class={`insp-occ ${contested ? 'contested' : ''}`} aria-label="Occupation">
      <h3><OwnerMark playerId={o.occupierId} /> {contested ? 'Contested orbit' : `Occupied by ${o.occupierId === me ? 'you' : playerName(o.occupierId)}`}</h3>
      <div class="insp-bar" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.floor(p * 100)} aria-label="Occupation progress"><i style={{ width: `${p * 100}%` }} /></div>
      {contested
        ? <p>Relief and occupiers are locked together. The battle is decided in <Countdown to={o.contestedUntilMs!} />, and until then the clock stands still and nobody there can leave. Every ship that arrives in time counts.</p>
        : o.endsMs != null && <p>{s.ownerId && s.access !== 'own' && !friend ? 'Changes hands' : friend ? `Becomes ${o.occupierId === me ? 'yours' : `${playerName(o.occupierId)}'s`}` : 'Will be lost'} in <strong class="mono">{span(o.endsMs - t)}</strong>, at <At at={o.endsMs} />, after {need} of control.{o.resting && ' The clock is stopped while the owner rests.'}</p>}
      {o.guard != null && <p class="dim">Holding the orbit with guard {num(o.guard)}: {ships((o.forces ?? []).reduce<Record<string, number>>((n, f) => { for (const [k, x] of Object.entries(f.ships)) n[k] = (n[k] ?? 0) + x; return n; }, {}))}.</p>}
      {mine.length > 0 && !contested && <Withdraw fleets={mine} />}
    </section>
  );
}
function Withdraw({ fleets }: { fleets: Fleet[] }) {
  return <>{fleets.map((f) => <Recall key={f.id} fleet={f} named={fleets.length > 1} />)}</>;
}

function Threats({ site: s }: { site: Site }) {
  const list = view.value!.threats.filter((t) => t.targetId === s.id);
  if (!list.length) return null;
  return (
    <section class="insp-threats">
      {list.map((t) => <p key={t.fleetId}><strong class="threat">Unknown fleet in <Countdown to={t.arriveMs} /></strong>{t.originId && <> from <SiteLink id={t.originId} /></>}{t.size && `, ${t.size}`}{t.mission && `, on a ${t.mission}`}. <span class="dim">Lands <At at={t.arriveMs} /></span></p>)}
    </section>
  );
}

/** Own and allied ships bound for or stationed at this place. */
function Presence({ site: s }: { site: Site }) {
  const list = view.value!.fleets.filter((f) => f.targetId === s.id && (f.state === 'outbound' || f.state === 'support' || f.state === 'relief')).sort((a, b) => a.arriveMs - b.arriveMs);
  if (!list.length) return null;
  return (
    <section class="insp-here">
      <h3>Friendly ships</h3>
      {list.map((f) => (
        <div key={f.id} class="insp-fleet">
          <span class={relationTo(f.ownerId)}><ShipGlyph ship={leadShip(f.ships)} size={22} /></span>
          <p>{ships(f.ships)} <span class="dim">{relationTo(f.ownerId) === 'own' ? 'yours' : playerName(f.ownerId)}, {f.state === 'outbound' ? <>lands in <Countdown to={f.arriveMs} /></> : f.state === 'relief' ? 'fighting for the orbit' : 'on station'}</span></p>
          <Recall fleet={f} />
        </div>
      ))}
    </section>
  );
}

function Photograph({ site: s }: { site: Site }) {
  const i = s.intel;
  if (!i) return s.kind === 'outpost'
    ? <p>Nobody has settled here. An anchor ship can found a colony after {rules.value!.occupationMinutes.outpost} minutes in orbit.</p>
    : <p class="insp-none"><strong>No photograph.</strong> Nobody on your side has seen what is here.</p>;
  const age = now.value - i.atMs, stale = age > 6 * 3_600_000;
  if (s.kind === 'outpost' && !total(i.ships)) return <p>Photographed {ago(age)}: nobody has settled here. An anchor ship can found a colony after {rules.value!.occupationMinutes.outpost} minutes in orbit.</p>;
  return (
    <section class="insp-photo" aria-label="Intelligence">
      <h3>Photographed {ago(age)}{stale && <span class="threat"> (old)</span>}</h3>
      <p class="dim">By {i.byId === view.value!.me.id ? 'your scouts' : `${playerName(i.byId)}'s scouts`}, <At at={i.atMs} />{i.ownerId !== s.ownerId && `. It belonged to ${playerName(i.ownerId)} then`}</p>
      <div class="insp-ships">{Object.entries(i.ships).filter(([, n]) => n > 0).map(([k, n]) => <span key={k} title={k}><ShipGlyph ship={k} size={20} /> <b class="mono">{n}</b> <small>{k}{n === 1 ? '' : 's'}</small></span>)}{!total(i.ships) && <span>No ships in port</span>}</div>
      <dl class="insp-dl"><dt>Guard</dt><dd>{num(i.guard)}</dd><dt>In store</dt><dd>{num(i.alloy)} alloy, {num(i.propellant)} propellant</dd></dl>
      <details><summary>Structures then</summary><dl class="insp-dl">{Object.entries(i.levels).map(([k, n]) => <><dt>{structureNames[k] ?? k}</dt><dd>{n}</dd></>)}</dl></details>
    </section>
  );
}

function Actions({ site: s }: { site: Site }) {
  const v = view.value!, o = s.occupation, friendHolds = !!o && relationTo(o.occupierId) !== 'foe', future = forecastAt.value != null;
  const others = myColonies.value.filter((x) => x.id !== s.id);
  if (s.kind === 'berth') return null;
  const open = (mission?: Mission, side?: Side) => compose({ targetId: s.id, mission, side });
  const can = (m: Mission) => canDo(m, s).why;
  let main: { label: string; mission?: Mission; side?: Side; why?: string }, more: { label: string; mission: Mission; side?: Side; why?: string }[] = [];
  if (friendHolds) main = { label: 'Reinforce the occupation', mission: 'reinforce', side: 'occupier' };
  else if (s.access !== 'none' && o) main = { label: 'Send relief', mission: 'reinforce', side: 'owner', why: others.length ? undefined : 'You have no other colony to send from.' };
  else if (s.access !== 'none') { main = { label: s.access === 'own' ? 'Bring ships here' : 'Send support', mission: 'reinforce', side: 'owner', why: others.length || s.access === 'ally' ? undefined : 'You have no other colony to send from.' }; more = [{ label: 'Send supplies', mission: 'supply', why: main.why ?? can('supply') }]; }
  else { main = { label: 'Send a fleet here' }; more = [{ label: 'Scout it', mission: 'scout', why: can('scout') }]; }
  const asked = v.alliance?.sos.some((x) => x.siteId === s.id);
  const needy = v.alliance && !asked && ((s.access === 'own' && (o || v.threats.some((t) => t.targetId === s.id))) || o?.occupierId === v.me.id);
  return (
    <section class="insp-acts">
      {s.access === 'own' && !o && <p>Orders leave from here. Choose a destination on the chart{others.length ? ', or move ships and stock in' : ''}.</p>}
      {(s.access !== 'own' || others.length > 0) && (
        <div class="row wrap">
          <button class={s.access === 'own' && !o ? '' : 'primary'} data-action="send" disabled={!!main.why} onClick={() => open(main.mission, main.side)}>{main.label}</button>
          {more.map((m) => <button key={m.label} disabled={!!m.why} onClick={() => open(m.mission, m.side)}>{m.label}</button>)}
        </div>
      )}
      {[main, ...more].filter((x) => x.why && (s.access !== 'own' || others.length > 0)).map((x) => <p key={x.label} class="dim">{x.label}: {x.why}</p>)}
      {future && s.access !== 'own' && <p class="threat">You are looking at a forecast. An order from here leaves now, on today's lanes.</p>}
      {needy && <button onClick={async () => { if ((await order('sos.raise', { siteId: s.id, note: '' })).ok) drawer.value = 'alliance'; }}>Ask your allies for help here</button>}
      {asked && <p class="ally">Your alliance has been asked for help here. <button class="link" onClick={() => { drawer.value = 'alliance'; }}>See who is coming</button></p>}
    </section>
  );
}
