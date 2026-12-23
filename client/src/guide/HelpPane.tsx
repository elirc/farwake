import { drawer } from '../core/store';
import { Pane } from '../ui/bits';
export const HelpPane = () => <Pane title="Guide" label="Guide" side="left" onClose={() => { drawer.value = null; }}>{null}</Pane>;
