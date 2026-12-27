# 0044. Vehicles have a top speed, and choose again before setting off

- **Status:** Accepted
- **Date:** 2026-12-27

It amends the speeds of [0022](0022-speed-limits.md) and replanning in [0028](0028-replanning-split-roads-and-jams.md).

## Context

- A vehicle went at `min(own speed, limit)` and its own speed was 50 km/h, so limits above 50 did nothing.
- A vehicle still queued off the road, rerouting, kept the first segment of its route although it hadn't begun it, and could then make a U-turn at its end.

## Options considered

- **Separating the speeds**
  - *Raise every vehicle's speed and cap unsigned roads at 50*: vehicles given a faster speed of their own would change on unsigned maps.
  - *Two values: the speed on unsigned roads, and a top speed.*
- **Top speed**: 120 to 130 km/h, an ordinary motorway speed, or what a car can do (180 or more), which no street traffic model needs.

## Decision

- `Agent.Speed` is what a vehicle does on a road with no limit; `Agent.TopSpeed` is the most it does under one. A vehicle added without a speed has 50 and 130 km/h. One given a speed (or whose `Speed` is set) has that as both, as before.
- On a limited road it goes at `min(TopSpeed, limit)`. Routing by time uses the same (`RouteCost.TravelTime(top, unsigned)`), and so does a green wave with no speed given.
- A vehicle that isn't on the road yet (not stepped since it was sent, or waiting for a gap or its junction) has no road to finish. One standing in a lane behind another at a node with no junction counts as on it. Rerouting, a new limit, `Send` or a removed road further on give it a route from its start node, keeping how long it has waited.

## Consequences

- Unsigned maps behave as before. Limits from 50 to 130 km/h now speed vehicles up, which makes such roads more attractive to routing.
- Braking and look-ahead are worked out from the speed, so needed no change. At 130 km/h stopping takes about 190 m and 10 s, longer than the 3 s amber and 2 s all red. A vehicle that can't stop goes on holding the junction, so crossing traffic waits.
- Fuzz tests with default vehicles and limits up to 137 km/h, on links from a few metres to 150 m, show no crossing paths or missed reds. The braking harder than usual that remains is the known kind: merging behind a U-turn where there is no junction (0032), and a route changed just short of a node. Differences in speed may make it somewhat more common.
- People and vehicles given a speed of their own are unaffected by limits above it.
- Vehicles already on the road can still make U-turns when they reroute.
