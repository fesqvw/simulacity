# 0034. Short signalled links are never red, and small rings are not let fill up

- **Status:** Accepted
- **Date:** 2026-12-27

Decided without the owner, who asked not to be consulted. It amends the signals of [0031](0031-junction-rules.md).

## Context

Two signalled crossroads 8 to 20 m apart jammed: up to 121 of 524 trips given up. A signalled crossing of two dual carriageways (four nodes) stopped flowing with a gap of 9 to 14 m. In both, a vehicle waiting at a red light on the short road between two junctions fills it, so the junction behind can't be used, including by the traffic that has to clear before the queue can move. Rings of road (roundabouts, tried with vehicles routed one way round) locked solid under heavy load: a vehicle at the head of every road of the ring, each waiting for room in the next.

## Options considered

- **Short links**
  - *Merge the nodes into one junction*: simple for the simulator, but loses the drawn shape.
  - *Junction clusters with one shared phase plan*: more faithful, but clusters need finding and a clock of their own.
  - *Never show red on a short road between two signalled junctions*: a few lines, and the junction rules still keep crossing paths apart.
- **Rings**
  - *Priority on the ring only*: it already mostly has it, and still locks.
  - *Entry cap counting every vehicle on the ring*: also counts traffic that only clips one side of a crossing or block. Worse on tight random grids.
  - *Entry cap counting those that stay on for another road of the ring, below the number of roads*.

## Decision

- **Short links.** An arm is always green if its road is shorter than `TrafficSignal.LinkLength` (30 m) and both its ends are signalled junctions. `Junction.IsGreen` says so, so snapshots and renderers agree with the simulation. Both ends must be signalled, so a side road joining just before a signal can't bypass it.
- **Rings.** A ring is a loop of at most 200 m and 32 roads, each road used one way, found by turning as far to one side as possible at every node (dead ends left out) with that side inside. It is worked out from the roads, so it also covers the middle of a dual-carriageway crossing and blocks under 50 m square. Each way round is its own ring.
- **Entry.** A vehicle counts towards a ring while its route goes from one road of it on to another. One that would start counting may not take the junction while the count is at the capacity: half the vehicle spacings that fit in the ring, at most one less than its roads, at least one. Patience doesn't override it. Vehicles already going round, and those using a single road of it, are not held.
- Rings are kept until the road network's version changes.

## Consequences

Measured with each arm feeding vehicles for 900 s (arms of 200 m, default options, one seed). Read the figures as jams or not, not as capacity.

| Case | Before | After |
|---|---|---|
| Two signalled crossroads 8 to 20 m apart, 350 an hour per arm: given up of 524 | 45 to 121 | 0 |
| The same, last arrival | 2,600 to 5,600 s | 1,090 to 1,130 s |
| The same at 150 an hour, 8 to 14 m: last arrival | 2,700 s | 945 s |
| Four signalled nodes 9 or 14 m apart, 500 an hour: arrived by 1,500 s | 263 of 500 | 500 of 500 |
| One-way ring of 4 nodes, radius 8 to 30 m, 700 an hour: arrived | 84 to 121 of 700 | 642 to 690 |
| The same, longest time with no arrival | over 4,000 s | under 40 s |
| One-way ring of 8 nodes, radius 12 to 30 m, 700 an hour: arrived | 76 to 152 of 700 | 677 to 700 |
| Two-way ring of 8 nodes, radius 12 m, 1,800 an hour: arrived | 325 of 1,800, 898 still stuck | 1,700, none stuck |

- A one-lane ring at these rates is over capacity, so some vehicles still give up.
- Rings of 8 m radius with 8 nodes have roads shorter than the spacing. They never locked and are not improved.
- Junctions 30 to 40 m apart are unchanged, and are slower to clear than closer ones (last arrival up to 1,600 s at 350 an hour).
- On random grids 18 to 40 m apart with signals on a quarter of the junctions, give-ups rose a little (0.2% to 2% of trips, about a sixth more than before): never-red links on the tightest, the ring cap on 40 m blocks. Signals that never show red also mean a chain of short signalled links has no protected phase on them.
- A road shorter than 30 m between signals shows a permanent green, whatever its length of queue. There are still no shared phase plans or signal offsets.
- No collisions or red running in the fuzz tests. On grids tight enough to put junctions on top of each other a vehicle very rarely (about once in 600,000 moves) stops harder than it may, before this change and after.
- A step costs about the same as before.
