# 0039. Which lane vehicles drive in, and how they change lanes

- **Status:** Accepted
- **Date:** 2026-12-27

It builds on the lanes of [0037](0037-lanes.md) and the junction rules of [0038](0038-signal-phases-and-offsets.md), and amends the queues of [0021](0021-vehicle-collision-and-queueing.md) and the rings of [0034](0034-close-junctions-and-rings.md).

## Context

Roads have any number of lanes with turn arrows, but every vehicle drove in lane 0. Vehicles should get into the lane for their turn before the junction, and more lanes should carry more traffic.

## Options considered

- **Choosing a lane**
  - *When the route is planned*: stale as soon as roads or routes change.
  - *From the roads and the route each step*: nothing to keep up to date.
- **Changing lanes**
  - *Over several steps, in both lanes meanwhile*: smoother, but every queueing rule would have to know.
  - *At once, one lane a step*: a tick is 1 s, about what a change takes.
- **A vehicle that can't get into its lane**
  - *Stop and wait for a gap*: two that need each other's lane, or a full turn lane, can lock a road for good.
  - *Turn from where it is*: the junction rules already keep crossing paths apart.

## Decision

- **Queues are by lane.** Following, merging, claims and gaps work on the lane each vehicle means to use on every road ahead of it.
- **Planning.** On entering a road a vehicle takes a lane from which the turn at the next junction is allowed (`Junction.InLanes`), looking through nodes that aren't junctions, and of those the one nearest the lane the junction it comes through leads into. The plan is worked out from the roads, route and current lane, and is fixed once a junction is held.
- **Setting off**, it takes the allowed lane with the fewest vehicles.
- **Changing** is a pass of its own before the vehicles move, in order of the distance left and then ID. A change is instant, one lane a step. It needs no junction held, room left before the next one (the junction radius and a vehicle spacing or the braking distance), and neither the vehicle nor whoever is then behind it, including those about to come from the road before, braking at more than half the deceleration.
- **First those that must**, to get to a lane for their turn. **Then those that gain**: held up, with a clearly longer gap or shorter queue next door in a lane for the same turn, and not within 5 s of their last change.
- **Never stop for a change.** A vehicle still in the wrong lane turns from it, on that lane's light. `AgentTechnique.WrongLaneTurns` counts these.
- **Lanes running together** without a junction (a road loses lanes): a vehicle falls in behind those nearer the node in other lanes, ties by ID.
- **Lights and junctions** are asked about by lane: a lane only for turning left waits for the left-turn stage, and the lane-aware conflict rule of 0038 applies. A vehicle only stops short for one joining the same lane.
- **Rings** have room in proportion to the fewest lanes round them.

## Consequences

- With one lane each way behaviour is as before: seeded traces of 100 grids were identical.
- Two lanes carry about twice one, and four twice two (within 10% in the tests).
- On 10 by 10 grids with 2 and 3 lanes, wrong-lane turns happened only with 5,000 vehicles all setting off at once (up to about 100 of them), and none were left stuck.
- Vehicles side by side that need each other's lanes don't ease off to let each other in; both turn from the wrong lane.
- A change is a jump in the snapshot. Renderers have to smooth it.
- Where lanes run together, falling in can take the full deceleration, and very rarely a vehicle still stops harder than that.
- Lowering a road's lane count puts vehicles in the lanes left, where they may be closer than the spacing.
- Each step costs about 10% more on one-lane maps.
