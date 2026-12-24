// What the coach knows. Every step is judged from the player's own snapshot, so an order that was refused never counts as done.
import { signal } from '@preact/signals';
import { localTime, num, playerName, span } from '../core/format';
import { compose, draft, drawer, forecastAt, now, openReport, order, rules, select, selected, sites, view } from '../core/store';
import type { Counts, Fleet, Site, View } from '../core/types';
import { hopsFrom, ringNames, turnsBetween } from '../map/orbit';
import { scrubbing } from '../map/state';
import { heads, reload } from '../war/reports';

export const FINISHED = 99;
const HOUR = 3_600_000;

export interface Step {
  /** What to do, as an instruction short enough for a phone. */
  title: string;
  why: string;
  /** Something the player should know right now, shown in amber. */
  alert?: string;
  done: boolean;
  /** Only ever navigates: selects, opens, or fills in an order form. Never gives an order. */
  show?: () => void;
  /** What the button says, when "Show me" would be wrong. */
  label?: string;
  /** Controls to point at, first match on screen wins. */
  point?: string[];
}

const mine = (v: View) => v.sites.filter((s) => s.access === 'own');
const fleets = (v: View) => v.fleets.filter((f) => f.ownerId === v.me.id);
const working = (s: Site) => !!s.colony && s.colony.builds.length + s.colony.yard.length > 0;
const sum = (c?: Counts) => Object.values(c ?? {}).reduce((a, b) => a + b, 0);
const on = (id: string) => `[data-site="${id}"]`;
const composing = (id: string) => draft.value?.targetId === id;
const hopText = (n: number) => `${n} ${n === 1 ? 'hop' : 'hops'}`;
const times = (n: number, one: string) => `${n} ${one}${n === 1 ? '' : 's'}`;
const rough = (ms: number) => span(ms).replace(/ \d+ s$/, '');
const present = () => { forecastAt.value = null; scrubbing.value = false; draft.value = null; };
const open = (id: string) => { present(); openReport.value = null; drawer.value = null; select(id); };

const reportFor = (id: string, kind: string) => heads.value?.find((r) => r.siteId === id && r.kind === kind)?.id;
/** The list of reports may lag behind the news by some seconds. Fetch it and open the report when it comes, unless the player has moved on. */
function openWhenHere(id: string, kind: string) {
  const found = () => { const r = reportFor(id, kind); if (r) openReport.value = r; return !!r; };
  if (found()) return;
  reload();
  let tries = 0;
  const timer = setInterval(() => { if (selected.value !== id || draft.value || found() || ++tries > 25) clearInterval(timer); }, 200);
}
const showing = (id: string, kind: string) => { const r = reportFor(id, kind); return !!r && openReport.value === r; };

/** The next turn of the rings that brings somewhere useful much closer to a colony. */
export function conjunction(from: Site, not: string[] = []): { site: Site; at: number; rings: number[]; before: number; after: number } | null {
  const v = view.value!, t = now.value || v.nowMs, today = new Map(hopsFrom(from.id, t));
  let best: ReturnType<typeof conjunction> = null, score = 1;
  for (const turn of turnsBetween(t + 60_000, t + 12 * HOUR)) {
    const then = hopsFrom(from.id, turn.at + 1);
    for (const s of v.sites) {
      if (s.access !== 'none' || s.kind === 'berth' || not.includes(s.id)) continue;
      const before = today.get(s.id)!, after = then.get(s.id)!, gain = before - after + (s.kind === 'settlement' ? 0.5 : 0) - (turn.at - t) / (6 * HOUR) - after;
      if (before - after >= 2 && gain > score) { score = gain; best = { site: s, at: turn.at, rings: turn.rings, before, after }; }
    }
  }
  return best;
}
/** Chosen once per coach, so the advice does not jump about while the player reads it. */
let chosen: { key: string; c: ReturnType<typeof conjunction> } | null = null;
function steadyConjunction(from: Site, target: string) {
  const v = view.value!, key = `${v.name}/${from.id}`;
  if (!chosen || chosen.key !== key || !chosen.c || chosen.c.at <= (now.value || v.nowMs)) chosen = { key, c: conjunction(from, [target]) };
  return chosen.c;
}

/** Ships that beat a photographed garrison clearly: twice its power, so the anchor is in no danger. */
export function enough(guard: number, port: Counts): Counts {
  const r = rules.value!.ships, want = (guard + 12) * 2;
  const interceptors = Math.min(4, port.interceptor ?? 0);
  return { raider: Math.max(0, Math.ceil((want - interceptors * r.interceptor.strike) / r.raider.strike)), interceptor: interceptors, anchor: 1 };
}
const list = (c: Counts) => Object.entries(c).filter(([, n]) => n > 0).map(([k, n]) => times(n, k)).join(', ').replace(/, ([^,]*)$/, ' and $1');
/** The rings may turn while an order is being written. Then the new route has to be confirmed first. */
const GO = ['[data-action="confirm-route"]', '[data-action="launch"]'];
/** Points at the first ship count that is still short, then at the launch button. */
const fill = (c: Counts) => {
  const short = Object.entries(c).find(([k, n]) => n > 0 && Number(document.querySelector<HTMLInputElement>(`input[name="ship-${k}"]`)?.value ?? 0) < n);
  return short ? [`input[name="ship-${short[0]}"]`] : GO;
};

/** The world in which this player has looked past the conjunction. Looking is one thing and coming back to the present another. */
let lookedIn = '';

/** The occupation whose battle report has been opened. */
let readFight = '';

/** What was already in the captured colony's yard, so that a queue left behind by the last owner is not mistaken for the player's order. */
const inherited = signal<{ key: string; ids: string[] } | null>(null);
const orderedHere = (s: Site, v: View) => {
  const key = `farwake.guide.${v.name}.${s.id}`, ids = [...s.colony!.yard, ...s.colony!.builds].map((x) => x.id);
  if (inherited.peek()?.key !== key) {
    let was: string[] | null = null;
    try { was = JSON.parse(sessionStorage.getItem(key) ?? 'null'); } catch { /* private browsing */ }
    inherited.value = { key, ids: was ?? ids };
    try { sessionStorage.setItem(key, JSON.stringify(was ?? ids)); } catch { /* as above */ }
  }
  return ids.some((id) => !inherited.peek()!.ids.includes(id));
};

// ---- The guided sandbox ----

export const LESSON: Record<string, string> = { 'first-wake': 'M07' };

export function lesson(targetId: string): Step[] {
  const v = view.value!, r = rules.value!, t = now.value || v.nowMs, home = sites.value.get(v.me.homeId)!, target = sites.value.get(targetId)!;
  const port = home.colony?.garrison ?? {}, own = target.access === 'own', occ = target.occupation?.occupierId === v.me.id ? target.occupation : undefined;
  const flying = (mission: Fleet['mission']) => fleets(v).find((f) => f.targetId === targetId && f.mission === mission && f.state === 'outbound');
  const scout = flying('scout'), strike = flying('conquest'), help = flying('reinforce'), intel = target.intel;
  const foe = playerName(target.ownerId), taken = own || !!occ;
  const other = v.sites.find((s) => s.ownerId === target.ownerId && s.id !== targetId && !own), far = other && hopsFrom(other.id, t).get(targetId);
  const near = steadyConjunction(home, targetId), looking = !!near && (forecastAt.value ?? 0) >= near.at;
  if (looking) lookedIn = v.name + v.me.id;
  const looked = lookedIn === v.name + v.me.id;
  const fleet = enough(intel?.guard ?? 0, port), short = (port.raider ?? 0) < fleet.raider || !port.anchor;
  const threat = v.threats.find((x) => x.targetId === targetId), contested = occ?.contestedUntilMs;
  const repelled = !!occ && !!heads.value?.some((r) => r.siteId === targetId && r.kind === 'battle' && r.atMs > occ.startedMs);
  const strong = (occ?.guard ?? 0) >= 220 || (repelled && !threat);
  const spare = Math.max(0, Math.min((port.interceptor ?? 0) - 6, Math.ceil((250 - (occ?.guard ?? 0)) / r.ships.interceptor.guard)));
  const weak = !!occ && !strong && !help && spare > 0, unread = !!occ && !!reportFor(targetId, 'battle') && !repelled && readFight !== `${targetId}/${occ.startedMs}`;
  if (occ && showing(targetId, 'battle')) readFight = `${targetId}/${occ.startedMs}`;
  const coming = threat ? `Unknown ships land there in ${span(threat.arriveMs - t)}.${weak ? ' Reinforce now.' : ''}` : undefined;
  const reinforce = () => { present(); select(targetId); compose({ originId: home.id, targetId, mission: 'reinforce', side: 'occupier' }); };
  const reinforcing = composing(targetId) ? fill({ interceptor: Math.max(1, spare) }) : selected.value === targetId ? ['[data-action="send"]'] : [on(targetId)];
  // A photograph goes stale: after a battle there, or while somebody reads for a few minutes in a fast world.
  const lastFight = heads.value?.find((x) => x.siteId === targetId && x.kind === 'battle'), look = scout;
  const stale = !!intel && (look || !!port.scout) && t - intel.atMs > (lastFight && lastFight.atMs > intel.atMs ? 0 : 6 * HOUR);
  const next = own ? v.sites.filter((s) => s.access === 'none' && s.kind === 'settlement').sort((a, b) => hopsFrom(targetId, t).get(a.id)! - hopsFrom(targetId, t).get(b.id)!)[0] : undefined;
  const ready = Object.keys(target.colony?.garrison ?? {}).length > 0;

  return [
    { title: `Open your home, ${home.name}`, why: 'Everything starts from a colony. It makes alloy and propellant, builds ships and launches them.',
      done: selected.value === home.id || working(home) || !!scout || !!intel, show: () => open(home.id), point: [on(home.id)] },
    { title: 'Put something in a queue', why: 'Raise the mine, or any other structure. A store that fills up throws away everything after that, so never leave a colony idle.',
      done: mine(v).some(working) || sum(home.colony?.levels) > 24, show: () => { open(home.id); reveal('[data-build]:not(:disabled)'); }, point: selected.value === home.id ? ['[data-build]:not(:disabled)'] : [on(home.id)] },
    { title: `Send one scout to ${target.name}`, why: `${foe} holds it, two hops along your own ring. A photograph shows how many ships defend it. Attacking blind is how fleets are lost.`,
      done: !!scout || !!intel || taken, show: () => { present(); select(targetId); compose({ originId: home.id, targetId, mission: 'scout' }); },
      point: composing(targetId) ? GO : selected.value === targetId ? ['[data-action="send"]'] : [on(targetId)] },
    { title: intel ? 'Read what the scout saw' : 'The scout is on its way', why: intel ? 'The figure that matters is guard. Your strike has to beat it, and beat it well.' : scout ? `It lands in ${span(scout.arriveMs - t)}. At this speed a minute of the world is a second of yours.` : 'It has not reported yet.',
      done: taken || (!!intel && (selected.value === targetId && !draft.value && t - intel.atMs > 12 * 60_000 || showing(targetId, 'scout'))), show: intel ? () => { open(targetId); openWhenHere(targetId, 'scout'); } : undefined, point: intel ? [on(targetId)] : [] },
    near
      ? looking
      ? { title: `Now ${near.site.name} is ${hopText(near.after)} away`, why: 'That is a conjunction. A fleet that leaves after the turn has far less to fly, and so has anyone coming the other way. Orders always leave now, so come back to the present.',
        done: taken || !!strike, show: present, label: 'Back to now', point: ['.dock-head .primary'] }
      : { title: `Look ahead ${rough(near.at - t)}`, why: `The rings turn at different speeds. ${near.site.name} is ${hopText(near.before)} from home now and ${hopText(near.after)} once the ${near.rings.map((x) => ringNames[x].toLowerCase()).join(' and ')} ring turns. Sometimes waiting is the faster way.`,
        done: taken || !!strike || looked, show: () => { present(); select(near.site.id); scrubbing.value = true; forecastAt.value = near.at + 60_000; }, point: scrubbing.value ? ['.dock-range input'] : ['.fw-tools button:last-child'] }
      : { title: 'Look ahead', why: 'The rings turn at different speeds, so distances change through the day.', done: true },
    stale && !strike && !taken
      ? { title: look ? `The new photograph lands in ${span(look.arriveMs - t)}` : `Photograph ${target.name} again`, why: `The last one is ${rough(t - intel!.atMs)} old${lastFight && lastFight.atMs > intel!.atMs ? ', and there has been a battle since' : ''}. What defends it now may be quite different, and a scout costs almost nothing.`,
        done: false, show: look ? undefined : () => { present(); select(targetId); compose({ originId: home.id, targetId, mission: 'scout' }); }, point: look ? [] : composing(targetId) ? GO : selected.value === targetId ? ['[data-action="send"]'] : [on(targetId)] }
      : { title: intel ? `Take ${target.name}: send ${list(fleet)}` : `Take ${target.name}`,
      why: `${intel ? `That is ${num(Object.entries(fleet).reduce((n, [k, x]) => n + r.ships[k].strike * x, 0))} strike against the ${num(intel.guard)} guard you photographed. ` : ''}Win by a wide margin: a lone anchor does not survive a close fight, and without the anchor there is no claim.`,
      alert: forecastAt.value != null ? 'The chart shows the future. Orders always leave now.' : short ? `${home.name} is short of ships for this. Order more ${port.anchor ? 'raiders' : 'raiders and an anchor'} first.` : undefined,
      done: taken || !!strike, show: () => { present(); select(targetId); compose({ originId: home.id, targetId, mission: 'conquest' }); },
      point: composing(targetId) ? fill(fleet) : selected.value === targetId ? ['[data-action="send"]'] : [on(targetId)] },
    { title: occ ? `You hold the orbit. Send ${spare || 'some'} more interceptors now` : strike ? `Your fleet lands in ${span(strike.arriveMs - t)}` : 'Waiting for the battle',
      why: occ ? `${foe} has another colony${far ? ` ${hopText(far)} away` : ''} and will try to relieve this one within the hour. Interceptors hold best. Once they are on their way there is time to read the report.` : 'Strike meets guard once. The loser loses everything there. The winner loses little if the margin was wide.',
      alert: coming, done: own || !!occ && (!!help || strong || !spare), show: occ ? reinforce : undefined, point: occ ? reinforcing : [] },
    { title: contested ? `The orbit is contested for ${span(contested - t)}` : occ?.endsMs ? `Hold ${target.name} for ${span(occ.endsMs - t)}` : `Hold ${target.name}`,
      why: contested ? 'Nobody can leave, and one battle decides it when the time is up. Every ship that arrives before then fights.'
        : unread ? `${help ? `Your interceptors land in ${span(help.arriveMs - t)}. ` : ''}Now read the battle report. It shows every number in the sum, and what it cost you.`
        : help ? `Your interceptors land in ${span(help.arriveMs - t)}. When the clock runs out, everything there is yours.`
        : repelled && !threat ? `The relief came and was beaten off. Guard ${num(occ?.guard ?? 0)} is left in orbit. Use the time: build at home, or open World to move the clock along.`
        : strong ? `Guard ${num(occ!.guard!)} is a strong hold. Nothing more is needed here. Use the time: build at home, or open World to move the clock along.`
        : `Guard ${num(occ?.guard ?? 0)} is in orbit. More interceptors would make it safer.`,
      alert: coming, done: own, show: unread && !(threat && weak) ? () => { present(); openReport.value = reportFor(targetId, 'battle')!; } : weak ? reinforce : () => open(targetId),
      point: threat && weak ? reinforcing : [] },
    { title: `${target.name} is yours. Open it`, why: 'One anchor was spent on it, and output is halved for a while until the place settles.',
      done: own && selected.value === targetId && !draft.value, show: () => open(targetId), point: [on(targetId)] },
    { title: `${target.name} is yours. Order a ship there`, why: 'The structures, stock and shipyard came with it. A captured shipyard is worth more than loot: from now on you build two hops nearer to everything out here.',
      done: own && orderedHere(target, v), show: () => { open(targetId); reveal('[data-ship]:not(:disabled)'); }, point: selected.value === targetId ? ['[data-ship="scout"]:not(:disabled)', '[data-ship]:not(:disabled)'] : [on(targetId)] },
    { title: `Launch from ${target.name}`, why: ready ? `Choose a new destination${next ? `, such as ${next.name}` : ''}. The ships that took this colony can fly on from it.` : 'Your new ship is nearly built. Then it can fly from here.',
      done: own && fleets(v).some((f) => f.state === 'outbound' && f.path[0] === targetId), show: next && ready ? () => { present(); select(next.id); compose({ originId: targetId, targetId: next.id, mission: target.colony!.garrison.scout ? 'scout' : 'raid' }); } : undefined,
      point: draft.value?.originId === targetId ? GO : [] },
  ];
}
/** Steps from which a failed claim sends the player back to try again. */
export const CLAIM = 5, HELD = [6, 7];

// ---- The first evening in an ordinary world ----

export function firstEvening(): Step[] {
  const v = view.value!, r = rules.value!, t = now.value || v.nowMs, home = sites.value.get(v.me.homeId)!, hops = new Map(hopsFrom(home.id, t));
  const nearest = (kind: Site['kind']) => v.sites.filter((s) => s.kind === kind && !s.relay && !s.occupation && s.access === 'none').sort((a, b) => hops.get(a.id)! - hops.get(b.id)! || a.id.localeCompare(b.id))[0];
  const seen = v.sites.find((s) => s.intel), scouting = fleets(v).find((f) => f.mission === 'scout'), look = seen ?? nearest('settlement'), claim = nearest('outpost');
  const going = fleets(v).find((f) => f.mission === 'conquest'), more = mine(v).length > 1, held = going && sites.value.get(going.targetId);
  const anchor = home.colony?.garrison.anchor, making = home.colony?.yard.find((y) => y.ship === 'anchor');
  const later = more || !!going;
  return [
    { title: `Put ${home.name} to work`, why: 'Raise the mine first. It pays for everything else, and it works while you sleep.', done: later || mine(v).some(working) || sum(home.colony?.levels) > 13 || !!anchor || !!making,
      show: () => { open(home.id); reveal('[data-build="mine"]'); }, point: selected.value === home.id ? ['[data-build="mine"]:not(:disabled)', '[data-build]:not(:disabled)'] : [on(home.id)] },
    { title: look ? `Scout ${look.name}` : 'Scout a neighbour', why: 'A settlement nearby may be held by only a ship or two. A scout tells you, in a few minutes, for almost nothing.', done: later || !!scouting || !!seen,
      show: look && (() => { present(); select(look.id); compose({ originId: home.id, targetId: look.id, mission: 'scout' }); }), point: draft.value ? GO : look ? [on(look.id)] : [] },
    { title: seen ? 'Read what the scout saw' : 'The scout is on its way', why: seen ? 'Guard is what a strike must beat. The photograph keeps its date: by tomorrow it may be wrong.' : scouting && scouting.state === 'outbound' ? `It lands in ${span(scouting.arriveMs - t)}. Meanwhile, look round your colony.` : 'It has not reported yet.',
      done: later || (!!seen && (selected.value === seen.id || showing(seen.id, 'scout'))), show: seen ? () => open(seen.id) : undefined, point: seen ? [on(seen.id)] : [] },
    { title: 'Order an anchor ship', why: `An anchor founds or takes a colony. It costs ${num(r.ships.anchor.alloy)} alloy and ${num(r.ships.anchor.propellant)} propellant, and it is the best thing you can buy tonight.`, done: later || !!anchor || !!making,
      show: () => { open(home.id); reveal('[data-ship="anchor"]'); }, point: selected.value === home.id ? ['[data-ship="anchor"]:not(:disabled)'] : [on(home.id)] },
    { title: claim ? `Claim ${claim.name}` : 'Claim an outpost', why: anchor ? 'Nobody lives there, so an anchor and two interceptors are plenty.' : making?.dueMs != null ? `Your anchor is ready at ${localTime(making.dueMs)}, in ${span(making.dueMs - t)}. Close the page until then if you like: the world carries on, and this guide will be here.` : 'Your anchor is still waiting for the slipway.',
      done: later, show: anchor && claim ? () => { present(); select(claim.id); compose({ originId: home.id, targetId: claim.id, mission: 'conquest' }); } : undefined,
      point: !anchor || !claim ? [] : composing(claim.id) ? fill({ anchor: 1, interceptor: 2 }) : [on(claim.id)] },
    { title: held?.occupation?.endsMs ? `${held.name} is yours in ${span(held.occupation.endsMs - t)}` : going ? `The anchor lands at ${localTime(going.arriveMs)}` : 'Your second colony', why: `An empty outpost needs ${r.occupationMinutes.outpost} minutes in orbit. A settlement needs an hour, a captain's colony four. Then it builds and launches for you.${held?.occupation?.endsMs ? ` Come back at ${localTime(held.occupation.endsMs)}.` : ''}`, done: more,
      show: held ? () => open(held.id) : undefined, point: [] },
  ];
}

/** Scrolls a control inside its panel into view once the panel has opened. */
export function reveal(selector: string) {
  setTimeout(() => {
    const el = document.querySelector<HTMLElement>(selector), body = el?.closest<HTMLElement>('.body');
    if (el && body) body.scrollTo({ top: body.scrollTop + el.getBoundingClientRect().top - body.getBoundingClientRect().top - body.clientHeight / 2 });
  }, 120);
}

export const setStep = (step: number) => order('guide', { step }, true);
