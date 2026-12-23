import { computed, effect, signal } from '@preact/signals';
import { activeColony, forecastAt, now, view } from '../core/store';
import { hopsFrom } from './orbit';

/** The list stands in for the chart, with the same selection. */
export const listMode = signal(false);
/** Whether the 24-hour scrubber is open. */
export const scrubbing = signal(false);
/** The route of the order being composed, drawn on the chart. */
export const preview = signal<string[] | null>(null);

/** The last forecast the player looked at, so the composer can say how the present differs from it. */
export const recentForecast = signal<{ atMs: number; leftAt: number } | null>(null);
let shown: number | null = null;
effect(() => {
  const f = forecastAt.value;
  if (f === null && shown !== null) recentForecast.value = { atMs: shown, leftAt: performance.now() };
  shown = f;
});

const laneKey = computed(() => view.value?.orbit.laneKey);
/** Hops from the active colony, at the time the chart is showing. */
export const hopsAway = computed(() => {
  laneKey.value;
  const from = activeColony.value;
  return view.value && from ? hopsFrom(from, forecastAt.value ?? Math.max(now.peek(), view.value.nowMs)) : new Map<string, number>();
});

/** The fleet pointed at in Arrivals or on the timeline, picked out on the chart. */
export const pointedFleet = signal<string | null>(null);
