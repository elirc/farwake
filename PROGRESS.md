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
- Ships need moorings, and command needs three spire levels each: three-week simulations showed fleets of 25,000 and command that limited nobody (docs/engineering/balance.md).
- The first ship of each kind always finds a mooring, so a beaten captain can always build the anchor that wins a colony back.

## Evidence so far
| Check | Result |
|---|---|
| Rules (`./test.sh sim`): 67 quick tests and four simulations of 21 days | pass |
| Server (`./test.sh server`): 9 tests over real SQLite, with races, double sends, stale routes, restart, failed commit, secrecy | pass |
| Gate 1: two browsers, one world, hard kill and restart | pass |
| Gate 2: production, scouting, order across a ring turn, raid with replayed arithmetic, expansion, convoy | pass |
| Gate 3: same orders twice, an ally the only difference, hard kill mid-occupation, one transfer, stale tab refused, launch from the captured colony | pass |

## Outstanding
Two Fable reviews are running. Then: offline-browser test, fixes, clean install, backup rehearsal, last critique.

## Exact next action
Read the two reviews, fix what matters, re-run every suite and gate.
