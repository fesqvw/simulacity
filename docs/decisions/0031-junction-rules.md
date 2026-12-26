# 0031. Junction rules: taking turns, priority and traffic signals

- **Status:** Accepted
- **Date:** 2026-12-26

Decided without the owner, who asked not to be consulted. It replaces the "Intersections have no rules" point of [0021](0021-vehicle-collision-and-queueing.md) and, at junctions, the "nearer goes first" merging rule of [0024](0024-vehicle-order-and-merging.md).

## Context

Vehicles only saw each other within a lane, so crossing streams drove through each other and two vehicles arriving side by side could end up almost on top of one another. Cities need give way rules and traffic lights. The rules must stay deterministic, cheap with thousands of vehicles, and must not lock the network up. Each direction of a segment is its own lane, vehicles are points, and a tick is 1 s, in which a vehicle can jump right over a junction.

## Options considered

- **What a vehicle reserves**
  - *The whole junction, one vehicle at a time*: simple, but opposite straight-on traffic would take turns for no reason.
  - *Points or cells inside the junction*: precise, but needs junction geometry that the road model doesn't have.
  - *A movement (arm in, arm out), checked against the others' for crossing paths*: needs only the order of the arms round the node.
- **Time**
  - *Continuous arrival times within a tick*: more throughput, much more to get right.
  - *A tick at a time*: two crossing movements never pass a node in the same tick.
- **Priority**
  - *Priority set by hand on each junction*: flexible, but every map would need it.
  - *Worked out from speed limits and the road's shape*, with signals where more is wanted.
- **Gridlock**
  - *Let vehicles creep into the junction as before*: a queue then stands across it and stops the crossing road.
  - *Only enter with room to get out* ("don't block the box").

## Decision

- **Junction.** A node with three or more road ends. Nodes with one or two have no rules. A vehicle within `AgentOptions.JunctionRadius` (4 m) of the node, measured along its route, is in the junction; one that can't go waits there, 4 m short of the node.
- **Movements and conflicts.** Traffic keeps to the right. The arms are sorted by the direction they leave the node in; on a circle round the node each arm has its way out and then its way in. Two movements conflict if their chords cross or they leave by the same arm. Movements from the same arm never do (those vehicles follow one another). A U-turn, or a trip ending or starting at the node, conflicts with everything from other arms; vehicles setting off don't conflict with each other. So opposite straight-on traffic, right turns and opposing left turns flow together.
- **Taking a junction.** Before passing the stop line a vehicle must hold the junction for its movement. It gets it if no conflicting movement holds it, its light isn't red, and there is room to get all the way out the other side. It keeps it until it has gone 4 m past the node. Movements that held a junction at any time in a tick block conflicting ones for the whole tick.
- **Close junctions.** Where one junction's far side is inside the next one's box, there is nowhere to wait between them, so both are taken at once or neither.
- **Priority** among those that could reach a junction in the same tick: the faster road (speed limit, with none counting as 50 km/h); then a road that carries straight on (within 45 degrees, to one at least as fast) over one that ends or turns off; then straight on and right over left and U-turns; then vehicles setting off; then the nearer, then the lower ID. The order is part of the movement order of [0024](0024-vehicle-order-and-merging.md): a vehicle waits to move until those ahead of it in this order have.
- **Patience.** A vehicle kept out for `AgentOptions.JunctionPatienceSeconds` (10) goes before any priority, longest waiting first, and while it still can't go it keeps conflicting movements out (unless the road beyond it is standing still, when that would only spread the jam).
- **Setting off.** A vehicle that starts inside a junction's box isn't on the road until it has the junction. It queues behind nobody and nobody queues behind it. With speed 0 it never appears on the road.
- **Signals.** `signals <node> [green seconds|off]` (5 to 45, default 20). Arms about opposite each other (within 45 degrees) share a phase; any other arm has its own. Phases take turns from time 0 of the simulation, with 2 s all red between them, so the lights are a function of the simulated time. Red only holds vehicles coming in by an arm; within a phase the priority rules still apply. Where two junctions are taken at once only the first one's light counts. Signals belong to the node in `RoadNetwork`, and do nothing while it has fewer than three arms.
- **Jams** ([0028](0028-replanning-split-roads-and-jams.md)). Standing at a red light, or behind a vehicle that is, doesn't add to the time a vehicle has waited, though it doesn't reset it either, so a red never makes anyone give up and a jam that spans several greens still does. A vehicle holding a junction doesn't replan.
- **Showing it.** Each node in a snapshot may carry one light per arm (`RoadNodeSnapshot.Signals`). The console renderer draws a signalled node as `S`, with `g` or `x` on each road into it.

## Consequences

- Crossing paths are never in a junction together. The exception is a change made under the vehicles (a road added so that two of them are suddenly in a new junction, or one sent elsewhere while inside), when they simply carry on.
- A conflicting pair needs at least one tick each, so a junction passes much less than it did when vehicles drove through each other. A full tick is coarse, and the box and stop line are the same size on every road.
- Congested rings (roundabouts, small blocks) can still lock solid, as they could before; rerouting and giving up are what clear them. There is no roundabout priority for traffic already on the ring.
- No slip lanes, turn lanes, separate turning phases, signal offsets, signals that react to traffic or priority set by hand.
- People still ignore junctions and lights.
- A tick with 5000 vehicles took about 17 ms in a release build, against 10 ms before.
- For acceleration and braking: everything that limits a vehicle's move is applied in `Traffic.Move` (`AgentTechnique.Traffic.cs`). `TakeJunctions` cuts the move to the stop line all at once; a braking model has to see that stop line early enough to stop at it, and to decide on the junction before it is too close to stop.
