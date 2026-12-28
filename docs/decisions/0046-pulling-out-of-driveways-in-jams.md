# 0046. Pulling out of driveways in jams

- **Status:** Accepted
- **Date:** 2026-12-27

It amends pulling out in [0045](0045-trips-start-and-end-along-roads.md).

## Context

With one agent per resident on the city map, the trips given up in three days went from 62 to 327 with 0045, and arrivals from 3,481 to 2,732. Nearly all were vehicles still waiting outside their building. They asked for room only while the queue beside them moved, so a queue that stopped and started closed up past them again and again. After 20 minutes they gave up. Vehicles also pulled out across the road without looking at oncoming traffic.

## Options considered

- **Getting in**
  - *A turn at the nearest junction*: a driveway has none.
  - *Always ask for room after the patience, standing queue or not.*
- **Sharing the road with a driveway that has several waiting**
  - *Let them all go one after another*: more arrivals in a test (3,500 against 3,310), but 180 trips given up by vehicles held behind them, against 26.
  - *After one pulls out, the others there start their patience again.*
- **Giving up outside**
  - *Never*: one stuck behind a vehicle that never moves waits for ever.
  - *Only after waiting long beside traffic that stands.*
- **Choosing the other way along the road from a driveway after a while**: 0045 says they do, but it only happens when limits or roads change. Turning it on for waiting cut arrivals from 3,320 to 2,420, so it is left off.

## Decision

- A vehicle that has waited the junction patience (10 s) to pull out asks for room whether or not its lane is moving. Vehicles that can still stop wait the spacing short of its place, for every such place in the lane.
- When one pulls out, those waiting at the same place start their patience again, so the road gets a turn between them.
- Its time towards giving up starts again whenever something beside it moves, and when it gets on to the road.
- A `RoadPoint` from a building knows which side of the road the building is on. A vehicle that has to cross the road to pull out waits while something coming the other way at more than 1 m/s is less than 4 s away. Slower traffic lets it through, and while only oncoming traffic keeps it, its own side is not held up.
- Turning back where there is no junction: a vehicle going round a jam doesn't do it just in front of one that couldn't stop, and those behind fall in behind one that is about to (as where lanes run together, [0039](0039-lane-choice-and-changing.md)). The changed timing brought this older fault into the access fuzz test.

## Consequences

City map, three days run, before and after:

| Residents an agent | Given up | Arrived | Mean trip | Mean wait to pull out |
|---|---|---|---|---|
| 10 | 0, 0 | 936, 936 | 199 s, 200 s | 4 s, 3 s |
| 3 | 5, 0 | 2,448, 2,486 | 388 s, 380 s | 42 s, 22 s |
| 1 | 327, 22 | 2,732, 3,347 | 852 s, 900 s | 489 s, 340 s |

- With one agent per resident, averaged over 8 spreads of departure times: 2,766 arrivals and 327 given up before, 3,345 and 26 after, 3,523 and 67 before 0045. There were no hard stops or spacing violations before or after.
- The starting map is practically unchanged, with nobody given up.
- **Some still wait very long.** At one agent per resident the city is over capacity, and behind a queue that only now and then moves up a car, a vehicle can wait most of the three days. Before, it gave up.
- **Turning across the road into a driveway still doesn't give way.** The vehicle would have to stand in its lane, with everyone behind it, which needs somewhere to wait such as a turning lane.
- A wait that nothing moving interrupts still ends after 20 minutes.
