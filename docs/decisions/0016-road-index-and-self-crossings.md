# 0016. A spatial index for roads, roads that cross themselves, and nodes in the same place

- **Status:** Accepted
- **Date:** 2026-12-21

This was decided autonomously by Claude during an experiment, while the owner was away. It extends [0011](0011-roads-meet-at-crossings.md) and doesn't change it: everything 0011 says still holds, apart from the three things it listed as not handled yet.

## Context

[0011](0011-roads-meet-at-crossings.md) left three things open:

- Every new road was checked against every segment in the map, so adding a road got slower the bigger the map was.
- A road that crosses itself (a polyline whose own pieces cross at the same height) wasn't looked at. Its pieces were never joined, so the graph came out disconnected there.
- Two different nodes in the same place weren't handled. When a road met another road at two nodes that were in the same place, the meeting was silently skipped, and the roads stayed unconnected.

## Options considered

- **Spatial index**
  - *A bounding-box tree (BVH)*: adapts to uneven maps, but it needs rebalancing as segments are added and removed, which happens on every split.
  - *A uniform grid of cells*: simple, and adding or removing a segment only touches its own cells. It copes less well with very uneven density, which a city map doesn't have much of at this scale.
- **A road that crosses itself**
  - *Refuse it*: simple, but a loop-the-loop or a "6" shaped road is something a player may draw on purpose.
  - *Split it at the crossing*, with a node there, like a crossing with any other road: the graph stays connected, and no new rule is needed.
- **Two nodes in the same place**
  - *Merge them*: the road network would have to remove a node it didn't create, change the ends of segments that already exist (and so give them new IDs) and move one node up to 1 m in height. Any ID the caller holds for the removed node would stop working. The simulator's commands take node IDs from the player, so that's likely to surprise.
  - *Join them with a zero-length segment*: keeps both IDs, but zero-length segments would be a special case for everything that follows, such as routing.
  - *Refuse the road, and name the node to use instead*: nothing is changed, the caller decides, and it needs no new operation. The simulator already finds an existing node when a road end is given as a point (`TryFindNode`).

## Decision

**A spatial index.** `RoadNetwork` keeps a uniform grid of cells over the plan, 32 m a side. Each straight piece of each segment's polyline is registered in the cells its bounding box touches, grown by a margin of 4 cm (more than the snap distance). Long diagonal pieces are cut in halves until each part covers only a few cells. Anything too large or too far out for the grid is kept in a list that every query returns.

- `AddRoad` asks the grid for the segments near the new road, then tests those exactly as before, in segment ID order. The grid only narrows down candidates, so **the result is the same as testing every segment**. That is checked by a test that builds the same random roads with and without the index and compares the two networks.
- The grid is kept up to date by `AddSegment`, `RemoveSegment` and so by splits.
- Nodes have a grid too (1 m cells), so `TryFindNode` no longer scans every node.
- A segment's polyline and its plan distances are worked out once, when it is added. Segments never change and nodes never move, so they stay valid. `PolylineOf` returns the kept polyline.
- The cell size is a constant for now. It can be tuned, or a different structure used, without changing results.

**A road that crosses itself** is split where its own pieces meet, as if the other piece were another road.

- Two pieces of the road that aren't neighbours **meet** if they cross or touch in plan, and their heights there are within the same 1 m tolerance (`MeetingHeightTolerance`) as for other roads. Touching within the snap distance counts. A road that passes over itself on a bridge doesn't meet itself.
- Where they meet, one node is used. It's a new node halfway between the two heights, unless the meeting is at an end of the road or at a node another road already has there, in which case that node is used. If the self-crossing is also a crossing with another road, they share the node.
- Neighbouring pieces share a bend, which isn't a meeting. Neighbouring pieces that fold back along each other at the same height are **refused** as an overlap, like two roads lying along each other (0011). A road that lies along a later stretch of itself is refused the same way.
- The stretch of road between the two visits to the node is a loop. **No segment starts and ends at the same node**, so the loop is cut halfway round, by plan distance, at one more node. A figure of eight becomes four segments, and two nodes are added: the crossing and the halfway point.
- A road whose end lies on its own earlier stretch, or that passes through its own start, is split the same way, using its own end or start node as the junction.

**Two different nodes in the same place** are **refused**. If `AddRoad` would join two different nodes that are within the snap distance of each other in plan, and within the meeting height tolerance in height, it throws an `ArgumentException` that names both nodes, and nothing is changed. That includes a road whose own two ends are in the same place. The caller should use one node for both. `TryFindNode` finds the existing one by position. Nodes at the same place but more than the height tolerance apart, such as one on a bridge, don't clash.

- All refusals are decided before the graph is changed.
- There is no `MergeNodes`. It can be added if a need comes up that refusing doesn't cover.

## Consequences

- Adding a road costs time in proportion to the roads near it, not the size of the map. A map with thousands of segments is fine. Only dense areas with many pieces in the same cell cost more.
- `RoadNetwork`'s public API is the same. `AddRoad` can now return more segments and nodes (loop pieces and a halfway node), and it can throw in one more case. `RoadAddition` is unchanged.
- The graph never contains a segment whose two ends are the same node, which keeps routing simpler.
- A halfway node on a loop is a node nobody asked for. It isn't a junction, just a degree-two node.
- Two nodes added at the same place with `AddNode` can't be joined by a road. The `node` command could refuse to add a node where one is already, and a later change can add that. (Done: the `node` command now refuses it.)
- The 0011 consequence "Adding a road costs time proportional to the number of segment pieces in the map" no longer holds, and neither does "two different nodes at the same place (they aren't merged)" or "a road that crosses itself". Splitting spline segments (0009) is still open.
- `Simulacity.Core` lets `Simulacity.Tests` see its internals, so tests can build a network without the index and compare.
- The same grid can serve land and height checks on roads later (0012).
