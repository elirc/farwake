import type { ComponentType } from 'preact';
import * as alliance from '../alliance/AlliancePane';
// The alliance builder is adding this export; until it lands the button is simply absent.
const Real = (alliance as unknown as { SosButton?: ComponentType<{ siteId: string }> }).SosButton;
export const SosButton = ({ siteId }: { siteId: string }) => (Real ? <Real siteId={siteId} /> : null);
