import './war.css';
import { shipNames } from '../core/format';
import { rules } from '../core/store';
import type { Counts } from '../core/types';
import { replay, type Force, type Replay, type Term } from './math';

const name = (ship: string, n: number) => shipNames[ship]?.[n === 1 ? 0 : 1] ?? ship;
const fig = (n: number) => n.toLocaleString('en', { maximumFractionDigits: 2 });
const three = (n: number) => n.toFixed(3);

/** Written-out arithmetic, one line per step, the way you would do it on paper. */
export function Sum({ r, guardPercent, arriving, holding, sharers }: { r: Replay; guardPercent: number; arriving: string; holding: string; sharers?: string[] }) {
  const S = r.arrivingPower / 100, G = r.holdingPower / 100, [w, l] = r.arrivingWins ? [S, G] : [G, S];
  const winner = r.arrivingWins ? arriving : holding, loser = r.arrivingWins ? holding : arriving, tie = S === G;
  return (
    <div class="sum">
      <Side title={`${arriving}, strike`} terms={r.strike} total={S} />
      <Side title={`${holding}, guard`} terms={r.guard} total={G} bonus={guardPercent ? { percent: guardPercent, raw: r.guardRaw } : undefined} />
      <section>
        <h4>Who wins</h4>
        <Line left={tie ? `${fig(S)} against ${fig(G)}. A tie goes to whoever is holding` : `${fig(w)} is more than ${fig(l)}`} right={winner} strong />
        {w > 0 && <><Line left={`Ratio: ${fig(l)} ÷ ${fig(w)}`} right={three(r.ratio)} /><Line left={`Squared: ${three(r.ratio)} × ${three(r.ratio)}`} right={three(r.squared)} /></>}
      </section>
      <section>
        <h4>What the winner loses</h4>
        {r.losses.map((x) => <div key={x.ship}><Line left={`${x.n} ${name(x.ship, x.n)} × ${three(r.squared)} = ${fig(x.exact)}`} right={`${x.lost} lost`} />{sharers && sharers.length > 1 && x.lost > 0 && x.shares.filter((_, i) => x.shares[i] > 0).length > 0 && <p class="dim share">shared by size of contribution: {x.shares.map((n, i) => (n > 0 ? `${sharers[i]} ${n}` : '')).filter(Boolean).join(', ')}</p>}</div>)}
        <p class="dim">Rounded to the nearest whole ship; a half rounds up. {loser === holding && !r.guard.length ? 'There was nobody to lose on the other side.' : `The losing side (${loser.toLowerCase()}) loses everything it had there.`}</p>
      </section>
    </div>
  );
}
const Line = ({ left, right, strong }: { left: string; right: string; strong?: boolean }) => <p class={`line ${strong ? 'strong' : ''}`}><span>{left}</span><i aria-hidden="true" /><b>{right}</b></p>;
const Side = ({ title, terms, total, bonus }: { title: string; terms: Term[]; total: number; bonus?: { percent: number; raw: number } }) => (
  <section>
    <h4>{title}</h4>
    {!terms.length && <p class="dim">No ships</p>}
    {terms.map((t) => <Line key={t.ship} left={`${t.n} ${name(t.ship, t.n)} × ${t.each}`} right={fig(t.sum)} />)}
    {bonus && <Line left={`Spire and terrain, +${bonus.percent}%: ${fig(bonus.raw)} × ${fig(1 + bonus.percent / 100)}`} right={fig(total)} />}
    <Line left="Total" right={fig(total)} strong />
  </section>
);

/** Two bars on one scale: the whole battle at a glance. */
export function Powers({ strike, guard, arriving, holding, arrivingTone = '', holdingTone = '' }: { strike: number; guard: number; arriving: string; holding: string; arrivingTone?: string; holdingTone?: string }) {
  const top = Math.max(strike, guard, 1);
  return (
    <div class="powers">
      <Bar label={arriving} what="strike" value={strike} top={top} tone={arrivingTone} won={strike > guard} />
      <Bar label={holding} what="guard" value={guard} top={top} tone={holdingTone} won={guard >= strike} />
    </div>
  );
}
const Bar = ({ label, what, value, top, tone, won }: { label: string; what: string; value: number; top: number; tone: string; won: boolean }) => (
  <div class={`power ${tone} ${won ? 'won' : ''}`}><span class="power-label">{label}{won && <em> won</em>}</span><span class="power-fig"><b>{fig(value)}</b> {what}</span><i aria-hidden="true"><i style={{ width: `${(value / top) * 100}%` }} /></i></div>
);

/** The worked example from the published rules, computed with this world's own numbers. */
export function WorkedExample() {
  const b = rules.value;
  if (!b) return null;
  const force = (before: Counts): Force => ({ before, lost: {}, after: {} });
  const r = replay([force({ raider: 10, interceptor: 6, anchor: 1 })], [force({ interceptor: 5 })], b.spireGuardPercentPerLevel, b);
  return (
    <figure class="worked">
      <figcaption>Ten raiders, six interceptors and one anchor arrive at a colony held by five interceptors behind a level 1 command spire.</figcaption>
      <Powers strike={r.arrivingPower / 100} guard={r.holdingPower / 100} arriving="Attackers" holding="Garrison" />
      <Sum r={r} guardPercent={b.spireGuardPercentPerLevel} arriving="Attackers" holding="Garrison" />
      <p>{r.arrivingWins && (r.losses.find((x) => x.ship === 'anchor')?.lost ?? 1) === 0 ? 'The anchor lives, so an occupation begins.' : 'No anchor survives, so no occupation begins.'} One anchor alone survives whenever the squared ratio is under a half. If the fight looks close, bring two.</p>
    </figure>
  );
}
