import { num, playerName, shipNames, total } from '../core/format';
import { rules, view } from '../core/store';
import type { Site } from '../core/types';
import { OwnerMark, ShipGlyph } from '../map/glyphs';
import { Who, standing } from '../colony/marks';
import { length, stamp } from '../colony/stock';
import { Powers, Sum } from './BattleMath';
import { decisive, disagreements, inOrder, replay, type Battle, type Force } from './math';
import { NextStep } from './NextStep';

export interface BattleBody {
  siteId: string; siteName: string; kind: 'Raid' | 'Conquest' | 'Relief'; atMs: number; ownerId?: string; arrivingLabel: string; holdingLabel: string; battle: Battle; verdict: string;
  names: Record<string, string>; lootAlloy: number; lootPropellant: number; elapsedMs?: number; requiredMs?: number; endsMs?: number; turning?: string;
}
const upper = (s: string) => s[0].toUpperCase() + s.slice(1);
const friendly = (id?: string) => ['you', 'ally'].includes(standing(id).word);

function headline(b: BattleBody): string {
  const w = b.battle.arrivingWins, empty = !b.battle.holding.some((f) => total(f.before));
  if (b.kind === 'Raid') return w ? (b.holdingLabel === 'occupiers' ? 'The raid broke the occupation' : 'The raid broke through') : `The ${b.holdingLabel} held`;
  if (b.kind === 'Relief') return w ? 'The occupation is broken' : b.endsMs != null ? 'The occupation held' : 'The occupiers won, but their last anchor is gone';
  if (!w) return `The ${b.holdingLabel} held`;
  if (b.endsMs != null) return empty ? 'The orbit was taken unopposed' : 'The orbit is taken';
  return b.battle.arriving.some((f) => f.after.anchor) ? `The ${b.holdingLabel} ${b.holdingLabel === 'occupiers' ? 'were' : 'was'} destroyed` : 'Won, but no anchor survived';
}

export function BattleView({ b, site }: { b: BattleBody; site?: Site }) {
  const x = b.battle, r = rules.value!;
  const who = (id?: string) => (id ? b.names[id] ?? playerName(id) : 'Independent');
  const arriving = upper(b.arrivingLabel), holding = upper(b.holdingLabel);
  const onArriving = x.arriving.some((f) => friendly(f.ownerId)), onHolding = !onArriving && (x.holding.some((f) => friendly(f.ownerId)) || (b.holdingLabel === 'garrison' && friendly(b.ownerId)));
  const won = onArriving ? x.arrivingWins : onHolding ? !x.arrivingWins : null;
  const again = replay(x.arriving, x.holding, x.guardPercent, r), wrong = disagreements(x, again);
  const winners = x.arrivingWins ? x.arriving : x.holding;
  const lead = b.kind === 'Relief' ? (x.arrivingWins ? b.ownerId : x.holding.find((f) => f.before.anchor)?.ownerId) : winners[0]?.ownerId;
  const turns = b.turning ? decisive(x, lead, r) : [];
  const nameOf = (f: Force) => (f.fleetId ? `${who(f.ownerId)} (${f.fleetId})` : `${who(f.ownerId)}'s garrison`);
  const hold = x.arriving.reduce((t, f) => t + Object.entries(f.after).reduce((s, [k, n]) => s + n * (r.ships[k]?.hold ?? 0), 0), 0), took = b.lootAlloy + b.lootPropellant;
  return (
    <article class="battle">
      <header>
        {won != null && <p class={`side-won ${won ? 'good' : 'foe'}`}>{won ? 'Your side won' : 'Your side lost'}</p>}
        <h3>{headline(b)}</h3>
        <p class="verdict">{b.verdict}</p>
      </header>

      {b.turning && (
        <section class={`turning ${turns.some((t) => friendly(t.ownerId)) ? 'ally' : 'foe'}`}>
          <h4>What decided it</h4>
          <p class="turning-text">{b.turning}</p>
          {turns.map((t) => <p key={t.ownerId} class="turning-sum"><OwnerMark playerId={t.ownerId} size={26} /><span><span class="mono">{num(t.part + t.rest)} − {num(t.part)} = {num(t.rest)}</span> {x.arrivingWins ? 'strike' : 'guard'} without {who(t.ownerId)}, against <span class="mono">{num(t.against)}</span> {x.arrivingWins ? 'guard' : 'strike'}.</span></p>)}
        </section>
      )}

      <Powers strike={x.arrivingPower / 100} guard={x.holdingPower / 100} arriving={arriving} holding={holding} arrivingTone={standing(x.arriving[0]?.ownerId).tone} holdingTone={standing(x.holding[0]?.ownerId ?? b.ownerId).tone} />

      <div class="sides">
        <Side title={arriving} forces={x.arriving} who={who} />
        <Side title={holding} forces={x.holding} who={who} />
      </div>

      {(b.requiredMs != null || took > 0 || b.kind === 'Raid') && (
        <dl class="after">
          {b.kind === 'Raid' && x.arrivingWins && <><dt>Loot</dt><dd><b>{num(b.lootAlloy)}</b> alloy and <b>{num(b.lootPropellant)}</b> propellant, in a surviving hold of {num(hold)}. {took < hold ? `They took everything above the reserve: the last ${r.reservePercent}% of each store cannot be raided.` : 'The hold was full.'}</dd></>}
          {b.kind === 'Raid' && !x.arrivingWins && <><dt>Loot</dt><dd>None.</dd></>}
          {b.requiredMs != null && <><dt>Clock</dt><dd><Clock b={b} /></dd></>}
        </dl>
      )}

      <details class="check">
        <summary>Check the sum{wrong.length > 0 && view.value!.rulesRevision === 0 && <span class="threat"> (does not match)</span>}</summary>
        <Sum r={again} guardPercent={x.guardPercent} arriving={arriving} holding={holding} sharers={winners.map(nameOf)} />
        {wrong.length && view.value!.rulesRevision > 0 ? <p>The host has changed this sandbox's numbers since this battle, so today's numbers give another sum. The stored result was right when it was fought.</p>
          : wrong.length ? <p class="threat" role="alert"><b>This does not match the stored report:</b> {wrong.join('; ')}. The stored result stands. Please tell the host.</p>
          : <p class="good">Worked out again in your browser from the ship counts. It matches the server's report exactly.</p>}
      </details>

      <NextStep site={site} wanted={b.kind === 'Raid' && onArriving ? 'raid' : friendly(b.ownerId) && !friendly(site?.ownerId) ? 'take' : undefined} />
    </article>
  );
}

function Clock({ b }: { b: BattleBody }) {
  const done = b.elapsedMs ?? 0, need = b.requiredMs!, broken = b.endsMs == null;
  return (
    <>
      <span class={`clockline ${broken ? 'broken' : ''}`} aria-hidden="true"><i style={{ width: `${Math.max(1, (done / need) * 100)}%` }} /></span>
      {b.kind === 'Conquest' ? <>Starts now: {length(need)} to hold. Complete at <time>{stamp(b.endsMs!)}</time> unless relief breaks it.</>
        : broken ? <>Stood at {length(done)} of {length(need)}. All of it is lost; a new occupation starts from nothing.</>
        : <>Stood at {length(done)} of {length(need)} and runs on from there. Complete at <time>{stamp(b.endsMs!)}</time>.</>}
    </>
  );
}

function Side({ title, forces, who }: { title: string; forces: Force[]; who: (id?: string) => string }) {
  const any = forces.some((f) => total(f.before));
  return (
    <section>
      <table class="fought">
        <thead><tr><th scope="col">{title}</th><th scope="col">Before</th><th scope="col">Lost</th><th scope="col">After</th></tr></thead>
        {!any && <tbody><tr><td colSpan={4} class="dim">No ships</td></tr></tbody>}
        {forces.filter((f) => total(f.before)).map((f, i) => (
          <tbody key={f.fleetId ?? `g${i}`}>
            <tr class="captain"><th colSpan={4} scope="rowgroup"><OwnerMark playerId={f.ownerId} size={18} /> <Who id={f.ownerId}>{who(f.ownerId)}</Who> <span class="dim">{f.fleetId ?? 'garrison'}</span></th></tr>
            {inOrder(f.before).map(([k, n]) => {
              const lost = f.lost[k] ?? 0, left = f.after[k] ?? 0;
              return <tr key={k}><th scope="row"><ShipGlyph ship={k} size={17} /> {shipNames[k]?.[1] ?? k}</th><td>{n}</td><td class={lost ? 'foe' : 'dim'}>{lost ? `−${lost}` : '0'}</td><td class={left ? '' : 'dim'}><b>{left}</b></td></tr>;
            })}
          </tbody>
        ))}
      </table>
      {any && !forces.some((f) => total(f.after)) && <p class="dim">Nothing left.</p>}
    </section>
  );
}
