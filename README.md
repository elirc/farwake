# Farwake

A persistent multiplayer strategy game for 3 to 20 friends in ordinary browsers. Capture moons, launch from them, and reach your allies in time.
One process, one SQLite file, no outside services.

## Play now
You need the .NET 10 SDK and Node 22.12 or later.

```powershell
.\start.ps1          # Windows
./start.sh           # macOS, Linux, Git Bash
```
Open **http://localhost:5280**, create an account (any name, any password of 10 or more characters; it stays on this machine) and choose
**Start the guided sandbox**. It is private to you and runs 60 times faster than real time.

An **ordinary world** runs in real time, day and night, also while every browser is closed. If the host computer is off, the world catches up in order when it returns. Sieges and arrivals
happen on time all the same, so choose rest hours that cover a nightly shutdown, or close the world for a longer break.
A sandbox left alone for long does not work through all of the lost time.
Ordinary worlds have no time controls. Sandboxes do: World panel, *Sandbox time*. Every sandbox is separate, and starting one never touches another world.

## Test alone, with bots
**Open a proving ground** on the start page gives you a fast sandbox with as many bots as you ask for. Bots stand in for real players: they have names, homes and habits, build, scout, raid and conquer, join
alliances, and answer calls for help. They act only through the orders a person can give. In any sandbox you host, the **Bots** panel (key 7) lets you

- add bots, up to 20 captains in the world, and choose their strength, way of playing and how often they look at the game, or make them absent;
- order one bot or all of them to scout, raid, conquer or defend the place you picked on the chart, call for help, chat, or take a turn at once;
- switch a bot's autopilot off, or **play its seat** yourself: you then see and command only what that captain can;
- give ships and stock to yourself or to a bot, and send a bot away. A friend or another bot can take the empty seat.

- set how fast bots build, for one or for all, and what they build: for each structure and ship *a lot*, *as it thinks best*, *little* or *never*. You can also order a building or ships from one bot now;
- set structure levels at your own or a bot's colony.

In the same sandbox, **World** holds the speed (listed steps, or any whole number from 1 to 3600) and **World numbers**: production, storage, costs, construction, shipbuilding and travel speed, siege time,
hours to victory, colonies to command, moorings, and the strike, guard, hold, cost, building time and flight of each ship. Changes apply to everybody there at once and show in the World panel.
Queues speed up or slow down; fleets already flying and sieges already begun keep their times. *Back to normal* undoes it all. If you lower storage, stock above the new limit is lost.
If so much happens that your computer cannot keep up, the sandbox runs slower than asked and says so. How often the rings turn cannot be changed. Restoring the opening position keeps your numbers and your bots.

None of this exists in an ordinary world. If you invite friends into a sandbox, they see which captains are bots. You can never play for a friend, give to one or see their secrets, but a bot
they take into their alliance shows you what it is shown. A bot put into a friend's old seat starts without that friend's alliance, reports and photographs.

## Play with friends
1. In your world open **World**, then **Make an invitation link**. Each link works once and lasts 72 hours. You can withdraw unused links there.
2. Your friend opens the link, creates their own account and picks a call sign. To try it alone, use a second browser or a private window: each has its own session.

**Same home network.** Start with `.\start.ps1 --Urls=http://0.0.0.0:5280`, open the site yourself through your computer's network address (for example
`http://192.168.1.20:5280`) so the links you make carry it, and send one. Your firewall may ask whether to allow it; that is your decision, nothing here changes it.
Traffic on your network is then unencrypted, so use a password you use nowhere else.

Others on your network could make accounts too. To admit only people you tell, add `--Farwake:RegistrationCode=<a word>`; the sign-up form then asks for it.

**Somebody left?** World, *Captains*, **Remove** takes away their access and keeps their empire for whoever you invite into the seat. **Close this world** stops it for everyone without deleting
anything; everybody keeps it in their list, and you can reopen it from yours. You can host up to 12 open worlds.

**Friends elsewhere.** The simplest private route is a mesh VPN such as Tailscale or WireGuard between your machines, using the same steps. Do not forward a port on your router
to this server as it stands.

### Before opening it to the public internet
HTTPS through a reverse proxy, with forwarded headers configured and `AllowedHosts` set; account recovery (there is no email, so a lost password is lost); off-machine backups; a registration code; abuse
reporting and moderation for the alliance channel; per-address limits at the proxy; monitoring. It is built for one host and a group who know each other.

## Look after it
Everything is in `src/Farwake.Server/saves` (change it with `--Farwake:DataDir=<folder>`): `farwake.db`, its `-wal` and `-shm` companions, and `keys` (signs sessions).

| | |
|---|---|
| Restart | Stop with Ctrl+C and start again. A crash or power cut is safe: every change is one transaction |
| Back up, even while running | `dotnet run --project src/Farwake.Server -c Release -- backup C:\backups\farwake-1.db` |
| Recover | Stop the server. Move `farwake.db`, `farwake.db-wal` and `farwake.db-shm` aside. Copy the backup in as `farwake.db`. Start. Events since the backup's moment run in order |
| Update | Back up, pull, start. Migrations apply on start |

The backup holds the worlds but not `keys`. Without `keys` everyone simply signs in again.

## Tests
```bash
dotnet restore
./test.sh sim                      # the rules
./test.sh server                   # the real server over real SQLite
cd client && npm run check         # types
cd e2e && npm ci && npx playwright install chromium && cd ..
./start.sh   # once, to build the client; then stop it
dotnet build src/Farwake.Server && ./stage.sh e2e && (cd e2e && npx playwright test)
```
On a machine busy with other work, set `FARWAKE_SLOW=3` so the browser tests wait longer.
The browser tests start and kill their own servers on ports 5391 to 5399 with throwaway data.

## Where things are
[Player guide](docs/player-guide.md) · [GAME.md](GAME.md) the design · [CONTRACTS.md](CONTRACTS.md) the exact rules · [How it is built](docs/engineering/world.md) ·
[A worked battle and event order](docs/engineering/battle-and-order.md) · [Decisions](docs/engineering/decisions.md) · [Balance](docs/engineering/balance.md) ·
[Reviews and what they changed](docs/engineering/reviews.md) · [PROGRESS.md](PROGRESS.md) state and evidence · [Credits](docs/credits.md)
