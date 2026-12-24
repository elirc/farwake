import { useEffect, useState } from 'preact/hooks';
import { get, post } from '../core/api';
import { num, shipNames } from '../core/format';
import { refresh, snapshot, toast, view, worldPath } from '../core/store';
import type { Rules, ShipSpec, ShipTuning, Tuning } from '../core/types';
import './numbers.css';

type Percent = 'production' | 'storage' | 'costs' | 'buildSpeed' | 'yardSpeed' | 'travelSpeed' | 'occupationTime';
const percents: [Percent, string, number, number][] = [
  ['production', 'Production', 10, 10_000], ['storage', 'Depot storage', 10, 10_000], ['costs', 'All costs', 1, 1_000], ['buildSpeed', 'Construction speed', 10, 10_000],
  ['yardSpeed', 'Shipbuilding speed', 10, 10_000], ['travelSpeed', 'Travel speed', 25, 1_000], ['occupationTime', 'Time to take a colony', 1, 1_000],
];
type Count = 'victoryHours' | 'commandCapacity' | 'mooringsPerColony';
interface Began extends Rules { baseCommandCapacity: number; mooringsPerColony: number }
const counts: [Count, string, number, (b: Began) => number][] = [
  ['victoryHours', 'Hours to victory', 720, (b) => b.victoryHours], ['commandCapacity', 'Colonies to command', 60, (b) => b.baseCommandCapacity], ['mooringsPerColony', 'Moorings per colony', 1_000, (b) => b.mooringsPerColony],
];
type Stat = keyof ShipTuning;
const stats: [Stat, string, number][] = [
  ['strike', 'Strike', 500], ['guard', 'Guard', 500], ['hold', 'Hold', 10_000], ['alloy', 'Alloy cost', 10_000], ['propellant', 'Propellant cost', 10_000],
  ['minutes', 'Minutes to build', 1_440], ['minutesPerHop', 'Minutes per hop', 60], ['fuelPerHop', 'Fuel per hop', 100],
];
const least = (spec: ShipSpec, k: Stat) => (k === 'strike' || k === 'guard' || k === 'hold' ? Math.min(1, spec[k]) : 1);
const title = (s: string) => s[0].toUpperCase() + s.slice(1);

/** What is not as it began, in words. Everybody in the sandbox may read it. */
function changes(t: Tuning): string[] {
  return [
    ...percents.filter(([k]) => t[k] !== 100).map(([k, label]) => `${label.toLowerCase()} ${num(t[k])}%`),
    ...counts.filter(([k]) => t[k] != null).map(([k, label]) => `${label.toLowerCase()} ${num(t[k]!)}`),
    ...Object.entries(t.ships).flatMap(([ship, x]) => stats.filter(([k]) => x[k] != null).map(([k, label]) => `${shipNames[ship]?.[0] ?? ship} ${label.toLowerCase()} ${num(x[k]!)}`)),
  ];
}
const onTop = (t: Tuning) => Object.values(t.ships).some((x) => ((x.alloy ?? x.propellant) != null && t.costs !== 100) || (x.minutes != null && t.yardSpeed !== 100) || (x.minutesPerHop != null && t.travelSpeed !== 100));
const plain: Tuning = { production: 100, storage: 100, costs: 100, buildSpeed: 100, yardSpeed: 100, travelSpeed: 100, occupationTime: 100, ships: {} };

export function WorldNumbers() {
  const v = view.value!, set = v.tuning ?? plain, said = changes(set);
  return (
    <section class="stack">
      <h3>World numbers</h3>
      <p class="dim">{said.length ? `Changed by the host: ${said.join(', ')}.` : 'As the rules have them.'}{onTop(set) && ' The percentages apply on top of the ship numbers.'}</p>
      {snapshot.value!.host && <Editor key={v.rulesRevision} set={set} />}
    </section>
  );
}

/** A number box that may stand empty while somebody types. Empty means the number the world began with, which it shows faintly. */
function Box({ name, min, max, value, base, onValue }: { name: string; min: number; max: number; value: number; base: number; onValue: (x: number) => void }) {
  const [text, setText] = useState(String(value));
  return <input name={name} type="number" step={1} min={min} max={max} placeholder={String(base)} value={text} onInput={(e) => { const x = e.currentTarget.value; setText(x); onValue(x === '' ? base : Number(x)); }} />;
}

let open = false; // the form is made anew after each change, and stays as open as it was
function Editor({ set }: { set: Tuning }) {
  const [began, setBegan] = useState<Began | null>(null), [t, setT] = useState<Tuning>(set), [ship, setShip] = useState('raider'), [busy, setBusy] = useState(false);
  useEffect(() => { get<Began>(worldPath('/tuning')).then(setBegan, (e) => toast((e as Error).message, 'bad')); }, []);
  const save = async (next: Tuning) => {
    setBusy(true);
    try { await post(worldPath('/tuning'), next); toast('The numbers are changed for everybody here.', 'good'); await refresh(); } catch (e) { toast((e as Error).message, 'bad'); } finally { setBusy(false); }
  };
  if (!began) return null;
  const spec = began.ships[ship], mine = t.ships[ship] ?? {};
  const setStat = (k: Stat, x: number) => {
    const now: ShipTuning = { ...mine, [k]: x === spec[k] ? undefined : x }, ships = { ...t.ships, [ship]: now };
    if (Object.values(now).every((y) => y == null)) delete ships[ship];
    setT({ ...t, ships });
  };
  return (
    <details class="numbers" open={open} onToggle={(e) => { open = e.currentTarget.open; }}>
      <summary>Change them</summary>
      <form class="stack" onSubmit={(e) => { e.preventDefault(); void save(t); }}>
        <p class="dim">In percent of normal. More is more: 200 builds twice as fast or costs twice as much.</p>
        <div class="grid">
          {percents.map(([k, label, min, max]) => <label key={k}><span>{label}, %</span><Box name={k} min={min} max={max} value={t[k]} base={100} onValue={(x) => setT({ ...t, [k]: x })} /></label>)}
          {counts.map(([k, label, max, base]) => <label key={k}><span>{label}</span><Box name={k} min={1} max={max} value={t[k] ?? base(began)} base={base(began)} onValue={(x) => setT({ ...t, [k]: x === base(began) ? undefined : x })} /></label>)}
        </div>
        <label><span>Ship</span><select name="tune-ship" value={ship} onChange={(e) => setShip(e.currentTarget.value)}>{Object.keys(began.ships).map((k) => <option key={k} value={k}>{title(shipNames[k]?.[0] ?? k)}{t.ships[k] ? ' (changed)' : ''}</option>)}</select></label>
        <div class="grid" key={ship}>
          {stats.map(([k, label, max]) => <label key={k}><span>{label}{mine[k] != null && <span class="dim"> (was {num(spec[k])})</span>}</span><Box name={`ship-stat-${k}`} min={least(spec, k)} max={max} value={mine[k] ?? spec[k]} base={spec[k]} onValue={(x) => setStat(k, x)} /></label>)}
        </div>
        <p class="dim">These are the ship's own numbers. The percentages for costs, shipbuilding and travel apply on top of them.</p>
        <p class="dim">Work in the queues speeds up or slows down at once. Fleets already flying and sieges already begun keep their times.</p>
        <div class="row wrap"><button class="primary" disabled={busy}>Apply</button>{changes(set).length > 0 && <button type="button" disabled={busy} onClick={() => void save(plain)}>Back to normal</button>}</div>
      </form>
    </details>
  );
}
