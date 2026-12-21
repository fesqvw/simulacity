# 0018. Buildings take one cell, stay off water and roads, and are drawn as letters

- **Status:** Accepted
- **Date:** 2026-12-21

This was decided autonomously, during an experiment while the owner was away. The owner can overturn any part of it with a new decision.

## Context

The backlog's next feature is buildings: residential, industrial and commercial. A later phase will route people between homes and jobs, so a building needs to say how many people live or work in it, and how it connects to the road network.

Several questions were open:

- Where does a building stand, and how big is it? Roads are polylines in continuous space ([0009](0009-3d-world.md)), while land is a grid of cells.
- How do buildings and roads keep out of each other, given that bridges and tunnels are only worked out from height ([0012](0012-bridges-and-tunnels-from-height.md))?
- Is a building's connection to the road network stored?
- What do snapshots and the renderer need ([0010](0010-snapshot-contents.md), [0004](0004-console-front-end.md))?

## Options considered

- **Footprint**
  - *One grid cell*: it matches the land grid, so "is the ground here dry?" and "is there already a building?" are single lookups. Buildings are all the same size, which a larger map or Godot can refine.
  - *Free-standing shapes in continuous space*: more flexible, but it needs polygon overlap tests against roads and other buildings for every change.
  - *A rectangle of cells*: more flexible than one cell, but the rules and drawing are the same as for one cell with extra bookkeeping. It can be added later as a width and a height.
- **When a road is "on" a building**
  - *Any contact*: a road along a cell's edge would block it, and the starting map's roads all lie on cell edges, so buildings could never stand beside them.
  - *A road's plan polyline enters the cell's inside, at ground level*: roads can run along edges or touch corners, and bridges and tunnels pass over and under buildings, as they do over and under other roads ([0011](0011-roads-meet-at-crossings.md)).
- **Access to the roads**
  - *Store the connection on the building*: fast to read, but it goes stale as roads are added and removed, so something has to update it.
  - *Work it out when asked*: always matches the roads, at the cost of a search each time. Roads are few for now, and a cache can come later.
- **Drawing**
  - *A letter per type, coloured*: works without colour, like the other characters, and the colours match the height key's style ([0015](0015-height-as-colour.md)).
  - *Colour alone*: would clash with the height colours and fail in a terminal without them.

## Decision

- **A building stands on exactly one cell.** It has an ID (`b1`, `b2`…, never reused), a type (residential, commercial or industrial) and its cell. `World.Buildings` holds them, at most one per cell. Larger footprints can come later.
- **Capacity comes from the type**, and isn't stored: a residential building has 20 residents, a commercial one 10 jobs and an industrial one 15 jobs (`Building.Residents` and `Building.Jobs`). These are placeholders to tune once there's an economy.
- **Rules, kept by `World`:**
  - `World.AddBuilding(type, x, y)` refuses a cell outside the grid, a water cell, a cell that already has a building, and a cell with a road through it. `RemoveBuilding(id)` removes one.
  - A road is **through a cell** if its plan polyline enters the cell's inside (the cell pulled in by 1 cm, `RoadNetwork.SnapDistance`) on a stretch at ground level. Running along an edge or touching a corner doesn't count. Bridges and tunnels, worked out from height as in 0012, don't count either.
  - `World.AddRoad` refuses a road through a building. `World.SetLand` refuses water under a building, and `World.SetCornerElevation(s)` refuses a change that brings a bridge down to ground level inside a building's cell. Like the water rule in 0012, a refused change is reverted, and nothing changes.
  - Changing `World.Buildings`, `Land` or `Roads` directly skips these rules, as before.
- **Access is a query, not stored.** `World.AccessNodeOf(buildingId, maxDistance)` returns the nearest road node, measured in plan from the middle of the building's cell, or null if none is within `maxDistance`. Only nodes on the ground that have at least one road count: a node on a bridge or in a tunnel can't be reached from the street, and one with no road leads nowhere. Ties go to the lowest node ID. It uses only the road network's public members.
- **Snapshots get buildings.** This adds to what 0010 lists: `SimulationSnapshot.Buildings` is a list of `{ Id, Kind, X, Y }` (kind is residential, commercial or industrial; X and Y are the cell, counted from the south-west), sorted by ID. It is an init property rather than a constructor parameter, so existing code that builds snapshots still compiles, and a snapshot without it, such as one from an older simulator, reads as having no buildings. The format is still length-prefixed JSON.
- **Simulator commands**: `building <residential|commercial|industrial> <x> <y>`, `remove-building <b1>` and `buildings` (a list with each building's cell and capacity). Building IDs are written `b1`, with the letter optional, like nodes and segments.
- **The renderer** draws a building as `R`, `C` or `I` on every character whose middle is on its cell, or on one character if the cell is smaller. It has a key under the map in the same style as the height key, with colours (blue, purple, red) that don't clash with the height colours. Buildings are drawn over roads on the ground and tunnels, and under bridges and nodes. `H` turns the colours off with the height colours; the letters stay.
- **The starting map** gets a buildings section ([0013](0013-map-scripts.md)).

## Consequences

- Placing buildings and routing people to them is two steps: the building opens onto nodes that exist, so a building beside the middle of a long road has no access node until a node (a junction or a road end) is nearby. Routing may later want access to any point on a road, which would be a new query, not stored data.
- Every road change checks buildings, and building and elevation changes check roads. That scans all roads, which is fine for the starting map. The spatial index from 0011 can serve this too.
- A bridge can't be lowered to the ground, or the ground raised to a bridge, over a building. The player has to remove the building or keep the bridge clear of it.
- When a cell is smaller than a character, which is the default view of the starting map, a building next to a road can be drawn on the road's row, because both land in the same row of characters. Zooming in separates them.
- Single-cell buildings make a 10 m cell the smallest building. A finer grid or larger footprints would change `Building` and the checks, not the snapshot's shape much.
- Land type and buildings are independent: only `Ground` cells can hold buildings, and a future land type (park, forest) would need its own rule.
