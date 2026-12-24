import { useEffect, useState } from 'preact/hooks';
import { get, post, refreshSession } from '../core/api';
import { user } from '../core/store';
import { go } from './App';

interface WorldRow { id: string; name: string; sandbox: boolean; fixture?: string; host: boolean; createdUtc: string; players: number; closed: boolean }
/** Rest is suggested as 23:00 to 07:00 wherever the player is. */
export const localToUtcHour = (h: number) => { const d = new Date(); d.setHours(h, 0, 0, 0); return d.getUTCHours(); };

export function Harbour() {
  const [worlds, setWorlds] = useState<WorldRow[] | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => { get<WorldRow[]>('/api/worlds').then(setWorlds).catch((e) => setError(e.message)); }, []);
  const open = worlds?.filter((w) => !w.closed) ?? [], closed = worlds?.filter((w) => w.closed) ?? [];
  const reopen = async (id: string) => { setError(''); try { await post(`/api/worlds/${id}/reopen`); go(`/w/${id}`); } catch (e) { setError((e as Error).message); } };
  const start = async (url: string, body: unknown) => {
    setBusy(true); setError('');
    try { go(`/w/${(await post<{ worldId: string }>(url, body)).worldId}`); } catch (e) { setError((e as Error).message); }
    finally { setBusy(false); }
  };
  const prove = (e: Event) => {
    e.preventDefault();
    void start('/api/sandboxes', { fixture: 'proving-ground', callSign: user.value, bots: Number(new FormData(e.currentTarget as HTMLFormElement).get('bots')) });
  };
  const create = (e: Event) => {
    e.preventDefault();
    const f = new FormData(e.target as HTMLFormElement);
    void start('/api/worlds', { name: f.get('name'), callSign: f.get('callSign'), seats: Number(f.get('seats')), rivals: Number(f.get('rivals')), restStartHourUtc: localToUtcHour(Number(f.get('rest'))) });
  };
  return (
    <main class="door" style={{ placeItems: 'start center' }}>
      <div class="harbour">
        <header class="spread"><h1>Farwake</h1><span class="row"><span class="dim">{user.value}</span><button class="quiet" onClick={async () => { await post('/api/logout'); await refreshSession(); user.value = null; }}>Sign out</button></span></header>
        {error && <p class="foe" role="alert">{error}</p>}
        {open.length > 0 && (
          <section>
            <h2>Your worlds</h2>
            {open.map((w) => (
              <div class="world-row" key={w.id}>
                <div><h3>{w.name}</h3><p class="dim">{w.sandbox ? 'Private sandbox, 60 times faster' : 'Ordinary world, real time'} · {w.players} {w.players === 1 ? 'captain' : 'captains'}{w.host ? ' · you host' : ''}</p></div>
                <button class={w === open[0] ? 'primary' : ''} onClick={() => go(`/w/${w.id}`)}>Enter</button>
              </div>
            ))}
          </section>
        )}
        {closed.length > 0 && (
          <details>
            <summary>Closed worlds ({closed.length})</summary>
            {closed.map((w) => <div class="world-row" key={w.id}><div><h3>{w.name}</h3><p class="dim">Standing still since {w.host ? 'you' : 'its host'} closed it. Nothing is lost.</p></div>{w.host && <button onClick={() => void reopen(w.id)}>Reopen</button>}</div>)}
          </details>
        )}
        <div class="two">
          <section class="stack">
            <h2>Learn in a fast sandbox</h2>
            <p>A private world of your own at 60 times speed. Capture a defended colony from a rival in under fifteen minutes, then launch from it.</p>
            <button class={open.length ? '' : 'primary'} disabled={busy} onClick={() => start('/api/sandboxes', { fixture: 'first-wake', callSign: user.value })}>Start the guided sandbox</button>
            <p class="dim">Or set up a three-captain skirmish and invite two friends into the other seats.</p>
            <button disabled={busy} onClick={() => start('/api/sandboxes', { fixture: 'cinder-crossing', callSign: user.value })}>Start Cinder Crossing</button>
            <p class="dim">Or take over an established empire against three rivals, with an empty seat beside you for an ally.</p>
            <button disabled={busy} onClick={() => start('/api/sandboxes', { fixture: 'long-frontier', callSign: user.value })}>Start Long Frontier</button>
            <form class="stack" onSubmit={prove}>
              <p class="dim">Or test alone against bots that stand in for players. You can add more, give their orders and play their seats.</p>
              <label><span>Bots to begin with</span><input name="bots" type="number" min={0} max={10} defaultValue={4} required /></label>
              <div><button disabled={busy}>Open a proving ground</button></div>
            </form>
          </section>
          <form class="stack" onSubmit={create}>
            <h2>Found an ordinary world</h2>
            <p>Runs in real time, day and night, for 3 to 20 captains. You invite the rest.</p>
            <label><span>World name</span><input name="name" required maxLength={24} placeholder="The Long Watch" /></label>
            <label><span>Your call sign</span><input name="callSign" required minLength={2} maxLength={24} defaultValue={user.value ?? ''} /></label>
            <div class="row">
              <label style={{ flex: 1 }}><span>Berths</span><input name="seats" type="number" min={3} max={20} defaultValue={6} /></label>
              <label style={{ flex: 1 }}><span>Server-run rivals</span><input name="rivals" type="number" min={0} max={8} defaultValue={2} /></label>
            </div>
            <label><span>Your eight rest hours begin at (your local time)</span><select name="rest">{Array.from({ length: 24 }, (_, h) => <option value={h} selected={h === 23}>{String(h).padStart(2, '0')}:00</option>)}</select></label>
            <button disabled={busy}>Create world</button>
          </form>
        </div>
      </div>
    </main>
  );
}
