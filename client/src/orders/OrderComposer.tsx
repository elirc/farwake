import { useEffect, useMemo, useRef, useState } from 'preact/hooks';
import { get, post, type ApiError } from '../core/api';
import { missionNames, num, playerName, shipNames, siteName, span, total } from '../core/format';
import { activeColony, draft, forecastAt, myColonies, now, order, rules, selected, sites, snapshot, view, worldPath, type OrderDraft } from '../core/store';
import type { Counts, Forecast, Mission, Quote, Side, Site } from '../core/types';
import { At, clockTime, utcToo } from '../map/clock';
import { captain, kindText } from '../map/describe';
import { relationTo, ShipGlyph, SiteGlyph } from '../map/glyphs';
import { hopsFrom } from '../map/orbit';
import { preview, recentForecast } from '../map/state';
import { Pane } from '../ui/bits';
import { canDo, missing, missionBlurb, missions, sensible } from './missions';
import { Opposition } from './Opposition';
import { LeaveOrWait } from './LeaveOrWait';
import './orders.css';

const hopText = (n: number) => `${n} ${n === 1 ? 'hop' : 'hops'}`;
const MissionIcon = ({ m }: { m: Mission }) => <ShipGlyph size={24} ship={{ scout: 'scout', raid: 'raider', conquest: 'anchor', reinforce: 'interceptor', supply: 'hauler' }[m]} />;

/** A new draft is a new order: nothing carries over from the last one. */
export function OrderComposer() {
  const d = draft.value!;
  return <Composer key={[d.targetId, d.originId, d.mission, d.side, d.sosId].join('|')} d={d} />;
}

function Composer({ d }: { d: OrderDraft }) {
  const v = view.value!, r = rules.value!, t = now.value || v.nowMs, target = sites.value.get(d.targetId)!;
  const toTarget = hopsFrom(d.targetId, t);
  const ports = myColonies.value.filter((s) => s.id !== d.targetId).sort((a, b) => toTarget.get(a.id)! - toTarget.get(b.id)! || a.name.localeCompare(b.name));
  const [chosen, setChosen] = useState<string | undefined>(() => { const a = d.originId ?? activeColony.value; return ports.find((p) => p.id === a && !p.occupation)?.id ?? (ports.find((p) => !p.occupation) ?? ports[0])?.id; });
  const origin = ports.find((p) => p.id === chosen) ?? ports[0];
  const start = useMemo(() => sensible(target), []);
  const [mission, setMission] = useState<Mission>(d.mission ?? start.mission);
  const [side, setSide] = useState<Side>(d.side ?? start.side);
  const [fleet, setFleet] = useState<Counts>((): Counts => (d.ships ? Object.fromEntries(Object.entries(d.ships).map(([k, n]) => [k, Math.min(n, origin?.colony?.garrison[k] ?? 0)])) : mission === 'scout' && origin?.colony?.garrison.scout ? { scout: 1 } : {}));
  const [cargo, setCargo] = useState({ alloy: 0, propellant: 0 });
  const [res, setRes] = useState<{ key: string; q?: Quote; error?: ApiError } | null>(null);
  const [route, setRoute] = useState<{ laneKey: string; path: string[]; key: string; fuel: number; travel: number } | null>(null);
  const [ahead, setAhead] = useState<Forecast | null>(null);
  const [busy, setBusy] = useState(false), [asked, setAsked] = useState<Mission | null>(null);
  // Did the player come here straight from a forecast? Then say how the present differs.
  const [glimpse] = useState(() => { const f = recentForecast.peek(); return f && performance.now() - f.leftAt < 1500 ? f.atMs : null; });

  const garrison = origin?.colony?.garrison ?? {}, chosenShips = Object.fromEntries(Object.entries(fleet).filter(([, n]) => n > 0));
  const body = { originId: origin?.id, targetId: target.id, mission, side: mission === 'reinforce' ? side : 'owner', ships: chosenShips, cargo: mission === 'supply' ? cargo : undefined, sosId: d.sosId };
  const key = JSON.stringify(body), empty = !total(chosenShips), lacks = origin ? missing(mission, chosenShips, cargo, origin) : null, beat = Math.floor(t / (20_000 * (snapshot.value?.speed ?? 1)));

  // Live quote. Only the newest answer counts.
  const seq = useRef(0);
  useEffect(() => {
    const n = ++seq.current;
    if (busy) return; // the ships in this order are leaving
    if (lacks || !origin) { setRes(null); return; }
    const timer = setTimeout(() => {
      post<Quote>(worldPath('/quote'), body).then((q) => { if (n === seq.current) setRes({ key, q }); }, (error) => { if (n === seq.current) setRes({ key, error }); });
    }, res?.key === key ? 0 : 160);
    return () => clearTimeout(timer);
  }, [key, v.version, v.orbit.laneKey, beat, busy]);
  const fresh = res?.key === key, q = res?.q;

  // The route the player has actually seen. When the rings turn it is quoted again, and only a different trip needs a new yes.
  useEffect(() => { setRoute(null); }, [origin?.id]);
  const seen = (x: Quote) => ({ laneKey: x.laneKey, path: x.path, key, fuel: x.fuel, travel: x.arriveMs - x.departMs });
  // Fuel and time are compared for the same order only: changing the ships changes them too.
  const differs = !!route && !!q && fresh && (route.path.join() !== q.path.join() || (route.key === key && (route.fuel !== q.fuel || route.travel !== q.arriveMs - q.departMs)));
  const turned = differs && q!.laneKey !== route!.laneKey, settling = !!q && fresh && q.laneKey !== v.orbit.laneKey;
  useEffect(() => { if (fresh && q && !turned && (!route || differs || route.laneKey !== q.laneKey || route.key !== key)) setRoute(seen(q)); }, [res, route, key]);

  const path = fresh && q ? q.path.join() : '';
  useEffect(() => { preview.value = path ? path.split(',') : null; return () => { preview.value = null; }; }, [path]);

  const pace = q?.minutesPerHop ?? (mission === 'conquest' ? r.ships.anchor : mission === 'scout' ? r.ships.scout : r.ships.raider).minutesPerHop;
  useEffect(() => {
    let live = true;
    if (origin) get<Forecast>(worldPath(`/forecast?from=${origin.id}&to=${target.id}&perHop=${pace}`)).then((f) => { if (live) setAhead(f); }, () => {});
    return () => { live = false; };
  }, [origin?.id, target.id, pace, v.orbit.laneKey]);

  const close = () => { draft.value = null; };
  if (!origin) return <Pane title={`To ${target.name}`} label="Order" side="right" onClose={close}><p>You have no other colony to send ships from.</p></Pane>;

  const chooseMission = (m: Mission) => {
    if (canDo(m, target).why) { setAsked(m); return; }
    setAsked(null); setMission(m);
    if (m === 'scout') setFleet(garrison.scout ? { scout: Math.max(1, fleet.scout ?? 0) } : {});
    else if (mission === 'scout') setFleet({});
  };
  const chooseOrigin = (id: string) => { const g = sites.value.get(id)!.colony!.garrison; setChosen(id); setFleet(Object.fromEntries(Object.entries(fleet).map(([k, n]) => [k, Math.min(n, g[k] ?? 0)]))); };
  const launch = async () => {
    setBusy(true);
    const out = await order('fleet.launch', { ...body, laneKey: route!.laneKey });
    if (out.ok) close(); else setBusy(false);
  };

  const travel = q ? q.arriveMs - q.departMs : 0, arrive = t + travel, future = forecastAt.value, speed = snapshot.value!.speed;
  const ready = fresh && !!q && route?.laneKey === q.laneKey && !turned && !settling && future == null && !busy;
  const hopsNow = hopsFrom(origin.id, t).get(target.id)!, hopsThen = glimpse != null ? hopsFrom(origin.id, glimpse).get(target.id)! : 0;
  const slowest = q && Object.keys(chosenShips).find((k) => r.ships[k].minutesPerHop === q.minutesPerHop);
  const sos = d.sosId ? v.alliance?.sos.find((x) => x.id === d.sosId) : undefined;
  const other = selected.value && selected.value !== target.id && selected.value !== origin.id ? sites.value.get(selected.value) : undefined;
  const blockers = missions.filter((m) => canDo(m, target).why), reason = asked && canDo(asked, target).why;
  const friendly = target.access !== 'none', friendHolds = !!target.occupation && relationTo(target.occupation.occupierId) !== 'foe';

  const footer = (
    <div class="oc-foot">
      {future != null ? <><p class="threat">The chart shows {clockTime(future)}, not the present. Orders always leave now.</p><button onClick={() => { forecastAt.value = null; }}>Back to now</button></>
        : turned ? <p class="threat">The rings turned. Check the new route above and confirm it.</p>
        : lacks ? <p class="dim" data-lacks>{lacks}</p>
        : res?.error && fresh ? <p class="foe" role="alert">{res.error.message}</p>
        : settling ? <p class="dim">The rings just turned. Checking your route…</p>
        : q ? <p>Leaves now, {hopText(q.hops)}, lands <At at={arrive} />.</p>
        : <p class="dim">Working out the route…</p>}
      <button class="primary" data-action="launch" disabled={!ready} onClick={launch}>{q && fresh && !turned ? `Launch now, ${hopText(q.hops)}` : 'Launch'}</button>
    </div>
  );

  return (
    <Pane title={`${missionNames[mission]}: ${target.name}`} label="Order" side="right" tall onClose={close} footer={footer}>
      <div class={`oc ${fresh || lacks ? '' : 'stale'}`}>
        {glimpse != null && (
          <p class="oc-note" role="alert"><strong>That was a forecast.</strong> At {clockTime(glimpse)} this trip {hopsThen === hopsNow ? `would be ${hopText(hopsThen)}, the same as now` : <>would be {hopText(hopsThen)}. Leaving now it is <strong>{hopText(hopsNow)}</strong></>}. This order leaves now, and nothing is launched for you later.</p>
        )}
        {turned && (
          <div class="oc-note" role="alert">
            <p><strong>The rings turned while you were planning.</strong> Your route was {hopText(route!.path.length - 1)}: {route!.path.map(siteName).join(', ')}. Now it is {hopText(q!.hops)}: {q!.path.map(siteName).join(', ')}, landing <At at={arrive} /> for {num(q!.fuel)} propellant.</p>
            <button data-action="confirm-route" onClick={() => setRoute(seen(q!))}>Use the new route</button>
          </div>
        )}
        {sos && <p class="ally">Answering {playerName(sos.byId)}'s call for help. {empty || !q ? `Help is needed by ${clockTime(sos.deadlineMs)}, in ${span(sos.deadlineMs - t)}.` : arrive <= sos.deadlineMs ? `You land ${span(sos.deadlineMs - arrive)} before the deadline.` : <strong class="foe">You land {span(arrive - sos.deadlineMs)} after the deadline.</strong>}</p>}
        {other && other.kind !== 'berth' && <p class="oc-swap">{other.name} is selected on the chart. {other.access === 'own' && <button class="link" onClick={() => chooseOrigin(other.id)}>Send from there</button>}{other.access === 'own' && ' or '}<button class="link" onClick={() => { draft.value = { targetId: other.id, originId: origin.id }; }}>send there instead</button></p>}

        <div class="oc-ends">
          <label><span>From</span><select value={origin.id} onChange={(e) => chooseOrigin(e.currentTarget.value)}>{ports.map((p) => <option key={p.id} value={p.id} disabled={!!p.occupation}>{p.name}, {p.occupation ? 'occupied' : hopText(toTarget.get(p.id)!)}</option>)}</select></label>
          <div class="oc-to"><SiteGlyph site={target} size={36} /><p>{target.name}<small>{kindText(target)}{target.ownerId && target.access !== 'own' ? `, ${captain(target.ownerId)}` : ''}</small></p></div>
        </div>

        <fieldset class="oc-missions">
          <legend class="sr">Mission</legend>
          {missions.map((m) => <button key={m} type="button" data-mission={m} aria-pressed={m === mission} aria-disabled={!!canDo(m, target).why} onClick={() => chooseMission(m)}><MissionIcon m={m} />{missionNames[m]}</button>)}
        </fieldset>
        <p class="oc-say" aria-live="polite">{reason ? <><strong>{missionNames[asked!]}:</strong> {reason}</> : <>{missionBlurb[mission]}{blockers.length > 0 && <span class="dim"> Tap a dimmed mission to see why.</span>}</>}</p>

        {mission === 'reinforce' && target.occupation && (
          <fieldset class="oc-sides">
            <legend>Fight for</legend>
            <button type="button" data-side="owner" aria-pressed={side === 'owner'} disabled={!friendly} title={friendly ? undefined : 'The owner is not your ally'} onClick={() => setSide('owner')}>The owner<small>{captain(target.ownerId)}</small></button>
            <button type="button" data-side="occupier" aria-pressed={side === 'occupier'} disabled={!friendHolds} title={friendHolds ? undefined : 'The occupier is not on your side'} onClick={() => setSide('occupier')}>The occupier<small>{captain(target.occupation.occupierId)}</small></button>
          </fieldset>
        )}

        <Ships garrison={garrison} fleet={fleet} mission={mission} origin={origin} set={setFleet} />
        {mission === 'supply' && <Cargo origin={origin} target={target} hold={q?.hold ?? Object.entries(chosenShips).reduce((n, [k, x]) => n + r.ships[k].hold * x, 0)} cargo={cargo} fuel={q?.fuel ?? 0} set={setCargo} />}

        {q && !empty && (
          <>
            <section class="oc-route">
              <h3>The trip</h3>
              <ol>{q.path.map((p, i) => <li key={p} class={i && p[0] !== q.path[i - 1][0] ? 'bridge' : ''}>{siteName(p)}{i > 0 && p[0] !== q.path[i - 1][0] && <small> by bridge</small>}</li>)}</ol>
              <dl class="oc-dl">
                <dt>Time</dt><dd>{q.hops} × {q.minutesPerHop} min = <b>{span(travel).replace(' 00 s', '')}</b>{slowest && <small>{shipNames[slowest][1]} set the pace</small>}</dd>
                <dt>Lands</dt><dd><b>{clockTime(arrive)}</b> {utcToo(arrive) && <span class="mono">/ {utcToo(arrive)}</span>}{speed !== 1 && <small>{snapshot.value!.paused ? 'the sandbox is paused' : `about ${span(travel / speed)} of real time at ${speed}× speed`}</small>}</dd>
                {q.homeMs != null && <><dt>Home again</dt><dd>{clockTime(q.homeMs - q.departMs + t)} {utcToo(q.homeMs) && <span class="mono">/ {utcToo(q.homeMs - q.departMs + t)}</span>}</dd></>}
                <dt>Fuel</dt><dd><b>{num(q.fuel)}</b> of {num(origin.colony!.propellant)} propellant<small>paid once, covers the way home</small></dd>
                <dt>Next turn</dt><dd>in {span(q.nextTurnMs - t)}<small>then distances change; a fleet already flying keeps its route</small></dd>
              </dl>
            </section>
            <Opposition target={target} mission={mission} side={side} q={q} ships={chosenShips} arrive={arrive} />
            {mission === 'conquest' && q.occupationRequiredMs != null && q.occupationEndsMs != null && (
              <p>Win, and it becomes yours at <b><At at={q.occupationEndsMs - q.departMs + t} /></b> after {span(q.occupationRequiredMs).replace(' 00 m', '').replace(' 00 s', '')} of control{q.occupationEndsMs - q.arriveMs > q.occupationRequiredMs + 60_000 ? `, plus ${span(q.occupationEndsMs - q.arriveMs - q.occupationRequiredMs)} of the owner's rest hours when the clock stops` : ''}. One anchor is used up.</p>
            )}
            <section><h3>Left at {origin.name}</h3><p>{Object.entries(q.homeShipsAfter).filter(([, n]) => n > 0).map(([k, n]) => `${n} ${shipNames[k]?.[n === 1 ? 0 : 1] ?? k}`).join(', ') || 'No ships at all'}. Garrison guard {num(q.homeGuardAfter)}, was {num(origin.colony!.guard)}.{q.homeGuardAfter === 0 && <strong class="threat"> Anyone could take what is stored there.</strong>}</p></section>
            {q.warning && <p class="oc-note" role="alert"><strong>{q.warning}</strong></p>}
          </>
        )}
        {ahead && <LeaveOrWait ahead={ahead} pace={pace} t={t} fuel={q?.fuel} hopsNow={hopsNow} targetId={target.id} />}
      </div>
    </Pane>
  );
}

function Ships({ garrison, fleet, mission, origin, set }: { garrison: Counts; fleet: Counts; mission: Mission; origin: Site; set: (c: Counts) => void }) {
  const r = rules.value!, all = Object.keys(r.ships), usable = all.filter((k) => (mission === 'scout' ? k === 'scout' : true));
  const here = usable.filter((k) => garrison[k] > 0), missing = usable.filter((k) => !garrison[k]);
  const put = (k: string, n: number) => set({ ...fleet, [k]: Math.max(0, Math.min(garrison[k] ?? 0, Math.floor(n) || 0)) });
  const sum = (f: 'strike' | 'guard' | 'hold') => here.reduce((n, k) => n + r.ships[k][f] * (fleet[k] ?? 0), 0);
  return (
    <section class="oc-ships">
      <div class="spread"><h3>Ships</h3>{here.length > 1 && <span><button class="link" onClick={() => set(Object.fromEntries(here.map((k) => [k, garrison[k]])))}>Send everything</button>{total(fleet) > 0 && <> or <button class="link" onClick={() => set({})}>clear</button></>}</span>}</div>
      {here.map((k) => {
        const n = fleet[k] ?? 0, s = r.ships[k];
        return (
          <div class="oc-ship" key={k}>
            <ShipGlyph ship={k} size={26} />
            <label for={`ship-${k}`}>{shipNames[k][0].replace(/^./, (c) => c.toUpperCase())}<small>{k === 'hauler' ? `holds ${s.hold}` : k === 'scout' ? 'photographs' : `strike ${s.strike}, guard ${s.guard}`}</small></label>
            <button type="button" aria-label={`One fewer ${k}`} disabled={!n} onClick={() => put(k, n - 1)}>−</button>
            <input id={`ship-${k}`} name={`ship-${k}`} type="number" inputMode="numeric" min={0} max={garrison[k]} value={n} onFocus={(e) => e.currentTarget.select()} onInput={(e) => { const x = Number(e.currentTarget.value); put(k, x); if (x > garrison[k]) e.currentTarget.value = String(garrison[k]); }} />
            <button type="button" aria-label={`One more ${k}`} disabled={n >= garrison[k]} onClick={() => put(k, n + 1)}>+</button>
            <button type="button" class="all" aria-label={`All ${garrison[k]} ${shipNames[k][1]}`} disabled={n >= garrison[k]} onClick={() => put(k, garrison[k])}>all {garrison[k]}</button>
          </div>
        );
      })}
      {!here.length && <p>{origin.name} has no {mission === 'scout' ? 'scouts' : 'ships in port'}. Build some there, or send from another colony.</p>}
      {here.length > 0 && missing.length > 0 && <p class="dim">None in port: {missing.map((k) => shipNames[k][1]).join(', ')}.{mission === 'conquest' && missing.includes('anchor') && <strong class="threat"> Conquest needs an anchor.</strong>}</p>}
      {total(fleet) > 0 && mission !== 'scout' && <p class="oc-sum">Together: strike <b>{num(sum('strike'))}</b>, guard <b>{num(sum('guard'))}</b>, hold <b>{num(sum('hold'))}</b></p>}
    </section>
  );
}

function Cargo({ origin, target, hold, cargo, fuel, set }: { origin: Site; target: Site; hold: number; cargo: { alloy: number; propellant: number }; fuel: number; set: (c: { alloy: number; propellant: number }) => void }) {
  const c = origin.colony!, load = cargo.alloy + cargo.propellant, there = target.colony;
  const most = { alloy: Math.max(0, Math.min(Math.floor(c.alloy), hold - cargo.propellant)), propellant: Math.max(0, Math.min(Math.floor(c.propellant) - fuel, hold - cargo.alloy)) };
  return (
    <section class="oc-ships">
      <h3>Cargo</h3>
      {(['alloy', 'propellant'] as const).map((k) => (
        <div class="oc-cargo" key={k}>
          <label for={`cargo-${k}`}>{k[0].toUpperCase() + k.slice(1)}<small>{num(c[k])} here{there ? `, room for ${num(Math.max(0, there.cap - there[k]))} there` : ''}</small></label>
          <input id={`cargo-${k}`} name={`cargo-${k}`} type="number" inputMode="numeric" min={0} value={cargo[k]} onFocus={(e) => e.currentTarget.select()} onInput={(e) => set({ ...cargo, [k]: Math.max(0, Math.floor(Number(e.currentTarget.value)) || 0) })} />
          <button type="button" class="all" disabled={!most[k] || cargo[k] === most[k]} onClick={() => set({ ...cargo, [k]: most[k] })}>most</button>
        </div>
      ))}
      <p class={load > hold ? 'foe' : 'oc-sum'}>Holds <b>{num(load)}</b> of {num(hold)}{hold === 0 && '. Add haulers or raiders to carry it'}.</p>
    </section>
  );
}
