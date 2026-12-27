# 0037. Roads have any number of lanes, with turn arrows

- **Status:** Accepted
- **Date:** 2026-12-27

## Context

Every road had one lane each way. Preselection for turning needs several lanes, each saying where it leads, and the owner wants no limit on how many. This first step adds them to the world, the commands and the snapshot; how vehicles drive doesn't change yet.

## Options considered

- **A fixed maximum (such as 4 lanes)**: simpler to draw and store, but the owner asked for any number.
- **One segment per lane**: routing and junctions would need no new idea, but crossings, limits and removal would have to treat the lanes of a street as one anyway.
- **Lane counts on the segment**: one road stays one segment with one polyline.

## Decision

- A segment has `LanesForward` and `LanesBackward`, each 1 or more, default 1, with no upper limit. Splitting keeps them on every piece.
- The polyline stays the divider between the two directions. Traffic keeps to the right, and lane 0 is the leftmost lane of its direction, next to the divider. A lane is 3.25 m wide.
- A direction with two or more lanes takes its whole width (lanes × 3.25 m, without shoulders or kerbs) beside the polyline, and that mustn't reach into a building's cell at ground level. Adding a building or a road, widening a road, or changing the terrain so that it would, is refused. A direction with one lane counts as before: only the centre line matters, so buildings stay right beside ordinary roads.
- Each lane has turn arrows (left, through, right) for the junction it leads to. They are stored per end of a segment, or left unset and worked out from the roads there. A split keeps set arrows at the road's two outer ends; changing a direction's number of lanes, or removing the road, drops them.
- Automatic arrows: one lane has all three. With more, the leftmost is left only if there is a left exit and somewhere else to go, the rightmost is through and right, and those between are through. With no through exit the lanes are split between left and right, left getting the odd one. An arrow is only painted where there is an exit for it. Exits are classed with the 45 degree tolerance of decision 0031. A U-turn counts as left but doesn't by itself make a left-turn lane. At a node that isn't a junction every lane has all arrows.
- Signals store a left-turn time (0, or 3 to 20 s) and an offset in time. Neither changes the lights yet.
- The snapshot carries lane counts, resolved arrows, the lane of each vehicle and of its next road, and a light per lane, all with defaults so older data still reads.

## Consequences

- Junction rules, driving and the renderers can be built on lane counts, arrows and `Agent.Lane` separately. Until then vehicles all drive in lane 0 and every lane of an arm shows the same light.
- A U-turn may have no lane with a left arrow; it is then made from lane 0.
- Arrows set by hand needn't match the exits. A turn no lane has an arrow for is made from the lane nearest its side.
- Snapshots, and the memory to build them, grow with the number of lanes, so a huge number can be more than can be sent.
- The width check ignores the small gap where two separate segments meet at an angle, and doesn't keep wide roads back from water or each other.
