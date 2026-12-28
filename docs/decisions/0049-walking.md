# 0049. Walking: pavements, footpaths and crossings where vehicles give way

- **Status:** Accepted
- **Date:** 2026-12-28

Decided without the owner, who asked not to be consulted. When built it replaces the "People" points of [0021](0021-vehicle-collision-and-queueing.md) and [0031](0031-junction-rules.md), amends the stop distance of [0040](0040-stop-lines-at-wide-junctions.md) and the day length and car-only commuting of [0020](0020-commuters.md). The build plan is [research/public-transport.md](../research/public-transport.md).

## Context

The owner asked for walking to be more complete. Today a person is a point on the road's centre line who takes the same route as a vehicle, ignores junctions and lights, and can't have a path of their own. Commuters always drive.

## Options considered

- **Where people walk**
  - *The road graph, with a side of the road kept on the agent*: little new code, but every corner and crossing becomes a special case in the movement code.
  - *A walk graph worked out from the roads* (pavements, corners, crossings, footpaths), as junctions and rings are: routing and movement follow plain polylines. Nothing new is stored but footpaths and crossings.
  - *A walk graph drawn by hand*: every map would need it.
- **Footpaths**
  - *A separate network*: repeats splitting, crossing, heights, bridges and the spatial index.
  - *Road segments of another kind*: all of that comes free, but everything meant for vehicles must skip them.
- **Who yields**
  - *People wait for a gap everywhere*: simple, but they can wait for ever and vehicles never give way.
  - *Vehicles always stop for people*: a steady stream of people locks the road.
  - *People have priority at unsignalled crossings, in turns with vehicles; signals share the time.*
- **The stop line**
  - *Leave it 4 m from the node*: the crossing would lie on the crossing road, and waiting vehicles on the crossing.
  - *Move it back behind the crossing where the road is long enough.*
- **Time**: at a 24-minute day an hour lasts 60 s, so a 500 m walk (6 minutes) takes 6 hours of the city's day.

## Decision

- **Kinds of road.** `RoadSegment.Kind` is `Road` (the default) or `Footpath`; the kind gives which modes may use it. Vehicles never route over a footpath, and only road arms make a vehicle junction, ring or corner.
- **Pavements** are part of a road: both sides by default, or `none`, `left` or `right`. They are 2 m wide, outside the kerb. Like a one-lane road's width they claim no land.
- **Walk graph.** Worked out from the roads: pavement along each side, a corner between neighbouring arms, a crossing over each road arm of a junction, footpaths along their centre line. People cross only at junctions, at marked crossings and round dead ends. A footpath that meets a road makes a crossing there.
- **Crossings** are signalled or not. At a signalled junction people cross an arm while its own traffic has red. A marked crossing away from a junction can be a zebra or a push-button signal (`crossing`).
- **Priority.** At a zebra or an unsignalled junction a person steps on when every approaching vehicle can still stop. Vehicles stop for people on a crossing, turning ones included. After vehicles have waited 10 s for a crossing no one else steps on until they have gone.
- **People never wait for a standing vehicle**, only for moving ones and ones too close to stop. So no circle of waiting can include a person on a crossing: they always finish, and crossings can't gridlock.
- **Waiting for people** counts like waiting at a red light: it never makes a vehicle give up.
- **Stop lines** move back to clear the crossing (about 7 m from the node where one-lane roads cross), but only where the road keeps 45 m to queue on. This is kept only if the jam measurements in the plan hold; otherwise the line stays and the crossing is drawn at the junction's mouth.
- **Speed** is 1.4 m/s; commuters vary from 1.2 to 1.6 m/s by ID. People don't get in each other's way.
- **Choosing to walk.** A commuter walks if that costs less than driving: walking time against driving time plus 200 s for the car, and no walk over 1,200 m if a car is to be had. That makes trips under about 340 m walks.
- **Day length** for commuters becomes 7,200 s (an hour is 5 minutes), and the clock starts at 06:45.

## Consequences

- People are drawn beside the road because that is where the simulation has them.
- Junctions pass somewhat fewer vehicles: longer boxes, and turners wait for people.
- Person agents' positions and trip lengths change, so tests of them change.
- A day takes five times as long to watch at the same speed, and rush hour traffic is a fifth as dense. Tests and maps that relied on the old day set it themselves.
- No crossing in the middle of a block without one marked, no jaywalking, no crowding, no one-way or shared-space streets.
