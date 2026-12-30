# 0074. Cars are drawn smaller than the room they take

- **Status:** Accepted
- **Date:** 2026-12-30

## Context

Vehicles can still be drawn over each other in junctions, and keeping them apart in the simulation costs traffic
(decisions 0070 and 0071). The user accepts some visual overlap and asked for the drawn size of a car to differ
from the space it takes.

## Decision

The simulation is unchanged: a car is 4.5 m long and keeps 2 m behind the one ahead. Both renderers draw it
4.0 m by 1.7 m (it was 4.5 m by 1.8 m). A car the simulator gives another length is drawn shorter in the same
proportion. Buses, trams and trains are drawn at full size. The shortening round turns of decision 0071 still
applies, to the drawn length.

## Consequences

- No cost to traffic. A one-lane standstill queue just past a right turn, drawn 0.27 m into itself before
  (full car rectangles, console geometry), now doesn't overlap.
- Stopped cars in a straight queue show a gap of 2.5 m, not 2 m.
- Other overlaps in junctions are smaller but not gone. They were not counted again.
