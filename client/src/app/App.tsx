import { useEffect } from 'preact/hooks';
import { signal } from '@preact/signals';
import { refreshSession } from '../core/api';
import { enterWorld, leaveWorld, shutOut, toast, toasts, user, view, worldId } from '../core/store';
import { Door } from './Door';
import { Game } from './Game';
import { Harbour } from './Harbour';
import { Join } from './Join';

/** Paths: / (your worlds), /w/{id}, /join/{token}. */
export const path = signal(location.pathname);
export function go(to: string) { if (to !== location.pathname) history.pushState(null, '', to); path.value = to; }
addEventListener('popstate', () => { path.value = location.pathname; });

export function App() {
  useEffect(() => { refreshSession().then((n) => { user.value = n; }).catch((e) => { user.value = null; toast(e.message, 'bad'); }); }, []);
  const world = path.value.match(/^\/w\/([0-9a-f]+)/)?.[1];
  const signedIn = user.value;
  useEffect(() => {
    if (!signedIn) return;
    if (world) enterWorld(world).catch((e) => { toast(e.message, 'bad'); go('/'); });
    else leaveWorld();
  }, [world, signedIn]);
  useEffect(() => {
    if (!shutOut.value) return;
    if (world === shutOut.value) { go('/'); toast('You are no longer in that world. Its host closed it, or gave up your seat.', 'bad'); }
    shutOut.value = null;
  }, [shutOut.value]);
  useEffect(() => { document.title = view.value ? `${view.value.name} · Farwake` : 'Farwake'; }, [view.value?.name]);
  const token = path.value.match(/^\/join\/([\w-]+)/)?.[1];
  return (
    <>
      {signedIn === undefined ? <main class="door"><p class="dim">Opening the atlas…</p></main>
        : signedIn === null ? <Door />
        : token ? <Join token={token} />
        : world ? (view.value && worldId.value === world ? <Game /> : <main class="door"><p class="dim">Charting the rings…</p></main>)
        : <Harbour />}
      <div class="toasts" role="status" aria-live="polite">{toasts.value.map((t) => <div key={t.id} class={`toast ${t.tone}`}>{t.text}</div>)}</div>
    </>
  );
}
