# 0022. Speed limits on road segments, and routing by travel time

- **Status:** Accepted
- **Date:** 2026-12-21

This was decided autonomously, during an experiment in which the owner was away and asked for sensible decisions to be taken without their input. Review it and supersede it if you disagree.

## Context

Routing ([0017](0017-routing-and-agents.md)) minimises length and agents move at a fixed speed, so every road is as good as any other of the same length. Cities have streets and fast roads. The TODO lists "per-kind road access and speed limits in routing cost" and agents avoiding each other (0017, 0019). Segments are immutable records that `AddRoad` replaces with new ones when it splits them ([0011](0011-roads-meet-at-crossings.md), [0016](0016-road-index-and-self-crossings.md)), so a limit stored on a segment has to survive the split. Another change is working on agents at the same time, so this one adds what routing needs and leaves wiring agents to it for afterwards.

## Options considered

- **Where a limit lives**
  - *A side table in `RoadNetwork`* (segment ID to limit): the segment stays as it was, but anyone holding a `RoadSegment`, such as the snapshot builder or `roads`, can't see the limit without asking.
  - *On `RoadSegment`*: visible wherever a segment is. A change replaces the stored record, since records are immutable, and everything else keys on the ID, so nothing else moves. It is an optional last constructor parameter, so existing code compiles unchanged.
- **Who is limited**
  - *Everyone*: people walking at 1.4 m/s would be held to 30 km/h as if it mattered, and a limit of 5 km/h would slow them.
  - *Vehicles only*: limits are traffic rules, and a limit above 5 km/h can't matter to a walker anyway. People ignore them.
- **Limit meaning "no limit set"**
  - *A default limit on every segment (say 50 km/h)*: every road looks limited, and it would be set in the road, not in the vehicle.
  - *`null`*: a vehicle goes at its own speed, which is `Agent.DefaultVehicleSpeed` (50 km/h) today.
- **How the cost is chosen**
  - *A separate method for time*: duplicates the search.
  - *A `RouteCost` value passed to `FindRoute`*: one search, the edge cost comes from the value. `RouteCost.Length` is the default, so existing calls don't change.
- **How to set limits in a map script, as segment IDs change when roads split**
  - *A `limit` command alone*: scripts would name segments by number, which breaks when a section is added or reordered, against [0013](0013-map-scripts.md).
  - *Also an option on `road`* (`limit=<km/h>`): the limit is set where the road is created, by position like everything else in the script. The `limit` command stays for changing a limit later.

## Decision

- **`RoadSegment.SpeedLimit`** is a `double?` in metres per second, `null` for none. `RoadNetwork.SetSpeedLimit(id, metresPerSecond)` sets or (with `null`) clears it and returns the segment. A limit that isn't finite and above zero throws `ArgumentOutOfRangeException` (an `ArgumentException`) and changes nothing, and an unknown segment throws `KeyNotFoundException`. `SpeedLimitOf(id)` reads it, and `SpeedOn(id, freeFlowSpeed)` gives the lower of a vehicle's speed and the limit. `SpeedLimits` converts between km/h and m/s.
- **Limits are for vehicles only.** People on foot aren't limited. There is no default road limit: `null` means the vehicle's own speed (`Agent.DefaultVehicleSpeed`, 50 km/h; walking is `Agent.DefaultPersonSpeed`, 1.4 m/s). A limit above a vehicle's speed doesn't speed it up.
- **Splitting passes the limit on.** Every piece of a split segment gets the segment's limit, including when a road crosses it more than once or crosses itself. The new road's own segments get no limit: it is set afterwards, or by `limit=` in the command.
- **Routing by cost.** `Router.FindRoute(roads, from, to, RouteCost cost)`. `RouteCost.Length` (the default, which is what `FindRoute(roads, from, to)` uses) minimises length as before. `RouteCost.TravelTime(freeFlowSpeed)` minimises seconds, where a segment takes `length / min(freeFlowSpeed, segment limit or freeFlowSpeed)`. Tie-breaks are the same, on the cost: costs within 1e-9 are equal, then the lowest previous node ID, then the lowest segment ID, so the result doesn't depend on the order segments were added.
- **What a route records.** `RouteStep` has an optional `Seconds` (`null` for a route found by length), and `Route.TravelSeconds` is their sum, or `null` if any step has none (a route with no steps takes 0 s). Validity ([0017](0017-routing-and-agents.md)) is unchanged: it is about segments still existing and joining the same nodes. A limit that changes later doesn't invalidate a route, only perhaps makes it no longer the quickest. Whoever cares reroutes.
- **Simulator.** `limit <segment> <km/h|none>` sets or clears a limit, from above 0 up to 500 km/h, and publishes only if it changed. `road <from> <to> [points…] limit=<km/h>` sets the limit on the new road's segments (not on roads it splits, which keep theirs). `roads` shows `, limit 30 km/h` on a limited segment. km/h is on the command line and m/s inside.
- **Starting map.** The downtown grid is 30 km/h and the long road over the hill 80 km/h, both with `limit=` on their `road` lines. A `## Speed limits` section adds an 80 km/h bypass south of downtown that is longer than the street beside it but quicker for a vehicle.
- **Not changed yet.** The snapshot and renderer don't carry or show limits. Agents and commuters still route by length and move at their own speed; the orchestrator wires them to `RouteCost.TravelTime` and the limits afterwards (done in [0023](0023-agents-use-speed-limits.md)).

## Consequences

- Routes can differ by what is minimised. The same two nodes give a different route by length and by time once a longer road is faster.
- A vehicle's speed on a segment is `min(own speed, limit)`, so agent movement has to apply `SpeedOn` per segment to match the route's times. Until it does, an agent's actual time can differ from `TravelSeconds`.
- Replacing the stored record on a limit change means a `RoadSegment` held earlier has the old limit. Always read the network.
- Time routing uses one speed per search, so vehicles of different speeds need a search each. Per-kind road access (no cars on footpaths) is still open.
- There is no road class (street, highway) with a default limit, and no limit per direction or per stretch (bridge, tunnel). If those come, `SpeedLimit` would become a property of a road class and an override.
