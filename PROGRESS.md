# Progress

Lead: Claude Opus 5.6 (owner's choice: "use 5.6 to lead, fable to review"). Builders: Claude Opus 5.6. Reviews: Claude Fable 5.2.

## Decisions
- World state is one versioned JSON document per world in SQLite, written in the same transaction as receipts, reports, notices and ledger rows.
  One writer per world. A failed commit discards memory and reloads. Simple, atomic, trivially restorable; fine at 60 sites and 20 players.
- SignalR says only "changed"; browsers fetch their own authorised snapshot. There are no private subscriptions to revoke.
- A ring turn is four slots, not one (see docs/engineering/reviews.md). Without it the brief's six-to-two example cannot happen.
- Added a hauler ship: convoys need a hull.
- Contested orbit: 30 minutes, no losses, no leaving, then one deciding battle. A lone anchor does not survive a near-even battle, so reinforce or bring a spare.
- Neutral sites take 1 h to occupy, outposts 30 min, players' colonies 4 h.
- This machine is short on memory and CPU: `heavy.sh` serialises every build and test across agents.

## Evidence so far
| Check | Result |
|---|---|
| Worked match, both runs, restart in the middle (rules) | pass |
| Gate 1 in two real browser contexts, with a hard kill and restart (`e2e/gate1.spec.ts`) | pass |
| Server: receipts, races, restart, failed commit, access, invites, CSRF, hub (8 tests, real SQLite) | pass |

## Outstanding
Wave 1 integration (map, alliance, colony), then rivals, guided sandbox and tutorial.

## Exact next action
Run `./stage.sh e2e && cd e2e && npx playwright test gate1`, then integrate wave 1 handoffs.
