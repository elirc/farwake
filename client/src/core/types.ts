// Mirrors src/Farwake.Sim/View.cs. The server decides; these are only shapes.
export type Counts = Record<string, number>;
export type SiteKind = 'outpost' | 'settlement' | 'berth' | 'player';
export type Mission = 'scout' | 'raid' | 'conquest' | 'reinforce' | 'supply';
export type Side = 'owner' | 'occupier';
export type FleetState = 'outbound' | 'returning' | 'support' | 'occupying' | 'relief' | 'adrift';

export interface Me {
  id: string; name: string; colour: number; homeId: string; allianceId?: string; protectedUntilMs: number; restStartHour?: number;
  pendingRestStartHour?: number; pendingRestFromMs?: number; allianceBarredUntilMs: number; seenMs: number; guideStep: number;
  commandUsed: number; commandCapacity: number; fuelPercent: number; mooringsUsed: number; moorings: number;
}
export interface PlayerView { id: string; name: string; colour: number; allianceId?: string; allianceTag?: string; rival: boolean; bot: boolean; vacant: boolean; protected: boolean; colonies: number; restStartHour?: number }
export interface Fleet {
  id: string; ownerId: string; originId: string; targetId: string; mission: Mission; side: Side; state: FleetState; ships: Counts;
  alloy: number; propellant: number; path: string[]; departMs: number; arriveMs: number; fromPermille: number; sosId?: string;
}
export interface Occupation {
  occupierId: string; startedMs: number; requiredMs: number; elapsedMs: number; runningSinceMs?: number; contestedUntilMs?: number; endsMs?: number;
  resting: boolean; forces?: Fleet[]; guard?: number;
}
export interface Intel { atMs: number; byId: string; ownerId?: string; ships: Counts; levels: Counts; alloy: number; propellant: number; guard: number }
export interface BuildItem { id: string; structure: string; toLevel: number; remainingMs: number; dueMs?: number }
export interface ShipItem { id: string; ship: string; count: number; remainingMs: number; dueMs?: number }
export interface Upgrade { structure: string; level: number; nextLevel: number; alloy: number; propellant: number; ms: number; before: string; after: string; blocked?: string }
export interface YardOption { ship: string; alloy: number; propellant: number; ms: number; /** How many more the empire has moorings for. */ room: number; blocked?: string }
export interface Colony {
  alloy: number; propellant: number; alloyRate: number; propellantRate: number; cap: number; reserve: number; levels: Counts; garrison: Counts;
  builds: BuildItem[]; yard: ShipItem[]; /** Percent of the usual construction speed. */ buildSpeed: number; guard: number; guardPercent: number; sensorMinutes: number; unrestUntilMs?: number; graceUntilMs?: number;
  upgrades?: Upgrade[]; ships?: YardOption[];
}
export interface Site {
  id: string; name: string; ring: number; index: number; trait: string; relay: boolean; kind: SiteKind; ownerId?: string; access: 'own' | 'ally' | 'none';
  lastColony: boolean; occupation?: Occupation; colony?: Colony; intel?: Intel;
}
export interface Threat { fleetId: string; targetId: string; originId?: string; arriveMs: number; size?: string; mission?: Mission }
export interface AllianceMember { playerId: string; role: 'leader' | 'officer' | 'member'; joinedMs: number }
export interface Pledge { playerId: string; siteId: string; etaMs: number; atMs: number }
export interface Sos { id: string; byId: string; siteId: string; side: Side; deadlineMs: number; note: string; atMs: number; pledges: Pledge[] }
export interface Alliance {
  id: string; name: string; tag: string; members: AllianceMember[]; invites: { playerId: string; byId: string; atMs: number }[];
  channel: { id: string; byId?: string; atMs: number; text: string }[]; pings: { id: string; byId: string; siteId: string; kind: string; note: string; atMs: number }[];
  rally?: { byId: string; siteId: string; arriveByMs: number; note: string; atMs: number }; sos: Sos[];
}
export interface Victory { holder?: string; elapsedMs: number; runningSinceMs?: number; winner?: string; winnerName?: string; wonMs?: number }
export interface View {
  name: string; sandbox: boolean; restWindows: boolean; utcMidnightOffsetMs: number; version: number; nowMs: number; me: Me;
  orbit: { offsets: number[]; periodsMs: number[]; laneKey: string; nextTurnMs: number };
  players: PlayerView[]; sites: Site[]; fleets: Fleet[]; threats: Threat[]; alliance?: Alliance;
  allianceInvites: { allianceId: string; name: string; tag: string; byId: string; atMs: number }[]; victory: Victory;
  /** Rises when the host changes the world's numbers; the rules have to be fetched again then. */
  rulesRevision: number; tuning?: Tuning;
}
export type ShipTuning = Partial<Pick<ShipSpec, 'strike' | 'guard' | 'hold' | 'alloy' | 'propellant' | 'minutes' | 'fuelPerHop' | 'minutesPerHop'>>;
export interface Tuning {
  production: number; storage: number; costs: number; buildSpeed: number; yardSpeed: number; travelSpeed: number; occupationTime: number;
  victoryHours?: number; commandCapacity?: number; mooringsPerColony?: number; ships: Record<string, ShipTuning>;
}
export interface Snapshot { worldId: string; speed: number; paused: boolean; /** The computer that runs it cannot keep up with the speed asked for. */ behind: boolean; host: boolean; /** The viewer's own seat, even while playing for a bot. */ seat: string; fixture?: string; serverMs: number; view: View }

export interface ShipSpec { alloy: number; propellant: number; minutes: number; strike: number; guard: number; hold: number; fuelPerHop: number; minutesPerHop: number; shipyard: number; moorings: number }
export interface TraitSpec { label: string; blurb: string }
export interface Rules {
  version: number; ringStride: number; ringPeriodsHours: number[]; ships: Record<string, ShipSpec>; traits: Record<string, TraitSpec>; maxLevel: number; maxQueue: number;
  occupationMinutes: { player: number; neutral: number; outpost: number }; contestedMinutes: number; contestedRatioPermille: number; victoryHours: number; protectionHours: number;
  graceHours: number; unrestHours: number; restHours: number; restNoticeHours: number; allianceMax: number; allianceRejoinHours: number; spireGuardPercentPerLevel: number;
  sensorSizeLevel: number; sensorMissionLevel: number; reservePercent: number; freeColonies: number; fuelPercentPerExtraColony: number;
}
export interface Quote {
  originId: string; targetId: string; mission: Mission; side: Side; path: string[]; hops: number; minutesPerHop: number; fuel: number; departMs: number; arriveMs: number;
  homeMs?: number; laneKey: string; nextTurnMs: number; hold: number; strike: number; guard: number; homeGuardAfter: number; homeShipsAfter: Counts;
  occupationEndsMs?: number; occupationRequiredMs?: number; warning?: string;
}
export interface Departure { departMs: number; arriveMs: number; hops: number; laneKey: string }
export interface Forecast { now: Departure; best?: Departure; windows: Departure[] }
export interface ReportHead { id: string; kind: string; atMs: number; siteId?: string; title: string }
export interface Notice { id: number; atMs: number; kind: string; text: string; siteId?: string; reportId?: string; fleetId?: string }
export interface CommandResult<T = unknown> { ok: boolean; code: string; message: string; data?: T }
