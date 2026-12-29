# 0060. A crossing opens to vehicles half by half

- **Status:** Accepted
- **Date:** 2026-12-29

It amends giving way at crossings in [0049](0049-walking.md).

## Context

A person on a crossing closed all of it until they were over. On a wide road that is 20 s or more, most of it spent in lanes a vehicle held there would never drive over. With people about, vehicles finished far fewer trips on the test grids ([0052](0052-stop-lines-behind-crossings.md)).

## Options considered

- **What a person on a crossing closes**
  - *All of it*, as before.
  - *The halves of the road (one for each direction of travel) that they are in or have yet to reach.*
  - *Only the lanes near them*: a little more, but a lane choice made after the check could drive into them.
- **Turns for vehicles at zebras** (10 s of waiting, then 8 s to themselves), and the 15 s a person waits before moving vehicles must stop
  - *Turns after 5 s, or for 15 s*: up to 9% more vehicle trips on top of the halves, but 3 to 7% fewer walks and longer ones.
  - *People waiting 30 s*: under 2% either way.
  - *Leave them.*

## Decision

- A person on a crossing closes the half of the road they are walking towards until they are off, and the half behind them until they are 0.5 m past the middle of the road. A vehicle is held only by the half it would use.
- A person still steps on only when no vehicle that can't stop is coming to either half. A person who has waited too long, and a push-button crossing, still close both.
- The turns at zebras are unchanged: they only move time from people to vehicles.

## Consequences

Trips that vehicles finished within the 600 s in which new trips start:

| | Before | After | With no people |
|---|---|---|---|
| Jammed grids, 1 lane, 150 people | 52,300 | 56,700 | 75,200 |
| Jammed grids, 2 lanes, 150 people | 56,100 | 63,600 | 89,600 |
| Jammed grids, 3 lanes, 150 people | 46,700 | 56,200 | 90,700 |
| Fuzz grids, 60 people, slow and fast limits (14 kinds) | | +6% to +24% on grids of 70 m and less, +2% to +6% on 150 m | |

- People walk as much and as fast as before.
- Without people nothing changes.
- Vehicles now drive behind people who are still on the crossing.
- The gap to having no people is smaller but still large: 25% to 38% on the jammed grids. Much of it is people's share of the junctions.
