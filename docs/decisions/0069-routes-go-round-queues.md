# 0069. Routes go round queues

- **Status:** Accepted
- **Date:** 2026-12-29

## Context

The owner asked for one-way streets ([0067](0067-one-way-roads.md)) to handle more traffic. On a 2 km import
of central Utrecht, with each car given a new trip as it arrives, far fewer trips were made than when the
streets were two-way, and from 1000 cars the town locked up.

Measured with the cause of every standing vehicle followed back to what it waited for:

- Most standing vehicles were in, or behind, a circle of vehicles each waiting for room in the one ahead: one-way
  loops several hundred metres round, packed full. Some circles held 100 to 190 vehicles and held up 300 to 540.
- Short roads (5 to 10 m) are part of those loops, but are not what locks them.
- Every vehicle took the quickest way for empty roads, however long the queue on it. A one-way grid leaves
  fewer ways, so they piled on to the same loops.

## Options considered

Tried on the same data (one seed), against 1950 arrivals at 1000 cars:

- **Ring rules of [0034](0034-close-junctions-and-rings.md) for long loops** (600 m or 1500 m): worse, 1500 to 1730.
- **Keeping spare room on a road for those already on it** ("bubble" flow control): 2300, and no help once
  routing went round queues.
- **Letting a detected circle move together**: about 1960. A packed loop moves too slowly to matter.
- **Priority on rings, merging rules, clusters of close junctions**: not built; the loops are the cause.
- **Routes that count queues**: about 3700 for new trips alone, and about 4200 once vehicles under way also
  look again.

## Decision

- With `AgentOptions.QueueDelaySeconds` above zero, a route's cost in time has that many seconds added for each
  vehicle queueing on a lane of a road (20 s where it is on). Queueing means held up and standing, not at a
  red light.
- It applies to new trips, and once a minute to a vehicle with a queue ahead of it (in turns, by ID). A vehicle
  keeps its way for at least 50 m beyond what it takes to brake, so its next turns don't change at short notice.
  A new speed limit replans it the same way while there are queues.
- A line's vehicles keep to their way. Trips are still planned (commuters' choice of how to travel) for empty
  roads.
- **It is off by default in `AgentTechnique` and on in the simulator.** Changing anyone's way changes where
  vehicles meet, and the driving fuzz tests, which allow no hard stops, pass on particular seeds
  ([0047](0047-turning-back-and-corner-overlaps.md)). With it on, some of those seeds hit the rare hard stops
  that remain. On other seeds (1000 to 1039 or 1079, all 16 grids, one run each) it is no worse than without:
  2 hard stops and 3 seeds with a spacing fault on, against 5 and 4 off, and 439 trips given up against 659 of
  about 355,000. So the seeds in the tests pass partly by luck, with or without it.

## Consequences

Utrecht import, 1800 steps, arrivals / give-ups (before: means of three seeds; after: the same seeds):

| Cars | Two-way import (before 0067) | One-way, before | One-way, after |
|---|---|---|---|
| 200 | 1946 / 0 | 1597 / 0 | 1591 / 0 |
| 500 | 4464 / 0 | 3125 / 0 | 3444 / 0 |
| 1000 | 4807 / 1 | 1900 / 15 | 4146 / 4 |
| 2000 | 4767 / 20 | 1405 / 103 | 3770 / 70 |
| 4000 | not measured | 958 / 168 | 1933 / 163 |

- Trips on the one-way town are about 21% longer, so it can't match the two-way figures at low loads. At 1000
  and 2000 cars it now makes about as many vehicle-kilometres as the two-way import did.
- 4000 cars still jam it, and give-ups are at their limit of one each 10 s.
- At the same 2000 cars some full loops still form. Entry control for large loops is the next thing to try.
- Without queues routes are as before. With it off, the simulation is as before.
