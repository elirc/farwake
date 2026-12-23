import type { ComponentChildren } from 'preact';
import { useState } from 'preact/hooks';
import { span } from '../core/format';
import { sites, snapshot } from '../core/store';
import { Countdown, When } from '../ui/bits';

/** 5 m, 1 h 20 m, 14 m 09 s. Whole minutes lose their seconds, and it never breaks across lines. */
export const brief = (ms: number) => span(ms).replace(/ 00 [ms]$/, '').replaceAll(' ', '\u00a0');
/** Time left, and the hour on the clock where world time runs at the pace of the clock. */
export const Until = ({ at }: { at: number }) => <><Countdown to={at} />{snapshot.value!.speed === 1 && at > 0 && <span class="dim"> (<When at={at} />)</span>}</>;
export const spare = (ms: number, before: boolean) => (ms > 0 ? `${brief(ms)} before the deadline` : ms === 0 ? (before ? 'the same instant, which is too late' : 'exactly on the deadline, which still counts') : `${brief(-ms)} too late`);

/** Asks in place before doing something that cannot be taken back. */
export function Confirm({ label, ask, yes, onYes, quiet }: { label: string; ask: ComponentChildren; yes: string; onYes: () => unknown; quiet?: boolean }) {
  const [sure, setSure] = useState(false);
  if (!sure) return <button class={quiet ? 'link dim' : ''} onClick={() => setSure(true)}>{label}</button>;
  return (
    <div class="confirm" role="group" aria-label={label} onKeyDown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); setSure(false); } }}>
      <p>{ask}</p>
      <div class="row wrap"><button class="danger" ref={(b) => b?.focus()} onClick={async () => { await onYes(); setSure(false); }}>{yes}</button><button onClick={() => setSure(false)}>Keep things as they are</button></div>
    </div>
  );
}

const rings = ['Inner ring', 'Middle ring', 'Outer ring'];
export const SiteChoice = ({ value, onChange }: { value: string; onChange: (id: string) => void }) => (
  <label><span>Where</span>
    <select value={value} onChange={(e) => onChange(e.currentTarget.value)}>
      <option value="" disabled>Choose a moon</option>
      {rings.map((r, i) => <optgroup key={r} label={r}>{[...sites.value.values()].filter((s) => s.ring === i).sort((a, b) => a.name.localeCompare(b.name)).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</optgroup>)}
    </select>
  </label>
);
