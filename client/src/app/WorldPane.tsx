import { useEffect, useState } from 'preact/hooks';
import { del, get, post } from '../core/api';
import { localTime, playerName, span } from '../core/format';
import { soundOn, toggleSound } from '../core/sound';
import { beat, drawer, now, order, refresh, rules, select, snapshot, toast, view, worldPath } from '../core/store';
import { Pane, SiteLink } from '../ui/bits';
import { go } from './App';
import { WorldNumbers } from './WorldNumbers';

interface Invites { free: number; vacant: { id: string; name: string }[]; invites: { id: string; seatId?: string; expiresUtc: string; revokedUtc?: string; maxUses: number; uses: number }[] }
interface HistoryRow { id: number; atMs: number; kind: string; siteId?: string; text: string }

export function WorldPane() {
  const v = view.value!, s = snapshot.value!;
  const [history, setHistory] = useState<HistoryRow[]>([]);
  useEffect(() => { get<HistoryRow[]>(worldPath('/history')).then(setHistory).catch(() => {}); }, [beat.value]);
  const [ask, setAsk] = useState<string | null>(null); // whose seat to empty, or 'close'
  const remove = async (id: string) => { setAsk(null); try { await del(worldPath(`/members/${id}`)); toast('The seat is empty. Invite somebody to take it over.', 'good'); await refresh(); } catch (e) { toast((e as Error).message, 'bad'); } };
  const close = async () => { try { await post(worldPath('/close')); go('/'); } catch (e) { toast((e as Error).message, 'bad'); } };
  return (
    <Pane title={v.name} label="World" side="left" onClose={() => { drawer.value = null; }} tall footer={<button class="quiet" onClick={() => go('/')}>Leave for your worlds</button>}>
      <div class="stack">
        <Relays />
        {s.host && <Friends />}
        {s.host && v.sandbox && <SandboxClock />}
        {v.sandbox && <WorldNumbers />}
        {v.restWindows && <Rest />}
        <section class="stack">
          <h3>Captains</h3>
          {s.host && v.sandbox && <div><button onClick={() => { drawer.value = 'bots'; }}>Add and control bots</button></div>}
          {v.players.map((p) => <div class="spread wrap" key={p.id}><button class="link" onClick={() => select(v.sites.find((x) => x.ownerId === p.id)?.id ?? null)}>{p.name}{p.allianceTag ? ` [${p.allianceTag}]` : ''}</button><span class="dim">{p.id === v.me.id ? 'you · ' : p.rival ? 'server-run · ' : p.bot ? 'bot · ' : p.vacant ? 'empty seat · ' : ''}{p.protected ? 'protected · ' : ''}{p.colonies} {p.colonies === 1 ? 'colony' : 'colonies'}{s.host && !p.rival && !p.vacant && p.id !== s.seat && <> · <button class="link" onClick={() => setAsk(ask === p.id ? null : p.id)}>Remove<span class="sr"> {p.name}</span></button></>}</span>
            {ask === p.id && <div class="row wrap"><span>{p.bot ? `${p.name} stops playing.` : `${p.name} loses access.`} Their colonies, ships, reports and alliance stay with the seat, for whoever you invite next.</span><button class="primary" onClick={() => void remove(p.id)}>Yes, remove {p.name}</button><button onClick={() => setAsk(null)}>Keep</button></div>}</div>)}
        </section>
        <section class="stack">
          <h3>Sound</h3>
          <label class="row"><input type="checkbox" checked={soundOn.value} onChange={toggleSound} /> <span>Soft tones for orders, threats and new colonies</span></label>
        </section>
        <section class="stack">
          <h3>History</h3>
          {history.length === 0 && <p class="dim">Nothing has changed hands yet.</p>}
          {history.map((h) => <p key={h.id}><time class="dim">{localTime(h.atMs)}</time> {h.text}</p>)}
        </section>
        {s.host && (
          <section class="stack">
            <h3>Close this world</h3>
            {ask === 'close'
              ? <div class="row wrap"><span>It stops where it is, for everybody. Nothing is deleted, and you can reopen it from your worlds.</span><button class="primary" onClick={() => void close()}>Close it</button><button onClick={() => setAsk(null)}>Keep it open</button></div>
              : <div><button onClick={() => setAsk('close')}>Close this world</button></div>}
          </section>
        )}
      </div>
    </Pane>
  );
}

function Relays() {
  const v = view.value!, r = rules.value!, vic = v.victory;
  const held = vic.elapsedMs + (vic.runningSinceMs != null ? now.value - vic.runningSinceMs : 0);
  const holder = vic.holder ? (vic.holder.startsWith('p:') ? playerName(vic.holder.slice(2)) : v.players.find((p) => p.allianceId === vic.holder!.slice(2))?.allianceTag ?? 'An alliance') : null;
  return (
    <section class="stack">
      <h3>The three relays</h3>
      <p>Hold one relay on each ring at the same time for {r.victoryHours} hours, alone or with your alliance.</p>
      {v.sites.filter((x) => x.relay).map((x) => <div class="spread" key={x.id}><SiteLink id={x.id} /><span class="dim">{playerName(x.ownerId)}{x.occupation ? `, under occupation by ${playerName(x.occupation.occupierId)}` : ''}</span></div>)}
      {vic.winner ? <p class="good">{vic.winnerName} won on {localTime(vic.wonMs!)}. The world goes on.</p>
        : holder ? <p class="threat">{holder} holds all three. {vic.runningSinceMs == null ? 'The count is paused by an occupation.' : `${span(r.victoryHours * 3_600_000 - held)} to victory.`}</p>
        : <p class="dim">Nobody holds all three.</p>}
    </section>
  );
}

function Friends() {
  const [data, setData] = useState<Invites | null>(null);
  const [made, setMade] = useState<{ url: string; who: string } | null>(null);
  const load = () => get<Invites>(worldPath('/invites')).then(setData).catch(() => {});
  useEffect(() => { void load(); }, [beat.value]); // a friend who joins or leaves changes the world
  const invite = async (seat?: { id: string; name: string }) => {
    try {
      const r = await post<{ path: string }>(worldPath('/invites'), { seatId: seat?.id ?? null, maxUses: 1, hours: 72 });
      setMade({ url: location.origin + r.path, who: seat ? `for ${seat.name}'s seat` : 'for one friend' });
      await load();
    } catch (e) { toast((e as Error).message, 'bad'); }
  };
  if (!data) return null;
  const live = data.invites.filter((i) => !i.revokedUtc && i.uses < i.maxUses && new Date(i.expiresUtc + (i.expiresUtc.endsWith('Z') ? '' : 'Z')) > new Date());
  return (
    <section class="stack">
      <h3>Invite friends</h3>
      {data.vacant.map((x) => <button key={x.id} onClick={() => invite(x)}>Invite someone to play {x.name}</button>)}
      {data.free > 0 ? <button onClick={() => invite()}>Make an invitation link</button> : data.vacant.length === 0 && <p class="dim">Every seat is taken.</p>}
      {made && <label><span>Link {made.who}. Works once, for 72 hours. It is shown only now.</span><input readOnly value={made.url} onFocus={(e) => e.currentTarget.select()} /></label>}
      {made && <button onClick={() => navigator.clipboard?.writeText(made.url).then(() => toast('Link copied.', 'good'), () => toast('Select the link and copy it.', 'bad'))}>Copy link</button>}
      {live.map((i) => <div class="spread" key={i.id}><span class="dim">Unused link, expires {new Date(i.expiresUtc + (i.expiresUtc.endsWith('Z') ? '' : 'Z')).toLocaleDateString()}</span><button class="link" onClick={async () => { await del(worldPath(`/invites/${i.id}`)); await load(); }}>Withdraw</button></div>)}
    </section>
  );
}

function SandboxClock() {
  const s = snapshot.value!;
  const [sure, setSure] = useState(false);
  const act = async (body: unknown) => { try { await post(worldPath('/clock'), body); await refresh(); } catch (e) { toast((e as Error).message, 'bad'); } };
  return (
    <section class="stack">
      <h3>Sandbox time</h3>
      <div class="row wrap">
        <button onClick={() => act({ action: 'next' })}>To next event</button>
        <button onClick={() => act({ action: 'skip', ms: 3_600_000 })}>Skip an hour</button>
        <button onClick={() => act({ action: s.paused ? 'resume' : 'pause' })}>{s.paused ? 'Resume' : 'Pause'}</button>
      </div>
      <label><span>Speed</span><select value={String(s.speed)} onChange={(e) => act({ action: 'speed', speed: Number(e.currentTarget.value) })}>{[...new Set([1, 10, 60, 240, 900, s.speed])].sort((a, b) => a - b).map((x) => <option value={x}>{x === 1 ? 'Real time' : `${x} times faster`}</option>)}</select></label>
      <form class="row exact" key={s.speed} onSubmit={(e) => { e.preventDefault(); void act({ action: 'speed', speed: Number(new FormData(e.currentTarget).get('exact')) }); }}>
        <label><span>Or exactly this many times faster (1 to 3600)</span><input name="exact" type="number" min={1} max={3600} required defaultValue={s.speed} /></label><button>Set speed</button>
      </form>
      {s.behind && <p class="threat" role="status">There is more going on than this computer can work out at {s.speed} times normal speed. Time runs as fast as it can.</p>}
      {s.fixture && (sure
        ? <div class="row wrap"><span>Everyone in this sandbox returns to the opening position. World numbers and bots stay as you set them.</span><button class="primary" onClick={() => { setSure(false); void act({ action: 'restore' }); }}>Restore it</button><button onClick={() => setSure(false)}>Keep playing</button></div>
        : <button onClick={() => setSure(true)}>Restore the opening position</button>)}
    </section>
  );
}

function Rest() {
  const me = view.value!.me, r = rules.value!;
  const show = (h?: number) => { if (h == null) return 'none'; const d = new Date(); d.setUTCHours(h, 0, 0, 0); return `${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })} your time`; };
  const pending = me.pendingRestFromMs != null && me.pendingRestFromMs > now.value;
  const current = me.pendingRestFromMs != null && !pending ? me.pendingRestStartHour : me.restStartHour;
  return (
    <section class="stack">
      <h3>Rest window</h3>
      <p>For {r.restHours} hours a day, occupations of your colonies make no progress. Yours begins at {show(current)}.{pending && ` It changes to ${show(me.pendingRestStartHour)} in ${span(me.pendingRestFromMs! - now.value)}.`}</p>
      <label><span>Move it to start at (takes {r.restNoticeHours} hours to apply)</span><select value="" onChange={(e) => { const d = new Date(); d.setHours(Number(e.currentTarget.value), 0, 0, 0); void order('rest.set', { startHourUtc: d.getUTCHours() }); }}><option value="" disabled>Choose an hour</option>{Array.from({ length: 24 }, (_, h) => <option value={h}>{String(h).padStart(2, '0')}:00</option>)}</select></label>
    </section>
  );
}
