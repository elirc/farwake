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

| # | Outcome | Owner | Files | State |
|---|---|---|---|---|
| 0 | Contracts, rules core, server, client shell, gate 1 | lead | everything not below | in progress |
| 1 | Orbital chart, inspector, forecast, order composer, arrivals | Opus "map" | `client/src/map`, `client/src/orders` | next |
| 2 | Alliances, SOS, relief planner, chat, pings, rally | Opus "alliance" | `Sim/Alliances.cs`, `Sim/Relief.cs`, `client/src/alliance`, `tests/.../AllianceTests.cs` | next |
| 3 | Colony panel, resource bar, empire list, battle and occupation reports | Opus "colony" | `client/src/colony`, `client/src/war` | after 1 or 2 |
| 4 | Rivals, guided sandbox, tutorial, away summary, help, long simulations | Opus "scenarios" | `Sim/Rivals.cs`, `Sim/Fixtures.cs`, `client/src/guide`, `tests/.../LongRunTests.cs` | after 2 |
| 5 | Server failure and recovery tests, occupation edge cases, e2e gates 1-3 | lead with Opus "proof" | `tests/`, `e2e/` | continuous |
| 6 | Fable gate reviews, fixes, docs | lead | `docs/` | at gates |
