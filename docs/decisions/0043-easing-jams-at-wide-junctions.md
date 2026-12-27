# 0043. Easing jams at wide junctions and in queues to set off

- **Status:** Accepted
- **Date:** 2026-12-27

It amends giving up and going round in [0028](0028-replanning-split-roads-and-jams.md), and "the box" and "short roads" in [0040](0040-stop-lines-at-wide-junctions.md).

## Context

- Since [0040](0040-stop-lines-at-wide-junctions.md), jammed multi-lane grids gave up more trips and made many more turns from the wrong lane. Vehicles held each junction for much longer, so less got through. Every wrong-lane turn was made by a vehicle that had gone round a jam, onto a way its lane had no arrow for.
- On short blocks, vehicles still stood inside wide junctions.
- On the starting map with one agent per resident, the trips given up were all vehicles still waiting to set off. They were in a queue off the road, so their leaving freed nothing. Slower turns ([0036](0036-slowing-for-turns-and-arrivals.md)) had made that queue drain more slowly.

## Options considered

- **Queues to set off**
  - *Faster turns again*: hides it, and a long enough queue still gives up.
  - *Never give up before getting on to the road*: nothing would then end a wait that can't end.
  - *Give up only after much longer.*
- **Holding a junction**
  - *Until the far edge of the box* (0040): long waits for everyone else.
  - *Until the junction radius past the node*, as before 0040, with the stop lines left where they are.
  - *Until then, only while moving*: about half the gain.
- **Going round from the wrong lane**
  - *Always*: the wrong-lane turns stay.
  - *Never*: no wrong-lane turns, but about a third more trips given up.
  - *Only on a second or later try.*
- **Short blocks**
  - *Full width everywhere, or a smaller `QueueRoom`*: grids jam.
  - *Take close junctions as one cluster, never stopping between them*: in a grid every link is short, so a vehicle needs its whole way at once.

## Decision

- **Setting off.** A vehicle that isn't on the road yet gives up only after ten times `GiveUpAfterSeconds`. It still looks for another way every `RerouteAfterSeconds`.
- **Letting go.** A junction is let go `JunctionRadius` past its node, however wide it is. Stop lines, and the room needed beyond before entering, are as in 0040.
- **Going round.** The first time, a vehicle only takes a way that it can turn into from the lane it is in. From twice `RerouteAfterSeconds` of waiting it takes any.
- **Short roads.** A road to another junction keeps 45 m to queue on, not 50.

## Consequences

Jammed 4 by 4 grids with 2 and 3 lanes, blocks of 16 to 150 m, with and without signals, two loads, 3 seeds, new trips for 600 s:

| | Before 0040 | Before this | After |
|---|---|---|---|
| Trips completed or given up | 307,000 | 256,000 | 274,000 |
| Given up | 3.6% | 4.4% | 2.2% |
| Turns from the wrong lane | 6,100 | 18,000 | 2,000 |

- One-lane roads differ only in the queues to set off. On the same grids with one lane, trips given up fell from 2.75% to 0.06%.
- The starting map with one agent per resident, departures spread over 0 to 60 s, 8 start times each: 137 of 10,800 trips given up before, none after. The city map with one agent per resident: 120 of about 1,700 before, 41 after.
- Crossing traffic can be let in once a vehicle is 4 m past the node, while it is still on the far side of the drawn junction. If it stops there, the two are drawn through each other.
- Going round from the wrong lane still happens after the second try.
- A queue to set off that can never move now takes 20 minutes to give up, one vehicle every 10 s.
- **Standing inside the drawn junction is only fixed for blocks of about 60 m.** Share of standing time spent inside:

  | Block | 16 m | 25 m | 40 m | 50 m | 60 m |
  |---|---|---|---|---|---|
  | 2 lanes | 84% | 51% | 37% | 28% | 0% |
  | 3 lanes | 82% | 73% | 50% | 37% | 2% |

  Leaving no queue room at all brings this to under 1% at every length, but with 3.6% of trips given up instead of 2.7% and 12% fewer trips made (measured before the change to letting go). A cluster of close junctions, tried on links under 30 m, gave up 5% to 23% of trips on 16 to 25 m blocks and made a quarter of the trips.
- A new fuzz-test allowance: on one grid, three vehicles going round a jam turn back at a node that isn't a junction, just in front of others, and stop at once. 0032 already had this case.
- Vehicles make U-turns at such nodes as before.
- Merging this with the on-demand left-turn stages of [0042](0042-left-turn-stages-on-demand.md) brought out a fault in falling in where lanes run together ([0039](0039-lane-choice-and-changing.md)): a vehicle was only listed for others as far ahead as it looked itself, so a fast one saw a slow one too late and stopped harder than it may. It is now listed as far ahead as the vehicle that looks farthest.
