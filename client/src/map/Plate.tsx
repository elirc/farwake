// The engraved plate: everything on the chart that never changes. Drawn once per world.
import { EDGE, RADII, bridgeNames, polar } from './orbit';

const f = (n: number) => n.toFixed(1);
const at = (slot: number, r: number) => { const p = polar(slot, r); return `${f(p.x)} ${f(p.y)}`; };

/** Small deterministic generator, so the same sky is over every session. */
function seeded(a: number) {
  return () => { a = (a + 0x6d2b79f5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
}

const sky = (() => {
  const rnd = seeded(41), mags = ['', '', ''], far = 1700;
  let cross = '', ringed = '', dust = '';
  for (let i = 0; i < 520; i++) {
    const x = (rnd() * 2 - 1) * far, y = (rnd() * 2 - 1) * far, m = rnd();
    if (Math.hypot(x, y) < 150) continue;
    if (m > 0.985) cross += `M${f(x - 7)} ${f(y)}Q${f(x)} ${f(y)} ${f(x)} ${f(y - 11)}Q${f(x)} ${f(y)} ${f(x + 7)} ${f(y)}Q${f(x)} ${f(y)} ${f(x)} ${f(y + 11)}Q${f(x)} ${f(y)} ${f(x - 7)} ${f(y)}Z`;
    else if (m > 0.965) ringed += `M${f(x - 4)} ${f(y)}a4 4 0 1 0 8 0a4 4 0 1 0-8 0M${f(x)} ${f(y)}h0`;
    else mags[m > 0.88 ? 2 : m > 0.6 ? 1 : 0] += `M${f(x)} ${f(y)}h0`;
  }
  // A band of dust across the plate, denser towards its spine.
  for (let i = 0; i < 700; i++) {
    const u = (rnd() * 2 - 1) * far, spread = (rnd() + rnd() + rnd() - 1.5) * 260, bend = Math.sin(u / 620) * 130;
    dust += `M${f(u * 0.86 - (spread + bend) * 0.5)} ${f(u * 0.5 + (spread + bend) * 0.86 - 60)}h0`;
  }
  return { mags, cross, ringed, dust };
})();

const ticks = RADII.map((r) => {
  let minor = '', major = '';
  for (let i = 0; i < 200; i++) {
    const s = i / 10;
    if (i % 10 === 0) major += `M${at(s, r - 9)}L${at(s, r + 9)}`;
    else minor += `M${at(s, r + 5)}L${at(s, r + (i % 5 === 0 ? 11 : 8))}`;
  }
  return { minor, major };
});

const border = (() => {
  let fine = '', bold = '';
  for (let i = 0; i < 360; i++) { const s = i / 18; if (i % 10 === 0) bold += `M${at(s, EDGE - 18)}L${at(s, EDGE)}`; else fine += `M${at(s, EDGE - (i % 5 === 0 ? 11 : 7))}L${at(s, EDGE)}`; }
  return { fine, bold };
})();

const star = (() => {
  const rnd = seeded(9);
  let rays = '', inner = '';
  for (let i = 0; i < 240; i++) {
    const s = i / 12, long = i % 60 === 0 ? 92 : i % 30 === 0 ? 62 : i % 6 === 0 ? 30 : 8 + rnd() * 15;
    rays += `M${at(s, 66)}L${at(s, 66 + long)}`;
    if (i % 2 === 0) inner += `M${at(s, 50 + rnd() * 6)}L${at(s, 60)}`;
  }
  return { rays, inner };
})();

const bridges = [0, 5, 10, 15].flatMap((slot, i) => [0, 1].map((gap) => {
  const from = RADII[gap] + 27, to = RADII[gap + 1] - 27;
  let rungs = '';
  for (let y = from + 5; y < to; y += 9) rungs += `M-5 ${-y}H5`;
  return { key: `${slot}-${gap}`, deg: slot * 18, name: bridgeNames[i], from, to, rungs };
}));

/** Labels for the bridges live in screen pixels so they stay readable; the engine places them. */
export const bridgeLabels = [0, 5, 10, 15].flatMap((slot, i) => [0, 1].map((gap) => ({ key: `${slot}-${gap}`, slot, r: (RADII[gap] + RADII[gap + 1]) / 2, text: `${bridgeNames[i]} bridge` })));

const arc = (r: number, from: number, to: number) => `M${at(from, r)}A${r} ${r} 0 0 1 ${at(to, r)}`;
const engraved = RADII.flatMap((r, i) => [2.5, 7.5, 12.5, 17.5].map((mid) => {
  const under = mid > 5 && mid < 15; // keep lettering upright on the lower half
  const [a, b] = [mid - 2.2, mid + 2.2], rr = under ? r - 20 : r - 28;
  return { id: `ring-${i}-${mid}`, d: under ? `M${at(b, rr)}A${rr} ${rr} 0 0 0 ${at(a, rr)}` : arc(rr, a, b), ring: i };
}));

export function Plate({ hours }: { hours: number[] }) {
  return (
    <g class="plate" aria-hidden="true">
      <defs>
        <radialGradient id="fw-lit" gradientUnits="userSpaceOnUse" cx="0" cy="0" r="1250">
          <stop offset="0" stop-color="var(--lit-0)" /><stop offset=".3" stop-color="var(--lit-1)" /><stop offset=".72" stop-color="var(--lit-2)" /><stop offset="1" stop-color="var(--ink-0)" />
        </radialGradient>
        {engraved.map((e) => <path key={e.id} id={e.id} d={e.d} />)}
      </defs>
      <circle r="1250" fill="url(#fw-lit)" />
      <path class="p-dust" d={sky.dust} />
      {sky.mags.map((d, i) => <path key={i} class={`p-star p-star-${i}`} d={d} />)}
      <path class="p-cross" d={sky.cross} /><path class="p-ringed" d={sky.ringed} />

      {/* construction lines an engraver would have left */}
      <g class="p-faint">
        <circle r={EDGE + 14} /><circle r={(RADII[0] + RADII[1]) / 2} stroke-dasharray="2 7" /><circle r={(RADII[1] + RADII[2]) / 2} stroke-dasharray="2 7" /><circle r="200" />
        {[1, 4, 7, 10, 13, 16].map((s) => { const p = polar(s, 395); return <circle key={s} cx={f(p.x)} cy={f(p.y)} r="395" />; })}
        <path d={[2.5, 7.5, 12.5, 17.5].map((s) => `M${at(s, 200)}L${at(s, EDGE - 18)}`).join('')} />
      </g>
      <circle class="p-line" r={EDGE} /><path class="p-tick" d={border.fine} /><path class="p-tick-bold" d={border.bold} />

      {RADII.map((r, i) => (
        <g key={r}>
          <circle class="p-lane-bed" r={r} /><circle class="p-lane" r={r} />
          <circle class="p-line-dim" r={r - 14} /><circle class="p-line-dim" r={r + 15} />
          <path class="p-tick" d={ticks[i].minor} /><path class="p-tick-bold" d={ticks[i].major} />
        </g>
      ))}
      {engraved.map((e) => <text key={e.id} class="p-engraved"><textPath href={`#${e.id}`} startOffset="50%" text-anchor="middle">{['Inner', 'Middle', 'Outer'][e.ring]} ring, turns every {hours[e.ring]} hours</textPath></text>)}

      {bridges.map((b) => (
        <g key={b.key} class="p-bridge" transform={`rotate(${b.deg})`}>
          <path class="p-bed" d={`M0 ${-b.from}V${-b.to}`} />
          <path class="p-rung" d={b.rungs} /><path class="p-rail" d={`M-5 ${-b.from}V${-b.to}M5 ${-b.from}V${-b.to}`} />
          <path class="p-gate" d={`M-15 ${-b.from + 7}Q-7 ${-b.from + 1}-5 ${-b.from - 8}M15 ${-b.from + 7}Q7 ${-b.from + 1} 5 ${-b.from - 8}M-15 ${-b.to - 7}Q-7 ${-b.to - 1}-5 ${-b.to + 8}M15 ${-b.to - 7}Q7 ${-b.to - 1} 5 ${-b.to + 8}`} />
        </g>
      ))}
      {[0, 5, 10, 15].map((s) => <g key={s} class="p-compass" transform={`rotate(${s * 18})`}><path d={`M0 ${-EDGE - 46}L9 ${-EDGE - 6}L0 ${-EDGE + 6}L-9 ${-EDGE - 6}Z`} /><path class="half" d={`M0 ${-EDGE - 46}L9 ${-EDGE - 6}L0 ${-EDGE + 6}Z`} /></g>)}

      <g class="p-dead">
        <circle class="p-corona" r="96" /><path class="p-rays" d={star.rays} />
        <circle class="p-core" r="62" /><path class="p-rays-in" d={star.inner} /><circle class="p-rim" r="62" />
        <path class="p-disc" d="M-118 26A124 30 -13 1 0 118-26M-104 14A108 21 -13 1 0 104-32" />
      </g>
    </g>
  );
}
