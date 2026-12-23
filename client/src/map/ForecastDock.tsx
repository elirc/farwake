import { useEffect } from 'preact/hooks';
import { siteName, span } from '../core/format';
import { activeColony, forecastAt, now, selected, view } from '../core/store';
import { clockTime, utcToo } from './clock';
import { hopsFrom, turnsBetween, turnText } from './orbit';
import { scrubbing } from './state';

const DAY = 24 * 3_600_000, STEP = 5 * 60_000;
const hopText = (n: number) => `${n} ${n === 1 ? 'hop' : 'hops'}`;

/** Twenty-four hours to pull through. The page above it turns to parchment, so it can never pass for the present. */
export function ForecastDock() {
  const t = now.value || view.value!.nowMs, at = forecastAt.value, turns = turnsBetween(t, t + DAY);
  // The present can overtake a forecast, especially in a fast sandbox.
  useEffect(() => { if (at != null && at <= t) forecastAt.value = null; }, [at, t]);
  const set = (ms: number) => { forecastAt.value = ms <= t + 1000 ? null : Math.min(ms, t + DAY); };
  const next = turns.find((x) => x.at > (at ?? t) + 1), prev = [...turns].reverse().find((x) => x.at < (at ?? t) - 1);
  const from = activeColony.value, to = selected.value;
  const pair = from && to && from !== to ? { now: hopsFrom(from, t).get(to)!, then: hopsFrom(from, at ?? t).get(to)! } : null;
  return (
    <section class="fw-dock" aria-label="Forecast of the rings">
      <div class="dock-head">
        {at == null
          ? <p><strong>The present.</strong> <span class="dock-note">Pull the marker to see where the moons will stand.</span></p>
          : <p role="status"><strong>Forecast for {clockTime(at)}</strong><span class="mono">{utcToo(at) && ` (${utcToo(at)})`}, {span(at - t)} from now</span></p>}
        <button class={at == null ? 'quiet' : 'primary'} onClick={() => { forecastAt.value = null; if (at == null) scrubbing.value = false; }}>{at == null ? 'Close' : 'Back to now'}</button>
      </div>
      <div class="dock-track">
        <button class="quiet" aria-label="Previous ring turn" disabled={at == null} onClick={() => set(prev?.at ?? t)}>‹</button>
        <div class="dock-range">
          <input type="range" min={0} max={DAY} step={STEP} value={at == null ? 0 : at - t} aria-label="Hours ahead" aria-valuetext={at == null ? 'Now' : `In ${span(at - t)}`} onInput={(e) => set(t + Number(e.currentTarget.value))} />
          <div class="dock-turns">
            {turns.map((x) => <button key={x.at} class={at != null && Math.abs(at - x.at) < 1000 ? 'on' : ''} style={{ left: `${((x.at - t) / DAY) * 100}%` }} title={`${turnText(x.rings)} ${clockTime(x.at)}`} aria-label={`${turnText(x.rings)} in ${span(x.at - t)}`} onClick={() => set(x.at)}>{x.rings.map((r) => ['I', 'M', 'O'][r]).join('')}</button>)}
          </div>
        </div>
        <button class="quiet" aria-label="Next ring turn" disabled={!next} onClick={() => next && set(next.at)}>›</button>
      </div>
      {at != null && <p class="dock-foot"><strong>Orders are given in the present.</strong> {pair
        ? `${siteName(from)} to ${siteName(to)}: ${hopText(pair.then)} then, ${hopText(pair.now)} now.`
        : 'Owners are shown as they are today. Fleets and occupations are left out.'}</p>}
    </section>
  );
}
