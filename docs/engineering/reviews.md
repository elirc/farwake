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
