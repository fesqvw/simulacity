# 0063. A new way is taken only if the vehicle can still stop on it

- **Status:** Accepted
- **Date:** 2026-12-29

It amends replanning in [0028](0028-replanning-split-roads-and-jams.md) and [0047](0047-turning-back-and-corner-overlaps.md).

## Context

A few vehicles still stopped dead ([0047](0047-turning-back-and-corner-overlaps.md)), among them car-only fuzz seeds 240 and 324. Most were vehicles that took another way when a speed limit changed (at once, or later, on leaving a junction) and found just past the next node a vehicle they could no longer stop behind: one standing there, or one holding the junction to come on to that road. That one had been let in because it crossed nobody's path then.

## Options considered

- *Leave them.*
- *Never replan close to a node*: loses good routes.
- *Keep the old way for now if anything on the new one is within braking distance*, and choose again at a later step, as for turning back.

## Decision

On a new speed limit, a vehicle takes the new way only if, on the part it wasn't already going, every vehicle on it, or holding a junction to come on to it, is far enough to stop behind. Lanes are not told apart.

## Consequences

- With six times the fuzz seeds for cars (480 a case), hard stops go from 8 to 2.
- The two left are not from new routes: one is a lane chosen afresh just short of a junction, into which another had already been let (fast, 25 m grid, seed 418); the other (fast, 150 m, seed 410) was not traced.
- Removing a road or changing a destination can still turn a fast vehicle back.
- Nothing changes unless limits do.
