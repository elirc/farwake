import './war.css';
import { signal } from '@preact/signals';
import { useEffect, useRef, useState } from 'preact/hooks';
import { get } from '../core/api';
import { ago } from '../core/format';
import { drawer, now, openReport, sites, worldPath } from '../core/store';
import type { ReportHead } from '../core/types';
import { Icon, Pane } from '../ui/bits';
import { stamp } from '../colony/stock';
import { BattleView, type BattleBody } from './BattleView';
import { ScoutLostView, ScoutView, TransferView, type LostBody, type ScoutBody, type TransferBody } from './OtherReports';
import { failed, heads, isNew, markRead, reload, verdicts, watching } from './reports';
export { reportsBadge } from './reports';

type Full = ReportHead & { body: unknown };
const bodies = new Map<string, Full>();
const filters: [string, string, (k: string) => boolean][] = [
  ['all', 'All', () => true], ['battle', 'Battles', (k) => k === 'battle'], ['transfer', 'Takeovers', (k) => k === 'transfer'], ['scout', 'Scouting', (k) => k.startsWith('scout')],
];
const filter = signal('all');
let cameFrom: string | null = null;

export function ReportsPane() {
  useEffect(() => { watching.value = true; return () => { watching.value = false; openReport.value = null; cameFrom = null; }; }, []);
  const id = openReport.value;
  // Escape and the close button step back from a report to the list, then close the list.
  const close = () => { if (openReport.value) openReport.value = null; else drawer.value = null; };
  return <Pane title={id ? 'Report' : 'Reports'} label="Reports" side="left" tall onClose={close}>{id ? <Report key={id} id={id} /> : <List />}</Pane>;
}

const icons: Record<string, string> = {
  battle: 'M5 4l10 11M19 4L9 15M4 14l6 6M20 14l-6 6M5.5 18.5L3 21M18.5 18.5L21 21', transfer: 'M7 21V4M7 5h11l-3 4 3 4H7M4 21h6',
  scout: 'M3 12q9-10 18 0-9 10-18 0zM12 9a3 3 0 100 6 3 3 0 000-6z', 'scout-lost': 'M3 12q9-10 18 0-9 10-18 0zM4 20L20 4',
};
const KindMark = ({ kind }: { kind: string }) => <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d={icons[kind] ?? icons.battle} /></svg>;

function List() {
  const all = heads.value, ref = useRef<HTMLUListElement>(null);
  useEffect(() => { if (cameFrom) ref.current?.querySelector<HTMLElement>(`[data-report="${cameFrom}"]`)?.focus(); cameFrom = null; }, []);
  if (!all) return failed.value ? <p class="foe">The reports did not load. <button class="link" onClick={reload}>Try again</button></p> : <p class="dim">Fetching reports…</p>;
  if (!all.length) return <p class="dim">No reports yet. Every battle, scouting run and takeover you are part of is written up here, with the sums.</p>;
  const match = filters.find(([k]) => k === filter.value)![2], shown = all.filter((r) => match(r.kind)), fresh = all.filter(isNew).length;
  return (
    <div class="reports">
      <div class="report-filter" role="group" aria-label="Show">{filters.map(([k, label, ok]) => <button key={k} class="quiet" aria-pressed={filter.value === k} onClick={() => { filter.value = k; }}>{label} <span class="mono dim">{all.filter((r) => ok(r.kind)).length}</span></button>)}</div>
      {fresh > 0 && <p class="spread"><span class="threat">{fresh} new</span><button class="link" onClick={() => markRead(all.reduce((a, b) => (isNew(b) && Number(b.id.slice(1)) > Number(a.id.slice(1)) ? b : a)).id)}>Mark all as read</button></p>}
      {!shown.length && <p class="dim">None of this kind yet.</p>}
      <ul ref={ref}>{shown.map((r) => <li key={r.id}><Row r={r} /></li>)}</ul>
    </div>
  );
}

function Row({ r }: { r: ReportHead }) {
  const said = verdicts.value.get(r.id), fresh = isNew(r);
  // The server tells each captain of a takeover in their own words: "X is yours. Build and launch from it now."
  const cut = r.kind === 'transfer' && said ? said.indexOf('. ') : -1, title = cut > 0 ? said!.slice(0, cut) : r.title;
  const line = r.kind === 'scout-lost' ? 'More enemy scouts were on patrol than you sent.' : cut > 0 ? said!.slice(cut + 2) : said === `${title}.` ? undefined : said?.replace(`${r.title}. `, '');
  return (
    <button class={`report-row ${fresh ? 'new' : ''}`} data-report={r.id} onClick={() => { openReport.value = r.id; }}>
      <KindMark kind={r.kind} />
      <span><strong>{title}</strong>{line && <span class="line2">{line}</span>}</span>
      <span class="when">{fresh && <b class="threat">new</b>}<time>{ago(now.value - r.atMs)}</time></span>
    </button>
  );
}

function Report({ id }: { id: string }) {
  const [full, setFull] = useState<Full | null>(bodies.get(id) ?? null), [error, setError] = useState(''), ref = useRef<HTMLDivElement>(null);
  const fetchIt = () => { setError(''); get<Full>(worldPath(`/reports/${id}`)).then((r) => { bodies.set(id, r); setFull(r); }, (e) => setError(e.message)); };
  useEffect(() => {
    cameFrom = id;
    if (!full) fetchIt();
    ref.current?.closest('.body')?.scrollTo(0, 0);
    ref.current?.focus({ preventScroll: true });
  }, [id]);
  useEffect(() => { if (full) markRead(id); }, [full]);
  const site = sites.value.get(full?.siteId ?? '');
  return (
    <div class="report" ref={ref} tabIndex={-1}>
      <div class="report-top"><button class="quiet" onClick={() => { openReport.value = null; }}><Icon name="list" size={18} /> All reports</button>{full && <span class="dim">{full.title}<br /><time>{stamp(full.atMs)}</time>, {ago(now.value - full.atMs)}</span>}</div>
      {error && <p class="foe" role="alert">{error} <button class="link" onClick={fetchIt}>Try again</button></p>}
      {!full && !error && <p class="dim">Unfolding the report…</p>}
      {full?.kind === 'battle' && <BattleView b={full.body as BattleBody} site={site} />}
      {full?.kind === 'transfer' && <TransferView b={full.body as TransferBody} site={site} />}
      {full?.kind === 'scout' && <ScoutView b={full.body as ScoutBody} site={site} />}
      {full?.kind === 'scout-lost' && <ScoutLostView b={full.body as LostBody} site={site} />}
    </div>
  );
}
