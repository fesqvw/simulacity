# 0042. Left-turn stages are given on demand

- **Status:** Accepted
- **Date:** 2026-12-27

It amends the left-turn stage of [0038](0038-signal-phases-and-offsets.md).

## Context

On the city map, `left=8` on High Street raised the mean trip time over a day from 195 s to 249 s. Both directions' left turns already shared one stage. The cost was the stage itself: with 3 s amber and 2 s all red it took 13 s of a 73 s cycle, cutting each road's share of green from 25 of 60 s to 25 of 73 s, at every junction in every cycle. Logged over a day, 198 of 248 stages had nobody waiting to turn left, and the other 50 had somebody on one side only, never on both.

## Options considered

- **A shorter stage or shorter greens**: tried `left=3` to `20` and greens from 15 to 30 s. A shorter left stage made left turners queue (271 s at 3 s), and none came near 195 s.
- **Permitted left turns during straight on**: not protected.
- **Leave an uncalled stage out**: alone it helps little (244 s), because a stage called by one side still stops the side opposite.
- **Leave it out, and let a side that calls alone go ahead with its through traffic**: 210 s with the map's timing as it was.
- **Shorten the cycle when a stage is left out**: breaks the common cycle that a green wave needs.

## Decision

- As a left-turn stage begins, it is **called** for each arm with a vehicle in a left-only lane, or going a way only those lanes lead, that is no farther from the stop line than it can drive at 50 km/h during the stage's green.
- **Both arms call:** the stage as before, the two left turns together.
- **One arm calls:** its left and through lanes are green from the start of the stage, and its through lanes stay green into the through stage. The arm opposite stays red until then.
- **Neither calls:** both arms go straight on from the start of the stage. Left-only lanes stay red that cycle.
- The cycle length, and when straight on ends, never change. A green wave is kept: a through green can only start earlier.
- The calls are kept in `RoadNetwork` beside the signals and read by `Junction.IsGreen` and `IsAmber`, so the simulation and snapshots agree. The agent technique makes them (`Junction.CallLeftStage`). With none made, the lights are the programmed ones.
- A vehicle that arrives just after a stage begins waits for the next cycle. It is not worth starting a stage late, when the opposite side may already have green.
- **City map:** High Street changes from 25 s green and 8 s left to 20 s and 15 s. A long left stage now costs time only when it is used.

## Consequences

Mean trip time on the city map over a day (318 trips, nobody gives up, everyone gets home):

| Signals on High Street | Mean | Stops eastbound in the first 650 s |
|---|---|---|
| 25 s green, `left=8`, before | 248.6 s | 332 |
| The same, stages on demand | 209.8 s | 269 |
| 20 s green, `left=15` (the map now) | 181.8 s | 207 |
| 25 s green, no left stage | 195.1 s | 234 |
| 20 s green, no left stage | 200.1 s | 255 |

- Lights are no longer a function of the time alone where there are left stages: they also depend on where vehicles are. The run is still deterministic.
- With `left=0`, or where no lane is only for turning left, nothing changes.
- A left turner can wait longer than under a fixed plan if it just misses its stage.
- Results depend on demand. Where both sides call in most cycles this is the fixed plan of 0038.
- Right turns from the cross street are not given a green during left stages.
