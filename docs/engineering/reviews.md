# Reviewer objections and what changed

## Rules review, before locking (Claude Fable 5.2)
| Objection | Decision |
|---|---|
| Contested window let a defender pause the clock for free by recalling at minute 29 | Adopted. No fleet of either side can leave a contested orbit; no losses until the one deciding battle |
| Three allies let a friend take their homes, making each relay an unbreakable last colony | Adopted. Last-colony protection never covers relays |
| Raids and conquests at an occupied site were undefined | Adopted. They fight the occupiers, then contesting relief |
| Fleets returning to their own occupied port were undefined | Adopted. They divert like stranded fleets |
| Join, read every garrison, leave, attack | Adopted. Twelve-hour truce between former allies |
| Allies arriving in the same millisecond fought one after another | Adopted. They fight as one force |
| Whose anchor counts and is spent | Adopted. Only the occupier's own |
| Zero-power battles divide by zero | Adopted |
| A protected newcomer could break occupations with impunity | Adopted. Relief that fights ends protection |
| Expiry instants ambiguous | Adopted. All timed effects are half-open |
| Version nudge reveals that somebody acted | Not adopted. The snapshot carries a world version anyway, and among invited friends the fact that something happened is not a secret. No detail leaks |

## Found by the lead while testing
| Problem | Change |
|---|---|
| Turning a ring one slot can shorten a route by at most one hop, so the brief's own example (six hops becoming two) could never occur and waiting almost never paid | A turn is four slots. Every moon still reaches a bridge exactly once in five turns, and six-to-two happens on real seeds (tested) |

## Review of the whole, rules and server (Claude Fable 5.2, fresh, told only to break it)
| Objection | Decision |
|---|---|
| **Proven.** A stranger who destroys the occupiers of a contested orbit and loses every ship doing it crashed the event loop. The occupation vanished, the relief was stuck in orbit, and the half-finished state could be saved | Fixed. The relief keeps the orbit. The reviewer's exact case is a test, for raid and for conquest |
| **By trace.** Any exception inside an event left half a change in memory for the next commit | Fixed. Memory is discarded, the world reloads its last commit and passes over the failed event, which is recorded; a fleet it concerned goes home. One fault can no longer stop a world. Tested with two planted faults |
| **Proven.** A siege given up a minute before its end and begun again freezes a colony for ever | Fixed. After a withdrawal neither that occupier nor their allies may begin another occupation there for two hours. Losing the orbit in battle carries no wait: the ships are the price |
| **Proven.** Numbers for missions and sides that do not exist were accepted, giving ghost fleets and unannounced ones | Fixed at two levels |
| **Proven.** The victory count stayed paused after a third party freed a relay | Fixed |
| The host cannot limit accounts, remove anybody or stop a world | Adopted: registration code, empty a seat, close and reopen, twelve open worlds an account |
| Receipts and notices grow for ever; reads are not limited | Adopted. Receipts are kept a week and the newest thousand notices a captain; reports and the ledger are kept. Reads are limited to 600 a minute |
| Tests that would pass if the feature broke (connectivity, a token that was always empty, limits never exercised, reports) | Fixed |
| World time runs while the host computer is off, so sieges finish unanswered | Not changed, and written in the README. The rest window covers a nightly shutdown if everybody chooses it; the host can also close the world |
| Eight wrong passwords lock a name for five minutes, so somebody can lock a friend out | Accepted. The other choice is unlimited guessing |
| An ally can open a contest, then leave the alliance and take the ships home | Accepted. It costs twelve hours without an alliance and a truce, and the brief requires a safe return |
| At twenty seats relays lie one hop from some homes and five from others | Accepted. The rings turn, and it matters late. Noted as a limitation |

Held: four-slot turns over the whole 1,925-hour cycle (725 lane states, six worlds): always connected, symmetric, and forecast as they happen. Single completion, conservation of ships and stock,
membership and secrecy on every route, idempotency, CSRF and injection.

## Playing as a newcomer (Claude Fable 5.2, fresh, given only the README and the player guide)
It played the guided sandbox through ten of eleven steps on a desktop and four on a phone, the opening of an ordinary world, parts of Long Frontier, and an invitation into Cinder Crossing. It did not see an SOS or a contested
orbit between two people; Gates 3 and 4 cover those.

| Objection | Decision |
|---|---|
| It lost fifteen ships in the tutorial, because the clock runs while you read and the warning of the relief came after "read the report" | Fixed. Reinforcing comes first and reading second. The coach can stop a sandbox's clock while you read |
| After a failed claim the coach repeated advice based on an old photograph | Fixed. It asks for a new photograph after a battle there, or after six hours |
| The coach lay over the reports list, and over filters on a phone; there it lost its button | Fixed, and tested: at four sizes, with every panel, it may overlap nothing and must keep its button |
| Tab went through the moons one by one | Fixed. The intended single tab stop had never worked: the attribute was misspelt for SVG |
| "Show me" did nothing when the report list was some seconds behind | Fixed |
| "Holding power" and "guard" were the same number; "lanes hold for"; site codes in the empire list; "order a ship" with every mooring taken | Fixed |
| An ordinary world has little to do after three minutes | Partly. It is meant to be left. The coach now says at what time to come back and for what |
| Small touch targets on a phone | Slider, arrows and coach buttons are 44 px. The marks for ring turns stay small; the arrows beside them do the same |
| A refused quote shows as a 400 in the browser console | Not changed. The player sees the reason in the composer |
| The away summary hides the coach until dismissed | Not changed. One thing at a time |

## Final critique of a clean install (Claude Fable 5.2, fresh)
Verdict: "Yes, hand it over today, with two small client fixes first." No blocker. It played a call for help, a contested orbit and its reversal with three browsers, and attacked the API as a stranger and as a member.

| Objection | Decision |
|---|---|
| A removed captain, or anybody in a world its host closes, is left on "Charting the rings…" for ever | Fixed. They return to their worlds with the reason. Closed worlds stay in every member's list, marked as closed |
| "Send now" in the relief planner opened an order with no ships, and did not say that they were too few | Fixed. The ships come along, and the planner says whether they win, lose or contest, and how many more are needed |
| The host's invitations went stale when somebody joined or left | Fixed |
| Two buttons with one name; a new captain inherits the reports of the seat; "Raid at Fennimore." without the outcome; the contested panel did not say how much is still missing | Fixed. Inheriting is meant, and the confirmation now says so |
| "What decided it" credits the ally and not the owner's own ships | Not changed. It answers what the ally changed; the ships of everybody are listed below |
| A colony just lost shows "no photograph" | Not changed. The transfer report has the last known state |
| On a phone the countdown of a fleet just launched covers the name of its origin | Not changed. It moves off within a minute or two of flight |

Not reached by any reviewer: victory in a browser, rest windows and protection in a real-time world, screen reader output, twenty people at once. The first two are covered by rule tests.

## Bots and test controls (Claude Fable 5.2, reading only)
| Objection | Decision |
|---|---|
| A bot put into a removed person's seat let the host read that person's reports, alliance and photographs | Fixed. The seat leaves its alliance and its reports, notices and photographs are cleared. A server test covers it |
| The bar "You are playing…" never reserved its space, so panels could lie under it | Fixed. The browser test measures it at 390 px |
| Reloading in a bot's seat left the bot switched off | Fixed. The tab remembers the seat |
| Restoring could be refused for good when names had changed seats | Fixed |
| The target list could show another place than the orders went to; "Take a turn now" could count wrong; an order retried across a change of seat; refusals reloaded the world | Fixed |

Found by the lead's tests: the server refused bot settings sent by name; list boxes ignored their preselected choice, which also made new captains' rest hours start at 00:00 instead of 23:00 unless they chose.

## World numbers and what bots build (Claude Fable 5.2, reading only)
No fault found in the re-timing of queues, permissions, restoring or old saves.

| Objection | Decision |
|---|---|
| "Anchors: never" made a bot save for an anchor it would never build, and "Depot: never" made it wait for a building its depot could never pay for | Fixed. Tests put a bot in exactly these positions; they fail without the fixes |
| Without interceptors to order, a bot with a thin garrison might not build the anchor it grows by | Fixed. The test for it also passes without the fix, so the effect was small at most |
| Progress lines of buildings ignored construction speed | Fixed. The server says how fast a colony builds |
| "Little" did nothing for scouts, haulers and anchors | Fixed for scouts and anchors. Not offered for haulers, which bots never build unasked |
| A ship's own cost is changed again by "All costs" | Kept, so that every percentage works the same way. The form and the summary say so |
| Fuel for a gigantic fleet could overflow; a bot's queue kept its speed after its seat was emptied; some planning constants ignored changed numbers | Fixed |

Found by the lead: with everything at its maximum, 19 bots need 31 s of work for six hours of play (debug build). At 3600 times normal speed the debt would have grown without end, and the host's own
Pause would have waited behind it. A sandbox that cannot keep up now runs slower and says so.
