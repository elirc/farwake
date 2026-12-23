import { useState } from 'preact/hooks';
import { ago, playerName, siteName } from '../core/format';
import { compose, now, order, selected, view } from '../core/store';
import { Both, Countdown, Icon, SiteLink } from '../ui/bits';
import { brief, SiteChoice } from './parts';

const kinds: Record<string, string> = { watch: 'Watch this', defend: 'Defend this', strike: 'Strike this', scout: 'Scout this' };
const waits = [15, 30, 45, 60, 90, 120, 180, 240, 360, 480, 720, 1440];

/** The rally and the marks allies leave on moons. */
export function Marks({ officer }: { officer: boolean }) {
  const v = view.value!, a = v.alliance!, r = a.rally;
  const [adding, setAdding] = useState(false);
  return (
    <section class="stack">
      <div class="spread"><h3>Marks on the chart</h3>{!adding && <button class="link" onClick={() => setAdding(true)}>Mark a moon</button>}</div>
      {adding && <MarkForm officer={officer} onDone={() => setAdding(false)} />}
      {r && (
        <div class="rally">
          <Icon name="home" size={20} />
          <div>
            <p><b>Rally at <SiteLink id={r.siteId} /></b> within <Countdown to={r.arriveByMs} /></p>
            <p class="dim">Arrive by <Both at={r.arriveByMs} />. Called by {playerName(r.byId)}.</p>
            {r.note && <p class="quote">“{r.note}”</p>}
            <p class="row wrap"><button onClick={() => compose({ targetId: r.siteId })}>Send a fleet there</button>{officer && <button class="quiet" onClick={() => order('alliance.unrally')}>Clear the rally</button>}</p>
          </div>
        </div>
      )}
      {a.pings.length > 0 && (
        <ul class="marks">
          {[...a.pings].reverse().map((p) => (
            <li key={p.id}><span><b>{kinds[p.kind] ?? p.kind}:</b> <SiteLink id={p.siteId} />{p.note && <>. {p.note}</>} <span class="dim">{p.byId === v.me.id ? 'You' : playerName(p.byId)}, {ago(now.value - p.atMs)}</span></span>
              {(officer || p.byId === v.me.id) && <button class="quiet close" aria-label={`Remove the mark on ${siteName(p.siteId)}`} onClick={() => order('alliance.unping', { pingId: p.id }, true)}><Icon name="close" size={16} /></button>}</li>
          ))}
        </ul>
      )}
      {!r && !a.pings.length && !adding && <p class="dim">Nothing is marked. A mark shows on every ally's chart.</p>}
    </section>
  );
}

function MarkForm({ officer, onDone }: { officer: boolean; onDone: () => void }) {
  const [site, setSite] = useState(selected.value ?? '');
  const [kind, setKind] = useState('watch');
  const [note, setNote] = useState('');
  const [wait, setWait] = useState(120);
  const send = async (e: Event) => {
    e.preventDefault();
    const r = kind === 'rally' ? await order('alliance.rally', { siteId: site, arriveByMs: Math.round(now.value) + wait * 60_000, note }) : await order('alliance.ping', { siteId: site, kind, note });
    if (r.ok) onDone();
  };
  return (
    <form class="stack mark-form" onSubmit={send}>
      <SiteChoice value={site} onChange={setSite} />
      <div class="row">
        <label class="grow"><span>What for</span><select value={kind} onChange={(e) => setKind(e.currentTarget.value)}>{Object.entries(kinds).map(([k, t]) => <option key={k} value={k}>{t}</option>)}{officer && <option value="rally">Rally here</option>}</select></label>
        {kind === 'rally' && <label class="grow"><span>Arrive within</span><select value={wait} onChange={(e) => setWait(Number(e.currentTarget.value))}>{waits.map((m) => <option key={m} value={m}>{brief(m * 60_000)}</option>)}</select></label>}
      </div>
      <label><span>Note (optional)</span><input value={note} maxLength={400} onInput={(e) => setNote(e.currentTarget.value)} /></label>
      <div class="row"><button disabled={!site}>{kind === 'rally' ? 'Call the rally' : 'Mark it'}</button><button type="button" class="quiet" onClick={onDone}>Cancel</button></div>
    </form>
  );
}
