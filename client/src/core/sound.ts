import { effect, signal } from '@preact/signals';
import { toasts, view } from './store';

// Three quiet sounds, made here and off until asked for. Everything they say is also on the screen.
const KEY = 'farwake-sound';
const read = () => { try { return localStorage.getItem(KEY) === 'on'; } catch { return false; } };
export const soundOn = signal(read());
let audio: AudioContext | null = null;

function play(notes: number[], step: number, gain: number) {
  if (!soundOn.peek() || document.hidden) return;
  audio ??= new AudioContext();
  void audio.resume();
  notes.forEach((hz, i) => {
    const osc = audio!.createOscillator(), vol = audio!.createGain(), at = audio!.currentTime + i * step;
    osc.type = 'sine';
    osc.frequency.value = hz;
    vol.gain.setValueAtTime(0, at);
    vol.gain.linearRampToValueAtTime(gain, at + 0.015);
    vol.gain.exponentialRampToValueAtTime(0.0001, at + 0.9);
    osc.connect(vol).connect(audio!.destination);
    osc.start(at);
    osc.stop(at + 1);
  });
}
const order = () => play([660], 0, 0.04), threat = () => play([330, 311], 0.22, 0.08), won = () => play([392, 494, 587], 0.14, 0.06);

export function toggleSound() {
  soundOn.value = !soundOn.value;
  try { localStorage.setItem(KEY, soundOn.value ? 'on' : 'off'); } catch { /* it still works until the tab closes */ }
  won();
}

let world = '', seen = new Set<string>(), held = 0, lastToast = 0;
effect(() => {
  const v = view.value;
  if (!v) { world = ''; return; }
  const threats = v.threats.map((t) => t.fleetId), mine = v.sites.filter((s) => s.access === 'own').length, id = v.me.id + v.name;
  if (world === id) {
    if (mine > held) won();
    else if (threats.some((t) => !seen.has(t))) threat();
  }
  [world, seen, held] = [id, new Set(threats), mine];
});
effect(() => {
  const t = toasts.value.at(-1);
  if (t && t.id > lastToast) { lastToast = t.id; if (t.tone === 'good') order(); }
});
