# How the world is built

```
 browser ── cookie + CSRF ──▶ HTTP API ──▶ WorldHost (one per world, one writer) ──▶ Simulation (pure rules)
    ▲                                         │  1 take the gate                        ▲
    │                                         │  2 seen this order number? return receipt│ no clock, no I/O,
    │ "changed" {worldId, version}            │  3 AdvanceTo(world now)  ────────────────┘ no randomness
    └── SignalR ◀── after commit ─────────────│  4 Execute(order)
                                              │  5 one SQLite transaction: state + receipt + reports + notices + ledger
 GET snapshot ◀── ViewFor(player) ────────────┘  6 plan the next wake-up
```

`WorldRegistry` holds a single timer aimed at the earliest due event of any world. There is no per-ship timer and no per-second loop.
On start every world is loaded and overdue events run in order at the times they were due.

## The rings

```
            slot 0
     outer ●────●────●   20 moons a ring, 60 in all. Neighbours on a ring always join.
     middle   ●─┼─●      Bridges at slots 0, 5, 10 and 15 join whichever moons are there now.
     inner      ●        Inner turns every 5 h, middle 7 h, outer 11 h. A turn is four slots,
  slot 15 ┼  dead star  ┼ slot 5   so every moon spends exactly one turn in five at a bridge.
            slot 10
```

Homes alternate between the inner and outer rings, evenly spaced, each beside an undefended outpost. The middle ring is all frontier.

## Files
| Path | What |
|---|---|
| `src/Farwake.Sim` | All rules. `Simulation.cs` event loop and dispatch, `Economy.cs`, `Fleets.cs`, `Battle.cs`, `Occupation.cs`, `Victory.cs`, `Alliances.cs`, `Relief.cs`, `Rivals.cs`, `Bots.cs` (stand-ins for people and the host's test controls), `Tuning.cs` (a sandbox host's changed numbers and levels), `Generation.cs`, `Fixtures.cs`, `View.cs` (who may see what), `balance.v1.json` (every number) |
| `src/Farwake.Server` | Accounts, worlds, invitations, persistence, SignalR, static client |
| `client/src` | Preact and TypeScript. Displays and interpolates; never decides |
| `tests`, `e2e` | Rules, server over real SQLite, and real browsers against a real server process |
