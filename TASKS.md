# Task board

Lead and integrator: Claude Opus 5.6 (the brief asked for Fable 5.2; the owner chose "5.6 to lead, Fable to review").
Builders: Claude Opus 5.6. Reviewer at each gate: Claude Fable 5.2.

House rules for builders
- Work only in the files listed for your task. Need something elsewhere? Say so in the handoff, or add the smallest possible export and name it.
- No new dependencies. No installs. No commits outside your own clone and branch.
- Every build, test, type-check or browser run goes through `./heavy.sh`. This machine is short of memory and CPU.
- Rules live in `Farwake.Sim` only. The client may display and interpolate, never decide.
- Colour is never the only signal. 390 px wide works. Keyboard works. No inert controls.
- Handoff: files changed, commands actually run with their result lines, what you saw, what is still risky.

| # | Outcome | Owner | State |
|---|---|---|---|
| 0 | Contracts, rules core, server, client shell, gate 1 | lead | done |
| 1 | Orbital chart, inspector, forecast, order composer, arrivals | Opus "map" | done, integrated |
| 2 | Alliances, SOS, relief planner, chat, pings, rally | Opus "alliance" | done, integrated |
| 3 | Colony panel, resource bar, empire list, battle and occupation reports | Opus "colony" | done, integrated |
| 4 | Rivals, sandboxes, tutorial, away summary, help, long simulations | Opus "scenarios" | done, integrated |
| 5 | Moorings and dearer command after the long simulations | lead | done |
| 6 | Gates 1, 2 and 3 in real browsers | lead | pass |
| 7 | Gate 4: failure and recovery | lead | mostly covered; offline browser check to write |
| 8 | Review of the whole: rules and server; play | Fable 5.2, two reviewers | running |
| 9 | Clean install, backup and restore rehearsal, phone and desktop look, final critique | lead, then Fable 5.2 | next |
