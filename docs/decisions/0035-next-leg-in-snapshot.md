# 0035. Snapshots carry each agent's next road leg

- **Status:** Accepted
- **Date:** 2026-12-27

## Context

The 3D renderer animates vehicles between snapshots ([0033](0033-godot-renderer.md)). Knowing only the road a vehicle is on, it cannot draw a turn from the start, or slow and park a vehicle on its last road.

## Options considered

- **Guess from later snapshots**: no contract change, but the turn or arrival is only known once it has happened.
- **Send the whole route**: more than a renderer needs, and it grows with the map.
- **Send the next leg only**: small and enough to draw turns and arrivals.

## Decision

`RoadLocationSnapshot` has two optional properties: `Next` (segment and direction of the next road on the route) and `IsLast`. `IsLast` is separate so that a missing `Next` from an older sender isn't read as the end of the route.

## Consequences

Renderers can round corners and park vehicles smoothly. They still only draw: the simulation is unchanged, so a drawn vehicle can lag or catch up with the simulated one for a few seconds.
