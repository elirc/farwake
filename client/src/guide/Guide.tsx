import { useEffect, useRef, useState } from 'preact/hooks';
import { signal } from '@preact/signals';
import { post } from '../core/api';
import { acting, drawer, now, refresh, snapshot, toast, view, worldPath } from '../core/store';
import { Icon } from '../ui/bits';
import { away } from './AwaySummary';
import { CLAIM, FINISHED, firstEvening, HELD, LESSON, lesson, setStep } from './state';
import './guide.css';

/** Folded to one line by the player. Lasts until the page is reloaded. */
const folded = signal(false);

/**
 * The coach. It watches the same snapshot the player sees and says what to do next and why. It never blocks a control and never gives an order.
 * Progress is kept on the server, so another device picks up where this one stopped.
 */
export function Guide() {
  const v = view.value, s = snapshot.value;
  if (!v || !s || v.me.guideStep >= FINISHED || away.value || acting.value) return null;
  if (s.fixture && !LESSON[s.fixture]) return null;
  return <Coach key={s.worldId} target={s.fixture ? LESSON[s.fixture] : undefined} />;
}

/** Publishes the height of whatever sits in the coach's place, for guide.css. */
export function useStrip(ref: { current: HTMLElement | null }, shown: unknown) {
  useEffect(() => {
    const el = ref.current, root = document.documentElement;
    if (!el) return;
    const watch = new ResizeObserver(() => root.style.setProperty('--coach', `${el.offsetHeight + 6}px`));
    watch.observe(el);
    return () => { watch.disconnect(); root.style.removeProperty('--coach'); };
  }, [shown]);
}

function Coach({ target }: { target?: string }) {
  const v = view.value!, steps = target ? lesson(target) : firstEvening(), saved = v.me.guideStep;
  now.value; // countdowns
  // The best step reached so far. A failed claim is the one thing that sends the player back.
  const top = useRef(saved);
  if (saved < top.current - 1) top.current = saved; // the guide was started again
  let at = Math.max(top.current, saved);
  const failed = !!target && HELD.includes(at) && !steps[HELD[HELD.length - 1]].done && !steps[CLAIM].done;
  if (failed) at = CLAIM;
  while (at < steps.length && steps[at].done) at++;
  const [setback, setSetback] = useState(false);
  useEffect(() => {
    if (failed) setSetback(true); else if (at !== CLAIM) setSetback(false);
    top.current = at;
    if (at !== saved) void setStep(at);
  }, [at, failed]);

  // Panels, lists and messages keep clear of the coach, whatever its height.
  const card = useRef<HTMLElement>(null);
  useStrip(card, at >= steps.length);

  const step = steps[at];
  const paused = snapshot.value!.paused, sandbox = v.sandbox && snapshot.value!.host;
  if (!step) return (
    <aside class="coach done" ref={card} aria-label="Guide">
      <h3>{target ? 'You have played the whole loop' : 'Your second colony is founded'}</h3>
      <p>{target
        ? 'Scout, choose the moment, win with an anchor alive, hold, then launch from what you took. An ordinary world is the same, in real time and with real neighbours.'
        : 'Keep every colony busy, photograph your neighbours, and find somebody to be allied with before you need them.'}</p>
      <div class="coach-acts"><button class="primary" onClick={() => void setStep(FINISHED)}>Finish</button><button class="quiet" onClick={() => { drawer.value = 'help'; }}>Read the full guide</button></div>
    </aside>
  );
  return (
    <>
      <aside ref={card} class={`coach ${folded.value ? 'folded' : ''} ${step.label ? 'back' : ''}`} aria-label="Guide">
        <header>
          <span class="mono dim">{at + 1}/{steps.length}</span>
          <h3 aria-live="polite">{step.title}</h3>
          <button class="quiet coach-fold" aria-expanded={!folded.value} aria-label={folded.value ? 'Unfold the guide' : 'Fold the guide'} onClick={() => { folded.value = !folded.value; }}><Icon name={folded.value ? 'plus' : 'minus'} size={18} /></button>
        </header>
        {step.alert && <p class="threat coach-alert" role="status">{step.alert}</p>}
        <div class="coach-more">
          {setback && at === CLAIM && <p class="threat">That claim failed and those ships are gone. Nothing else is lost: read the report, then try again with more.</p>}
          <p>{step.why}</p>
          <div class="coach-acts">
            {step.show && <button onClick={step.show}>{step.label ?? 'Show me'}</button>}
            {sandbox && <button class="quiet" onClick={() => void hold(!paused)}>{paused ? 'Start the clock' : 'Stop the clock while I read'}</button>}
            <button class="quiet" onClick={() => void setStep(FINISHED)}>Skip the guide</button>
          </div>
        </div>
      </aside>
      {step.point && step.point.length > 0 && <Pointer at={step.point} />}
    </>
  );
}

async function hold(stop: boolean) {
  try { await post(worldPath('/clock'), { action: stop ? 'pause' : 'resume' }); await refresh(); } catch (e) { toast((e as Error).message, 'bad'); }
}

/** A ring drawn round a control, wherever it is. It takes no clicks, and disappears when the control is absent or covered. */
function Pointer({ at }: { at: string[] }) {
  const ref = useRef<HTMLDivElement>(null), want = useRef(at);
  want.current = at;
  useEffect(() => {
    const look = () => {
      const box = ref.current;
      if (!box) return;
      const el = want.current.map((q) => { try { return [...document.querySelectorAll(q)].find(seen); } catch { return undefined; } }).find(Boolean);
      box.hidden = !el;
      if (!el) return;
      const r = el.getBoundingClientRect(), round = el instanceof SVGElement;
      Object.assign(box.style, { left: `${r.left - 5}px`, top: `${r.top - 5}px`, width: `${r.width + 10}px`, height: `${r.height + 10}px`, borderRadius: round ? '50%' : '9px' });
    };
    look();
    const timer = setInterval(look, 150);
    return () => clearInterval(timer);
  }, []);
  return <div ref={ref} class="coach-ring" aria-hidden="true" hidden />;
}
function seen(el: Element): boolean {
  const r = el.getBoundingClientRect(), x = r.left + r.width / 2, y = r.top + r.height / 2;
  if (!r.width || x < 0 || y < 0 || x > innerWidth || y > innerHeight) return false;
  const top = document.elementFromPoint(x, y);
  return !!top && (el === top || el.contains(top) || top.contains(el) && !top.matches('.pane, .body, .coach'));
}
