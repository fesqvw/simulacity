# 0024. Vehicles move after those they follow, and give way where lanes merge

- **Status:** Accepted
- **Date:** 2026-12-26

Decided without the owner, who asked not to be consulted. It replaces the "Order" and "Cross-lane staleness" points of [0021](0021-vehicle-collision-and-queueing.md); the rest of 0021 stands.

## Context

0021 moved vehicles in order of the distance left on their own segment. A follower about to cross a node therefore moved before a leader already past it, saw where the leader had been, and was slowed at every node. A vehicle entering a lane also looked only along its own route, so it could land closer than the minimum spacing in front of a vehicle waiting to enter from another road.

## Options considered

- **Order**
  - *Sort by position along the route*: there is no single such position across different routes.
  - *Move each vehicle after the one it follows*: exact, still linear apart from the sort.
- **Merging**
  - *Queue all feeders as one lane by distance to the node, however far away*: a parked vehicle on one road would hold up the others long before the junction.
  - *Only forbid landing just in front of a nearer vehicle*: local, and needs no junction model.

## Decision

- A vehicle moves only after the vehicle it is following has, including one in a lane further along its route. Otherwise the order is as in 0021.
- Vehicles can wait for each other in a circle (a full loop). One that is waiting for a vehicle in another lane then moves first and sees it where it was.
- Where lanes merge, the vehicle that started the step nearer the merging lane goes first (ties by ID). A vehicle behind it in that order may enter the lane only if it ends the step the minimum spacing clear in front of it. Otherwise it stops the spacing farther from the node than the other, even though they are on different roads.
- `Agent.IsBlocked` compares the distance moved with the distance the vehicle would have covered in the step with nothing in the way, through every speed limit on the way.

## Consequences

- A convoy with a legal gap is no longer slowed at nodes.
- A vehicle stopped within the spacing of a junction stops slower traffic from the other roads there; traffic able to get the spacing past it in one step still goes through.
- Vehicles that reach a junction side by side can still be closer than the spacing: the first goes, and the second waits until there is room.
- There are still no priority rules or conflict areas for crossing streams.
