# 0036. Vehicles slow for turns and brake before they arrive

- **Status:** Accepted
- **Date:** 2026-12-27

It replaces the "Arriving" point of [0032](0032-acceleration-braking-and-headway.md), and its "no slowing for bends or turns".

## Context

Vehicles turned corners at 50 km/h and vanished at their destination from any speed.

## Options considered

- **Turn speed**
  - *A speed per kind of movement (left, right, U)*: says nothing about bends, or angles in between.
  - *From the angle, at a comfortable sideways acceleration*: one rule for junctions, nodes and bends.
  - *From the fitted radius of the drawn curve*: would see smooth curves too, but needs road geometry that the model doesn't have.
- **Arriving**
  - *Brake to a stand at the node*: every vehicle for one place stands on the road, or in the junction, first.
  - *Brake to a slow turn-off speed*: what a car turning into a car park does.
- **Routing**: cost turns and arrivals, or leave the free-flow estimate.

## Decision

- **Corners.** A change of direction in plan of more than 15 degrees, at a node on the way (directions taken over 5 m, as for junctions) or at a point inside a road's shape, is a corner. Up to 15 degrees is straight on.
- **Speed.** A corner of angle θ is taken as an arc that leaves the roads 9 m from it, so its radius is `9 / tan(θ/2)`, at `AgentOptions.LateralAcceleration` (2.5 m/s²): `sqrt(2.5 * radius)`, and never below 3 m/s. Infinity switches it off.

  | Angle | 15° or less | 30° | 45° | 90° | 135° or more |
  |---|---|---|---|---|---|
  | km/h | not slowed | 33 | 27 | 17 | 11 |

  A right angle gets the 9 m radius of an ordinary street corner. 2.5 m/s² is brisk but ordinary driving, and matches the acceleration. 3 m/s is about what a car's tightest turning circle allows.
- **Braking and speeding up** work as for a lower limit (0032): the vehicle brakes at no more than `Deceleration` so that the step that takes it past the corner is no faster than the corner, then speeds up as usual. The speeds don't depend on the step length.
- **Arriving.** A vehicle brakes as if to stand at the end of its route, but to no less than 3 m/s, at which it turns off the road. The step that gets it there is at most 3.5 m/s, so it brakes no harder than usual with the 1 s tick.
- **Held up.** Braking for one's own corner or arrival is part of the speed on an empty road, so it isn't `IsBlocked` and doesn't count as waiting.
- **Routing** still uses free-flow time along the roads. A turn costs about 2 s at 50 km/h, which hasn't caused trouble.

## Consequences

- Trips take longer and junctions pass somewhat fewer vehicles, as they are held while vehicles go through slowly. In stress runs (grids, random roads, the starting map), mean trip times rose by 2% to 25%, the most on short, winding trips. Nothing locked up that didn't before.
- With ten times the starting map's commuters leaving within 30 to 60 s, trips given up rose from 14 to 38 of 5,280, mostly round the signalled junctions where many of them end. At the normal number none are given up.
- A place where many trips end slows the road into it: a 100 km/h lane feeding one node measured about 1,800 vehicles an hour, against 2,000 to 2,100 past it.
- A vehicle may reach the corner itself at up to one step's braking above the corner speed, as with lower limits.
- A smooth curve drawn with many points, each turning 15 degrees or less, isn't slowed for.
- With steps longer than 1 s a vehicle holds one speed for a whole step, so it goes slowly for longer after a corner, as it does after a lower limit. Steps shorter than 1 s make the stop from 3 m/s harder than 3.5 m/s².
- The renderer's own braking before an arrival (`AgentAnimator`, `AgentDrive`) is no longer needed and should be revisited.
