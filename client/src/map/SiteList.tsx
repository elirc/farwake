import { useState } from 'preact/hooks';
import { siteName, span } from '../core/format';
import { activeColony, forecastAt, now, rules, select, selected, view } from '../core/store';
import type { Site } from '../core/types';
import { clockTime } from './clock';
import { captain, kindText, spoken } from './describe';
import { OwnerMark, relationOf, SiteGlyph, TraitGlyph } from './glyphs';
import { ringNames } from './orbit';
import { hopsAway } from './state';

type Kind = 'all' | 'own' | 'ally' | 'foe' | 'settlement' | 'outpost' | 'relay' | 'berth' | 'trouble';
const kinds: [Kind, string][] = [['all', 'Every site'], ['own', 'Yours'], ['ally', 'Allied'], ['foe', 'Rival colonies'], ['settlement', 'Settlements'], ['outpost', 'Outposts'], ['relay', 'Relays'], ['trouble', 'Occupied or threatened'], ['berth', 'Sealed berths']];

export function SiteList() {
  const v = view.value!, hops = hopsAway.value, from = activeColony.value, at = forecastAt.value;
  const [text, setText] = useState(''), [kind, setKind] = useState<Kind>('all'), [sort, setSort] = useState<'hops' | 'name' | 'ring'>('hops');
  const threatened = new Set(v.threats.map((t) => t.targetId));
  const fits = (s: Site) => {
    const q = text.trim().toLowerCase(), rel = relationOf(s);
    if (q && ![s.name, s.id, captain(s.ownerId), rules.value!.traits[s.trait]?.label ?? ''].some((x) => x.toLowerCase().includes(q))) return false;
    switch (kind) {
      case 'all': return true;
      case 'own': case 'ally': case 'foe': return rel === kind;
      case 'relay': return s.relay;
      case 'trouble': return !!s.occupation || threatened.has(s.id);
      default: return s.kind === kind;
    }
  };
  const rows = v.sites.filter(fits).sort((a, b) => (sort === 'hops' ? (hops.get(a.id) ?? 99) - (hops.get(b.id) ?? 99) : sort === 'ring' ? a.ring - b.ring || a.index - b.index : 0) || a.name.localeCompare(b.name));
  return (
    <section class="site-list" aria-label="List of sites">
      <div class="list-tools">
        <label><span>Find</span><input type="search" value={text} placeholder="Name, captain or trait" onInput={(e) => setText(e.currentTarget.value)} /></label>
        <label><span>Show</span><select value={kind} onChange={(e) => setKind(e.currentTarget.value as Kind)}>{kinds.map(([k, n]) => <option key={k} value={k}>{n}</option>)}</select></label>
        <label><span>Order by</span><select value={sort} onChange={(e) => setSort(e.currentTarget.value as 'hops')}><option value="hops">Distance</option><option value="name">Name</option><option value="ring">Ring</option></select></label>
      </div>
      <p class="list-note">{rows.length} {rows.length === 1 ? 'site' : 'sites'}. Hops from {siteName(from)}{at == null ? ' now' : ` as forecast for ${clockTime(at)}`}.</p>
      <ul>
        {rows.map((s) => (
          <li key={s.id}>
            <button data-site={s.id} aria-pressed={selected.value === s.id} aria-label={spoken(s, hops.get(s.id), from)} onClick={() => select(s.id)}>
              <SiteGlyph site={s} size={38} />
              <span class="li-name"><b>{s.name}</b><small>{kindText(s)}, {ringNames[s.ring].toLowerCase()} ring</small></span>
              <span class="li-owner">{s.ownerId && s.access !== 'own' ? <><OwnerMark playerId={s.ownerId} size={18} /> {captain(s.ownerId)}</> : ''}</span>
              <span class="li-trait">{s.kind !== 'berth' && <><TraitGlyph trait={s.trait} size={16} /> {rules.value!.traits[s.trait]?.label}</>}</span>
              <span class="li-state">{at != null ? '' : s.occupation ? (s.occupation.contestedUntilMs != null ? 'Contested' : `Occupied${s.occupation.endsMs != null ? `, ${span(s.occupation.endsMs - now.value)}` : ''}`) : threatened.has(s.id) ? 'Fleet incoming' : s.intel ? `Seen ${span(now.value - s.intel.atMs)} ago` : ''}</span>
              <span class="li-hops">{s.id === from ? 'here' : <><b>{hops.get(s.id)}</b> {hops.get(s.id) === 1 ? 'hop' : 'hops'}</>}</span>
            </button>
          </li>
        ))}
      </ul>
      {rows.length === 0 && <p class="dim">No site matches. Clear the search or show every site.</p>}
    </section>
  );
}
