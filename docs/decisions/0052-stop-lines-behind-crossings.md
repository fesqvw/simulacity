# 0052. Stop lines move back behind crossings only where every road has room

- **Status:** Accepted
- **Date:** 2026-12-28

It amends the stop lines of [0049](0049-walking.md) and [0040](0040-stop-lines-at-wide-junctions.md).

## Context

With crossings at junctions, the stop line should be behind the crossing. Moving it back road by road caused a hard stop in the driving fuzz tests and jams where junctions are close together. The longer junctions also cut the city map's green wave from a 20% saving in stops to 7%.

## Options considered

- **Move each road's stop line where that road has room**: a hard stop and jams.
- **Move them only where every road of the junction has room**: elsewhere, waiting vehicles stand over the crossing.
- **Never move them**: waiting vehicles stand over every junction crossing.

## Decision

- Stop lines move back only where every road of the junction has room to queue.
- The city map's green wave is retimed from 50 to 45 km/h, which restores the 20% saving.

## Consequences

- At close-set junctions, vehicles waiting at the line stand over the crossing.
- With no people, the jam grids finish 1.8% fewer trips. On the overloaded city map (one resident per agent), trips given up rise from 0.62% to 1.21%, slightly over the plan's limit of half a point.
- With 150 people walking, vehicles finish 25-40% fewer trips on the test grids. Nothing locks.
