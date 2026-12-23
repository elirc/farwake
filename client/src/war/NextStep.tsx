import { playerName, span } from '../core/format';
import { compose, myColonies, now, select } from '../core/store';
import type { Site } from '../core/types';
import { SosButton } from '../alliance/AlliancePane';
import { standing } from '../colony/marks';

/** What a reader can do about it now. Reads the site as it is today, not as it was in the report. */
export function NextStep({ site, wanted }: { site?: Site; wanted?: 'take' | 'raid' }) {
  if (!site) return null;
  const o = site.occupation, holder = standing(o?.occupierId).word, friendlyOrbit = !!o && holder !== 'rival';
  const mine = site.access === 'own', canSend = myColonies.value.some((c) => c.id !== site.id && !c.occupation), grace = site.colony?.graceUntilMs;
  const left = o?.endsMs != null ? `, ${span(o.endsMs - now.value)} left on the clock` : o?.contestedUntilMs != null ? `, contested for another ${span(o.contestedUntilMs - now.value)}` : '';
  const state = o ? `${playerName(site.ownerId)} holds the title. ${holder === 'you' ? 'You occupy' : `${playerName(o.occupierId)} occupies`} the orbit${left}.`
    : mine ? 'It is yours and open for orders.' : site.ownerId ? `It belongs to ${playerName(site.ownerId)}.` : 'Nobody owns it.';
  return (
    <section class="next">
      <h3>{site.name} now</h3>
      <p>{state}{mine && grace != null && grace > now.value && ` No conquest can start here for ${span(grace - now.value)}.`}</p>
      <div class="row wrap">
        {friendlyOrbit && canSend && <button class="primary" onClick={() => compose({ targetId: site.id, mission: 'reinforce', side: 'occupier' })}>Reinforce the occupation</button>}
        {!friendlyOrbit && o && site.access !== 'none' && canSend && <button class="primary" onClick={() => compose({ targetId: site.id, mission: 'reinforce', side: 'owner' })}>Send relief</button>}
        {mine && !o && <button class="primary" onClick={() => select(site.id)}>Build here</button>}
        {!o && site.access === 'ally' && <button class="primary" onClick={() => compose({ targetId: site.id, mission: 'reinforce', side: 'owner' })}>Reinforce it</button>}
        {!friendlyOrbit && site.access === 'none' && site.kind !== 'berth' && <>
          <button class={wanted ? 'primary' : ''} onClick={() => compose({ targetId: site.id, mission: wanted === 'raid' ? 'raid' : 'conquest' })}>{wanted === 'raid' ? 'Raid it again' : wanted === 'take' ? 'Take it back' : 'Plan a conquest'}</button>
          <button onClick={() => compose({ targetId: site.id, mission: 'scout' })}>Scout it</button>
        </>}
        {o && <SosButton siteId={site.id} />}
        {!(mine && !o) && <button class="quiet" onClick={() => select(site.id)}>Show on the chart</button>}
      </div>
    </section>
  );
}
