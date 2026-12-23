import { useEffect, useState } from 'preact/hooks';
import { get } from '../core/api';
import { playerName, ships, siteName } from '../core/format';
import { compose, drawer, forecastAt, now, order, sites, view, worldPath } from '../core/store';
import type { Counts, Side, Sos } from '../core/types';
import { Countdown, Icon, SiteLink } from '../ui/bits';
import { brief, Confirm, spare, Until } from './parts';
import { causeOf, inTime, launchedFor, openSos, standingFor } from './state';

// Mirrors src/Farwake.Sim/Relief.cs.
interface Trip { departMs: number; arriveMs: number; hops: number; fuel: number; marginMs: number; inTime: boolean }
interface Option { siteId: string; available: Counts; ships: Counts; strike: number; guard: number; minutesPerHop: number; now?: Trip; affordable: boolean; fuelShort: number; later?: Trip; waitIsBetter: boolean; blocked?: string }
interface Plan { sosId: string; siteId: string; side: Side; cause: string; deadlineMs: number; before: boolean; laneKey: string; nextTurnMs: number; options: Option[] }

/** Asked again whenever the world changes or the lanes turn. The last answer stays up meanwhile. */
function usePlan(sosId: string) {
  const v = view.value!;
  const [plan, setPlan] = useState<Plan | null>(null);
  const [error, setError] = useState('');
  useEffect(() => {
    let current = true;
    get<Plan>(worldPath(`/relief?sosId=${encodeURIComponent(sosId)}`)).then((p) => { if (current) { setPlan(p); setError(''); } }, (e) => { if (current) setError(e.message); });
    return () => { current = false; };
  }, [sosId, v.version, v.orbit.laneKey]);
  return { plan, error };
}

export function SosCard({ s, only }: { s: Sos; only: boolean }) {
  const v = view.value!, cause = causeOf(s, v), before = s.side === 'occupier' && cause === 'incoming';
  const open = only || openSos.value === s.id;
  const mine = s.byId === v.me.id, name = <SiteLink id={s.siteId} />;
  return (
    <article class="sos-card" data-sos={s.id} aria-label={`SOS, ${siteName(s.siteId)}`}>
      <header>
        <Icon name="sos" size={26} />
        <h3>{mine ? 'You need' : `${playerName(s.byId)} needs`} help {s.side === 'owner' ? <>defending {name}</> : <>holding {name}</>}</h3>
        <p class="deadline"><Countdown to={s.deadlineMs} done="Now" /><span>{{ incoming: 'until they land', occupied: 'until it is lost', contested: 'until the battle', holding: 'still to hold' }[cause]}</span></p>
      </header>
      {!open && <button class="quiet" onClick={() => { openSos.value = s.id; }}>Show who can help</button>}
      {open && <>
        <p><Why s={s} cause={cause} /></p>
        {s.note && <p class="quote">“{s.note}”</p>}
        <Answers s={s} before={before} />
        <Helpers s={s} />
        {(mine || v.alliance!.members.some((m) => m.playerId === v.me.id && m.role !== 'member')) && <Confirm label="Close this SOS" ask="Your allies stop seeing this call. Fleets already on their way carry on." yes="Close it" onYes={() => order('sos.close', { sosId: s.id })} />}
      </>}
    </article>
  );
}

function Why({ s, cause }: { s: Sos; cause: ReturnType<typeof causeOf> }) {
  const v = view.value!, o = sites.value.get(s.siteId)?.occupation;
  const t = v.threats.find((x) => x.targetId === s.siteId && x.arriveMs === s.deadlineMs);
  const who = t?.mission ? `A ${t.mission} fleet` : 'An unknown fleet', size = t?.size ? `, ${t.size},` : '';
  if (cause === 'incoming') return <>{who}{size} {t?.originId ? <>from <SiteLink id={t.originId} /> </> : ''}arrives in <Until at={s.deadlineMs} />. {s.side === 'owner' ? 'Help that lands by then fights beside the garrison.' : 'Help has to land before it does.'}</>;
  if (cause === 'contested') return <>The orbit is contested. One battle decides it in <Until at={s.deadlineMs} />, with whoever is there by then.</>;
  if (cause === 'occupied') return <>{playerName(o?.occupierId)} holds the orbit{o?.guard != null && <> with <b>{o.guard} guard</b></>} and takes the colony in <Until at={s.deadlineMs} />. Bring more strike than that to break it.</>;
  return <>No attack is in sight. The occupation completes in <Until at={s.deadlineMs} />{o?.guard != null && <>; <b>{o.guard} guard</b> holds it now</>}.</>;
}

/** Facts first, then intentions, and never in the same words. */
function Answers({ s, before }: { s: Sos; before: boolean }) {
  const v = view.value!, flying = launchedFor(s, v), there = standingFor(s, v), who = (id: string) => (id === v.me.id ? 'You' : playerName(id));
  if (!flying.length && !there.length && !s.pledges.length) return <p class="threat">Nobody has answered yet.</p>;
  return (
    <ul class="answers">
      {there.map((f) => <li key={f.id} class="fact"><Icon name="alliance" size={18} /><span><b>{who(f.ownerId)}</b>: {ships(f.ships)} already there</span></li>)}
      {flying.map((f) => {
        const m = s.deadlineMs - f.arriveMs, ok = inTime(m, before);
        return <li key={f.id} class={ok ? 'fact' : 'fact late'} data-launched={f.id}><Icon name="send" size={18} /><span><b>{who(f.ownerId)} launched</b> {ships(f.ships)}. {f.arriveMs > now.value ? <>Arrives in <Until at={f.arriveMs} />, </> : 'Arriving now, '}{spare(m, before)}.</span></li>;
      })}
      {s.pledges.map((p) => (
        <li key={p.playerId} class="intent" data-pledge={p.playerId}><Icon name="clock" size={18} /><span><b>{who(p.playerId)} {p.playerId === v.me.id ? 'intend' : 'intends'} to send help</b> from {siteName(p.siteId)} within <Countdown to={p.etaMs} />. Nothing has left yet.
          {p.playerId === v.me.id && <> <button class="link" onClick={() => order('sos.pledge', { sosId: s.id })}>Take it back</button></>}</span></li>
      ))}
    </ul>
  );
}

function Helpers({ s }: { s: Sos }) {
  const { plan, error } = usePlan(s.id), me = view.value!.me.id;
  const [all, setAll] = useState(false);
  if (!plan) return <p class={error ? 'foe' : 'dim'}>{error || 'Working out which of your colonies can help…'}</p>;
  const able = plan.options.filter((o) => !o.blocked), unable = plan.options.filter((o) => o.blocked);
  const shown = all ? able : able.slice(0, 3);
  const best = able.find((o) => o.later?.inTime || o.now?.inTime);
  const eta = best && (best.waitIsBetter ? best.later!.arriveMs : plan.deadlineMs);
  const promised = s.byId === me || s.pledges.some((p) => p.playerId === me) || launchedFor(s, view.value!).some((f) => f.ownerId === me);
  return (
    <section class="helpers">
      <h4>Which of my colonies can help</h4>
      {plan.options.length === 0 && <p class="dim">You have no other colony to send from.</p>}
      {shown.map((o, i) => <Helper key={o.siteId} o={o} plan={plan} first={i === 0} />)}
      {able.length > shown.length && <button class="quiet" onClick={() => setAll(true)}>Show {able.length - shown.length} more</button>}
      {unable.map((o) => <p key={o.siteId} class="dim cannot"><SiteLink id={o.siteId} />: {o.blocked}</p>)}
      {!promised && best && eta! > now.value && <p class="promise"><button onClick={() => order('sos.pledge', { sosId: s.id, siteId: best.siteId, etaMs: eta })}>Say I intend to help</button><span class="dim">Your allies see the promise. No ship leaves.</span></p>}
    </section>
  );
}

function Helper({ o, plan, first }: { o: Option; plan: Plan; first: boolean }) {
  const t = o.now!, later = o.later;
  // The answer was right when it was given; leaving this second arrives that much later.
  const margin = Math.min(t.marginMs, plan.deadlineMs - Math.max(now.value, t.departMs) - (t.arriveMs - t.departMs));
  const ok = inTime(margin, plan.before), wait = !!later && later.departMs > now.value && (!ok || o.waitIsBetter);
  const power = plan.side === 'owner' && plan.cause !== 'incoming' ? `${o.strike} strike` : `${o.guard} guard`;
  const hops = (n: number) => `${n} ${n === 1 ? 'hop' : 'hops'}`;
  return (
    <div class={`helper ${ok ? 'can' : ''}`} data-helper={o.siteId}>
      <div class="helper-what">
        <p><b><SiteLink id={o.siteId} /></b> <span class="dim">{ships(o.ships)}, {power}</span></p>
        <p class={ok ? 'ally' : 'threat'}>{ok ? 'In time' : 'Too late'} if sent now: {hops(t.hops)}, {brief(t.arriveMs - t.departMs)}, {spare(margin, plan.before)}.</p>
        {later && later.departMs > now.value && <p class={wait ? 'ally' : 'dim'}>{wait ? <b>Better to wait: </b> : 'Or wait: '}the rings turn in <Countdown to={later.departMs} />, then {hops(later.hops)}, {spare(later.marginMs, plan.before)}. <button class="link" onClick={() => { forecastAt.value = later.departMs; }}>See those lanes</button></p>}
        <p class="dim">{t.fuel} propellant{o.fuelShort > 0 && <span class="threat">, {o.fuelShort} more than it has. Send fewer ships.</span>}</p>
      </div>
      <button class={first && ok && !wait ? 'primary' : ''} data-action="send-help" onClick={() => compose({ originId: o.siteId, targetId: plan.siteId, mission: 'reinforce', side: plan.side, sosId: plan.sosId })}>{wait ? 'Send now' : 'Send help'}<span class="sr"> from {siteName(o.siteId)}</span></button>
    </div>
  );
}

/** One click calls for help at a threatened colony or a held orbit. Once open, it says so and leads to the call. Absent where no call is possible. */
export function SosButton({ siteId }: { siteId: string }) {
  const v = view.value, site = sites.value.get(siteId);
  const [busy, setBusy] = useState(false);
  if (!v?.alliance || !site) return null;
  const show = (id: string) => { openSos.value = id; drawer.value = 'alliance'; };
  const open = v.alliance.sos.find((s) => s.siteId === siteId);
  if (open) {
    const n = launchedFor(open, v).length + standingFor(open, v).length;
    return <button class="sos-button on" onClick={() => show(open.id)}><Icon name="sos" size={18} /> SOS is open, {n ? `${n} ${n === 1 ? 'fleet' : 'fleets'} answering` : open.pledges.length ? 'help is promised' : 'no answer yet'}</button>;
  }
  const mine = site.access === 'own' ? !!site.occupation || v.threats.some((t) => t.targetId === siteId) : site.occupation?.occupierId === v.me.id;
  if (!mine) return null;
  return <button class="sos-button" disabled={busy} onClick={async () => { setBusy(true); await order('sos.raise', { siteId }); setBusy(false); }}><Icon name="sos" size={18} /> Call allies for help</button>;
}
