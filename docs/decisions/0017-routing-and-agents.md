# 0017. Routing and agents: shortest paths, route validity and the tick

- **Status:** Accepted
- **Date:** 2026-12-21

This was decided autonomously, during an experiment in which the owner was away and asked for sensible decisions to be taken without their input. Review it and supersede it if you disagree.

## Context

[0008](0008-simulation-approach.md) says the world is shared, the simulation technique sits behind a minimal interface, and the agent-based technique comes first. The next step is entities that move through the road network, which needs four things: a way to find routes, a way to put an agent at a point along a segment, the agent model, and a tick length. Segments are replaced with new IDs when a road splits them ([0011](0011-roads-meet-at-crossings.md)) or can be removed, so anything that holds on to a route has to cope with that.

## Options considered

- **Routing**
  - *A\**: faster on big maps, but needs a heuristic that stays admissible with 3D lengths, and the graphs are small for now.
  - *Dijkstra by length*: simple, exact and deterministic. A\* can be added behind the same `Router.FindRoute` later.
- **Route validity when the roads change**
  - *Cache routes and invalidate them from the network*: needs hooks in `RoadNetwork`, which another change is rewriting.
  - *A route holds only IDs and is checked*: `Route.IsValidIn(roads)` looks each segment up. Nothing is cached, so nothing goes stale silently. A check per agent per tick costs a lookup per remaining step.
- **An agent whose road disappears**
  - *Throw or drop the agent*: loses state and surprises callers.
  - *Reroute from where it is, or stop*: the agent survives and ends somewhere sensible.
- **Where agents live**
  - *In `Simulation` or `World`*: ties every technique to agents, against 0008.
  - *In `AgentTechnique`*: only the agent-based technique has agents. `Simulation` offers `Agents`, `AddAgent` and `SendAgent` as conveniences that use it.
- **Tick length**
  - *Whatever the caller passes each time*: results would depend on how often the front end calls `Step`.
  - *A fixed constant*: the same commands always give the same city.

## Decision

- **Routing** (`Simulacity.Core.Routing`): `Router.FindRoute(roads, from, to)` runs Dijkstra over the road graph. Roads are bidirectional and an edge costs `RoadNetwork.LengthOf` (3D length along the shape). It returns a `Route` or `null` for no route (also for an unknown node); it never throws for that. From a node to itself is a route with no steps. It only uses the public API of `RoadNetwork` and keeps nothing between calls.
- **Deterministic ties**: nodes are settled in order of (distance, node ID). Among equally long ways into a node, the one arriving from the lowest node ID wins, then the lowest segment ID. Lengths within 1e-9 m count as equal. The result doesn't depend on the order segments were added.
- **`Route`** is an ordered list of `RouteStep(Segment, From, To, Length, Forward)` plus the total length. It stores IDs and the length it had, no geometry. **Rule:** a route is *valid* while every step's segment still exists and joins the same nodes (`IsValidIn`, `FirstInvalidStep`). A route that stops being valid is never repaired in place: a new one is found.
- **`Router.FindNearestNode(roads, position, maxDistance)`** finds the node nearest to a position in plan (height ignored), within a maximum distance, lowest ID on a tie. It scans every node until there is a spatial index (a TODO under 0011).
- **Polylines**: `Polyline.PointAt`, `HeadingAt` and `SampleAt` give the position (in 3D) and heading a distance along a polyline, measured in 3D like `Polyline.Length`, clamped to the ends, and optionally walking the polyline backwards. Heading is in radians counter-clockwise from east, in (-π, π]. At a vertex the heading is the piece that starts there.
- **Agents** (`Simulacity.Core.Agents`): `AgentId`, `AgentKind` (`Person`, `Vehicle`), `AgentState` (`Idle`, `Travelling`, `Arrived`) and `Agent` (route, step, distance on the step, speed in m/s, position, heading). Default speeds are 1.4 m/s for a person and 50 km/h for a vehicle. Agents don't see each other yet: they pass through one another. (Vehicles queue since [0021](0021-vehicle-collision-and-queueing.md); people still pass through one another.)
- **`ISimulationTechnique`** has one method, `Step(World world, double deltaSeconds)`, and nothing else. `Simulation` owns one technique, calls it on every tick and uses `AgentTechnique` unless it is given another. `new Simulation(world)` works as before.
- **Tick length**: `Simulation.TickSeconds` is a constant 1 s. One `Step()` is one second of simulated time.
- **`AgentTechnique`** moves agents in ID order. Each step an agent travels `speed × deltaSeconds`, carrying leftover distance from one segment into the next within the same step, and arrives (state `Arrived`, at the destination node) if it runs out of route. Distance beyond the end is discarded. Nothing is random.
- **Sending**: `Send` starts an idle or arrived agent from its node. An agent already travelling finishes its current segment, then carries on to the new destination. If there is no route, `Send` returns `false` and the agent keeps doing what it was doing.
- **When the road changes under an agent**, checked at the start of each step:
  - A *later* segment of its route is gone: it finishes its current segment, then reroutes to the same destination from the node at its end. If there's no way, it stops (`Idle`) at the end of the current segment.
  - Its *current* segment is gone (removed, or replaced by a split): it is moved to the nearer end of that segment (the start if equally near) and reroutes from there. If there's no way, it idles there. If neither end node still exists it idles where it was, off the network (`Node` is `null`); `Send` then starts it from the nearest node.

## Consequences

- Routing and agent movement can be tested without any renderer, transport or Godot.
- The snap to the nearer end means an agent can jump when its road is rebuilt under it. A smarter rule (staying on the split piece it is on) needs to know which new segments replaced the old one, which `RoadAddition` reports but `RoadNetwork` doesn't keep. Revisit if the jump shows.
- Validating the rest of the route every tick costs one lookup per remaining step per agent. If it shows up in profiles, a change counter on the network would let agents skip it.
- `FindNearestNode` and Dijkstra scan and allocate per call. Fine for the starter maps; an imported city needs a spatial index and likely A* or contraction hierarchies.
- Roads are bidirectional and have no speed limit (added by [0022](0022-speed-limits.md)), capacity or kind restrictions yet (people on foot versus cars). Those will change the edge cost, and `AgentKind` is where the restriction would come from.
- Nothing yet sends agents' positions to the renderer. The simulator, snapshot and renderer wiring is a later step (done in [0019](0019-agents-in-snapshot-and-commands.md)).
