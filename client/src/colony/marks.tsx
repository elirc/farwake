import type { ComponentChildren } from 'preact';
import { playerName } from '../core/format';
import { players, view } from '../core/store';

/** How somebody stands to the player, in one word and one colour class. */
export function standing(id?: string | null): { tone: string; word: string } {
  const me = view.value!.me;
  if (!id) return { tone: 'dim', word: 'independent' };
  if (id === me.id) return { tone: 'own', word: 'you' };
  if (me.allianceId && players.value.get(id)?.allianceId === me.allianceId) return { tone: 'ally', word: 'ally' };
  return { tone: 'foe', word: 'rival' };
}
export const Who = ({ id, children }: { id?: string | null; children?: ComponentChildren }) => {
  const s = standing(id);
  return <span class={s.tone}>{children ?? playerName(id)}</span>;
};
