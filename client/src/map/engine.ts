// Moves things on the chart by writing attributes. Preact renders each object once; nothing here re-renders the tree.
import { forecastAt, snapshot, worldNow } from '../core/store';
import type { Fleet, Threat } from '../core/types';
import { EDGE, RADII, SLOTS, polar, turnedAt } from './orbit';

interface Point { x: number; y: number }
interface Place extends Point { slot: number; r: number }
interface Rect { l: number; t: number; r: number; b: number }
interface LabelSize { name: number; owner: number; trait: number }

const reduced = matchMedia('(prefers-reduced-motion: reduce)');
const ease = (t: number) => (t < 0.5 ? 4 * t * t * t : 1 - (-2 * t + 2) ** 3 / 2);
const clamp = (n: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, n));
const hit = (a: Rect, b: Rect) => a.l < b.r && a.r > b.l && a.t < b.b && a.b > b.t;
const measurer = document.createElement('canvas').getContext('2d')!;
const widths = new Map<string, number>();
const widthOf = (text: string, font: string) => {
  const key = font + text;
  let w = widths.get(key);
  if (w === undefined) { measurer.font = font; w = measurer.measureText(text).width; widths.set(key, w); }
  return w;
};
/** Shortest way round between two slots. */
const around = (a: number, b: number) => { const d = (((b - a) % SLOTS) + SLOTS * 1.5) % SLOTS - SLOTS / 2; return d === -SLOTS / 2 ? SLOTS / 2 : d; };

export class ChartEngine {
  k = 0.8;
  private c: Point = { x: 0, y: 0 };
  private w = 0;
  private h = 0;
  private turned = [0, 0, 0];
  private goal = [0, 0, 0];
  private tween: { from: number[]; t0: number; ms: number } | null = null;
  private cam: { k0: number; c0: Point; k1: number; c1: Point; t0: number; ms: number } | null = null;
  private places = new Map<string, Place>();
  private meta = new Map<string, { ring: number; index: number; rank: number; size: LabelSize; wide: boolean; picked: boolean; clock: boolean }>();
  private moons = new Map<string, SVGGElement[]>();
  private labels = new Map<string, SVGGElement>();
  private spots = new Map<string, number>();
  private fleets: Fleet[] = [];
  private threats: Threat[] = [];
  private route: string[] | null = null;
  private els = new Map<string, SVGGraphicsElement>();
  private bridges: SVGGElement[] = [];
  private dirty = true;
  private relabel = true;
  private raf = 0;
  private timer = 0;
  private drawnK = 0;
  private started = false;
  private off: (() => void)[] = [];
  private pointers = new Map<number, Point>();
  private drag: { at: Point; moved: boolean; gap: number } | null = null;
  onZoom: (k: number) => void = () => {};

  private sheets: SVGSVGElement[];
  private put = { x: 0, y: 0 };

  constructor(private box: HTMLElement) {
    this.sheets = [...box.querySelectorAll<SVGSVGElement>(':scope > svg')];
    const on = <K extends keyof HTMLElementEventMap>(t: K, f: (e: HTMLElementEventMap[K]) => void, o?: AddEventListenerOptions) => { box.addEventListener(t, f as EventListener, o); this.off.push(() => box.removeEventListener(t, f as EventListener, o)); };
    const ro = new ResizeObserver(() => { this.w = box.clientWidth; this.h = box.clientHeight; this.drawnK = 0; this.dirty = this.relabel = true; if (this.started) { const p = this.texts.find((s) => s.picked); if (p) this.after = [p.id]; } this.kick(); });
    ro.observe(box);
    this.off.push(() => ro.disconnect());
    this.w = box.clientWidth; this.h = box.clientHeight;
    on('scroll', () => { if (Math.abs(box.scrollLeft - this.put.x) < 1.5 && Math.abs(box.scrollTop - this.put.y) < 1.5) return; if (!this.cam && this.drawnK && box.clientWidth === this.w && box.clientHeight === this.h) { const o = this.origin(); this.c = { x: (box.scrollLeft + this.w / 2 - o.x) / this.k, y: (box.scrollTop + this.h / 2 - o.y) / this.k }; } }, { passive: true });
    on('wheel', (e) => { e.preventDefault(); const r = box.getBoundingClientRect(); this.zoomAt(this.k * Math.exp(-clamp(e.deltaY, -240, 240) * (e.ctrlKey ? 0.01 : 0.0016)), { x: e.clientX - r.left, y: e.clientY - r.top }); }, { passive: false });
    on('pointerdown', (e) => { if (e.button) return; this.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY }); this.drag = { at: this.middle(), moved: this.pointers.size > 1, gap: this.gap() }; });
    on('pointermove', (e) => this.move(e));
    for (const t of ['pointerup', 'pointercancel'] as const) on(t, (e) => { this.pointers.delete(e.pointerId); if (this.pointers.size) this.drag = { at: this.middle(), moved: true, gap: this.gap() }; else { box.classList.remove('dragging'); setTimeout(() => { if (!this.pointers.size) this.drag = null; }); } });
    // A drag that ends over a moon is not a click on it.
    on('click', (e) => { if (this.drag?.moved) { e.stopPropagation(); e.preventDefault(); } this.drag = null; }, { capture: true });
    void document.fonts.ready.then(() => { widths.clear(); this.measure(); this.relabel = true; this.kick(); });
  }

  destroy() { cancelAnimationFrame(this.raf); clearTimeout(this.timer); this.off.forEach((f) => f()); }

  // ---- Camera. The chart is a real scroll area, so focus, magnifiers and scroll-into-view all work. ----
  get minK() { return Math.max(0.3, Math.min(this.w, this.h - 150) / 1660); }
  readonly maxK = 2.6;
  private origin(): Point { return { x: EDGE * this.k + this.w / 2, y: EDGE * this.k + this.h / 2 }; }
  private gap() { const [a, b] = [...this.pointers.values()]; return a && b ? Math.hypot(a.x - b.x, a.y - b.y) : 0; }
  private middle(): Point { const p = [...this.pointers.values()]; return { x: p.reduce((n, q) => n + q.x, 0) / p.length, y: p.reduce((n, q) => n + q.y, 0) / p.length }; }

  private move(e: PointerEvent) {
    if (!this.pointers.has(e.pointerId) || !this.drag) return;
    this.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
    const m = this.middle(), d = this.drag;
    if (!d.moved && Math.hypot(m.x - d.at.x, m.y - d.at.y) < 5) return;
    if (!d.moved) { d.moved = true; this.box.setPointerCapture(e.pointerId); this.box.classList.add('dragging'); }
    this.cam = null;
    const r = this.box.getBoundingClientRect(), g = this.gap();
    this.c = { x: this.c.x - (m.x - d.at.x) / this.k, y: this.c.y - (m.y - d.at.y) / this.k };
    if (g && d.gap) this.zoomAt(this.k * (g / d.gap), { x: m.x - r.left, y: m.y - r.top });
    d.at = m; d.gap = g;
    this.dirty = true;
    this.kick();
  }

  zoomAt(k: number, p: Point) {
    k = clamp(k, this.minK, this.maxK);
    const wx = this.c.x + (p.x - this.w / 2) / this.k, wy = this.c.y + (p.y - this.h / 2) / this.k;
    this.c = { x: wx - (p.x - this.w / 2) / k, y: wy - (p.y - this.h / 2) / k };
    this.k = k; this.cam = null; this.dirty = this.relabel = true;
    this.kick();
  }
  zoomBy(f: number) { if (this.k * f <= this.minK * 1.05) { this.glide(this.minK, this.towards({ x: 0, y: 0 }, this.minK)); return; } const s = this.safe(); this.glide(this.k * f, this.towards(this.world({ x: (s.l + s.r) / 2, y: (s.t + s.b) / 2 }), clamp(this.k * f, this.minK, this.maxK))); }
  private world(p: Point): Point { return { x: this.c.x + (p.x - this.w / 2) / this.k, y: this.c.y + (p.y - this.h / 2) / this.k }; }
  /** The camera centre that puts a world point in the middle of the uncovered part of the chart. */
  private towards(p: Point, k: number): Point { const s = this.safe(); return { x: p.x - ((s.l + s.r) / 2 - this.w / 2) / k, y: p.y - ((s.t + s.b) / 2 - this.h / 2) / k }; }
  private glide(k: number, c: Point, ms = 380) {
    k = clamp(k, this.minK, this.maxK);
    c = { x: clamp(c.x, -EDGE - 300, EDGE + 300), y: clamp(c.y, -EDGE - 300, EDGE + 300) };
    if (reduced.matches || !this.started) { this.k = k; this.c = c; this.cam = null; this.dirty = this.relabel = true; }
    else this.cam = { k0: this.k, c0: this.c, k1: k, c1: c, t0: performance.now(), ms };
    this.kick();
  }
  /** The part of the chart not covered by panels and bars, in chart pixels. */
  private safe(): Rect {
    const o = this.box.getBoundingClientRect(), phone = this.w <= 760;
    const s = phone ? { l: 6, t: 58, r: this.w - 6, b: this.h - 122 } : { l: 70, t: 58, r: this.w - 62, b: this.h - 84 };
    for (const p of document.querySelectorAll('.game > .pane')) {
      const r = p.getBoundingClientRect();
      if (r.width > this.w * 0.8) s.b = Math.min(s.b, r.top - o.top);
      else if (p.classList.contains('left')) s.l = Math.max(s.l, r.right - o.left);
      else s.r = Math.min(s.r, r.left - o.left - 56);
    }
    const dock = document.querySelector('.fw-dock')?.getBoundingClientRect();
    if (dock?.height) s.b = Math.min(s.b, dock.top - o.top);
    return s.b - s.t < 90 || s.r - s.l < 90 ? { l: 0, t: 0, r: this.w, b: this.h } : s;
  }
  private screen(p: Point): Point { return { x: (p.x - this.c.x) * this.k + this.w / 2, y: (p.y - this.c.y) * this.k + this.h / 2 }; }
  centreOn(id: string, k = this.k) {
    const p = this.places.get(id);
    if (p) this.glide(k, this.towards({ x: p.x * 0.76, y: p.y * 0.76 }, clamp(k, this.minK, this.maxK)), 520);
  }
  /** Brings a moon out from under a panel or in from off the edge; otherwise leaves the view alone. */
  reveal(id: string) {
    const p = this.places.get(id);
    if (!p) return;
    const s = this.safe(), q = this.screen(p), m = 44;
    if (q.x < s.l + m || q.x > s.r - m || q.y < s.t + m || q.y > s.b - m) this.glide(this.k, this.towards(p, this.k));
  }
  /** Shows a whole route, zooming out only if it must. */
  private fit(ids: string[]) {
    const pts = ids.map((i) => this.places.get(i)).filter((p) => !!p);
    if (!pts.length) return;
    const b = { l: Math.min(...pts.map((p) => p.x)), r: Math.max(...pts.map((p) => p.x)), t: Math.min(...pts.map((p) => p.y)), b: Math.max(...pts.map((p) => p.y)) };
    const s = this.safe(), a = this.screen({ x: b.l, y: b.t }), z = this.screen({ x: b.r, y: b.b }), m = 50;
    if (s.r - s.l >= this.w || (a.x > s.l + m && a.y > s.t + m && z.x < s.r - m && z.y < s.b - m)) return;
    const k = Math.min(this.k, (s.r - s.l - 2 * m) / Math.max(1, b.r - b.l), (s.b - s.t - 2 * m) / Math.max(1, b.b - b.t));
    this.glide(k, this.towards({ x: (b.l + b.r) / 2, y: (b.t + b.b) / 2 }, clamp(k, this.minK, this.maxK)), 520);
  }
  /** Once the rings come to rest, make sure these moons can be seen. */
  settleOn(ids: string[]) { this.after = ids; this.kick(); }
  private after: string[] | null = null;
  /** The nearest moon in the direction of an arrow key. */
  neighbour(id: string, dx: number, dy: number): string | null {
    const o = this.places.get(id)!;
    let best: string | null = null, score = Infinity;
    for (const [k, p] of this.places) {
      const x = p.x - o.x, y = p.y - o.y, along = x * dx + y * dy, across = Math.abs(x * dy - y * dx);
      if (k === id || along <= 4 || across > along * 1.7) continue;
      const s = Math.hypot(x, y) + across * 1.2;
      if (s < score) { score = s; best = k; }
    }
    return best;
  }

  // ---- Data ----
  /** Called after each render: finds the elements and what they stand for. */
  bind(d: { sites: { id: string; ring: number; index: number; rank: number; picked: boolean; name: string; owner: string; trait: string; wide: boolean }[]; fleets: Fleet[]; threats: Threat[]; route: string[] | null; home: string; k0: number }) {
    this.moons.clear(); this.labels.clear(); this.els.clear();
    for (const e of this.box.querySelectorAll<SVGGElement>('[data-m]')) { const id = e.dataset.m!; this.moons.set(id, [...(this.moons.get(id) ?? []), e]); }
    for (const e of this.box.querySelectorAll<SVGGElement>('[data-l]')) this.labels.set(e.dataset.l!, e);
    for (const e of this.box.querySelectorAll<SVGGraphicsElement>('[data-e]')) this.els.set(e.dataset.e!, e);
    this.bridges = [...this.box.querySelectorAll<SVGGElement>('[data-bridge]')];
    this.fleets = d.fleets; this.threats = d.threats; this.route = d.route;
    this.texts = d.sites;
    this.measure();
    this.aim();
    if (!this.started && this.w) {
      this.turned = [...this.goal];
      this.place();
      this.k = d.k0;
      this.centreOn(d.home);
      this.started = true;
    }
    this.dirty = this.relabel = true;
    this.kick();
  }
  private texts: Parameters<ChartEngine['bind']>[0]['sites'] = [];
  private measure() {
    for (const s of this.texts) {
      this.meta.set(s.id, {
        ring: s.ring, index: s.index, rank: s.rank, wide: s.wide, picked: s.picked, clock: s.owner.startsWith('88'),
        size: { name: widthOf(s.name, s.wide ? "700 15.5px 'Alegreya'" : "500 14px 'Alegreya Sans'"), owner: s.owner ? widthOf(s.owner, "500 12.5px 'Alegreya Sans'") : 0, trait: widthOf(s.trait, "400 12.5px 'Alegreya Sans'") + 15 },
      });
    }
  }

  private aim() {
    const t = forecastAt.value ?? worldNow(), next = [0, 1, 2].map((r) => turnedAt(r, t));
    if (next.every((n, r) => n === this.goal[r])) return;
    this.goal = next;
    if (reduced.matches || !this.started) { this.turned = [...next]; this.tween = null; this.dirty = this.relabel = true; }
    else this.tween = { from: [...this.turned], t0: performance.now(), ms: this.scrub ? 420 : 1700 };
  }
  /** Scrubbing sweeps quickly; a real turn of the rings is slow enough to follow. */
  scrub = false;

  kick() { if (!this.raf) { clearTimeout(this.timer); this.raf = requestAnimationFrame(() => { this.raf = 0; this.frame(); }); } }

  private frame() {
    if (!this.w || !snapshot.value) return;
    const t = performance.now();
    this.aim();
    if (this.tween) {
      const p = Math.min(1, (t - this.tween.t0) / this.tween.ms), e = ease(p);
      this.turned = this.goal.map((g, r) => this.tween!.from[r] + (g - this.tween!.from[r]) * e);
      this.dirty = true;
      if (p === 1) { this.tween = null; this.relabel = true; }
    }
    this.box.classList.toggle('turning', !!this.tween);
    if (this.cam) {
      const p = Math.min(1, (t - this.cam.t0) / this.cam.ms), e = ease(p), { k0, k1, c0, c1 } = this.cam;
      this.k = k0 + (k1 - k0) * e;
      this.c = { x: c0.x + (c1.x - c0.x) * e, y: c0.y + (c1.y - c0.y) * e };
      this.dirty = true;
      if (k0 !== k1) this.relabel = true;
      if (p === 1) this.cam = null;
    }
    if (this.dirty) { this.camera(); this.place(); this.drawMoons(); this.drawRoutes(); }
    this.drawFleets();
    if (this.relabel && !this.tween) { this.relabel = false; this.layLabels(); }
    this.dirty = false;
    if (this.after && !this.tween && !this.cam) { const ids = this.after; this.after = null; if (ids.length > 1 && ids[0] !== ids[1]) this.fit(ids); else this.reveal(ids[0]); }
    const s = snapshot.value!, flying = !forecastAt.value && !s.paused && this.fleets.some((f) => f.state === 'outbound' || f.state === 'returning');
    if (this.tween || this.cam) this.kick();
    else this.timer = window.setTimeout(() => this.kick(), flying && s.speed > 5 ? 33 : 1000);
  }

  private camera() {
    const k = this.k, W = 2 * EDGE * k + this.w, H = 2 * EDGE * k + this.h;
    if (k !== this.drawnK) {
      this.drawnK = k;
      for (const s of this.sheets) { s.setAttribute('width', String(W)); s.setAttribute('height', String(H)); s.setAttribute('viewBox', `${-W / 2 / k} ${-H / 2 / k} ${W / k} ${H / k}`); }
      this.box.dataset.z = k < 0.5 ? '0' : k < 1.05 ? '1' : k < 1.6 ? '2' : '3';
      this.onZoom(k);
    }
    this.box.scrollLeft = W / 2 + this.c.x * k - this.w / 2;
    this.box.scrollTop = H / 2 + this.c.y * k - this.h / 2;
    this.put = { x: this.box.scrollLeft, y: this.box.scrollTop };
  }

  private place() {
    for (const [id, m] of this.meta) { const slot = m.index + this.turned[m.ring], r = RADII[m.ring]; this.places.set(id, { ...polar(slot, r), slot, r }); }
  }
  /** Glyphs grow a little with zoom but never as fast as the chart. */
  private get glyph() { return clamp(0.66 + 0.46 * this.k, 0.74, 1.6); }

  private drawMoons() {
    const k = this.k, g = this.glyph / k, reach = Math.min(23, 51 * k) / k;
    for (const [id, els] of this.moons) {
      const p = this.places.get(id);
      if (p) for (const e of els) e.setAttribute('transform', `translate(${p.x.toFixed(2)} ${p.y.toFixed(2)}) scale(${(e.dataset.hit ? reach / 23 : g).toFixed(4)})`);
    }
    for (const [id, e] of this.labels) { const p = this.places.get(id); if (p) e.setAttribute('transform', `translate(${p.x.toFixed(2)} ${p.y.toFixed(2)}) scale(${(1 / k).toFixed(4)})`); }
    for (const e of this.bridges) {
      const p = polar(Number(e.dataset.slot), Number(e.dataset.r)), side = Number(e.dataset.slot) % 10 === 0;
      e.setAttribute('transform', `translate(${p.x.toFixed(1)} ${p.y.toFixed(1)}) scale(${(1 / k).toFixed(4)})`);
      (e.firstElementChild as SVGElement).setAttribute('transform', side ? 'translate(13 4)' : 'translate(0 -12)');
    }
  }

  /** Between two moons along their ring, or across a bridge; a spiral if the rings have parted since. */
  private along(a: Place, b: Place, f: number): Point { return polar(a.slot + around(a.slot, b.slot) * f, a.r + (b.r - a.r) * f); }
  private line(ids: string[]): string {
    const p = ids.map((i) => this.places.get(i)!).filter(Boolean);
    if (p.length < 2) return '';
    let d = `M${p[0].x.toFixed(1)} ${p[0].y.toFixed(1)}`;
    for (let i = 1; i < p.length; i++) for (let s = 1; s <= 8; s++) { const q = this.along(p[i - 1], p[i], s / 8); d += `L${q.x.toFixed(1)} ${q.y.toFixed(1)}`; }
    return d;
  }
  private drawRoutes() {
    for (const f of this.fleets) this.els.get(`path-${f.id}`)?.setAttribute('d', this.line(f.path));
    for (const t of this.threats) if (t.originId) this.els.get(`path-${t.fleetId}`)?.setAttribute('d', this.line([t.originId, t.targetId]));
    for (const key of ['route-a', 'route-b']) this.els.get(key)?.setAttribute('d', this.route ? this.line(this.route) : '');
  }

  private names: Rect[] = [];
  /** Clocks beside fleets take whichever side is clear of names and of each other; in a crush the less urgent ones wait. */
  private layClocks(marks: { key: string; p: Point; first: string }[]) {
    const k = this.k, spots: Record<string, [number, number, string, number, number]> = { right: [19, 4.5, 'start', 17, -9], left: [-19, 4.5, 'end', -85, -9], below: [0, 26, 'middle', -34, 14], above: [0, -17, 'middle', -34, -31] };
    const discs = marks.map((m) => ({ l: m.p.x * k - 11, r: m.p.x * k + 11, t: m.p.y * k - 11, b: m.p.y * k + 11 })), used: Rect[] = [];
    marks.forEach((m, n) => {
      const tag = this.els.get(m.key)!.lastElementChild as SVGElement, last = tag.dataset.side === 'left' || tag.dataset.side === 'right' ? (m.first === 'below' ? undefined : tag.dataset.side) : tag.dataset.side;
      const box = (s: string): Rect => { const [, , , l, t] = spots[s], x = m.p.x * k + l, y = m.p.y * k + t; return { l: x, r: x + 68, t: y, b: y + 17 }; };
      const order = [...new Set([m.first, ...(last ? [last] : []), ...(m.first === 'below' ? ['above', 'right', 'left'] : ['right', 'left', 'below', 'above'])])];
      const side = order.find((s) => { const b = box(s); return !used.some((u) => hit(b, u)) && !this.names.some((u) => hit(b, u)) && !discs.some((u, i) => i !== n && hit(b, u)); });
      const mute = side ? '' : '1';
      if (tag.dataset.mute !== mute) tag.dataset.mute = mute;
      if (!side) return;
      used.push(box(side));
      if (last !== side) { const [x, y, a] = spots[side]; tag.dataset.side = side; tag.setAttribute('transform', `translate(${x} ${y})`); tag.setAttribute('text-anchor', a); }
    });
  }

  /** Where the nth fleet of unknown origin is marked: above its moon, in whichever upper direction is clear of the lanes. */
  private over(to: Point, n: number): Point {
    const out = Math.atan2(to.y, to.x), lanes = [out + Math.PI / 2, out - Math.PI / 2, ...(Math.abs(Math.sin(2 * out)) < 0.2 ? [out, out + Math.PI] : [])];
    const clear = (a: number) => Math.min(...lanes.map((l) => Math.acos(clamp(Math.cos(a - l), -1, 1))));
    const up = [-Math.PI / 2, -Math.PI / 4, (-3 * Math.PI) / 4].reduce((a, b) => (clear(b) > clear(a) + 0.01 ? b : a)), far = (27 * this.glyph + 18 + n * 28) / this.k;
    return { x: to.x + Math.cos(up) * far, y: to.y + Math.sin(up) * far };
  }

  private drawFleets() {
    if (forecastAt.value) return;
    const now = worldNow(), k = this.k, marks: { key: string; p: Point; first: string }[] = [], put: Point[] = [], inv = 1 / k, near = 27 * this.glyph;
    const set = (key: string, p: Point, deg: number, flip: boolean, first?: string) => {
      const e = this.els.get(key);
      if (!e) return;
      e.setAttribute('transform', `translate(${p.x.toFixed(2)} ${p.y.toFixed(2)}) scale(${inv.toFixed(4)})`);
      (e.firstElementChild as SVGElement).setAttribute('transform', `rotate(${deg.toFixed(1)})`);
      // Along a level lane the clock hangs below; otherwise it sits on the outer side.
      marks.push({ key, p, first: first ?? (Math.abs(Math.cos((deg * Math.PI) / 180)) > 0.72 ? 'below' : flip ? 'left' : 'right') });
    };
    for (const f of this.fleets) {
      const ids = f.path.map((i) => this.places.get(i)!).filter(Boolean);
      if (!ids.length || !this.els.has(`fleet-${f.id}`)) continue;
      const from = f.state === 'returning' ? f.fromPermille / 1000 : 0, span = Math.max(1, f.arriveMs - f.departMs);
      const p = f.state === 'adrift' ? 1 : clamp(from + (1 - from) * ((now - f.departMs) / span), 0, 1);
      const legs = ids.length - 1, i = Math.min(legs - 1, Math.floor(p * legs)), a = legs ? ids[i] : ids[0], b = legs ? ids[i + 1] : ids[0], u = legs ? p * legs - i : 1;
      let q = legs ? this.along(a, b, u) : a;
      const e = this.along(a, b, Math.min(1, u + 0.04)), s = this.along(a, b, Math.max(0, u - 0.04)), dir = Math.atan2(e.y - s.y, e.x - s.x);
      // Never sit on top of a moon: wait at its edge when leaving or arriving.
      for (const [end, sign] of [[ids[0], 1], [ids[ids.length - 1], -1]] as const) {
        const d = Math.hypot(q.x - end.x, q.y - end.y) * k;
        if (d < near) { const ang = d > 2 ? Math.atan2(q.y - end.y, q.x - end.x) : sign > 0 ? dir : dir + Math.PI; q = { x: end.x + (Math.cos(ang) * near) / k, y: end.y + (Math.sin(ang) * near) / k }; }
      }
      // Fleets sharing a stretch of wake ride side by side.
      const base = q;
      for (let n = 1; put.some((o) => Math.hypot(o.x - q.x, o.y - q.y) * k < 21) && n < 14; n++) {
        const off = ((n % 2 ? 1 : -1) * Math.ceil(n / 2) * 22) / k;
        q = { x: base.x - Math.sin(dir) * off, y: base.y + Math.cos(dir) * off };
      }
      put.push(q);
      set(`fleet-${f.id}`, q, (dir * 180) / Math.PI, q.x < 0);
    }
    const fan = new Map<string, number>();
    for (const t of this.threats) {
      const to = this.places.get(t.targetId), src = t.originId ? this.places.get(t.originId) : undefined;
      if (!to) continue;
      const n = fan.get(t.targetId) ?? 0;
      fan.set(t.targetId, n + 1);
      if (!src) {
        const q = this.over(to, n);
        set(`fleet-${t.fleetId}`, q, 0, false, q.x < to.x - 1 ? 'left' : 'right');
        continue;
      }
      const base = this.along(to, src, 0.12);
      const ang = Math.atan2(base.y - to.y, base.x - to.x) + ((n % 2 ? 1 : -1) * Math.ceil(n / 2) * Math.PI) / 5.5;
      const d = (near + 13 + clamp((t.arriveMs - now) / 3_600_000, 0, 1) * 62) / k;
      set(`fleet-${t.fleetId}`, { x: to.x + Math.cos(ang) * d, y: to.y + Math.sin(ang) * d }, (ang * 180) / Math.PI + 180, to.x < 0);
    }
    const urgent = marks.splice(marks.length - [...fan.values()].reduce((a, n) => a + n, 0));
    this.layClocks([...urgent, ...marks]);
  }

  /** Greedy, most important first. A name that does not fit waits for more zoom. */
  private layLabels() {
    this.names = [];
    const k = this.k, z = Number(this.box.dataset.z), body = 21 * this.glyph, taken: Rect[] = [];
    taken.push({ l: -72 * k, r: 72 * k, t: -72 * k, b: 72 * k });
    const px = (p: Point) => ({ x: p.x * k, y: p.y * k });
    for (const [id, p] of this.places) { const q = px(p), r = this.meta.get(id)!.wide ? body : 13 * this.glyph; taken.push({ l: q.x - r, r: q.x + r, t: q.y - r, b: q.y + r }); }
    const over = new Map<string, number>();
    if (!forecastAt.value) for (const t of this.threats) {
      const to = this.places.get(t.targetId), n = over.get(t.targetId) ?? 0;
      over.set(t.targetId, n + 1);
      if (to && !t.originId) { const q = px(this.over(to, n)); taken.push({ l: q.x - 13, r: q.x + 13, t: q.y - 13, b: q.y + 13 }); }
    }
    for (const e of this.bridges) {
      const q = px(polar(Number(e.dataset.slot), Number(e.dataset.r))), side = Number(e.dataset.slot) % 10 === 0, w = widthOf(e.textContent ?? '', "500 12.5px 'Alegreya Sans'") + 4;
      taken.push(side ? { l: q.x - 8, r: q.x + 13 + w, t: q.y - 9, b: q.y + 9 } : { l: q.x - w / 2, r: q.x + w / 2, t: q.y - 24, b: q.y + 8 });
    }
    for (const [id, m] of [...this.meta].sort((a, b) => b[1].rank - a[1].rank || a[0].localeCompare(b[0]))) {
      const e = this.labels.get(id), p = this.places.get(id);
      if (!e || !p) continue;
      const q = px(p), trait = z >= 2, r = (m.picked ? 41 : m.wide ? (trait ? 29 : 25) : trait ? 23 : 14) * this.glyph;
      const w = Math.max(m.size.name, z >= 1 || m.clock ? m.size.owner : 0, trait ? m.size.trait : 0), h = 16 + ((z >= 1 || m.clock) && m.size.owner ? 14 : 0) + (trait ? 15 : 0);
      const boxes: [number, number, string][] = [[r, -h / 2, 'start'], [-r, -h / 2, 'end'], [0, r - 3, 'middle'], [0, -r - h + 3, 'middle'], [r * 0.72, r * 0.6, 'start'], [-r * 0.72, r * 0.6, 'end'], [r * 0.72, -r * 0.6 - h, 'start'], [-r * 0.72, -r * 0.6 - h, 'end']];
      const out = Math.atan2(p.x, -p.y), sideways = Math.abs(Math.sin(out)) > 0.62;
      const order = sideways ? (p.x > 0 ? [0, 2, 3, 1] : [1, 2, 3, 0]) : p.y > 0 ? [2, 0, 1, 3] : [3, 0, 1, 2];
      order.push(...(p.x > 0 ? [4, 6, 5, 7] : [5, 7, 4, 6]));
      const last = this.spots.get(id);
      if (last !== undefined) order.sort((a, b) => (b === last ? 1 : 0) - (a === last ? 1 : 0));
      const rect = (i: number): Rect => { const [x, y, a] = boxes[i], l = q.x + x - (a === 'start' ? 0 : a === 'end' ? w : w / 2); return { l: l - 3, r: l + w + 3, t: q.y + y - 1, b: q.y + y + h + 1 }; };
      const own = taken.findIndex((t) => t.l < q.x && t.r > q.x && t.t < q.y && t.b > q.y);
      const pick = order.find((i) => { const b = rect(i); return !taken.some((t, n) => n !== own && hit(b, t)); });
      const spot = pick ?? (m.rank >= 90 ? order[0] : undefined);
      e.classList.toggle('off', spot === undefined);
      if (spot === undefined) { this.spots.delete(id); continue; }
      this.spots.set(id, spot);
      taken.push(rect(spot));
      this.names.push(rect(spot));
      const [x, y, a] = boxes[spot], inner = e.firstElementChild as SVGGElement;
      inner.setAttribute('transform', `translate(${x.toFixed(1)} ${(y + 12.5).toFixed(1)})`);
      inner.setAttribute('text-anchor', a);
      inner.dataset.a = a;
    }
  }
}
