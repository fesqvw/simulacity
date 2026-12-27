# 0045. Trips start and end on the road outside a building

- **Status:** Accepted
- **Date:** 2026-12-27

It amends the access of [0018](0018-buildings.md) and [0020](0020-commuters.md), and adds to the snapshot of [0035](0035-next-leg-in-snapshot.md).

## Context

Commuters appeared and vanished at the road node nearest their building, usually a junction.

## Options considered

- **Where**
  - *Split the road at each building*: routing and driving need no change, but every building adds a node that splits queues and junction approaches, and the split stays after the building goes.
  - *A point on a segment (segment and offset)*, leaving the road network alone.
- **Route**
  - *Give the last step a shorter length*: steps are measured from the segment's start everywhere (queue order, gaps), so vehicles on the same road would disagree.
  - *Whole steps, with the agent knowing where on the first and last it starts and stops.*
- **Pulling out**
  - *Appear in the lane once it is empty there*: vehicles behind could be forced to brake hard.
  - *Wait off the road until nobody would have to brake harder than is comfortable.*

## Decision

- `World.AccessPointOf(building, distance)` is the nearest point, in plan from the middle of the cell, of a road on the ground. It keeps a vehicle and its gap (6.5 m) clear of each end of the segment, and beyond a junction's stop line. It is worked out when asked, like `AccessNodeOf`, which stays. Commuters and their assignment use it, with road distance measured from door to door.
- `RoadPoint` is a segment and an offset. `AgentTechnique.AddAgent` and `Send` take one as well as a node; node-to-node trips are unchanged. A route is whole segments; `Agent.Goal` says where on the last one it ends. It follows the pieces if the road is split.
- A vehicle sent from a point is **pulling out** (`Agent.IsPullingOut`): it is not on the road, holds nothing and is in nobody's way. It gets on in the first step where its lane (one its next turn can be made from, kerb side first) has the spacing clear ahead, everyone coming can follow it braking comfortably, and no ring it would join is full. From then it is a vehicle like any other.
- After the junction patience (10 s) it asks for room: those that can still stop wait short of it.
- It chooses its route again, either way along the road, as others not yet set off do ([0044](0044-top-speed-and-setting-off-again.md)). It gives up only after the long wait of [0043](0043-easing-jams-at-wide-junctions.md).
- On arrival it brakes as at the end of any route and leaves the road at the point.
- The snapshot adds `OnRoad.IsPullingOut` and `EndDistance` (on the current leg, or on `Next`). The 3D renderer draws one waiting on the verge beside its place, and pulls an arriving one over where its trip ends.

## Consequences

- Either direction will do at both ends: a driveway may be left or entered across the road. Oncoming traffic, and the lanes crossed to reach an inner lane, are not looked at, and vehicles don't stop in the road to turn in.
- A segment shorter than twice the clearance (about 21 m, more at junctions) has no access, and a building may open onto the next road.
- Trips are a little longer and more homes and jobs are connected (more are within reach of a road than of a node). One day, three days run, default 10 residents an agent: starter map 20 commuters (was 16), mean trip 58 s (44); city map 156 (152), 199 s (185). Nobody gave up, braked hard or ran closer than the spacing.
- **Heavy overload is worse.** With 3 residents an agent on the city map 5 of 2,453 trips were given up (none before), with one agent for every resident about 330 (62), nearly all still waiting outside the building: a driveway has no turn at a junction, and no way into a standing queue. The arrivals in three days fall by a fifth at that load.
- Commuters who share a building leave from the same point one after another.
