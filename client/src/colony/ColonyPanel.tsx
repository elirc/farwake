import './colony.css';
import { signal } from '@preact/signals';
import { useId } from 'preact/hooks';
import { num, playerName, ships as shipText, shipNames, span, structureNames, total } from '../core/format';
import { now, order, rules, view } from '../core/store';
import type { Fleet, Site, Upgrade, YardOption } from '../core/types';
import { ShipGlyph } from '../map/glyphs';
import { Icon } from '../ui/bits';
import { StockGlyph, StructureGlyph } from './glyphs';
import { Who } from './marks';
import { affordable, balance, blockOf, length, levelsOf, minutes, rough, slowed, structureMs, sumOf, type Block } from './stock';

const name = (ship: string, n = 1) => shipNames[ship]?.[n === 1 ? 0 : 1] ?? ship;
const upper = (s: string) => s[0].toUpperCase() + s.slice(1);

/** Everything about running one colony. Read-only when it belongs to an ally. The inspector around it says whose it is, who is coming and who holds the orbit. */
export function ColonyPanel({ site }: { site: Site }) {
  const c = site.colony!, own = site.access === 'own';
  return (
    <div class="colony">
      <State site={site} />
      <Stores site={site} />
      {own && (
        <nav class="colony-jump" aria-label="Parts of this colony">
          {[['structures', 'Structures'], ['ships', 'Shipyard'], ['garrison', 'Garrison']].map(([k, label]) => <button class="quiet" key={k} onClick={(e) => jump(e.currentTarget, k)}>{label}</button>)}
        </nav>
      )}
      <section data-part="structures">
        <h3>Structures</h3>
        <BuildQueue site={site} />
        {own ? <ul class="lines">{c.upgrades!.map((u) => <Structure key={u.structure} site={site} u={u} />)}</ul>
          : <ul class="lines short">{Object.entries(structureNames).map(([k, label]) => <li key={k}><StructureGlyph structure={k} size={22} /><span>{label}</span><b class="mono">{c.levels[k] ?? 0}</b></li>)}</ul>}
      </section>
      <section data-part="ships">
        <h3>Shipyard</h3>
        <YardQueue site={site} />
        {own && <ul class="lines">{c.ships!.map((y) => <ShipLine key={y.ship} site={site} y={y} />)}</ul>}
      </section>
      <Garrison site={site} />
    </div>
  );
}

/** Scrolls the panel itself. scrollIntoView would also push the whole game frame. */
function jump(from: HTMLElement, part: string) {
  const body = from.closest<HTMLElement>('.body'), to = body?.querySelector<HTMLElement>(`[data-part="${part}"]`);
  if (!body || !to) return;
  body.scrollTo({ top: body.scrollTop + to.getBoundingClientRect().top - body.getBoundingClientRect().top - 54, behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
}

// ---- What is happening to the colony as a whole ----

function State({ site }: { site: Site }) {
  const c = site.colony!, o = site.occupation, b = balance(), t = now.value;
  const waiting = view.value!.fleets.filter((f) => f.targetId === site.id && f.state === 'relief').reduce((n, f) => n + Object.entries(f.ships).reduce((m, [k, x]) => m + rules.value!.ships[k].strike * x, 0), 0);
  const half = (p: number) => (p === 50 ? 'half' : `${p}%`);
  return (
    <>
      {o && (
        <section class="plight foe-rule">
          <h3>While it is occupied</h3>
          <dl>
            <dt>Frozen</dt><dd>Building, the shipyard and every launch. Paid work keeps the time it has left.</dd>
            <dt>Running</dt><dd>Mine and refinery at {half(b.occupationProductionPercent)} rate, into the store here. Whoever owns the colony at the end keeps the stock.</dd>
            {o.guard != null && <><dt>To break it</dt><dd>{o.contestedUntilMs != null ? <>One battle decides it in {span(o.contestedUntilMs - t)}. The relief there has <b>{num(waiting)} strike</b> against {num(o.guard)} guard{waiting > o.guard ? ', which wins as it stands' : <>: <b>{num(o.guard + 1 - waiting)} more</b> is needed</>}.</> : <>Relief with more than <b>{num(o.guard)} strike</b>, before the clock runs out.</>}</dd></>}
          </dl>
        </section>
      )}
      {c.unrestUntilMs != null && <p class="plight threat-rule"><b class="threat">Unrest</b> for <time>{span(c.unrestUntilMs - t)}</time>. Mine and refinery run at {half(b.unrestProductionPercent)} rate until it settles. Building and launching are not affected.</p>}
      {c.graceUntilMs != null && c.graceUntilMs > t && <p class="plight"><b>Newly taken.</b> Nobody can start a conquest here for <time>{span(c.graceUntilMs - t)}</time>. Raids are still possible.</p>}
    </>
  );
}

/** An own colony's stock is already in the top bar, so here it only speaks up when something is wrong. An ally's is shown in full. */
function Stores({ site }: { site: Site }) {
  const c = site.colony!, slow = slowed(site), ls = levelsOf(c), own = site.access === 'own', lost = ls.filter((l) => l.full);
  if (own && !lost.length && !slow) return null;
  return (
    <section class="stores" aria-label="Stores">
      {!own && ls.map((l) => (
        <div key={l.kind} class={`meter ${l.full ? 'full' : ''}`}>
          <StockGlyph kind={l.kind} />
          <span>{upper(l.kind)}</span>
          <span class="mono"><b>{num(l.have)}</b> / {num(l.cap)}</span>
          <span class={`mono ${l.full ? 'threat' : 'dim'}`}>{l.full ? 'full' : `+${num(l.rate)}/h`}</span>
          <i class="fill" aria-hidden="true"><i style={{ width: `${Math.min(100, (l.have / l.cap) * 100)}%` }} /></i>
        </div>
      ))}
      {lost.length > 0 && <p class={own ? 'plight threat-rule' : ''}><b class="threat">{lost.length === 2 ? 'Both stores are full.' : `The ${lost[0].kind} store is full.`}</b> {lost.map((l) => `${num(l.rate)} ${l.kind}`).join(' and ')} an hour is being thrown away.{own && ' Spend it, send it, or raise the depot.'}</p>}
      {slow && own && <p class="dim">The output figures below include the {slow.share.toLowerCase()}.</p>}
    </section>
  );
}

// ---- Queues ----

function BuildQueue({ site }: { site: Site }) {
  const c = site.colony!, max = rules.value!.maxQueue;
  let at = c.builds[0]?.dueMs ?? now.value;
  if (!c.builds.length) return <p class="idle">Nothing is being built.</p>;
  return (
    <ol class="queue" aria-label={`Construction queue, ${c.builds.length} of ${max}`}>
      {c.builds.map((b, i) => {
        if (i) at += b.remainingMs;
        return <Job key={b.id} title={`${structureNames[b.structure]} to level ${b.toLevel}`} first={i === 0} dueMs={b.dueMs} doneMs={at} leftMs={b.remainingMs} wholeMs={Math.max(b.remainingMs, structureMs(c, b.structure, b.toLevel))} frozen={!!site.occupation} />;
      })}
    </ol>
  );
}

function YardQueue({ site }: { site: Site }) {
  const c = site.colony!;
  const each = (ship: string, left: number) => c.ships?.find((y) => y.ship === ship)?.ms ?? left;
  let at = now.value;
  if (!c.yard.length) return <p class="idle">The slipways are empty.</p>;
  return (
    <ol class="queue" aria-label={`Shipyard queue, ${c.yard.length} of ${rules.value!.maxQueue}`}>
      {c.yard.map((y, i) => {
        const one = each(y.ship, y.remainingMs);
        at = (i ? at + one : y.dueMs ?? at + y.remainingMs) + (y.count - 1) * one;
        return <Job key={y.id} title={`${y.count} ${name(y.ship, y.count)}`} first={i === 0} dueMs={y.dueMs} doneMs={at} leftMs={y.remainingMs} wholeMs={Math.max(one, y.remainingMs)} frozen={!!site.occupation} many={y.count > 1} />;
      })}
    </ol>
  );
}

function Job({ title, first, dueMs, doneMs, leftMs, wholeMs, frozen, many }: { title: string; first: boolean; dueMs?: number; doneMs: number; leftMs: number; wholeMs: number; frozen: boolean; many?: boolean }) {
  const left = dueMs != null ? Math.max(0, dueMs - now.value) : leftMs;
  return (
    <li class={first ? 'working' : ''}>
      <span>{title}</span>
      <span>{frozen ? <span class="foe">frozen, <time>{span(left)}</time> left</span> : first ? <>{many && 'next in '}<time>{span(left)}</time></> : <span class="dim">done in <time>{rough(doneMs - now.value)}</time></span>}</span>
      {first && many && !frozen && <span class="dim all">all in <time>{rough(doneMs - now.value)}</time></span>}
      {first && <i class="fill" aria-hidden="true"><i style={{ width: `${Math.min(100, 100 - (left / wholeMs) * 100)}%` }} /></i>}
    </li>
  );
}

// ---- Structures ----

/** Sets "holds 4000, 400 safe" against "holds 6000, 600 safe" and shows only what moves. */
function Change({ before, after }: { before: string; after: string }) {
  const b = before.split(', '), a = after.split(', ');
  const show = (w: string) => w.replace(/\d{4,}/g, (n) => num(Number(n)));
  return (
    <>{a.map((clause, i) => {
      const sep = i ? ', ' : '';
      if (b[i] === clause) return <span key={i}>{sep}{show(clause)}</span>;
      if (b[i] == null) return <span key={i}>{sep}<b class="good">adds: {show(clause.replace(/^builds /, ''))}</b></span>;
      const x = b[i].split(' '), y = clause.split(' ');
      if (x.length !== y.length) return <span key={i}>{sep}{show(b[i])} <span class="to">→</span> <b>{show(clause)}</b></span>;
      return <span key={i}>{sep}{y.map((w, j) => <span key={j}>{j ? ' ' : ''}{x[j] === w ? show(w) : <><span class="mono">{show(x[j])}</span> <span class="to" aria-label="to">→</span> <b class="mono">{show(w)}</b></>}</span>)}</span>;
    })}</>
  );
}

const Cost = ({ alloy, propellant, ms, each }: { alloy: number; propellant: number; ms: number; each?: boolean }) => (
  <span class="cost"><span><StockGlyph kind="alloy" size={15} /><span class="mono">{num(alloy)}</span><span class="sr"> alloy</span></span><span><StockGlyph kind="propellant" size={15} /><span class="mono">{num(propellant)}</span><span class="sr"> propellant</span></span><span><Icon name="clock" size={14} /><time>{span(ms)}</time>{each && ' each'}</span></span>
);
const Why = ({ id, block }: { id: string; block: Block }) => (
  <p id={id} class="why">{block.text}{block.waitMs != null && Number.isFinite(block.waitMs) && <span class="dim">, ready in {rough(block.waitMs)}</span>}</p>
);

function Structure({ site, u }: { site: Site; u: Upgrade }) {
  const c = site.colony!, id = useId(), top = u.nextLevel >= rules.value!.maxLevel && u.ms === 0;
  const queued = c.builds.filter((b) => b.structure === u.structure).length;
  const block = top ? null : blockOf(c, u);
  return (
    <li class={block ? 'blocked' : ''}>
      <StructureGlyph structure={u.structure} size={32} />
      <div class="what">
        <h4>{structureNames[u.structure]} <span class="mono">{u.level}</span>{queued > 0 && <small class="dim"> {u.level + queued} queued</small>}</h4>
        <p>{top ? <>{u.before}. Highest level.</> : <Change before={u.before} after={u.after} />}</p>
        {!top && <Cost alloy={u.alloy} propellant={u.propellant} ms={u.ms} />}
        {block && <Why id={id} block={block} />}
      </div>
      {!top && <button data-build={u.structure} disabled={!!block} aria-describedby={block ? id : undefined} onClick={() => void order('build.enqueue', { siteId: site.id, structure: u.structure })}><span class="sr">Raise {structureNames[u.structure]} </span>To {u.nextLevel}</button>}
    </li>
  );
}

// ---- Ships ----

const role: Record<string, string> = {
  scout: 'Sees what is there. Cannot fight.', interceptor: 'Holds ground. The best guard for its price.', raider: 'Breaks garrisons and carries loot home.', hauler: 'Carries supplies between friends. Cannot attack.',
};
/** Which ship has its quantity line open, and how many were asked for. Kept outside the panel so the clock does not reset it. */
const many = signal<{ key: string; n: number } | null>(null);

function ShipLine({ site, y }: { site: Site; y: YardOption }) {
  const c = site.colony!, spec = rules.value!.ships[y.ship], occ = rules.value!.occupationMinutes, id = useId();
  const key = `${site.id}/${y.ship}`, open = many.value?.key === key, block = blockOf(c, y), can = affordable(c, y);
  return (
    <li class={block ? 'blocked' : ''}>
      <ShipGlyph ship={y.ship} size={32} />
      <div class="what">
        <h4>{upper(name(y.ship))}{c.garrison[y.ship] ? <small class="dim"> {c.garrison[y.ship]} here</small> : null}</h4>
        {y.ship === 'anchor'
          ? <p><b>The way to conquer.</b> Win a battle with an anchor still alive and it holds the orbit. After {minutes(occ.player)} ({minutes(occ.neutral)} for an independent colony) the place is yours, and one anchor is spent.</p>
          : <p>{role[y.ship]}</p>}
        <dl class="stats">{([['strike', spec.strike], ['guard', spec.guard], ['hold', spec.hold], ['min/hop', spec.minutesPerHop]] as [string, number][]).filter(([, n]) => n > 0).map(([k, n]) => <div key={k}><dt>{k}</dt><dd>{n}</dd></div>)}</dl>
        <Cost alloy={y.alloy} propellant={y.propellant} ms={y.ms} each />
        {block && <Why id={id} block={block} />}
      </div>
      <div class="acts">
        <button data-ship={y.ship} disabled={!!block} aria-describedby={block ? id : undefined} onClick={() => void order('ship.enqueue', { siteId: site.id, ship: y.ship, count: 1 })}>Build 1<span class="sr"> {name(y.ship)}</span></button>
        {(can > 1 || open) && <button class="quiet" aria-expanded={open} onClick={() => { many.value = open ? null : { key, n: Math.min(5, can) }; }}>{open ? 'Close' : 'Several'}<span class="sr"> {name(y.ship, 2)}</span></button>}
      </div>
      {open && <Several site={site} y={y} can={can} />}
    </li>
  );
}

function Several({ site, y, can }: { site: Site; y: YardOption; can: number }) {
  const c = site.colony!, spec = rules.value!.ships[y.ship], top = balance().maxShipBatch, n = many.value!.n, id = useId();
  const set = (x: number) => { many.value = { key: many.value!.key, n: Math.max(1, Math.min(top, Math.floor(x) || 1)) }; };
  const room = y.room;
  const block = n > room ? { text: `Your colonies have moorings for ${room} more ${name(y.ship, room)}. Raise a shipyard, or take another colony.` } : blockOf(c, y, n);
  const brings = [spec.strike && `${n * spec.strike} strike`, spec.guard && `${n * spec.guard} guard`, spec.hold && `${num(n * spec.hold)} hold`].filter(Boolean).join(', ');
  return (
    <form class="several" onSubmit={async (e) => { e.preventDefault(); if (!block && (await order('ship.enqueue', { siteId: site.id, ship: y.ship, count: n })).ok) many.value = null; }}>
      <div class="stepper">
        <button type="button" aria-label="One fewer" disabled={n <= 1} onClick={() => set(n - 1)}><Icon name="minus" size={18} /></button>
        <input type="number" inputMode="numeric" min={1} max={top} value={n} aria-label={`How many ${name(y.ship, 2)}`} onInput={(e) => set(Number(e.currentTarget.value))} onFocus={(e) => e.currentTarget.select()} />
        <button type="button" aria-label="One more" disabled={n >= top} onClick={() => set(n + 1)}><Icon name="plus" size={18} /></button>
        <button type="button" class="quiet" disabled={can < 1 || n === can} onClick={() => set(can)}>Most: {can}</button>
      </div>
      <p>{brings && <>{brings}. </>}<Cost alloy={y.alloy * n} propellant={y.propellant * n} ms={y.ms * n} /></p>
      {block && <Why id={id} block={block} />}
      <button class="primary" disabled={!!block} aria-describedby={block ? id : undefined}>Order {n} {name(y.ship, n)}</button>
    </form>
  );
}

// ---- Garrison ----

function Garrison({ site }: { site: Site }) {
  const c = site.colony!, v = view.value!, b = balance(), own = site.access === 'own';
  const support = v.fleets.filter((f) => f.targetId === site.id && f.state === 'support');
  const base = sumOf(c.garrison, 'guard') + support.reduce((t, f) => t + sumOf(f.ships, 'guard'), 0);
  const spire = (c.levels.spire ?? 0) * b.spireGuardPercentPerLevel, rock = c.guardPercent - spire;
  return (
    <section data-part="garrison">
      <h3 class="spread"><span>Garrison</span><span>{num(c.guard)} guard</span></h3>
      {total(c.garrison) === 0 && !support.length ? <p class="threat">Nobody is home. Any raid will get through.</p> : (
        <table class="muster">
          <thead><tr><th scope="col">Ships</th><th scope="col">Each</th><th scope="col">Guard</th></tr></thead>
          <tbody>
            {Object.entries(c.garrison).map(([k, n]) => <tr key={k}><th scope="row"><ShipGlyph ship={k} size={18} /> {n} {name(k, n)}</th><td>× {rules.value!.ships[k].guard}</td><td>{num(n * rules.value!.ships[k].guard)}</td></tr>)}
            {support.map((f) => <Support key={f.id} f={f} />)}
          </tbody>
          <tfoot>
            <tr><th scope="row" colSpan={2}>Command spire {c.levels.spire ?? 0}: +{spire}%{rock > 0 && `, ${b.traits[site.trait].label.toLowerCase()}: +${rock}%`}</th><td>+{num(c.guard - base)}</td></tr>
            <tr class="muster-total"><th scope="row" colSpan={2}>An attacker needs more than</th><td>{num(c.guard)}</td></tr>
          </tfoot>
        </table>
      )}
      {site.occupation && <p class="foe">The garrison was beaten when the occupation began. The bonus does not help relief.</p>}
      <p class="dim">Sensors warn {own ? 'you' : playerName(site.ownerId)} {length(c.sensorMinutes * 60_000)} before a hostile fleet arrives. Raiders cannot touch the last {num(c.reserve)} of each store.</p>
    </section>
  );
}

function Support({ f }: { f: Fleet }) {
  const mine = f.ownerId === view.value!.me.id;
  return (
    <tr data-support={f.id}>
      <th scope="row" colSpan={2}><Who id={f.ownerId}>{mine ? 'Your support' : `${playerName(f.ownerId)}'s support`}</Who>: {shipText(f.ships)}</th>
      <td>{num(sumOf(f.ships, 'guard'))}</td>
    </tr>
  );
}
