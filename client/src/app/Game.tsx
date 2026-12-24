import { useEffect } from 'preact/hooks';
import { Icon } from '../ui/bits';
import { draft, drawer, link, openReport, select, selected, snapshot, type Drawer } from '../core/store';
import { StarChart } from '../map/StarChart';
import { Inspector } from '../map/Inspector';
import { ResourceBar } from '../colony/ResourceBar';
import { EmpirePane } from '../colony/EmpirePane';
import { OrderComposer } from '../orders/OrderComposer';
import { ArrivalsPane } from '../orders/ArrivalsPane';
import { Timeline } from '../orders/Timeline';
import { ReportsPane, reportsBadge } from '../war/ReportsPane';
import { AlliancePane, allianceBadge } from '../alliance/AlliancePane';
import { ActingBar, BotsPane } from '../bots/BotsPane';
import { WorldPane } from './WorldPane';
import { Guide } from '../guide/Guide';
import { HelpPane } from '../guide/HelpPane';
import { AwaySummary } from '../guide/AwaySummary';

const tabs: [Exclude<Drawer, null>, string][] = [['empire', 'Empire'], ['arrivals', 'Arrivals'], ['reports', 'Reports'], ['alliance', 'Alliance'], ['world', 'World'], ['help', 'Guide']];
const botTab: typeof tabs[number] = ['bots', 'Bots'];
const shownTabs = () => (snapshot.value?.host && snapshot.value.view.sandbox ? [...tabs, botTab] : tabs);

export function Game() {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.target as HTMLElement).closest('input, select, textarea') || e.ctrlKey || e.metaKey || e.altKey) return;
      const i = Number(e.key) - 1;
      const tab = shownTabs()[i];
      if (tab) { drawer.value = drawer.value === tab[0] ? null : tab[0]; e.preventDefault(); }
      if (e.key === 'Escape') { if (draft.value) draft.value = null; else if (openReport.value) openReport.value = null; else if (drawer.value) drawer.value = null; else select(null); }
    };
    addEventListener('keydown', onKey);
    return () => removeEventListener('keydown', onKey);
  }, []);
  const d = drawer.value;
  // On a phone there is room for one panel: whichever was asked for last.
  const narrow = () => matchMedia('(max-width: 760px)').matches;
  useEffect(() => { if (d && narrow()) { draft.value = null; select(null); } }, [d]);
  useEffect(() => { if ((selected.value || draft.value) && narrow()) drawer.value = null; }, [selected.value, draft.value]);
  const right = draft.value ? 'order' : selected.value ? 'site' : null;
  const badge: Partial<Record<string, number>> = { reports: reportsBadge.value, alliance: allianceBadge.value };
  return (
    <div class={`game ${d || right ? 'has-pane' : ''}`}>
      <main class="chart"><StarChart /></main>
      <header class="topbar"><ResourceBar /></header>
      <nav class="rail" aria-label="Panels">
        {shownTabs().map(([key, label], i) => (
          <button key={key} aria-pressed={d === key} aria-label={badge[key] ? `${label}, ${badge[key]} new` : label} title={`${label} (${i + 1})`} onClick={() => { drawer.value = d === key ? null : key; }}>
            <Icon name={key} />{!!badge[key] && <span class="badge">{badge[key]}</span>}
          </button>
        ))}
      </nav>
      {d === 'empire' && <EmpirePane />}
      {d === 'arrivals' && <ArrivalsPane />}
      {d === 'reports' && <ReportsPane />}
      {d === 'alliance' && <AlliancePane />}
      {d === 'world' && <WorldPane />}
      {d === 'help' && <HelpPane />}
      {d === 'bots' && shownTabs().includes(botTab) && <BotsPane />}
      {right === 'order' ? <OrderComposer /> : right === 'site' ? <Inspector /> : null}
      <div class="bottom"><Timeline /></div>
      <Guide />
      <ActingBar />
      <AwaySummary />
      {link.value === 'lost' && <div class="lost" role="alert">Connection lost. Trying again…</div>}
    </div>
  );
}
