# 0023. Vehicles obey speed limits and route by travel time

- **Status:** Accepted
- **Date:** 2026-12-21

Decided autonomously during an experiment while the owner was away.

## Context

[0022](0022-speed-limits.md) added speed limits to segments and a travel-time route cost, but left agents untouched: they moved at their own speed and routed by length. [0021](0021-vehicle-collision-and-queueing.md) made vehicles queue, and left a single method, `AgentTechnique.DesiredSpeed`, as the place that decides how fast an agent wants to go.

## Options considered

- **Leave agents as they were**: simplest, but limits would only show in the `roads` listing and change nothing.
- **Apply limits to everyone**: simple, but 0022 says limits are for vehicles only, and people walk on pavements.
- **Vehicles obey limits and route by time; people don't**: matches 0022.

## Decision

- A vehicle's desired speed on a step is the lower of its own speed and the segment's limit (`RoadNetwork.SpeedOn`). A person's is always their own speed.
- A vehicle is routed by travel time at its own speed (`RouteCost.TravelTime`), so it may take a longer road with a higher limit. A person is routed by length.
- This applies wherever `AgentTechnique` finds a route: `Send`, rerouting after a road change, and commuters (which send their agents through `Send`).
- Limits are read when a vehicle moves, not stored on its route, so changing a limit takes effect on the next tick without invalidating routes. A route found before the change may no longer be the quickest.

## Consequences

- The starting map's 30 km/h downtown makes vehicles there slower than before, and the 80 km/h bypass can beat the shorter street.
- Vehicles don't re-plan when a limit changes mid-trip, only when their route breaks.
- A queue discharges at the segment's limit, which is what the limit is for.
