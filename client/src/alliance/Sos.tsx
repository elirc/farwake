import { useEffect, useRef, useState } from 'preact/hooks';
import { get } from '../core/api';
import { playerName, ships, siteName } from '../core/format';
import { compose, drawer, forecastAt, now, order, rules, select, sites, view, worldPath } from '../core/store';
import type { Counts, Side, Sos } from '../core/types';
import { Countdown, Icon, SiteLink } from '../ui/bits';
import { brief, Confirm, spare, Until } from './parts';
import { causeOf, inTime, launchedFor, openSos, standingFor } from './state';

// Mirrors src/Farwake.Sim/Relief.cs.
interface Trip { departMs: number; arriveMs: number; hops: number; fuel: number; marginMs: number; inTime: boolean }
interface Option { siteId: string; available: Counts; ships: Counts; strike: number; guard: number; minutesPerHop: number; now?: Trip; affordable: boolean; fuelShort: number; later?: Trip; waitIsBetter: boolean; blocked?: string }
interface Plan { sosId: string; siteId: string; side: Side; cause: string; deadlineMs: number; before: boolean; laneKey: string; nextTurnMs: number; options: Option[] }

/** Asked again whenever the world changes or the lanes turn. The last answer stays up meanwhile. */
function usePlan(sosId: string, wanted: boolean) {
  const v = view.value!;
  const [plan, setPlan] = useState<Plan | null>(null);
  const [error, setError] = useState('');
  useEffect(() => {
    if (!wanted) return;
    let current = true;
    get<Plan>(worldPath(`/relief?sosId=${encodeURIComponent(sosId)}`)).then((p) => { if (current) { setPlan(p); setError(''); } }, (e) => { if (current) setError(e.message); });
    return () => { current = false; };
  }, [sosId, wanted, v.version, v.orbit.laneKey]);
  return { plan, error };
}

/** The server's answer carried forward to this second: leaving later arrives that much later. */
function standingNow(o: Option, plan: Plan) {
  const t = o.now, later = o.later && o.later.departMs > now.value ? o.later : undefined;
  const margin = t ? Math.min(t.marginMs, plan.deadlineMs - Math.max(now.value, t.departMs) - (t.arriveMs - t.departMs)) : -Infinity;
  const ok = !!t && inTime(margin, plan.before);
  return { margin, ok, later, wait: !!later && (!ok || o.waitIsBetter) };
}

/** Folded calls still answer the one question that matters. Only the first few are asked about, so a long list stays cheap. */
const ASKED = 6;
export function SosCard({ s, index }: { s: Sos; index: number }) {
  const v = view.value!, cause = causeOf(s, v), before = s.side === 'occupier' && cause === 'incoming';
  const open = index === 0 || openSos.value === s.id;
  const { plan, error } = usePlan(s.id, open || index < ASKED);
  const ref = useRef<HTMLElement>(null);
  useEffect(() => { if (openSos.peek() === s.id) ref.current?.scrollIntoView({ block: 'nearest' }); }, []);
  const mine = s.byId === v.me.id, name = <SiteLink id={s.siteId} />;
  return (
    <article ref={ref} class="sos-card" data-sos={s.id} aria-label={`SOS, ${siteName(s.siteId)}`}>
      <header>
        <Icon name="sos" size={26} />
        <h3>{mine ? 'You need' : `${playerName(s.byId)} needs`} help {s.side === 'owner' ? <>defending {name}</> : <>holding {name}</>}</h3>
        <p class="deadline"><Countdown to={s.deadlineMs} done="Now" /><span>{{ incoming: 'until they land', occupied: 'until it is lost', contested: 'until the battle', holding: 'still to hold' }[cause]}</span></p>
      </header>
      {!open && <div class="folded">{plan && <Glance plan={plan} />}<button onClick={() => { openSos.value = s.id; }}>Open<span class="sr"> the SOS for {siteName(s.siteId)}</span></button></div>}
      {open && <>
        <p><Why s={s} cause={cause} /></p>
        {s.note && <p class="quote">“{s.note}”</p>}
        <Answers s={s} before={before} />
        <Helpers s={s} plan={plan} error={error} />
        {(mine || v.alliance!.members.some((m) => m.playerId === v.me.id && m.role !== 'member')) && <div><Confirm quiet label="Close this SOS" ask="Your allies stop seeing this call. Fleets already on their way carry on." yes="Close it" onYes={() => order('sos.close', { sosId: s.id })} /></div>}
      </>}
    </article>
  );
}

function Glance({ plan }: { plan: Plan }) {
  const best = plan.options.map((o) => ({ o, n: standingNow(o, plan) })).find(({ n }) => n.ok || n.later);
  if (!best) return <p class="dim">None of your colonies can get there in time.</p>;
  const { o, n } = best;
  return <p class="ally">{n.wait ? <>{siteName(o.siteId)} can be in time by leaving at the next turn, in <Countdown to={n.later!.departMs} />.</> : <>{siteName(o.siteId)} can be in time, {spare(n.margin, plan.before)}.</>}</p>;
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

function Helpers({ s, plan, error }: { s: Sos; plan: Plan | null; error: string }) {
  const v = view.value!, me = v.me.id;
  const [all, setAll] = useState(false);
  if (!plan) return <p class={error ? 'foe' : 'dim'}>{error || 'Working out which of your colonies can help…'}</p>;
  const able = plan.options.filter((o) => !o.blocked), unable = plan.options.filter((o) => o.blocked);
  const shown = all ? able : able.slice(0, 3);
  const best = able.map((o) => ({ o, n: standingNow(o, plan) })).find(({ n }) => n.ok || n.later);
  const eta = best && (best.n.wait ? best.n.later!.arriveMs : plan.deadlineMs);
  const sent = launchedFor(s, v).concat(standingFor(s, v)).some((f) => f.ownerId === me);
  const promised = sent || s.byId === me || s.pledges.some((p) => p.playerId === me);
  return (
    <section class="helpers">
      <h4>Which of my colonies can help</h4>
      {plan.options.length === 0 && <p class="dim">You have no other colony to send from.</p>}
      {shown.map((o, i) => <Helper key={o.siteId} s={s} o={o} plan={plan} lead={i === 0 && !sent} />)}
      {able.length > shown.length && <button class="quiet" onClick={() => setAll(true)}>Show {able.length - shown.length} more</button>}
      {unable.map((o) => <p key={o.siteId} class="dim cannot"><SiteLink id={o.siteId} />: {o.blocked}</p>)}
      {!promised && best && eta! > now.value && <p class="promise"><button onClick={() => order('sos.pledge', { sosId: s.id, siteId: best.o.siteId, etaMs: eta })}>Say I intend to help</button><span class="dim">Your allies see the promise. No ship leaves.</span></p>}
    </section>
  );
}

/** Whether these ships break the occupation, alone or with the relief already waiting at a contested orbit. */
function outlook(s: Sos, o: Option, plan: Plan): { text: string; good: boolean } | null {
  const v = view.value!, r = rules.value!, guard = sites.value.get(plan.siteId)?.occupation?.guard;
  if (plan.side !== 'owner' || guard == null || (plan.cause !== 'occupied' && plan.cause !== 'contested')) return null;
  const strike = (c: Counts) => Object.entries(c).reduce((n, [k, x]) => n + (r.ships[k]?.strike ?? 0) * x, 0);
  // Fleets meet the occupiers one at a time, unless the orbit is contested. Then everybody there fights together.
  const there = plan.cause === 'contested' ? v.fleets.filter((f) => f.targetId === s.siteId && (f.state === 'relief' || f.state === 'outbound' && f.mission === 'reinforce' && f.side === 'owner' && f.arriveMs <= plan.deadlineMs)).reduce((n, f) => n + strike(f.ships), 0) : 0;
  const sum = there + o.strike, short = guard + 1 - sum, close = Math.min(sum, guard) * 1000 >= Math.max(sum, guard) * r.contestedRatioPermille;
  const whole = there ? `With the ${there} strike there or on the way, ${sum}` : `${sum} strike`;
  if (plan.cause === 'contested') return short > 0 ? { text: `${whole} against ${guard} guard: ${short} more still needed.`, good: false } : { text: `${whole} beats ${guard} guard.`, good: true };
  if (close) return { text: `${whole} against ${guard} guard is close: the orbit would be contested for ${r.contestedMinutes} minutes.${short > 0 ? ` ${short} more must join by then.` : ''}`, good: short <= 0 };
  return short > 0 ? { text: `${whole} loses to ${guard} guard. It needs ${short} more.`, good: false } : { text: `${whole} beats ${guard} guard.`, good: true };
}

function Helper({ s, o, plan, lead }: { s: Sos; o: Option; plan: Plan; lead: boolean }) {
  const t = o.now!, { margin, ok, later, wait } = standingNow(o, plan);
  const power = plan.side === 'owner' && plan.cause !== 'incoming' ? `${o.strike} strike` : `${o.guard} guard`;
  const look = outlook(s, o, plan);
  const hops = (n: number) => `${n} ${n === 1 ? 'hop' : 'hops'}`;
  const verdict = ok ? (margin === 0 ? 'In time to the second' : <>In time, {brief(margin)} to spare</>) : margin === 0 ? 'Too late: lands in the same instant' : <>Too late by {brief(-margin)}</>;
  return (
    <div class="helper" data-helper={o.siteId}>
      <div class="helper-what">
        <p><b><SiteLink id={o.siteId} /></b></p>
        <p class={ok ? 'ally' : 'threat'}><b>{verdict}</b> if sent now</p>
        <p class="dim">{hops(t.hops)}, {brief(t.arriveMs - t.departMs)}, {t.fuel} propellant{o.fuelShort > 0 && <span class="threat">, {o.fuelShort} more than it has. Send fewer ships.</span>}</p>
        <p class="dim">{ships(o.ships)}, {power}</p>
        {ok && look && <p class={look.good ? 'ally' : 'threat'}>{look.text}</p>}
      </div>
      <button class={lead && ok && !wait ? 'primary' : ''} data-action="send-help" onClick={() => compose({ originId: o.siteId, targetId: plan.siteId, mission: 'reinforce', side: plan.side, sosId: plan.sosId, ships: o.ships })}>{ok || wait ? 'Send now' : 'Send anyway'}<span class="sr"> from {siteName(o.siteId)}</span></button>
      {later && <p class={`turn ${wait ? 'ally' : 'dim'}`}><Icon name="clock" size={18} /><span>{wait ? <b>Better to wait. </b> : 'Or wait. '}The rings turn in <Countdown to={later.departMs} />. Leave then: {hops(later.hops)}, {brief(later.marginMs)} to spare. <button class="link" onClick={() => { forecastAt.value = later.departMs; }}>See those lanes</button></span></p>}
    </div>
  );
}

/** One click calls for help at a threatened colony or a held orbit. Once open, it says so and leads to the call. Absent where no call is possible. */
export function SosButton({ siteId }: { siteId: string }) {
  const v = view.value, site = sites.value.get(siteId);
  const [busy, setBusy] = useState(false);
  if (!v?.alliance || !site) return null;
  // On a phone the site's sheet would cover the alliance's, so it steps aside.
  const show = (id: string) => { openSos.value = id; drawer.value = 'alliance'; if (matchMedia('(max-width: 760px)').matches) select(null); };
  const open = v.alliance.sos.find((s) => s.siteId === siteId);
  if (open) {
    const n = launchedFor(open, v).length + standingFor(open, v).length;
    return <button class="sos-button on" onClick={() => show(open.id)}><Icon name="sos" size={18} /> SOS is open, {n ? `${n} ${n === 1 ? 'fleet' : 'fleets'} answering` : open.pledges.length ? 'help is promised' : 'no answer yet'}</button>;
  }
  const mine = site.access === 'own' ? !!site.occupation || v.threats.some((t) => t.targetId === siteId) : site.occupation?.occupierId === v.me.id;
  if (!mine) return null;
  return <button class="sos-button" disabled={busy} onClick={async () => { setBusy(true); await order('sos.raise', { siteId }); setBusy(false); }}><Icon name="sos" size={18} /> Call allies for help</button>;
}
