import { drawer, rules, select, snapshot, view } from '../core/store';
import { Pane } from '../ui/bits';
import { WorkedExample } from '../war/BattleMath';
import { FINISHED, LESSON, setStep } from './state';
import './guide.css';

const parts: [string, string][] = [['loop', 'The loop'], ['rings', 'The rings'], ['taking', 'Taking a colony'], ['battle', 'Battles'], ['relief', 'Relief and SOS'], ['safety', 'Protection and rest'], ['winning', 'Winning']];

export function HelpPane() {
  const r = rules.value!, v = view.value!, s = snapshot.value!, c = r.occupationMinutes;
  const jump = (e: Event, id: string) => {
    const body = (e.currentTarget as HTMLElement).closest('.body')!, to = body.querySelector(`#help-${id}`)!;
    body.scrollTo({ top: body.scrollTop + to.getBoundingClientRect().top - body.getBoundingClientRect().top - 10 });
  };
  const coached = !s.fixture || LESSON[s.fixture];
  return (
    <Pane title="Guide" label="Guide" side="left" tall onClose={() => { drawer.value = null; }}>
      <div class="help">
        {coached && v.me.guideStep >= FINISHED && <button onClick={() => { drawer.value = null; void setStep(0); }}>Start the step-by-step guide again</button>}
        <nav aria-label="Parts of the guide">{parts.map(([id, name]) => <button class="link" key={id} onClick={(e) => jump(e, id)}>{name}</button>)}</nav>

        <section id="help-loop">
          <h3>The loop</h3>
          <ol>
            <li>Colonies make alloy and propellant into their own stores. What does not fit is lost.</li>
            <li>Spend it on structures and ships, colony by colony.</li>
            <li>Scout. A photograph shows one moment and keeps its date.</li>
            <li>Launch along the lanes that exist now, or wait for a better hour.</li>
            <li>Win with an anchor alive, hold the orbit, and the colony is yours to build in and launch from.</li>
          </ol>
          <p>Orders leave from the colony you selected last. The bar at the bottom shows what is due next.</p>
        </section>

        <section id="help-rings">
          <h3>The rings</h3>
          <p>Moons move with their ring. The inner ring turns every {r.ringPeriodsHours[0]} hours, the middle every {r.ringPeriodsHours[1]}, the outer every {r.ringPeriodsHours[2]}. The four bridges stay where they are, so each turn joins different moons.</p>
          <Conjunction />
          <p>When a turn brings two places close, that is a conjunction. Use <b>Look ahead</b> on the chart to find the next one. A route is fixed when you launch: later turns never change it, and a fleet always takes exactly as long coming home as it took going out.</p>
        </section>

        <section id="help-taking">
          <h3>Taking a colony, and keeping it</h3>
          <p>Send at least one anchor with enough strike to beat the garrison. If you win and an anchor lives, you hold the orbit and a clock starts.</p>
          <div class="h-clock" role="img" aria-label={`The battle, then up to ${c.player / 60} hours of occupation in which relief can come, then the colony is yours`}><span>Battle</span><span class="hot">{c.player / 60} hours: relief can still break it</span><span>It is yours</span></div>
          <dl><dt>{c.player / 60} hours</dt><dd>another captain's colony</dd><dt>{c.neutral / 60} hour</dt><dd>an independent settlement or relay</dd><dt>{c.outpost} min</dt><dd>an empty outpost</dd></dl>
          <p>Until then the owner keeps the title but can neither build nor launch there. Afterwards you get everything as it stands: structures, stock and paid orders. One anchor is used up, and output is halved for {r.unrestHours} hours. Nobody may start another conquest there for {r.graceHours} hours.</p>
          <p>Nobody can take a captain's last colony outside the relays. You will always have somewhere to play from.</p>
        </section>

        <section id="help-battle">
          <h3>Battles</h3>
          <p>Strike meets guard, once, with no luck in it. The higher number wins and a tie goes to whoever holds. The loser loses everything there. The winner loses the square of the ratio.</p>
          <WorkedExample />
          <h3>Contested orbits</h3>
          <p>If relief and occupiers are within a quarter of each other, nobody fires yet. The clock stops for {r.contestedMinutes} minutes, nobody can leave, and whoever arrives in time joins in. Then one battle decides it.</p>
          <p><b>A lone anchor does not survive a near-even battle.</b> Once the ratio squared reaches one half, which is a ratio of about 0.71, one anchor is lost even if you win, and the claim is lost with it. Bring interceptors, or a second anchor.</p>
        </section>

        <section id="help-relief">
          <h3>Relief and SOS</h3>
          <p>To save an occupied colony, send ships that can fight with <b>Send relief</b>, from another colony or from an ally's. Relief that lands in the very minute the clock runs out still fights first.</p>
          <p>An occupier can be reinforced too, by friends as well as by its own captain. Only the occupier's own anchor holds the claim.</p>
          <p>In an alliance, an SOS names the place and the deadline. A pledge is a promise. A launched fleet is a fact, and is listed apart with its arrival time. The relief planner shows which of your colonies can still get there.</p>
        </section>

        <section id="help-safety">
          <h3>Protection and rest</h3>
          <p>New captains cannot be raided or conquered for {r.protectionHours} hours. It ends early if you attack another captain or go for a relay, and the order form says so before you launch.</p>
          {v.restWindows
            ? <p>Choose {r.restHours} hours a day in which occupations of your colonies make no progress. Everyone can see the window. Set it in <button class="link" onClick={() => { drawer.value = 'world'; }}>World</button>. A change takes {r.restNoticeHours} hours.</p>
            : <p>Ordinary worlds also give every captain {r.restHours} rest hours a day, when occupations of their colonies make no progress. This sandbox has none.</p>}
          <p>Raiders never reach the last tenth of your store. Server-run rivals play by the same rules as you and see no more than you would in their place. Some raid, some hoard, some wait.</p>
        </section>

        <section id="help-winning">
          <h3>Winning</h3>
          <p>Each ring has one relay: {v.sites.filter((x) => x.relay).map((x, i) => <>{i > 0 && ', '}<button class="link" onClick={() => select(x.id)}>{x.name}</button></>)}. Hold all three for {r.victoryHours} hours, alone or as an alliance. The count stops while any of them is occupied, and starts again if they change hands. The world goes on after a victory.</p>
          <p>A command spire decides how many colonies you can govern. Beyond {r.freeColonies}, each one makes all your fuel {r.fuelPercentPerExtraColony}% dearer.</p>
          <p>Shipyards provide moorings. Every ship you own or order needs one, and an anchor needs five.</p>
        </section>
      </div>
    </Pane>
  );
}

/** Drawn with moons closer together than they are, so that both pictures fit. The same two moons before and after a turn of the outer ring: five hops round by the bridge, then one straight across it. */
function Conjunction() {
  const at = (slot: number, radius: number, cx: number): [number, number] => { const a = ((slot - 2.5) * 8 * Math.PI) / 180; return [cx + Math.sin(a) * radius, 236 - Math.cos(a) * radius]; };
  const arc = (from: number, to: number, radius: number, cx: number) => { const [x, y] = at(from, radius, cx), [u, w] = at(to, radius, cx); return `M${x} ${y}A${radius} ${radius} 0 0 1 ${u} ${w}`; };
  const half = (cx: number, home: number, title: string, note: string) => {
    const [bx, by] = at(5, 150, cx), [ox, oy] = at(5, 196, cx), [hx, hy] = at(home, 150, cx), [gx, gy] = at(5, 196, cx);
    return (
      <g>
        <text x={cx} y="14" text-anchor="middle">{title}</text>
        <path class="h-ring" d={arc(-0.2, 5.4, 150, cx)} /><path class="h-ring" d={arc(-0.2, 5.4, 196, cx)} />
        <path class="h-bridge" d={`M${bx} ${by}L${ox} ${oy}`} />
        <path class="h-route" d={`${home < 5 ? arc(home, 5, 150, cx) : `M${bx} ${by}`}L${ox} ${oy}`} />
        {[1, 2, 3, 4, 5].map((n) => { const [x, y] = at(n, 150, cx); return <circle key={n} class="h-moon" cx={x} cy={y} r="4.5" />; })}
        {[1, 2, 3, 4].map((n) => { const [x, y] = at(n, 196, cx); return <circle key={n} class="h-moon" cx={x} cy={y} r="4.5" />; })}
        <circle class="h-home" cx={hx} cy={hy} r="7" /><circle class="h-goal" cx={gx} cy={gy} r="7" />
        <text x={cx} y="122" text-anchor="middle">{note}</text>
      </g>
    );
  };
  return (
    <figure>
      <svg viewBox="0 0 340 130" role="img" aria-label="Before the turn your moon is four moons short of the bridge, five hops from the target. After the turn it stands at the bridge, one hop away.">
        {half(84, 1, 'Before the turn', '5 hops')}{half(256, 5, 'After the turn', '1 hop')}
      </svg>
      <figcaption>Your moon is pale, the target red. The heavy line is a bridge, which never moves.</figcaption>
    </figure>
  );
}
