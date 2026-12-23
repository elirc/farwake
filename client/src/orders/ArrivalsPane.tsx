import { ships, siteName } from '../core/format';
import { drawer, view } from '../core/store';
import { Countdown, Pane } from '../ui/bits';
export const ArrivalsPane = () => <Pane title="Arrivals" label="Arrivals" side="left" onClose={() => { drawer.value = null; }}><div class="stack">{view.value!.fleets.map((f) => <p key={f.id} data-fleet={f.id}>{f.id} {f.state}: {ships(f.ships)} to {siteName(f.state === 'returning' ? f.originId : f.targetId)} <Countdown to={f.arriveMs} /></p>)}</div></Pane>;
