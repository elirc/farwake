import { num, span } from '../core/format';
import { forecastAt, select } from '../core/store';
import type { Forecast } from '../core/types';
import { clockTime, utcToo } from '../map/clock';
import { scrubbing } from '../map/state';

const DAY = 24 * 3_600_000, W = 330, H = 40;
const hopText = (n: number) => `${n} ${n === 1 ? 'hop' : 'hops'}`;
const mins = (ms: number) => span(ms).replace(/ \d\d s$/, '').replace(' 00 m', '');

/** Leaving now against the next good moment, with the sums written out. Nothing here is ever launched by itself. */
export function LeaveOrWait({ ahead, pace, t, fuel, hopsNow, targetId }: { ahead: Forecast; pace: number; t: number; fuel?: number; hopsNow: number; targetId: string }) {
  const trip = (hops: number) => hops * pace * 60_000, landsNow = t + trip(hopsNow), b = ahead.best && ahead.best.departMs > t ? ahead.best : null;
  const gain = b ? landsNow - b.arriveMs : 0, wait = b ? b.departMs - t : 0;
  return (
    <section class="low">
      <h3>Leave now or wait?</h3>
      <dl class="low-sums">
        <dt>Leave now</dt><dd>{hopText(hopsNow)} × {pace} min = {mins(trip(hopsNow))}</dd><dd>lands {clockTime(landsNow)}</dd>
        {b && <><dt>Wait {mins(wait)}</dt><dd>{hopText(b.hops)} × {pace} min = {mins(trip(b.hops))}</dd><dd>lands {clockTime(b.arriveMs)}</dd></>}
      </dl>
      {!b ? <p>Leaving now is as short a trip as any in the next 24 hours.</p>
        : gain > 60_000 ? <p><strong>Wait {mins(wait)}, take {hopText(b.hops)}, arrive {mins(gain)} sooner.</strong></p>
        : <p>Waiting {mins(wait)} makes it {hopText(b.hops)} but lands {gain < -60_000 ? `${mins(-gain)} later` : 'no sooner'}.{fuel != null && ` It would burn about ${num(Math.ceil((fuel * b.hops) / hopsNow))} propellant instead of ${num(fuel)}.`}</p>}
      <Windows ahead={ahead} t={t} bestAt={b?.departMs} />
      {b && <p class="dim">Your ships will not leave by themselves. Come back at {clockTime(b.departMs)} {utcToo(b.departMs) && `(${utcToo(b.departMs)}) `} and give the order then. <button class="link low-see" onClick={() => { select(targetId); scrubbing.value = true; forecastAt.value = b.departMs; }}>See the chart at that time</button></p>}
    </section>
  );
}

/** The next day in miniature: how many hops the trip takes between one turn of the rings and the next. Lower is better. */
function Windows({ ahead, t, bestAt }: { ahead: Forecast; t: number; bestAt?: number }) {
  const list = ahead.windows, most = Math.max(...list.map((w) => w.hops), 1), x = (ms: number) => Math.max(0, Math.min(W, ((ms - t) / DAY) * W));
  return (
    <svg class="windows" viewBox={`0 0 ${W} ${H + 32}`} role="img" aria-label={`Hops needed over the next 24 hours: ${list.map((w, i) => `${i ? clockTime(w.departMs) : 'now'} ${w.hops}`).join(', ')}`}>
      {list.map((w, i) => {
        const a = x(w.departMs), z = i + 1 < list.length ? x(list[i + 1].departMs) : W, h = 5 + (w.hops / most) * (H - 8), best = w.departMs === bestAt;
        if (z - a < 0.5) return null;
        return (
          <g key={w.departMs} class={i === 0 ? 'w-now' : best ? 'w-best' : ''}>
            <title>{`${i ? clockTime(w.departMs) : 'Now'}: ${hopText(w.hops)}`}</title>
            <rect x={a + 0.8} y={14 + H - h} width={Math.max(1, z - a - 1.6)} height={h} />
            {z - a > 11 && <text x={(a + z) / 2} y={14 + H - h - 3} text-anchor="middle">{w.hops}</text>}
          </g>
        );
      })}
      <path class="w-axis" d={`M0 ${14 + H}H${W}`} />
      {[0, 6, 12, 18, 24].map((h) => <text key={h} class="w-hour" x={(h / 24) * W} y={H + 29} text-anchor={h === 0 ? 'start' : h === 24 ? 'end' : 'middle'}>{h ? `+${h} h` : 'now'}</text>)}
    </svg>
  );
}
