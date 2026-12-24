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

- A fault in one event is set aside and recorded; it can no longer stop a world. The host can require a registration code, empty a seat, and close or reopen a world.

## Evidence so far
| Check | Result |
|---|---|
| Rules (`./test.sh sim`): 116 quick tests, 16 of them on bots and 26 on changed numbers and what bots build, and four simulations of 21 days | pass |
| Server (`./test.sh server`): 20 tests, 4 of them on bots and 3 on changed numbers and overload, over real SQLite, with races, double sends, stale routes, restart, failed commit, planted faults, limits, secrecy | pass |
| Gate 1: two browsers, one world, hard kill and restart | pass |
| Gate 2: production, scouting, order across a ring turn, raid with replayed arithmetic, expansion, convoy | pass |
| Gate 3: same orders twice, an ally the only difference, hard kill mid-occupation, one transfer, stale tab refused, launch from the captured colony | pass |
| Gate 4: reply lost after commit, line dropped and restored, stranger refused | pass |
| Guided session by following the coach, desktop and phone | pass, about five real minutes of play |
| Layout: coach covers nothing at four sizes, chart is one tab stop | pass |
| Host controls and help from the planner: ships come along, removed captain and closed world lead back to the list | pass |
| Bots: spawn, bulk orders, a raid on me, playing a seat through a reload, alliance, gifts, sending away, phone width | pass |
| 20 captains, 19 of them veteran bots looking every 5 minutes, debug build | about 7 s of work for 6 hours of play, which last 24 s at the highest speed |
| World speed and numbers, what bots build and how fast, levels, back to normal, phone width | pass |
| The same 20 captains with every setting at its maximum, debug build | about 31 s for 6 hours of play, so the sandbox slows down at the highest speeds, says so, and can still be paused |
| Backup, kill, restore as the README says | done by hand, works |
| Clean clone, started as the README says | up in 32 s; first order at 16 s, scout report after 5 min 17 s of real time |
| Final Fable critique of the clean install | no blocker; three important findings fixed (docs/engineering/reviews.md) |

## Outstanding
Nothing planned. Known limits are in the README.
"Connection lost. Trying again…" was seen twice in browser tests while other programs kept this computer at full load. The cause is not known. `e2e/numbers.spec.ts` prints every failed request and closed socket for the next time.
Not tested in a browser: every setting at its maximum with a full world of bots at the highest speed.

## Exact next action
Play it with friends for a week, then look at docs/engineering/balance.md again.
