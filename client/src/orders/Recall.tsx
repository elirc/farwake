import { useEffect, useState } from 'preact/hooks';
import { ships, siteName } from '../core/format';
import { order, sites, view } from '../core/store';
import type { Fleet } from '../core/types';

/** Why a fleet cannot be called back, null when it can, undefined when the question does not arise. */
export function recallBar(f: Fleet): string | null | undefined {
  if (f.ownerId !== view.value!.me.id || f.state === 'returning' || f.state === 'adrift') return undefined;
  if (f.state !== 'outbound' && f.state !== 'support' && sites.value.get(f.targetId)?.occupation?.contestedUntilMs != null) return 'Locked in a contested orbit';
  return f.state === 'relief' ? undefined : null;
}

/** Asks once before giving up an occupation, because that cannot be undone. */
export function Recall({ fleet: f, named }: { fleet: Fleet; named?: boolean }) {
  const [sure, setSure] = useState(false), [busy, setBusy] = useState(false), bar = recallBar(f);
  useEffect(() => { if (!sure) return; const t = setTimeout(() => setSure(false), 6000); return () => clearTimeout(t); }, [sure]);
  if (bar === undefined) return null;
  if (bar) return <span class="dim">{bar}</span>;
  const holding = f.state === 'occupying' && !!f.ships.anchor && sites.value.get(f.targetId)?.occupation?.occupierId === f.ownerId
    && !view.value!.fleets.some((x) => x.id !== f.id && x.ownerId === f.ownerId && x.targetId === f.targetId && x.state === 'occupying' && x.ships.anchor);
  const go = async () => { if (holding && !sure) { setSure(true); return; } setBusy(true); await order('fleet.recall', { fleetId: f.id }); setBusy(false); setSure(false); };
  return <button class="recall" disabled={busy} aria-label={sure ? undefined : `${f.state === 'occupying' ? 'Withdraw' : 'Recall'} fleet ${f.id}, ${ships(f.ships)}, ${f.state === 'outbound' ? 'bound for' : 'from'} ${siteName(f.targetId)}`} onClick={go}>{sure ? 'End the occupation?' : `${f.state === 'occupying' ? 'Withdraw' : 'Recall'}${named ? ` ${f.id}: ${ships(f.ships)}` : ''}`}</button>;
}
