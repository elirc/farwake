# Key decisions

**One document per world.** The whole `WorldState` is a versioned JSON document written in the same SQLite transaction as receipts, reports, notices and ledger
rows. It makes a commit atomic, a backup one file, a fixture an ordinary save, and a rollback "reload the row". The cost is rewriting a few hundred kilobytes per
change, which a world of 60 sites and 20 people never notices. It would not suit thousands of players in one world.

**Push says only "changed".** Browsers then fetch their own authorised snapshot. There are no per-colony subscriptions, so there is nothing to forget to revoke when a
colony changes hands or an alliance ends.

**Refusals never mutate.** Handlers check everything, then change things. A refused order throws before the first write. An exception anywhere else discards the
in-memory world and reloads the last commit.

**The way home is the way out.** Returning takes exactly as long as going, whatever the rings have done. It gives the game its name, removes a class of surprises and
lets the quote promise a return time.

**A turn is four slots.** With one slot, a turn can shorten a trip by at most one hop, waiting hardly ever pays, and the rings are decoration.

**A third state for close fights.** Decisive battles alone would make relief a coin already tossed. A near-even relief opens a thirty-minute contest in which nobody may
leave and anyone may join. It is the moment the alliance channel exists for.

**Rivals use the same door.** They see what a player would see and act through the same command handler.

**Bots are captains, not a mode.** A bot is an ordinary player with a plan attached. Invitations, protection, notices, reports and views treat it as a person, so what is tested with bots is what people
will meet. It borrows the rivals' judgement without their manners: rivals hold back from people, a stand-in for a person must not. `?as=` reuses each existing read and order instead of adding a second set,
which means a host in a bot's seat gets that seat's filtered view and nothing more. All of it is refused outside sandboxes inside the rules themselves, not only at the door.

**Changed numbers are kept as changes.** A sandbox stores what the host set and the numbers it began with, and works out the numbers in force from both. So percentages never compound, "back to normal" is exact, and
everybody can be told what differs. The rules read one balance as before. Ring periods are left out: orbits follow from absolute time, so a new period would make every moon jump under fleets in flight.
