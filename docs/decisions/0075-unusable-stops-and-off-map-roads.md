# 0075. Unusable stops suspend their lines, and roads stay near the map

- **Status:** Accepted
- **Date:** 2026-12-31

## Context

`AddStop` checks where a stop goes, but later edits could leave one where it would be refused, such as on a railway built through it. Separately, a road point could be anywhere up to 10,000 km away, and the 3D renderer, which builds meshes along the whole of a road, could run out of memory.

## Options considered

- **Stops**
  - *Refuse the edit*: a stop with no line would block building roads and railways.
  - *Remove or move the stop*: loses what the user placed, and the line's order.
  - *Keep the stop and suspend the lines calling at it*, as for a line that has no way (0050): nothing is lost, and it comes back by itself.
- **How far off the map**
  - *Nowhere*: roads leading out of the map are reasonable, and saved maps may have them.
  - *A share of the map's size*: maps go up to 4,000 km across, so this bounds little.
  - *A fixed margin*: simple to explain.

## Decision

- Whether a stop can be used is worked out from the same rules that add one, whenever roads, land or stops change; nothing is stored. A line with such a stop is suspended with the reason, its vehicles are removed and passengers choose again. A new line can't be added along one. The stop itself stays.
- This covers stations too: a platform that no longer fits, or no pavement or footpath within reach.
- Road, footpath, tramway and railway points, and nodes, are limited to 1,000 m beyond the land's edges and 10,000 m above or below height 0, in commands (`World.AddNode`, `World.AddRoad`) and loaded maps alike. `RoadNetwork` itself doesn't check, as with the other rules.

## Consequences

- The simulator says which lines a command suspended or set running again, whatever the command.
- A saved map with an unusable stop loads, with its lines suspended. One with a road beyond the limit, which only an earlier version could save, is refused.
- Land more than 10,000 m high can't have roads.
