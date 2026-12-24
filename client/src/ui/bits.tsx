import type { ComponentChildren } from 'preact';
import { useEffect, useRef } from 'preact/hooks';
import { localTime, siteName, span, utcTime } from '../core/format';
import { now, select } from '../core/store';

/** Small shared controls. Anything used by more than one feature lives here. */
export function Pane({ title, side, onClose, children, footer, tall, label }: { title: ComponentChildren; side: 'left' | 'right'; onClose: () => void; children: ComponentChildren; footer?: ComponentChildren; tall?: boolean; label: string }) {
  const ref = useRef<HTMLElement>(null);
  useEffect(() => {
    const before = document.activeElement as HTMLElement | null;
    ref.current?.focus({ preventScroll: true });
    return () => before?.focus?.({ preventScroll: true });
  }, []);
  return (
    <section ref={ref} class={`pane ${side} ${tall ? 'tall' : ''}`} aria-label={label} tabIndex={-1} onKeyDown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); onClose(); } }}>
      <header><h2>{title}</h2><button class="quiet close" aria-label="Close" onClick={onClose}><Icon name="close" /></button></header>
      <div class="body">{children}</div>
      {footer && <footer>{footer}</footer>}
    </section>
  );
}

/** Counts down to a world instant. */
export const Countdown = ({ to, done = 'now' }: { to: number; done?: string }) => <time>{to > now.value ? span(to - now.value) : done}</time>;
export const When = ({ at }: { at: number }) => <time title={utcTime(at) || undefined}>{localTime(at)}</time>;
/** Local and UTC together, for anything two people must agree on. */
export const Both = ({ at }: { at: number }) => <time>{localTime(at)}{utcTime(at) && <span class="dim"> / {utcTime(at)}</span>}</time>;
export const SiteLink = ({ id }: { id: string }) => <button class="link" onClick={() => select(id)}>{siteName(id)}</button>;

const paths: Record<string, string> = {
  close: 'M6 6l12 12M18 6L6 18',
  empire: 'M4 19h16M6 19V9l6-5 6 5v10M10 19v-5h4v5',
  arrivals: 'M3 12h13M11 6l6 6-6 6M20.5 5v14',
  reports: 'M6 3h9l4 4v14H6zM9 11h7M9 15h7',
  alliance: 'M8 11a3 3 0 100-6 3 3 0 000 6zM16.5 12a2.6 2.6 0 100-5.2M3 19c0-3 2.2-5 5-5s5 2 5 5M15 14.4c3 0 5.4 1.6 5.4 4.6',
  world: 'M12 3a9 9 0 100 18 9 9 0 000-18zM3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18',
  bots: 'M5 9h14v10H5zM12 9V5M12 5h.1M9 13.5v1M15 13.5v1M2.5 12.5v3M21.5 12.5v3',
  help: 'M9 9.2a3 3 0 115 2.2c-1.2.9-2 1.4-2 3M12 18v.4',
  plus: 'M12 5v14M5 12h14', minus: 'M5 12h14', home: 'M4 12l8-7 8 7M7 10v9h10v-9', clock: 'M12 3a9 9 0 100 18 9 9 0 000-18zM12 7v5l3.5 2',
  sos: 'M12 4l9 16H3zM12 10v5M12 17.4v.4', send: 'M4 12l16-7-5 15-3.5-6z', list: 'M8 6h12M8 12h12M8 18h12M4 6h.1M4 12h.1M4 18h.1', sound: 'M4 10v4h3l5 4V6L7 10zM16 9c1.4 1.6 1.4 4.4 0 6', mute: 'M4 10v4h3l5 4V6L7 10zM16 10l4 4M20 10l-4 4',
};
export const Icon = ({ name, size = 22 }: { name: string; size?: number }) => (
  <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d={paths[name] ?? ''} /></svg>
);
