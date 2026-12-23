import { ago, num, playerName, ships as shipText, span, structureNames, total } from '../core/format';
import { now, rules, select } from '../core/store';
import type { Counts, Site } from '../core/types';
import { ShipGlyph, SiteGlyph } from '../map/glyphs';
import { StockGlyph, StructureGlyph } from '../colony/glyphs';
import { Who, standing } from '../colony/marks';
import { inOrder } from './math';
import { NextStep } from './NextStep';

export interface TransferBody {
  siteId: string; siteName: string; fromId?: string; toId: string; names: Record<string, string>; levels: Counts; alloy: number; propellant: number; garrison: Counts; support: string[];
  builds: number; yard: number; startedMs: number; unrestUntilMs?: number; graceUntilMs: number; policy: string;
}
export interface ScoutBody { atMs: number; ownerId?: string; ships: Counts; levels: Counts; alloy: number; propellant: number; guard: number }
export interface LostBody { lost: Counts; reason: string }

/** A colony changed hands. For its new owner this is the moment the game is about. */
export function TransferView({ b, site }: { b: TransferBody; site?: Site }) {
  const to = standing(b.toId).word, from = standing(b.fromId).word, t = now.value;
  const winner = b.names[b.toId] ?? playerName(b.toId), loser = b.fromId ? b.names[b.fromId] ?? playerName(b.fromId) : 'the independents';
  const still = to === 'you' && site?.access === 'own';
  return (
    <article class={`transfer ${to === 'you' ? 'mine' : from === 'you' ? 'gone' : ''}`}>
      <header>
        {site && <div class="medal"><Rays /><SiteGlyph site={site} size={92} /></div>}
        <h3>{to === 'you' ? `${b.siteName} is yours` : from === 'you' ? `${b.siteName} is lost` : `${b.siteName} belongs to ${winner}`}</h3>
        <p class="verdict">{to === 'you' ? 'Build and launch from it now.' : from === 'you' ? <><Who id={b.toId}>{winner}</Who> held the orbit to the end, and the title passed.</> : <>Taken from {loser}.{to === 'ally' && ' Your alliance has another port.'}</>}</p>
        {still && <button class="primary big" onClick={() => select(b.siteId)}>Open {b.siteName}</button>}
        {still && <p class="dim">Its stock is now in the top bar, and new orders leave from it until you choose another colony.</p>}
      </header>
      <section>
        <h4>{to === 'you' ? 'What you took over' : 'What went with it'}</h4>
        <ul class="taken">{Object.keys(structureNames).map((k) => <li key={k}><StructureGlyph structure={k} size={24} /><span>{structureNames[k]}</span><b class="mono">{b.levels[k] ?? 0}</b></li>)}</ul>
        <dl class="after">
          <dt>Stores</dt><dd><StockGlyph kind="alloy" size={16} /> <b>{num(b.alloy)}</b> alloy, <StockGlyph kind="propellant" size={16} /> <b>{num(b.propellant)}</b> propellant</dd>
          <dt>Garrison</dt><dd>{total(b.garrison) ? shipText(b.garrison) : <span class="threat">Nobody. It needs ships.</span>}</dd>
          {b.support.length > 0 && <><dt>Support</dt><dd>{b.support.join('; ')}</dd></>}
          <dt>Orders</dt><dd>{b.builds + b.yard === 0 ? 'None were under way.' : `${b.builds} ${b.builds === 1 ? 'structure' : 'structures'} and ${b.yard} ${b.yard === 1 ? 'ship' : 'ships'} already paid for, carrying on.`}</dd>
          {b.unrestUntilMs != null && <><dt>Unrest</dt><dd>{b.unrestUntilMs > t ? `Mine and refinery at half rate for another ${span(b.unrestUntilMs - t)}.` : 'Over. Full production.'}</dd></>}
          <dt>Grace</dt><dd>{b.graceUntilMs > t ? `No new conquest can start here for ${span(b.graceUntilMs - t)}. Raids can.` : 'Over. It can be attacked like any other colony.'}</dd>
        </dl>
        <p class="dim">{b.policy}</p>
      </section>
      {!still && <NextStep site={site} wanted={from === 'you' ? 'take' : undefined} />}
    </article>
  );
}
const Rays = () => (
  <svg class="rays" viewBox="-100 -100 200 200" aria-hidden="true">{Array.from({ length: 48 }, (_, i) => { const a = (i / 48) * Math.PI * 2, far = i % 4 === 0 ? 96 : i % 2 ? 72 : 82; return <line key={i} x1={Math.cos(a) * 58} y1={Math.sin(a) * 58} x2={Math.cos(a) * far} y2={Math.sin(a) * far} />; })}</svg>
);

export function ScoutView({ b, site }: { b: ScoutBody; site?: Site }) {
  const r = rules.value!, built = Object.keys(b.levels).length > 0;
  return (
    <article class="battle">
      <header><h3>{total(b.ships) ? shipText(b.ships) : built ? 'No ships at home' : 'Bare rock, nobody there'}</h3>
        <p class="verdict">A photograph from {ago(now.value - b.atMs)}. {b.ownerId ? <>The colony was <Who id={b.ownerId} />'s.</> : built ? 'The colony was independent.' : 'Whoever conquers it founds a new colony.'} Anything may have changed since.</p></header>
      <dl class="after">
        <dt>To win</dt><dd>Bring more than <b>{num(b.guard)}</b> strike{b.guard > 0 && <>. That is {Math.floor(b.guard / r.ships.raider.strike) + 1} raiders at the least, and they would be badly mauled</>}.</dd>
        {total(b.ships) > 0 && <><dt>Seen</dt><dd class="seen">{inOrder(b.ships).map(([k, n]) => <span key={k}><ShipGlyph ship={k} size={18} /> {n} {shipText({ [k]: n }).replace(/^\d+ /, '')}</span>)}</dd></>}
        {built && <><dt>Stores</dt><dd><b>{num(b.alloy)}</b> alloy, <b>{num(b.propellant)}</b> propellant</dd></>}
      </dl>
      {built && <ul class="taken">{Object.keys(structureNames).map((k) => <li key={k}><StructureGlyph structure={k} size={24} /><span>{structureNames[k]}</span><b class="mono">{b.levels[k] ?? 0}</b></li>)}</ul>}
      <NextStep site={site} />
    </article>
  );
}

export function ScoutLostView({ b, site }: { b: LostBody; site?: Site }) {
  return (
    <article class="battle">
      <header><p class="side-won foe">Lost: {shipText(b.lost)}</p><h3>The scouts did not come back</h3><p class="verdict">{b.reason} You learned nothing about what is there.</p></header>
      <p>Scouts only get through when at least as many arrive as are on patrol. Send more together, or accept the risk and look with a raid.</p>
      <NextStep site={site} />
    </article>
  );
}
