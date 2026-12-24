import { ago, num, playerName, ships as shipText, span, total } from '../core/format';
import { now, rules, view } from '../core/store';
import type { Counts, Mission, Quote, Side, Site } from '../core/types';
import { At } from '../map/clock';
import { relationTo } from '../map/glyphs';
import { strikeOf, winnerLosses } from './missions';

function Scales({ mine, theirs, mineSays, theirsSays }: { mine: number; theirs: number; mineSays: string; theirsSays: string }) {
  const top = Math.max(1, mine, theirs);
  return (
    <div class="scales">
      <span>{mineSays}</span><i class="mine" style={{ width: `${(mine / top) * 100}%` }} /><b class="mono">{num(mine)}</b>
      <span>{theirsSays}</span><i class="theirs" style={{ width: `${(theirs / top) * 100}%` }} /><b class="mono">{num(theirs)}</b>
    </div>
  );
}

/** What is known to be waiting there, how old that knowledge is, and what it would mean. */
export function Opposition({ target: s, mission, side, q, ships, arrive }: { target: Site; mission: Mission; side: Side; q: Quote; ships: Counts; arrive: number }) {
  const o = s.occupation, r = rules.value!, v = view.value!;
  if (mission === 'scout') return <p>Scouts are lost if more enemy scouts are based there than you send.</p>;
  if (mission === 'supply') return null;

  if (mission === 'reinforce') {
    if (!o) return null;
    if (side === 'occupier') {
      const threats = v.threats.filter((t) => t.targetId === s.id);
      return (
        <section>
          <h3>Holding the orbit</h3>
          {o.guard != null && <p>Guard {num(o.guard)} there now, <b>{num(o.guard + q.guard)}</b> with yours.</p>}
          {threats.map((t) => <p key={t.fleetId} class={arrive <= t.arriveMs ? '' : 'foe'}>An unknown fleet lands <At at={t.arriveMs} />. You are {arrive <= t.arriveMs ? `${span(t.arriveMs - arrive)} ahead of it` : `${span(arrive - t.arriveMs)} behind it`}.</p>)}
          {o.endsMs != null && arrive > o.endsMs && <p>The takeover is due {span(arrive - o.endsMs)} before you land. Your ships would then garrison the colony.</p>}
        </section>
      );
    }
    const there = v.fleets.filter((f) => f.targetId === s.id && f.state === 'relief').reduce((n, f) => n + strikeOf(f.ships), 0), mine = q.strike + there, guard = o.guard ?? 0;
    const late = o.endsMs != null && arrive > o.endsMs, missed = o.contestedUntilMs != null && arrive > o.contestedUntilMs;
    return (
      <section>
        <h3>Relief against {playerName(o.occupierId)}</h3>
        {o.guard != null && <Scales mine={mine} theirs={guard} mineSays={there ? 'Relief, with yours' : 'Your strike'} theirsSays="Occupiers' guard" />}
        {late ? <p class="foe"><strong>Too late.</strong> The colony changes hands {span(arrive - o.endsMs!)} before you land.</p>
          : o.endsMs != null && <p>You land {span(o.endsMs - arrive)} before the takeover.</p>}
        {o.contestedUntilMs != null ? <p class={missed ? 'foe' : ''}>{missed ? `The contested battle is decided ${span(arrive - o.contestedUntilMs)} before you land.` : `The orbit is contested. You join in time for the battle, ${span(o.contestedUntilMs - arrive)} before it is decided.`}</p>
          : o.guard != null && !late && <p>{Math.min(mine, guard) * 1000 >= r.contestedRatioPermille * Math.max(mine, guard) ? `As close as this, the orbit would be contested for ${r.contestedMinutes} minutes, time for either side to send more.` : mine > guard ? 'At this strength the occupation would break at once, unless they are reinforced.' : <strong class="foe">At this strength the relief would be lost at once. Send more, or arrive together with an ally.</strong>}</p>}
      </section>
    );
  }

  if (o) return <section><h3>Waiting there</h3><p>{playerName(o.occupierId)} holds this orbit{relationTo(o.occupierId) === 'foe' && s.ownerId ? `, not ${playerName(s.ownerId)}` : ''}. You would meet the occupiers first, and their strength cannot be seen from here.</p></section>;
  if (s.kind === 'outpost') return <section><h3>Waiting there</h3><p>An outpost has no garrison. Your fleet takes the orbit unopposed unless someone else gets there first.</p></section>;
  const i = s.intel;
  if (!i) return <section><h3>Waiting there</h3><p><strong class="threat">Unknown.</strong> Nobody on your side has photographed this place. Your strike is {num(q.strike)}. A scout would tell you what it has to beat.</p></section>;
  const age = now.value - i.atMs, wins = q.strike > i.guard, lost = winnerLosses(ships, q.strike, i.guard), anchorsLeft = (ships.anchor ?? 0) - (lost.anchor ?? 0);
  return (
    <section>
      <h3>Waiting there, seen {ago(age)}</h3>
      <p>{total(i.ships) ? shipText(i.ships) : 'No ships'}, guard {num(i.guard)}. {age > 6 * 3_600_000 && <strong class="threat">This is old. </strong>}<span class="dim">Photographed for {i.byId === v.me.id ? 'you' : playerName(i.byId)}.</span></p>
      <Scales mine={q.strike} theirs={i.guard} mineSays="Your strike" theirsSays="Their guard then" />
      {!wins ? <p class="foe"><strong>If nothing has changed there, you would lose every ship.</strong></p>
        : <p>If nothing has changed there, you win and lose {total(lost) ? shipText(lost) : 'nothing'}.{mission === 'conquest' && anchorsLeft <= 0 && <strong class="foe"> No anchor would survive, so there would be no occupation. Send more strike or a spare anchor.</strong>}{mission === 'raid' && ` The hold carries up to ${num(q.hold)} before losses, ${num(Math.floor(Math.max(0, i.alloy) + Math.max(0, i.propellant)))} was stored.`}</p>}
    </section>
  );
}
