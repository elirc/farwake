import './colony.css';
import { num, span } from '../core/format';
import { activeColony, drawer, myColonies, now, sites, snapshot, view } from '../core/store';
import { StockGlyph } from './glyphs';
import { levelsOf, needsOf, rough, slowed, stamp, type Level } from './stock';

const rings = ['Inner', 'Middle', 'Outer'];

export function ResourceBar() {
  const v = view.value!, s = sites.value.get(activeColony.value ?? '');
  const open = drawer.value === 'empire';
  const slow = s?.colony ? slowed(s) : null;
  const others = myColonies.value.filter((x) => x.id !== s?.id && needsOf(x).some((n) => n.tone !== 'plain')).length;
  const tight = v.me.commandUsed >= v.me.commandCapacity;
  return (
    <div class="resbar">
      <button class="quiet res-name" aria-expanded={open} aria-label={`${s?.name ?? 'No colony'}. Show all colonies${others ? `, ${others} in trouble` : ''}`} onClick={() => { drawer.value = open ? null : 'empire'; }}>
        <strong>{s?.name ?? 'No colony'}</strong>
        <small class={others ? 'threat' : 'dim'}><span class="wide">{others ? `${others} other${others === 1 ? '' : 's'} in trouble` : myColonies.value.length === 1 ? 'your only colony' : `1 of ${myColonies.value.length} colonies`}</span><span class="slim">{others ? `${others} in trouble` : `${myColonies.value.length} held`}</span><span aria-hidden="true"> ▾</span></small>
      </button>
      {s?.colony && levelsOf(s.colony).map((l) => <Stock key={l.kind} l={l} slow={slow} />)}
      <div class="res-command" title="Colonies you hold, occupations under way and conquest fleets in flight, against what your command spires allow">
        <span class="mono"><b>{v.me.commandUsed}</b> / {v.me.commandCapacity}</span>
        <small class={tight ? 'threat' : 'dim'}>{tight ? 'command full' : 'command'}</small>
      </div>
      <Clock />
    </div>
  );
}

function Stock({ l, slow }: { l: Level; slow: { share: string; why: string } | null }) {
  const name = l.kind === 'alloy' ? 'Alloy' : 'Propellant';
  const state = l.full ? 'Full, output lost' : slow ? `${slow.share}: ${slow.why}` : l.fullInMs != null ? `full in ${rough(l.fullInMs)}` : 'not producing';
  return (
    <div class={`res-stock ${l.full ? 'full' : slow ? 'slow' : ''}`}>
      <StockGlyph kind={l.kind} size={22} />
      <div>
        <span class="mono"><span class="sr">{name} </span><b>{num(l.have)}</b><span class="dim cap"> / {num(l.cap)}</span></span>
        <small><span class="mono rate">{l.full ? '+0' : `+${num(l.rate)}`}/h</span><span class="state"> {state}</span>{(l.full || slow) && <span class="slim">{l.full ? 'full' : slow!.share.split(' ')[0].toLowerCase()}</span>}</small>
        <i class="fill" aria-hidden="true"><i style={{ width: `${Math.min(100, (l.have / l.cap) * 100)}%` }} /></i>
      </div>
    </div>
  );
}

function Clock() {
  const s = snapshot.value!, v = s.view, next = v.orbit.nextTurnMs;
  const turning = v.orbit.periodsMs.map((p, i) => (next % p === 0 ? rings[i] : '')).filter(Boolean);
  const pace = !v.sandbox ? '' : s.paused ? 'Paused' : `${s.speed}×`;
  return (
    <div class="res-clock">
      <span class="mono"><b><span class="wide">{stamp(now.value)}</span><span class="slim">{stamp(now.value).split(' ').pop()}</span></b>{pace && <span class={s.paused ? 'threat' : 'dim'}> <span class="wide">{pace}</span><span class="slim" aria-hidden="true">{s.paused ? 'II' : pace}</span></span>}</span>
      <small class="dim"><span class="wide">{turning.length > 1 ? `${turning.join(' and ')} rings turn` : `${turning[0] ?? 'A'} ring turns`} in </span><span class="slim">turn </span><span class="mono"><span class="wide">{span(next - now.value)}</span><span class="slim">{rough(next - now.value)}</span></span></small>
    </div>
  );
}
