# A worked battle, and what happens first

## Battle
10 raiders, 6 interceptors and an anchor arrive at a colony held by 5 interceptors behind a level-1 command spire.

| | Sum | Power |
|---|---|---|
| Strike | 10 x 12 + 6 x 6 + 1 x 4 | 160 |
| Guard | 5 x 12 = 60, plus 5% | 63 |

Strike is higher, so the arriving fleet wins. The defenders lose everything. ratio = 63 / 160 = 0.394, squared 0.155. The winner loses that share of each
type, rounded half up: raiders 1.55 to 2, interceptors 0.93 to 1, anchor 0.155 to 0. The anchor lives, so an occupation begins.

All of this is integer arithmetic: `lost = floor((2 n L^2 + W^2) / (2 W^2))`. When several fleets share a side, losses are found for the side as a whole and then
dealt out by largest remainder, so splitting a fleet into single ships gains nothing.

A lone anchor dies once ratio squared reaches one half. A contested orbit means the ratio was at least 0.75, and 0.75 squared is 0.56, so **a lone anchor never
survives a contested orbit unless help arrives in those thirty minutes**.

## Equal times
`(due time, priority, sequence)` is a total order, stored with the world.

| | |
|---|---|
| 10 | rings turn |
| 20 | detection, unrest ends |
| 30 | structures and ships finish |
| 40 | fleets come home, convoys land |
| 41, 42 | support for the owner, then for the occupier |
| 43, 44, 45 | scouts, raids, conquests |
| 50 | contested orbit decided |
| 60 | occupation completes |
| 70, 90 | victory check, rivals think |

So relief landing at the exact deadline fights before ownership moves. If that opens a contest, the clock stops with nothing left on it; if the occupiers then win,
the takeover completes in that same millisecond. A command sent at time t is applied after everything due by t.

Rest hours are arithmetic, not events: elapsed time is wall time minus the overlap with the owner's window, so there is nothing to miss after an outage.
