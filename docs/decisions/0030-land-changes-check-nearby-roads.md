# 0030. Land and height changes only check the roads near them

- **Status:** Accepted
- **Date:** 2026-12-26

## Context

`World.SetLand` and `World.SetCornerElevations` checked every road for running through water at ground level (0012), so changing one cell cost in proportion to the size of the whole road network. The road index (0016) can find the roads near the change.

## Options considered

- **Check every road**: also notices a road that is already in water somewhere else, but slow on big maps.
- **Check the roads near the changed cells**: a change can only affect what's over or right beside those cells.

## Decision

Only roads near the changed cells are checked, in ID order. For height changes that's the box around all the cells whose corners were set.

## Consequences

- While the rules hold, which they do for everything changed through `World`, the result is the same as before.
- A road already in water because `LandGrid` or `RoadNetwork.AddSegment` was used directly (both skip the rules) no longer blocks changes elsewhere on the map.
