import { useEffect, useState } from 'preact/hooks';
import { post } from '../core/api';
import { siteName, span } from '../core/format';
import { activeColony, draft, order, sites, view, worldPath } from '../core/store';
import type { Mission, Quote } from '../core/types';
import { Both, Pane } from '../ui/bits';
export function OrderComposer() {
  const d = draft.value!, origin = d.originId ?? activeColony.value!;
  const [mission, setMission] = useState<Mission>(d.mission ?? 'conquest');
  const [ships, setShips] = useState<Record<string, number>>({});
  const [q, setQ] = useState<Quote | null>(null);
  const [error, setError] = useState('');
  const body = { originId: origin, targetId: d.targetId, mission, ships };
  useEffect(() => { post<Quote>(worldPath('/quote'), body).then((x) => { setQ(x); setError(''); }, (e) => { setQ(null); setError(e.message); }); }, [origin, d.targetId, mission, JSON.stringify(ships), view.value!.orbit.laneKey]);
  return (
    <Pane title={`To ${siteName(d.targetId)}`} label="Order" side="right" onClose={() => { draft.value = null; }}>
      <div class="stack">
        <div class="row wrap">{(['scout', 'raid', 'conquest', 'reinforce', 'supply'] as Mission[]).map((m) => <button key={m} data-mission={m} aria-pressed={m === mission} onClick={() => setMission(m)}>{m}</button>)}</div>
        {Object.entries(sites.value.get(origin)!.colony!.garrison).map(([k, n]) => <label key={k}><span>{k} (of {n})</span><input name={`ship-${k}`} type="number" min={0} max={n} value={ships[k] ?? 0} onInput={(e) => setShips({ ...ships, [k]: Number(e.currentTarget.value) })} /></label>)}
        {q ? <p>{q.hops} hops, {q.fuel} propellant, {span(q.arriveMs - q.departMs)}. Arrives <Both at={q.arriveMs} /></p> : <p class="foe">{error}</p>}
        <button class="primary" data-action="launch" disabled={!q} onClick={async () => { if ((await order('fleet.launch', { ...body, laneKey: q!.laneKey })).ok) draft.value = null; }}>Launch</button>
      </div>
    </Pane>
  );
}
