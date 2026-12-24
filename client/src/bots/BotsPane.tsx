import { effect, signal } from '@preact/signals';
import { useEffect, useRef, useState } from 'preact/hooks';
import { del, get, post } from '../core/api';
import { localTime, playerName, shipNames, ships, siteName, span, structureNames } from '../core/format';
import { acting, beat, chair, drawer, now, players, refresh, rules, selected, sites, sitIn, toast, view, worldPath } from '../core/store';
import type { Counts } from '../core/types';
import { useStrip } from '../guide/Guide';
import { Pane, SiteLink } from '../ui/bits';
import '../app/numbers.css';
import './bots.css';

type Wish = 'off' | 'low' | 'normal' | 'high';
type Style = 'balanced' | 'raider' | 'builder' | 'idle';
interface Bot {
  id: string; name: string; homeId: string; style: Style; buildSpeed: number; wishes: Record<string, Wish>; autopilot: boolean; social: boolean; everyMinutes: number; allianceTag?: string; invited: boolean;
  colonies: number; ships: Counts; fleetsOut: number; occupying: number; nextLookMs?: number; recent: { atMs: number; text: string }[];
}
interface Bots { bots: Bot[]; max: number; captains: number; vacant: { id: string; name: string }[] }

const styles: [Style, string][] = [['balanced', 'Balanced'], ['raider', 'Raider'], ['builder', 'Builder'], ['idle', 'Idle, never returns']];
const habits: [number, string][] = [[5, 'Every 5 minutes'], [15, 'Every 15 minutes'], [60, 'Every hour'], [240, 'Every 4 hours'], [720, 'Twice a day']];
const orders: [string, string][] = [['scout', 'Scout'], ['raid', 'Raid'], ['conquest', 'Conquer'], ['defend', 'Defend']];

/** The place quick orders aim at. It follows the chart and stays when a phone closes this panel. */
const aimed = signal<string | null>(null);
effect(() => { const s = sites.value.get(selected.value ?? ''); if (s && s.kind !== 'berth') aimed.value = s.id; });
effect(() => { void chair.value; aimed.value = null; });

/** Test controls for the host of a sandbox: stand-ins for people, their orders, and their seats. */
export function BotsPane() {
  const [data, setData] = useState<Bots | null>(null), [error, setError] = useState(''), [busy, setBusy] = useState(false), aim = aimed.value ?? view.value!.me.homeId, setAim = (id: string) => { aimed.value = id; };
  const load = () => get<Bots>(worldPath('/bots')).then((d) => { setData(d); setError(''); }, (e) => setError((e as Error).message));
  useEffect(() => { void load(); }, [beat.value]);
  const run = async (what: () => Promise<{ message?: string } | void>) => {
    setBusy(true);
    try { const r = await what(); if (r?.message) toast(r.message, 'good'); await refresh(); await load(); return true; }
    catch (e) { toast((e as Error).message, 'bad'); return false; } finally { setBusy(false); }
  };
  const command = (id: string, action: string, text?: string) => run(() => post(worldPath(`/bots/${id}/orders`), { action, siteId: aim, text }));
  const build = (id: string, body: unknown) => run(() => post(worldPath(`/bots/${id}/orders`), body));
  const change = (id: string, body: unknown) => run(() => post(worldPath(`/bots/${id}/settings`), body));
  const target = <Target aim={aim} setAim={setAim} />;
  return (
    <Pane title="Bots" label="Bots" side="left" onClose={() => { drawer.value = null; }} tall>
      <div class="stack bots">
        <p class="dim">Bots stand in for real players. They follow the same rules as people and see only what their seat shows. These test controls exist only in sandboxes, for the host.</p>
        {error && <p class="threat" role="alert">{error}</p>}
        {data && <Spawn data={data} busy={busy} run={run} />}
        {data && data.bots.length > 0 && (
          <section class="stack">
            <h3>Orders for bots</h3>
            {target}
            <fieldset disabled={busy}><legend>Every bot</legend>
              <div class="row wrap">
                {orders.map(([k, label]) => <button key={k} onClick={() => void command('all', k)}>{label}</button>)}
                <button onClick={() => void command('all', 'recall')}>Recall all fleets</button>
              </div>
              <div class="row wrap">
                <button onClick={() => void command('all', 'look')}>Take a turn now</button>
                {data.bots.some((b) => b.autopilot) && <button onClick={() => void change('all', { autopilot: false })}>Autopilots off</button>}
                {data.bots.some((b) => !b.autopilot) && <button onClick={() => void change('all', { autopilot: true })}>Autopilots on</button>}
              </div>
              <Building busy={busy} bots={data.bots} change={(body) => void change('all', body)} />
            </fieldset>
            {data.bots.map((b) => <BotCard key={b.id} b={b} aim={aim} busy={busy} run={run} command={command} change={change} build={build} />)}
          </section>
        )}
        {data && <Grant busy={busy} run={run} aim={aim} />}
      </div>
    </Pane>
  );
}

type Run = (what: () => Promise<{ message?: string } | void>) => Promise<boolean>;

function Spawn({ data, busy, run }: { data: Bots; busy: boolean; run: Run }) {
  const [seat, setSeat] = useState(''), [count, setCount] = useState(1), [round, setRound] = useState(0), free = data.max - data.captains, taken = data.vacant.some((v) => v.id === seat);
  if (free <= 0 && !data.vacant.length) return <p class="dim">This world has its {data.max} captains. Send a bot away to make a seat free.</p>;
  const inSeat = taken || free <= 0, one = inSeat || count === 1;
  const add = (e: Event) => {
    e.preventDefault();
    const f = new FormData(e.currentTarget as HTMLFormElement);
    // Afterwards a fresh form: reset() forgets which options were chosen for a start.
    void run(() => post(worldPath('/bots'), {
      count: inSeat ? 1 : count, name: one ? String(f.get('name') || '').trim() || null : null, style: f.get('style') || null, strength: f.get('strength') ?? 'newcomer',
      everyMinutes: Number(f.get('every')), social: f.get('social') === 'on', seatId: inSeat ? seat || data.vacant[0].id : null,
    })).then((ok) => { if (ok) { setRound(round + 1); setSeat(''); setCount(1); } });
  };
  return (
    <form key={round} class="stack" onSubmit={add}>
      <h3>Add bots</h3>
      {data.vacant.length > 0 && <label><span>Where</span><select value={inSeat && !taken ? data.vacant[0].id : seat} onChange={(e) => setSeat(e.currentTarget.value)}>
        {free > 0 && <option value="">A new home</option>}{data.vacant.map((v) => <option key={v.id} value={v.id}>{v.name}'s empty seat</option>)}
      </select></label>}
      <div class="pair">
        {!inSeat && <label><span>How many</span><input type="number" min={1} max={Math.min(10, free)} required value={count} onInput={(e) => setCount(Number(e.currentTarget.value))} /></label>}
        {!inSeat && <label><span>Starting strength</span><select name="strength"><option value="newcomer">Newcomer</option><option value="settled" selected>Settled</option><option value="veteran">Veteran</option></select></label>}
        <label><span>Plays like</span><select name="style"><option value="">A mixture</option>{styles.map(([k, l]) => <option key={k} value={k}>{l}</option>)}</select></label>
        <label><span>Looks at the game</span><select name="every">{habits.map(([k, l]) => <option key={k} value={k} selected={k === 15}>{l}</option>)}</select></label>
      </div>
      {one && <label><span>Name (or leave it to chance)</span><input name="name" maxLength={24} autoComplete="off" /></label>}
      <label class="row"><input type="checkbox" name="social" defaultChecked /> <span>Joins alliances and answers calls for help</span></label>
      <div><button class="primary" disabled={busy}>{one ? 'Add bot' : `Add ${count || ''} bots`}</button></div>
    </form>
  );
}

function Target({ aim, setAim }: { aim: string; setAim: (id: string) => void }) {
  const v = view.value!, who = players.value;
  const groups: [string, typeof v.sites][] = [
    ['Yours', v.sites.filter((s) => s.ownerId === v.me.id)],
    ['Other captains', v.sites.filter((s) => s.ownerId && s.ownerId !== v.me.id)],
    ['Settlements', v.sites.filter((s) => !s.ownerId && s.kind === 'settlement')],
    ['Empty places', v.sites.filter((s) => !s.ownerId && s.kind === 'outpost')],
  ];
  return (
    <label><span>Target. Picking a site on the chart sets it too.</span><select name="aim" value={aim} onChange={(e) => setAim(e.currentTarget.value)}>
      {groups.map(([label, list]) => list.length > 0 && <optgroup key={label} label={label}>{list.map((s) => <option key={s.id} value={s.id}>{s.name} ({s.id}){s.ownerId && s.ownerId !== v.me.id ? `, ${who.get(s.ownerId)?.name}` : ''}</option>)}</optgroup>)}
    </select></label>
  );
}

function BotCard({ b, aim, busy, run, command, change, build }: { build: (id: string, body: unknown) => Promise<boolean>; b: Bot; aim: string; busy: boolean; run: Run; command: (id: string, action: string, text?: string) => Promise<boolean>; change: (id: string, body: unknown) => Promise<boolean> }) {
  const v = view.value!, [sure, setSure] = useState(false), playing = acting.value === b.id;
  const status = b.style === 'idle' && b.autopilot ? 'idle' : !b.autopilot ? 'autopilot off' : b.nextLookMs ? `looks in ${b.nextLookMs > now.value ? span(b.nextLookMs - now.value) : 'a moment'}` : 'autopilot on';
  const play = async () => { if (await change(b.id, { autopilot: false })) await sitIn(b.id); };
  const away = () => run(async () => { await del(worldPath(`/members/${b.id}`)); return { message: `${b.name} has left the game. The seat is empty.` }; });
  const say = (e: Event) => { e.preventDefault(); const form = e.currentTarget as HTMLFormElement; void command(b.id, 'say', String(new FormData(form).get('text'))).then((ok) => { if (ok) form.reset(); }); };
  return (
    <details class="bot" data-bot={b.id}>
      <summary><strong>{b.name}{b.allianceTag ? ` [${b.allianceTag}]` : ''}</strong><span class="dim">{b.colonies} {b.colonies === 1 ? 'colony' : 'colonies'}{b.fleetsOut > 0 && `, ${b.fleetsOut} out`} · {status}</span></summary>
      <fieldset disabled={busy}><legend class="sr">{b.name}</legend>
        <p><SiteLink id={b.homeId} /> <span class="dim">has</span> {ships(b.ships)}{b.occupying > 0 && <span class="threat">. Occupying {b.occupying}</span>}</p>
        <div class="row wrap">{!playing && <button class="primary" onClick={() => void play()}>Play this seat</button>}<button onClick={() => void command(b.id, 'look')}>Take a turn now</button></div>
        <label class="row"><input type="checkbox" checked={b.autopilot} onChange={(e) => void change(b.id, { autopilot: e.currentTarget.checked })} /> <span>Autopilot</span></label>
        <label class="row"><input type="checkbox" checked={b.social} onChange={(e) => void change(b.id, { social: e.currentTarget.checked })} /> <span>Joins alliances and answers calls</span></label>
        <div class="pair">
          <label><span>Plays like</span><select value={b.style} onChange={(e) => void change(b.id, { style: e.currentTarget.value })}>{styles.map(([k, l]) => <option key={k} value={k}>{l}</option>)}</select></label>
          <label><span>Looks at the game</span><select value={String(b.everyMinutes)} onChange={(e) => void change(b.id, { everyMinutes: Number(e.currentTarget.value) })}>{habits.map(([k, l]) => <option key={k} value={k}>{l}</option>)}{!habits.some(([k]) => k === b.everyMinutes) && <option value={b.everyMinutes}>Every {b.everyMinutes} minutes</option>}</select></label>
        </div>
        <Building busy={busy} bots={[b]} change={(body) => void change(b.id, body)} order={(body) => void build(b.id, body)} />
        <p class="dim">Send to {siteName(aim)}:</p>
        <div class="row wrap">
          {orders.map(([k, label]) => <button key={k} onClick={() => void command(b.id, k)}>{label}</button>)}
          {b.fleetsOut > 0 && <button onClick={() => void command(b.id, 'recall')}>Recall fleets</button>}
        </div>
        <div class="row wrap">
          {b.allianceTag ? <><button onClick={() => void command(b.id, 'sos')}>Call for help at the target</button><button onClick={() => void command(b.id, 'leave')}>Leave the alliance</button></>
            : v.alliance && !acting.value && <button onClick={() => void command(b.id, 'ally')}>Bring into {v.alliance.name}</button>}
          {!b.allianceTag && !v.alliance && <span class="dim">Found an alliance and you can bring this bot in.</span>}
        </div>
        {b.allianceTag && <form class="row" onSubmit={say}><label style={{ flex: 1 }}><span>Say in the alliance channel</span><input name="text" required maxLength={400} autoComplete="off" /></label><button style={{ alignSelf: 'end' }}>Say</button></form>}
        {b.recent.length > 0 && <><p class="dim">Latest orders</p><ol class="notes">{[...b.recent].reverse().slice(0, 6).map((n, i) => <li key={i}><time class="dim">{localTime(n.atMs)}</time> {n.text}</li>)}</ol></>}
        {sure ? <div class="row wrap"><span>{b.name} stops playing. The colonies and ships stay with the empty seat.</span><button class="primary" onClick={() => void away()}>Yes, send away</button><button onClick={() => setSure(false)}>Keep</button></div>
          : !playing && <div><button onClick={() => setSure(true)}>Send away</button></div>}
      </fieldset>
    </details>
  );
}

const wishes: [Wish, string][] = [['high', 'A lot'], ['normal', 'As it thinks best'], ['low', 'Little'], ['off', 'Never']];

/** How fast one bot or all of them build, what they prefer, and for one bot what to build now. */
function Building({ bots, busy, change, order }: { busy: boolean; bots: Bot[]; change: (body: unknown) => void; order?: (body: unknown) => void }) {
  const same = <T,>(of: (b: Bot) => T) => (bots.every((b) => of(b) === of(bots[0])) ? of(bots[0]) : undefined);
  const speed = same((b) => b.buildSpeed), homes = view.value!.sites.filter((s) => s.ownerId === bots[0].id);
  const things: [string, string][] = [...Object.entries(structureNames), ...Object.entries(shipNames).map(([k, [, many]]): [string, string] => [k, many[0].toUpperCase() + many.slice(1)])];
  return (
    <details class="building">
      <summary>{order ? 'Building' : 'Building, for every bot'}{speed === undefined ? ', mixed speeds' : speed !== 100 && `, ${speed}% speed`}</summary>
      <div class="stack">
        <form class="row exact" key={String(speed)} onSubmit={(e) => { e.preventDefault(); change({ buildSpeed: Number(new FormData(e.currentTarget).get('speed')) }); }}>
          <label><span>Build speed, % of a person's (10 to 10000)</span><input name="speed" type="number" min={10} max={10000} required defaultValue={speed ?? ''} /></label><button disabled={busy}>Set</button>
        </form>
        <p class="dim">What the autopilot builds</p>
        <div class="grid">
          {things.map(([k, label]) => { const w = same((b) => b.wishes[k] ?? 'normal'); return (
            <label key={k}><span>{label}</span><select name={`wish-${k}`} value={w ?? ''} onChange={(e) => change({ wishes: { [k]: e.currentTarget.value } })}>{!w && <option value="" disabled>Mixed</option>}{wishes.filter(([x]) => x !== 'low' || k !== 'hauler').map(([x, l]) => <option key={x} value={x}>{l}</option>)}</select></label>
          ); })}
        </div>
        {order && homes.length > 0 && (
          <form class="stack" onSubmit={(e) => {
            e.preventDefault();
            const f = new FormData(e.currentTarget), what = String(f.get('what')), ship = what in shipNames;
            order({ action: ship ? 'ships' : 'build', siteId: f.get('at'), text: what, count: ship ? Number(f.get('count')) : 1 });
          }}>
            <p class="dim">Order now, at its normal cost</p>
            <div class="grid">
              <label><span>What</span><select name="what">{things.map(([k, l]) => <option key={k} value={k}>{l}</option>)}</select></label>
              <label><span>How many ships</span><input name="count" type="number" min={1} max={50} required defaultValue={1} /></label>
              <label><span>Where</span><select name="at">{homes.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></label>
              <button disabled={busy}>Order it</button>
            </div>
          </form>
        )}
      </div>
    </details>
  );
}

/** Ships and stock out of nowhere, for setting up a situation. Logged in the world's ledger. */
function Grant({ busy, run, aim }: { busy: boolean; run: Run; aim: string }) {
  const v = view.value!, open = v.sites.filter((s) => s.ownerId && (s.ownerId === v.me.id || players.value.get(s.ownerId)?.bot));
  const [to, setTo] = useState(v.me.homeId);
  useEffect(() => { if (open.some((s) => s.id === aim)) setTo(aim); }, [aim]);
  const give = (e: Event) => {
    e.preventDefault();
    const f = new FormData(e.currentTarget as HTMLFormElement), n = (k: string) => Number(f.get(k)) || 0;
    void run(() => post(worldPath('/grants'), { siteId: to, ships: Object.fromEntries(Object.keys(shipNames).map((k) => [k, n(k)]).filter(([, x]) => x)), alloy: n('alloy'), propellant: n('propellant') }));
  };
  const level = (e: Event) => {
    e.preventDefault();
    const form = e.currentTarget as HTMLFormElement, f = new FormData(form);
    void run(() => post(worldPath('/levels'), { siteId: to, levels: Object.fromEntries([...f].filter(([, x]) => x !== '').map(([k, x]) => [k, Number(x)])) })).then((ok) => { if (ok) form.reset(); });
  };
  return (<>
    <form class="stack" onSubmit={give}>
      <h3>Give ships and stock</h3>
      <label><span>To</span><select name="grant-to" value={to} onChange={(e) => setTo(e.currentTarget.value)}>{open.map((s) => <option key={s.id} value={s.id}>{s.name} ({s.id}), {playerName(s.ownerId)}</option>)}</select></label>
      <div class="trio">
        {Object.entries(shipNames).map(([k, [, many]]) => <label key={k}><span>{many[0].toUpperCase() + many.slice(1)}</span><input name={k} type="number" min={0} max={500} defaultValue={0} /></label>)}
        <label><span>Alloy</span><input name="alloy" type="number" min={0} max={1000000} defaultValue={0} /></label>
        <label><span>Propellant</span><input name="propellant" type="number" min={0} max={1000000} defaultValue={0} /></label>
      </div>
      <div><button disabled={busy}>Give</button></div>
    </form>
    <form class="stack" onSubmit={level}>
      <h3>Set structure levels</h3>
      <p class="dim">At {siteName(to)}, chosen above. Leave a box empty to keep its level.</p>
      <div class="trio">{Object.entries(structureNames).map(([k, label]) => <label key={k}><span>{label}</span><input name={k} type="number" min={1} max={rules.value!.maxLevel} /></label>)}</div>
      <div><button disabled={busy}>Set levels</button></div>
    </form>
  </>
  );
}

/** Says whose seat this is for as long as the host plays a bot's, and leads back. Takes the coach's place, which has nothing to teach a bot. */
export function ActingBar() {
  const ref = useRef<HTMLElement>(null), id = acting.value, v = view.value;
  const shown = !!id && v?.me.id === id;
  useStrip(ref, shown);
  if (!shown) return null;
  const back = async (autopilot: boolean) => {
    try { if (autopilot) await post(worldPath(`/bots/${id}/settings`), { autopilot: true }); } catch (e) { toast((e as Error).message, 'bad'); }
    await sitIn(null);
    drawer.value = 'bots';
  };
  return (
    <aside ref={ref} class="coach done acting" aria-label="Playing a bot's seat">
      <p role="status"><strong>You are playing {v.me.name}, a bot.</strong> You see and command only what this seat can.</p>
      <div class="coach-acts"><button class="primary" onClick={() => void back(true)}>Back to my seat</button><button onClick={() => void back(false)}>Back, autopilot off</button></div>
    </aside>
  );
}
