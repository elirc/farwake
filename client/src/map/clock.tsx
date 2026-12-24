// One clock per world. An ordinary world runs on real time, so moments are given in local time and UTC.
// A sandbox runs on its own fast clock, the one in the top bar, and real time would only mislead.
import { localTime, utcTime } from '../core/format';
import { now, view } from '../core/store';
import { Both } from '../ui/bits';

const DAY = 86_400_000, two = (n: number) => String(n).padStart(2, '0');
export function clockTime(ms: number): string {
  if (!view.value?.sandbox) return localTime(ms);
  const m = Math.floor(ms / 60_000), day = Math.floor(ms / DAY), t = now.value || view.value.nowMs;
  return `${day === Math.floor(t / DAY) ? '' : `Day ${day + 1}, `}${two(Math.floor(m / 60) % 24)}:${two(m % 60)}`;
}
/** The moment for two people to agree on. */
export const At = ({ at }: { at: number }) => (view.value?.sandbox ? <time>{clockTime(at)}</time> : <Both at={at} />);
export const utcToo = (ms: number) => (view.value?.sandbox ? '' : utcTime(ms));
