# Farwake contracts (rules version 1, locked after Fable review)

The lead owns this file. Change it here first, then in code. `src/Farwake.Sim/balance.v1.json` holds every number;
numbers below are explanatory. If they disagree, the balance file wins and this file is a bug.

## 1. Vocabulary
**World** one save. **Site** one of 60 named places, permanent id `I00-I19`, `M00-M19`, `O00-O19` (inner, middle, outer).
**Colony** the developed thing on a site (structures, stock, garrison). **Outpost** a site nobody has developed: conquering one creates a
level-1 colony. **Settlement** a neutral colony. **Relay** a neutral colony that counts for victory, one per ring. **Berth** a home slot
reserved for a player who has not joined; it cannot be targeted.
**Owner** legal title. **Occupier** the player whose anchor holds the orbit. **Garrison** the owner's ships at a site. **Support** someone's
fleet stationed at a site, still theirs. **Side** `owner` or `occupier`. **Strike** power when arriving. **Guard** power when holding.

## 2. Time
- `long` milliseconds of **world time** since the world began. `wall -> world`: `baseWorldMs + (wall - baseWall) * speed`. Ordinary worlds have
  speed 1 forever. Sandboxes may change speed, pause, or skip; that rewrites the base pair, never the rules.
- The browser clock is a hint. Snapshots carry `nowMs`, `speed` and server wall time; the client interpolates.
- World time never goes backwards, even if the host's clock does.
- Timed effects (protection, grace, unrest, cooldowns, truces) cover `[start, end)`: at the end instant they are already over.
- `UTC of world time t = utcMidnightOffsetMs + t`, used only for rest windows.

## 3. Orbits
- Ring `r` has 20 slots. Site `i` sits at slot `(i + offset_r + 4 x floor(t / period_r)) mod 20`: a turn is four slots. Periods 5 h, 7 h, 11 h (inner, middle, outer).
- Lanes: ring neighbours always. Bridges at slots 0, 5, 10, 15, joining inner-middle and middle-outer. A step at `T` applies to anything at `T`.
- `laneKey` = `"a.b.c"`, the three step counts. Shortest path by hops; ties go to the lexicographically smallest sequence of site ids.
- Travel = hops x the slowest ship's minutes per hop. The path, fuel and arrival are fixed at launch. Later turns never affect it.
- **Return wake**: a returning fleet takes exactly as long as it took outward. Recalling mid-flight takes the time already flown. Fuel is
  paid once at launch and covers both.

## 4. Quantities
Stock is stored in units of 1/3,600,000 (`Fx`), so `rate per hour x milliseconds` is exact with no lost fraction. Costs are whole units.
`Settle(colony, t)` adds production, clamps at the cap and discards overflow. It runs before any change to owner, stock, rate, cap or level.

## 5. Event order
Total order `(dueMs, priority, seq)`. `seq` is one per-world counter. Events carry an entity id and are ignored if the entity has moved on.

| Priority | Event |
|---|---|
| 10 | ring step |
| 20 | detection, unrest end |
| 30 | structure finished, ship finished |
| 40 | arrivals: fleets coming home, then supply |
| 41 | support for the **owner's** side |
| 42 | support for the **occupier's** side |
| 43 | scouts |
| 44 | raids |
| 45 | conquest fleets |
| 50 | contested battle decided |
| 60 | occupation completes |
| 70 | relay victory check |
| 90 | rival thinks |

A command at time `t` is applied after every event due at or before `t`. So relief arriving exactly at the takeover deadline fights first.
Within one priority, launch order decides. **Fleets of one player or alliance with the same mission, side, target and arrival instant fight as one
force**, so allies who synchronise get what they planned. Equal-time completions resolve in the order the occupations began.

## 6. Orders
| Mission | Target | On arrival |
|---|---|---|
| scout | any site not yours | dated intel, then home. Lost if more enemy scouts are based there than arrive |
| raid | an enemy or neutral colony, with strike > 0 | battle; winner takes loot up to hold, above the protected reserve, then home |
| conquest | not yours or an ally's; needs an anchor | battle; if won with a live anchor and the site is claimable, occupation begins |
| reinforce/owner | your colony or an ally's | yours merges into the garrison, an ally's stays as support. If occupied it is **relief** and fights |
| reinforce/occupier | a site you or an ally occupies | joins the occupation; if it completed for you or an ally, garrisons there; if it ended, turns home |
| supply | your colony or an ally's | unloads up to the cap, rides home with the rest. If occupied, turns back with its cargo |

Refused at launch: not your origin, origin occupied, unknown or zero ships, too little fuel or cargo, cargo over hold, target protected, target is a
berth, conquest of a last colony, over command capacity (checked at launch only), a truce with the target's owner, target in its post-conquest grace (conquest only), stale `laneKey`.
Checked **again on arrival**: ownership, alliance, protection, last colony, grace. An order that is no longer legal turns home without fighting.
A raid or conquest finding an owner or occupier who is now a friend turns home. **At an occupied site** a raid or conquest fights the occupiers (no
spire bonus) and then any contesting relief with what is left. Winning ends that occupation; a raid then loots, a conquest starts its own clock.

## 7. Battle
`arriving power = sum(count x strike)`; `guard = sum(count x guard) x (1 + 5% x spire level)`. The spire bonus applies to the owner's side
holding its own colony, never to occupiers. Everyone on a side fights together.
- Arriving > holding: arriving wins. Otherwise, ties included, the holder wins.
- `ratio = loser / winner`. The loser loses every ship. The winner loses `ratio^2` of each ship type, rounded half up over the whole side,
  then shared between contributing fleets by largest remainder (tie: lower fleet id).
- Integers only: `lost = floor((2nL^2 + W^2) / 2W^2)`. If the winner's power is 0 the ratio is 0. An exact tie leaves the holder with nothing
  that `ratio^2 = 1` does not destroy, but still in control.
- So a lone anchor survives unless `ratio^2 >= 1/2`. Win clearly or bring a spare.
- Loot: alloy then propellant in equal halves of the surviving hold; an unused half goes to the other.

**Worked example.** 10 raiders, 6 interceptors, 1 anchor strike with 10x12 + 6x6 + 1x4 = 160. Five interceptors behind a level-1 spire hold with
5x12x1.05 = 63. ratio 0.394, ratio^2 0.155: losses 2 raiders (1.55), 1 interceptor (0.93), 0 anchors (0.155).

## 8. Occupation
State: `occupierId, forces[], elapsedMs, runningSinceMs | null, contested | null, startedMs, requiredMs, restWindow`.
- Required: 4 h for a player's colony, 1 h for a neutral colony, 30 min for an outpost. One occupation per site.
- While occupied the owner cannot build, spend or launch there; construction and shipyard progress is suspended and resumes with the same time
  remaining. Mines and refineries run at half rate into local stock, which belongs to whoever ends up owning the colony.
- **Relief** (owner's side, strike > 0) meets the occupiers: all relief strike against all occupier guard, no spire bonus, ties to the occupiers.
  If `ratio < 3/4` the battle resolves at once. If `ratio >= 3/4` nobody loses ships yet: the orbit is **contested** until exactly 30 minutes after
  that arrival and the clock pauses. Until then fleets arriving for either side join without fighting, and **no fleet of either side in that orbit can
  be recalled**. Then one battle is fought on the same terms and resolved whatever the ratio. The contest timer ignores rest windows. If the occupiers
  win the clock resumes from its elapsed time, and if that already equals the requirement, completion fires in the same millisecond.
  Relief with no strike power joins an existing contest or turns home.
- Owner's side wins: the occupation is over and progress is lost. Surviving relief from allies stays as support; the owner's joins the garrison.
- **Only the occupier's own anchors hold the orbit** and are consumed. If none survives a battle, or the occupier withdraws them, the occupation ends
  even if the occupiers won. Survivors go home. After a **withdrawal** from a player's colony neither that occupier nor their allies may begin another
  occupation there for 2 h, checked at launch and on arrival. Losing the orbit in battle carries no such wait.
- A third party that destroys the occupiers and loses every ship doing it leaves the orbit to any relief already there.
- **A rival claimant** who beats occupiers and contesting relief with an anchor left starts a fresh clock.
- **Rest window** (ordinary worlds): the owner's eight daily hours do not count towards the clock. The window is public, and copied when the occupation
  starts, so changing it mid-siege does nothing. It is chosen on joining; changes need 24 h notice.
- Incoming fleets to an occupied site are visible to the occupier within 30 minutes of arrival.

**Completion**, once, in one transaction: settle at the deadline; title moves; one anchor is consumed; the occupier's remaining ships become the
garrison; allied support stays as support; structures, capped stock and paid queues carry over as they are with **no refund to anyone**, queues resume;
production runs at half for 12 h; no new conquest may target it for 2 h; one report to each party.
If the site is the owner's last colony (see 10) at that moment the occupation is lifted instead. When a completion leaves the loser with one such
colony, an occupation still running on it is lifted at once.

## 9. Stranded ships
Judged at the moment of landing. A fleet going home whose port is no longer its owner's, or is occupied, goes to that player's nearest open colony (fewest hops now, tie by site id), flying
from the lost port at no fuel cost. If every colony is occupied it waits in deep space and tries again every 30 minutes. Fleets are never deleted by politics.

## 10. Protection and limits
- New players: 48 h. Ends early on launching a raid or conquest at another player, supporting an occupation of a player's colony, relieving an
  occupied ally, or launching a conquest at a relay. Protected colonies cannot be raided or conquered. Scouting them is allowed.
- A player's last **non-relay** colony cannot be conquered. It can lose battles and loot. Relays are never protected this way, so nobody can make a
  relay unbreakable by losing everything else, and everybody always has a home.
- Moorings = sum over colonies of (10 + 10 x shipyard level). Every ship owned or on order takes one, an anchor five. At the limit no more can be ordered, except the first of each kind; losing colonies
  never destroys ships.
- Command capacity = 3 + sum over colonies of floor(spire level / 3). Owned + occupations held + conquests in flight must stay within it.
- Fuel multiplier 1 + 8% per colony beyond three. At most 40 fleets per player, 5 queued items per queue.
- Reserve raiders cannot touch: a tenth of the depot cap, of each resource.

## 11. Alliances
Up to 5 members. Roles leader, officer, member. Leader and officers invite and kick members; only the leader sets roles. A leaving leader is
succeeded by the longest-serving officer, else member. Joining any alliance takes 12 h after leaving. For the same 12 h the
leaver and each former ally are under **truce**: neither may launch raids or conquests at the other. No reading garrisons and pouncing.
Allies cannot attack each other: refused at launch, turned home on arrival. A join is refused while the joiner and any current member have an occupation
against each other's colony.
On leave or kick, in the same transaction: shared sight ends, support stationed between the former allies turns home, and fleets in flight to
support them turn round now. **An SOS** names a site and deadline. A **pledge** is an intention. A **launched** fleet is a fact, shown separately with its ETA.
`sos.pledge` without a `siteId` withdraws the pledge. The deadline is computed on every read: hostile arrival, else completion. Owner-side relief landing exactly on
the deadline is in time. For an occupier facing an incoming fleet a tie is too late, because relief (41) lands before occupier support (42).
Leaving an alliance is the one way out of a contested orbit; it costs the truce and the twelve hours.

## 12. Victory
All three relays held by one player, or by members of one alliance, for 24 h. The clock pauses while any relay is occupied and resets if the
holding party changes. Victory is recorded in history; the world continues.

## 13. Who may see what
| Fact | Owner | Owner's allies | Occupier side | Others |
|---|---|---|---|---|
| Site name, trait, owner, relay, occupation exists and by whom | yes | yes | yes | yes |
| Colony stock, levels, queues, rates | yes | yes, read-only | no | dated intel only |
| Garrison and support | yes | yes | no | dated intel only |
| Occupying force, clock | yes | yes | yes | clock only |
| Fleet: composition, cargo, path, mission | its owner and the owner's allies | | | no |
| Hostile incoming | from detection: origin and ETA; sensor 3+: size band; sensor 5+: mission | same | within 30 min: ETA | no |
| Battle report | participants only | | | no |
| Alliance chat, pings, rally, SOS, intel | | current members only | | no |

Detection time before arrival: 30 min x sensor level. Allied intel shows its age and who took it.

## 14. Commands
`POST /api/worlds/{id}/commands` with `{ commandId, type, payload }`. The player comes from the session, never from the body.
Result `{ ok, code, message, version, data }`. Accepted commands leave a receipt. The same id and payload returns that receipt; the same id with
another payload is `409 command_reused`. Refused commands change nothing except settling events that were already due.

`build.enqueue {siteId, structure}` · `ship.enqueue {siteId, ship, count}` ·
`fleet.launch {originId, targetId, mission, side?, ships, cargo?, laneKey, sosId?}` · `fleet.recall {fleetId}` (outbound, support or occupying) ·
`alliance.create {name, tag}` · `.invite {playerId}` · `.accept {allianceId}` · `.decline {allianceId}` · `.leave {}` · `.kick {playerId}` ·
`.role {playerId, role}` · `.say {text}` · `.ping {siteId, kind, note}` · `.unping {pingId}` · `.rally {siteId, arriveByMs, note}` · `.unrally {}` ·
`sos.raise {siteId, note}` · `sos.pledge {sosId, siteId, etaMs}` · `sos.close {sosId}` · `rest.set {startHourUtc}` · `seen {throughMs}` · `guide {step}`

Example
```json
{"commandId":"6f…","type":"fleet.launch","payload":{"originId":"O06","targetId":"M05","mission":"conquest",
 "ships":{"raider":10,"interceptor":6,"anchor":1},"laneKey":"0.0.0"}}
{"ok":true,"code":"ok","message":"Fleet F12 away. Arrives in 30 min.","version":41,"data":{"fleetId":"F12","arriveMs":19200000,"path":["O06","O05","M05"]}}
{"ok":false,"code":"lanes_changed","message":"The rings turned. Check the new route.","version":42,"data":null}
```
Reads: `GET snapshot` (everything this player may see, versioned) · `POST quote` (same payload as launch; no effect) ·
`GET forecast?from&to&perHop` · `GET relief?sosId` · `GET reports` · `GET history`.
SignalR `/hub` sends only `{worldId, version}` after commit; clients then fetch their own snapshot. No private data is ever pushed.

### Bots and test controls
For the host of a sandbox. Everybody else is refused with `host_only`, ordinary worlds with `not_a_sandbox`. Bots are captains with a `Bot` plan: style (balanced, raider, builder, idle), autopilot, social,
minutes between looks (5 to 1440). They act only through section 14's commands. Unlike rivals (section 10's restraint) they press people as people would.
`GET bots` · `POST bots {count 1..10, name?, style?, strength, everyMinutes, social, seatId?}` (no style: a mixture) · `POST bots/{id|all}/settings {style?, everyMinutes?, autopilot?, social?, buildSpeed? 10..10000, wishes? {structure or ship: off|low|normal|high}}` ·
`POST bots/{id|all}/orders {action, siteId?, text?, count?}` with action scout, raid, conquest, defend, recall, sos, say, leave, look, build (`text` a structure), ships (`text` a ship), or ally (one bot only) ·
`POST grants {siteId, ships, alloy, propellant}` to a colony of the host or of a bot, at most 500 of each ship, stock up to the depot cap. Sending a bot away is `DELETE members/{id}`, as for a person.
`?as={botId}` on any read, `quote` or `commands` answers as that bot's seat. The server checks on every request that the caller hosts this sandbox and that the seat is a bot's.
Given ships count as created (section 17). A world has at most 20 captains. When no berth is left a bot settles at the empty outpost farthest from everybody.
Restoring a sandbox brings back its people, its bots with their settings, and the host's numbers.
`buildSpeed` is a percentage of everybody else's speed. `wishes` guide the autopilot only, never the host's orders; unnamed keys stay as they are.
`POST levels {siteId, levels}`: 1 to the maximum, at a colony of the host or of a bot, refused with `being_built` for a structure in the queue.
`GET tuning` gives the numbers the world began with. `POST tuning` replaces the whole `Tuning` (Tuning.cs; ranges in `Tuning.Check`): percentages are of the beginning numbers, so they never compound; what is left out is normal. Costs, shipbuilding and travel percentages apply on top of a ship's own changed numbers.
What a ship is for cannot be tuned to nothing (strike, guard and hold stay at least 1 where they were). Flight is at most 120 minutes a hop. Ring periods cannot be tuned.
On a change: every colony is settled first, stock is cut to the new cap, work in the queues keeps the share that is done, a running victory count goes on to its new end. Fleets in flight and running occupations keep their times.
A sandbox that cannot be settled within `Farwake:SandboxPatienceMs` (1000) gives up the lost time instead of owing it, and says `behind` in the snapshot. A moment skipped to is always reached. Ordinary worlds always catch up in full.
The snapshot carries `rulesRevision` and `tuning`; a client fetches `GET rules` again when the revision differs.

## 15. Save format
SQLite through EF Core migrations. `Worlds.StateJson` is the whole `WorldState` with `schema` and `rulesVersion`; `Reports`, `Notices`, `Receipts`
and `Ledger` are append-only rows. One transaction writes all of them. Each world carries its own copy of the balance it started with. In a sandbox whose host changed numbers, `balance` holds the numbers in force, `baseBalance` the first ones and `tuning` the changes.

## 16. Worked match: Cinder Crossing (also the gate-3 fixture)
A and B allied; C alone. All offsets 0, rest windows off, `nowMs` starts at 17,400,000 (**04:50**); the inner ring turns at 05:00, so its site i then sits at slot i+4.
A home `O06`. B home `I01`. C frontier `M05` (5 interceptors, spire 1), C second colony `M09`.

| Time | Event | Result |
|---|---|---|
| 04:50 | A launches 10 raiders, 6 interceptors, 1 anchor. O06-O05-M05, 2 hops at 15 min | arrives 05:20 |
| 05:20 | Battle 160 v 63 | A keeps 8 raiders, 5 interceptors, 1 anchor. Occupation due 09:20 |
| 05:25 | C launches 14 raiders. M09-M08-M07-M06-M05, 4 hops at 10 min | arrives 06:05 |
| **Run 1** 06:05 | Relief 168 v 120 (8 raiders x5 + 5 interceptors x12 + anchor 20). ratio .714 | decided at once. Occupation broken. C keeps 7 raiders |
| **Run 2** 05:50 | B launches 12 interceptors. I01 now sits at slot 5, so I01-M05 is **one** hop. Before 05:00 it was five; without the turn it would arrive at 06:40 | arrives 06:00 |
| **Run 2** 06:05 | Relief 168 v 264. ratio .636, squared .405 | C loses 14. Occupiers lose 3 raiders and 7 interceptors (A 2, B 5). Anchor lives |
| **Run 2** 09:20 | Completion | M05 is A's: 5 raiders, 3 interceptors, 0 anchors. B still has 7 interceptors there. C keeps M09 |

Same orders by A and C. B's twelve interceptors, five minutes early, are the only difference.

## 17. Invariants (checked by tests after every event)
Every site has at most one owner and one occupation. Every fleet has one owner and one state. Ships created = ships alive + ships lost + anchors
consumed. Stock is within 0 and cap. A joined player always owns a colony. No event is due before the world clock. The same state and
commands give the same bytes.

## 18. File ownership
| Area | Owner |
|---|---|
| `Sim/Model`, `Sim/Engine`, `Sim/Orbits`, `Server/*`, `client/src/core`, `client/src/app`, migrations, dependencies | lead |
| other folders | assigned per task in `TASKS.md` |

## 19. UI hooks the end-to-end tests rely on
Real, visible controls only. `data-site="I05"` on each chart moon and each list entry (chart first in the DOM) · `data-action="send"` opens the composer from the inspector ·
`data-mission`, `data-side` on the choice buttons · `input[name="ship-raider"]`, `input[name="cargo-alloy"]` · `data-action="launch"` enabled only with a valid quote ·
`data-build="mine"`, `data-ship="scout"` on the order buttons in the inspector of an own colony (one click orders one ship) · `data-fleet="F12"` on each row in Arrivals ·
`data-report="R9"` on each report row · `.pane.left` and `.pane.right` for the open panels. Selecting an own colony makes it the default origin.
