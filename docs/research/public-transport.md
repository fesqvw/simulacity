# Walking and public transport: build plan

Written 2026-12-28 against commit `0b2f980`. Decisions: [0049](../decisions/0049-walking.md) (walking), [0050](../decisions/0050-public-transport.md) (public transport), [0051](../decisions/0051-rail.md) (rail). Figures marked "start" are first values to tune, not measurements.

## Before starting

- **Turn geometry (decision 0048, in progress elsewhere)** changes junctions, probably `Junction.cs`, `AgentTechnique.Traffic.cs`, `AgentTechnique.Corners.cs` and the renderers. **Start stage 1 after it is merged**, and re-read those files. If turns get their own curve and length, crossings must lie outside the curve (between it and the stop line), and pull-outs, gates and `JunctionHold` distances may be measured differently.
- Line numbers and method names below are those of `0b2f980`.
- Every stage adds its section to `maps/starter.txt` (every command must succeed, `StarterMapTests`), README commands, and tests. Build and test must pass at the end of each task.

## Stages

| Stage | Usable result | Needs |
|---|---|---|
| 1a | Footpaths and pavement options; vehicles ignore footpaths | 0048 merged |
| 1b | People walk on pavements and footpaths, drawn beside the road | 1a |
| 1c | Crossings: zebra and signalled, vehicles give way | 1b |
| 1d | Commuters walk short trips | 1b (1c first if possible) |
| 2a | Vehicles of different lengths | - |
| 2b | Bus stops and lines; buses run empty | 2a |
| 2c | Passengers walk, wait, ride and change (`send` a person) | 1c, 2b |
| 2d | Commuters choose car, walk or bus | 1d, 2c |
| 3a | Trams | 2 |
| 3b | Trains | 2 (3a for halting is not needed) |
| 3c | Subway | 3b |

## Shared-file rule for parallel work

`CommandInterpreter.cs`, `SnapshotBuilder.cs`, `SimulationSnapshot.cs` and `AgentTechnique.Traffic.cs` are each owned by **one task at a time**. The first task of a stage (the "contract task") makes `CommandInterpreter` and `SnapshotBuilder` partial, adds the dispatch lines and help text, adds every new snapshot type and field with defaults, and adds empty Core interfaces. Later tasks then only fill their own new files.

---

## Stage 1: walking

### Data model

```csharp
// Roads/RoadElements.cs
enum RoadKind { Road, Footpath }                       // later Tramway, Rail
[Flags] enum Pavements { None = 0, Left = 1, Right = 2, Both = 3 }   // seen from the start node
[Flags] enum TravelModes { None = 0, Foot = 1, Car = 2, Bus = 4 }    // later Tram, Train
record RoadSegment(..., RoadKind Kind = Road, Pavements Pavements = Both)  // Access derived from Kind
// Roads/Crossing.cs, stored per node in RoadNetwork like signals
record Crossing(CrossingKind Kind);                    // Zebra, Signalled
```

- A footpath has `LanesForward = LanesBackward = 1`, ignored; `limit`, `lanes`, `turnlanes` refuse it.
- Splitting keeps `Kind` and `Pavements`. `AddRoad` joins footpaths and roads by the usual rules (0011); a road may cross water only as now (0012), footpaths too.
- Building rules: a footpath may not run through a building's cell at ground level. Pavements are not checked.
- **Audit every use of `SegmentsAt` and `Segments`**; add `RoadNetwork.SegmentsAt(node, TravelModes)`. Places at `0b2f980`: `Junction.At` (arm count and arms, the main trap), `Junction` line 397 (setbacks), `Router`, `RoadDistances` (`CommuterAssignment`), `BuildingRules.NearestAccessNode` and `NearestAccessPoint`, `AgentTechnique.Rings`, `AgentTechnique.Lanes` (dead-end turn), `Corners`, `Router.FindNearestNode` callers (a stranded car must not snap to a footpath-only node), `CommandInterpreter` turnlanes, `SnapshotBuilder`.

Walk graph, in a new folder `Core/Walking`, built from `RoadNetwork` and cached by its `Version` (as `Rings` is):

```csharp
enum WalkEdgeKind { Pavement, Corner, Crossing, Footpath }
record WalkEdge(int Id, int From, int To, WalkEdgeKind Kind, IReadOnlyList<Point3> Path, double Length,
                SegmentId Segment, Side Side, NodeId? Crossing, JunctionArm? Arm);
class WalkNetwork { nodes, edges, adjacency; WalkPoint Nearest(Point3, maxDistance); }
record struct WalkPoint(SegmentId Segment, Side Side, double Offset);   // Side: Left, Right, Centre
```

Geometry rules:

- Pavement middle: `lanes × 3.25 + 1.95` m from the centre line, `lanes` being that side's (5.2 m for one lane: shoulder 0.5, kerb 0.45, half of 2 m).
- At a node, arms are sorted by bearing. Between each neighbouring pair is a **corner**, where the two facing pavements' offset lines meet (limit the distance from the node to 40 m, as `Junction` does; for two nearly parallel arms join them with a short edge). Pavements are trimmed to the corners.
- A **crossing** of arm *i* joins corner (i−1, i) to corner (i, i+1), square across the road, at distance `c` = the larger pavement offset of its two neighbours (at least 2 m) from the node. Length = road width. It exists where the node is a vehicle junction, has a `Crossing`, or has a footpath arm.
- At a dead end the two pavements join round the end. At a plain two-road node with no crossing, the sides don't join.
- A side without pavement has no edge; its corner still passes round it.
- A footpath arm joins the corner of the sector it lies in (no crossing needed to reach that side).

### Commands

```
footpath <from> <to> [x,y[,z]]…        like road, Kind = Footpath
road … [pavements=none|left|right|both]
pavements <segment> <none|left|right|both>
crossing <x,y>|<node> [zebra|signals|off]    a point on a road splits it there
roads                                   also lists kind, pavements, crossings
```

### Walking and routing

- `Core/Walking/WalkRouter`: Dijkstra over the walk graph, cost in metres plus a penalty for crossings (zebra 7 m, signalled: a quarter of the cycle × 1.4 m/s), ties by node then edge ID as `Router` does. Start and end may be `WalkPoint`s part way along an edge.
- `Agent` gets `WalkRoute? Walk` (list of `(edge, forward)`), `WalkStep`, `DistanceOnWalk`, `IsAtKerb`. `Agent.Route` is for vehicles only. `Send` keeps its signatures: for a `Person`, a node means the walk node nearest the road node, a `RoadPoint` means the pavement on its `OnLeft` side.
- New partial `AgentTechnique.Walking.cs` moves people; `Position` and `Heading` come from the edge path, so both renderers show people beside the road with no renderer logic. People keep accumulating no `WaitingSeconds` and never give up.
- Roads changed under a walker: rebuild, take the nearest walk point, route again; no way: `Idle` there.

### Crossing rules

State, in the technique (not the world): for each crossed arm `(node, segment, atStart)`, the people on it, those at its kerbs and how long they and vehicles have waited.

Step order each tick: **people first, then vehicles** (people already move first in `Step`).

A person at a kerb steps on when all of:

1. Signalled: the walk light shows and the time left is at least length/speed (always allowed in the first 3 s).
2. No vehicle holding the node, with this arm in its movement, is moving.
3. No vehicle within reach of the crossing is too fast to stop short of it (`Driving.BrakingDistance(velocity) > distance`). Build a per-tick index of vehicles by (segment, direction) from the agents, including those about to come through the node before (as `_approaching` does).
4. Unsignalled: no vehicle has waited 10 s or more for this arm.

Standing vehicles never stop a person.

Vehicles (all in `Traffic`):

- A gate (`FindGates`) whose in or out arm has someone on its crossing is treated as `Red`: not in `Want`, `HeldByRed` set, no patience claim.
- One already holding the junction (or past the stop line) stops short of the out arm's crossing while someone is on it: cap `travel` in `Move`.
- A marked crossing at a node with no junction becomes a gate with a null junction, stop distance 2 m.
- A person who has waited 15 s at a zebra: vehicles that can still stop treat it as occupied.
- A turning vehicle yields the same way, since the rule looks at its arms.

Signals:

- At a signalled junction, the walk light for arm X shows during the **straight-on stage** of a phase other than X's (not left-turn stages, not amber or all red). `Junction.IsWalk(arm, signal, seconds)`. With one phase only (an odd shape), add none and treat the arm as a zebra.
- A push-button crossing away from a junction: vehicles green; once someone waits and green has run 20 s: amber 3 s, red and walk for `length/1.4 + 2` s, all red 1 s. State in the technique; its light goes in the snapshot as node signals do.

**Why it can't gridlock:** a person on a crossing walks at a fixed speed with nothing in the way, so leaves in bounded time. People wait only for moving vehicles or those unable to stop, never for standing ones. So no cycle of waiting includes a person who is crossing, and the alternation (rule 4, and 15 s for people) bounds starvation both ways. A test must assert: no give-ups caused on a grid with heavy foot traffic that had none without it.

**Stop lines.** `Junction.StopDistance` at a junction with crossings becomes at least `c + 1.75` m (7 m for one-lane roads), where the road keeps `QueueRoom` (45 m) to queue on, as in 0040; `StopAtStart`/`StopAtEnd` in the snapshot already carry it. A hold must still be let go `JunctionRadius` past the node (0043). **Acceptance:** on the 0043 jam grids, given-up trips rise by no more than 0.5 points and completed trips fall by no more than 10%, with no people; the driving fuzz tests still show no hard stops. If not, leave stop lines alone and put `c` inside the box.

### Commuters (1d)

- `CommuterOptions`: `Modes` (default Walk|Car; tests of car traffic set Car), `CarOverheadSeconds` 200, `MaxWalkDistance` 1200, `CarOwnership` 1.0 (0.7 from 2d), `DayLengthSeconds` 7200, `StartHour` 6.75. Walking speed by ID: `1.2 + 0.4 × frac(id × 0.618…)`.
- New `Demand/ModeChoice.cs`: car = driving time (free flow) + overhead; walk = distance / 1.4; least wins, car on a tie. Without a car, walk whatever the length.
- `CommuterAssignment` pairs homes and jobs by the shorter of road and walk distance; a building needs a road or a footpath within reach (`World.AccessPointOf(building, distance, modes)`; on foot the point needs only 2 m clearance from nodes and may be on a footpath).
- `commuters` also shows how many walk and drive.

### Snapshot

All additions are init properties with defaults (as 0029 did):

- `RoadSegmentSnapshot.Kind`, `.Pavements`.
- `RoadNodeSnapshot.Crossings`: list of `(Segment, AtStart, Kind, Walk, Distance)`; `Distance` from the node so renderers don't work it out.
- `AgentSnapshot.OnWalk`: `Ahead` (up to 15 m of path from the position, for animation between frames) and `IsWaiting`. `OnRoad` is null for people.
- `RevisionsSnapshot.Roads` already covers kind, pavement and crossing changes if `RoadNetwork.Version` does.

### Renderers

- Console: footpath `,`; a crossing on the road `z` (only where marked or at signals, to avoid clutter); people stay `p` but must be drawn over roads at their pavement position. At one row per 10 m a pavement is within a character of its road; zooming separates them.
- Godot: `RoadLayout`/`RoadMeshBuilder` draw pavements and footpaths; `JunctionLayer` draws zebra stripes and walk lights; `BuildingPlacement`/`RoadProximity` keep buildings off pavements; `AgentAnimator` moves people along `OnWalk.Ahead` and drops its own standing-on-the-verge rules for people.

### Tests

- Filtering: a footpath across a road makes no vehicle junction, ring or route; a car never routes over one; existing traffic traces unchanged with no crossings or people (compare seeded grid traces before and after 1a).
- Walk graph: crossroads, T, dead end, sharp angle, wide road, footpath joining, pavements=none; every walk node on a connected default map is reachable.
- Walking: never on the carriageway outside crossings; time = length/speed; road removed underfoot.
- Crossings: vehicle stops for a person; person waits for a vehicle that can't stop; alternation; signalled phases; turners yield; a fuzz test asserting no vehicle passes a crossing with a person on it, no hard stops, everyone arrives.
- Commuters: a 100 m commute walks, a 1,000 m one drives; statistics; day options.
- Snapshot contract round trip, old JSON still reads; renderer geometry tests; starter map section.

### Split between agents

| Task | Owns | After |
|---|---|---|
| A (contract) | `Roads/*`, `Routing/*`, `World.cs`, `Buildings/BuildingRules.cs`, `Contracts`, `CommandInterpreter` (+ new `.Walking.cs`), `SnapshotBuilder`, filtering edits in `Rings`/`Lanes`/`Corners`, empty `IsWalk` | - |
| B | `Core/Walking/*`, `Agents/Agent.cs`, `AgentTechnique.cs`, `AgentTechnique.Walking.cs`, `AgentTechnique.Access.cs` | A |
| C | `Renderer.Console`, `Renderer.Geometry`, `Renderer.Godot` (against the contract; fixtures) | A |
| D | `AgentTechnique.Traffic.cs`, new `AgentTechnique.Crossings.cs`, `Junction.cs`, `SnapshotBuilder` crossing lights | B |
| E | `Demand/*`, commuter commands (new `CommandInterpreter.Commuters.cs`) | B |

B, C run together; then D, E together (both only read `Agent`; D owns any `Agent.cs` change after B).

### Risks

- **Breaking traffic tuning.** Junction filtering and stop lines touch what 0040 to 0043 tuned. Trace comparison in A; jam grids in D.
- **Tests.** About 50 uses of person agents (`AgentTests`, `AgentCommandTests`, `VehicleQueueTests` and others) and the commuter tests (16 in `CommuterSystemTests`, 12 in `CommuterAssignmentTests`) may assume centre-line positions, road lengths or the 1,440 s day.
- **Performance.** Walk graph is about 4 nodes and 6 edges a road node; rebuild on any road change (not on land or signals). Routes: one Dijkstra a departure; cache by (from, to, roads version). Budget: 5,000 people add under 20% to a 5,000-vehicle tick (17 ms in 0031); walking distances for assignment are one bounded search per home point.
- **Snapshot size.** `Ahead` adds points per walker; limit to 15 m.

---

### As built (1a, 1b)

Differences from the plan above, and what 1c builds on:

- A walk edge is `WalkEdge(Id, From, To, Kind, Path, Length, Segment, WalkSide Side, NodeId? Crossing)`. There is no `JunctionArm` on it: a crossing is named by its node (`Crossing`) and the segment crossed. At a plain two-road node that a footpath meets there is one crossing, on the lower-bearing road, standing for both.
- A place on the graph is `WalkPosition(Edge, Distance)`, not a `WalkPoint`, and a route's steps are `(Edge, From, To)`, so they can start and end part way along.
- `Agent.IsAtKerb` and `WalkLocationSnapshot.IsWaiting` are not set yet: people step onto crossings without looking (1c).
- A person that is added or arrives at a node stands at a corner of it; its `Node` is still the road node.
- The seeded grid trace comparison before and after 1a was not run; the existing traffic tests pass unchanged.
- Pavements are not drawn inside tunnel cuttings.

### As built (1c)

- `Crossing(CrossingKind)` is stored per node in `RoadNetwork`. Who goes first is in `AgentTechnique.Crossings.cs`, as planned above, with state keyed by node and road.
- A vehicle no faster than 0.01 m/s counts as standing. Braking can leave a speed of 1e-15, and without this people wait for that vehicle for ever.
- Stop lines move to `c + 1.75` only where **every** road of the junction has room. Moving them road by road gave a hard stop in the driving fuzz tests and jams at close junctions. Where they don't move, vehicles at the line stand over the crossing; they still stop behind it when someone is crossing.
- Moving the lines weakened the city map's green wave (stops fell by 7% with it rather than 20%), so it is now timed for 45 km/h instead of 50.
- Vehicle-only tests that assume a 4 m stop line build their roads without pavements.
- The snapshot lists every place people cross (`RoadNodeSnapshot.Crossings`), marked or not. Junctions without signals give way as zebras do, so they are drawn as zebras.

### As built (1d)

- `CommuterOptions.Modes` uses the road model's `TravelModes` (`Foot | Car`), and replaces `AgentKind`.
- The mode is chosen per commuter group while it is at home (`Commuter.Mode`), and kept until it is back. If that way has been cut, the other is tried.
- Driving time is the quickest route's, at 50 km/h or the limit, scaled to the shortest distance. Walking distance for matching is along footpaths and roads with pavements, ignoring the width of crossings.
- Walking speed is `1.2 + 0.4 x frac(id x sqrt 3)` and car ownership goes by `frac(id x sqrt 2)`, so neither follows the departure times.
- Tests of car traffic set `Modes = Car`.

## Stage 2: buses

### 2a. Vehicle lengths

`Agent.Length` (default `AgentOptions.VehicleLength`). Replace `spacing` where it means "behind that one" with `leader.Length + MinimumGap` (about 28 uses in `Traffic.cs`, 6 in `Lanes`, 5 in `Access`, 2 in `Rings`); "room to stand clear" uses the follower's own length; a junction is let go at `JunctionRadius + Length − 4.5` past the node; a ring counts a vehicle as `ceil((Length + gap) / 6.5)`; `AccessClearance` for a stop uses the bus length. `AgentKind.Bus`. **Test:** with all lengths 4.5 m, seeded traces are identical.

#### As built (2a)

- `Agent.Length` is set from `AgentOptions.BusLength` (12) or `VehicleLength` (4.5), and `AgentKind.Bus` has a top speed of 80 km/h. `Agent.IsVehicle` is what tests for "a road vehicle".
- Car traffic is unchanged: a hash of every agent's place at every tick, over seven seeded grids and both maps, was the same before and after.
- The plan's edits were not enough. A long vehicle's back is still in a lane its front has left, so such lanes are remembered (`Agent.Trail`, an `Overhang` each) and followers keep clear of them.
- Stopping behind a vehicle that joins from another arm uses the longest one coming to that junction, and each joiner's own length for where to stop. Cars alone are as before.
- A ring counts `ceil((Length + gap) / 6.5)` units, but an empty ring takes a vehicle of any length, or a bus could never enter a small one.
- Fixed on the way: a rounding error could move a vehicle yet to set off by 2e-15 m, after which it was taken to be in the junction it starts at, and drove through others there.
- The bus variants of the driving fuzz tests excuse a hard stop in the step a route is planned again (a speed limit changed behind a standing vehicle). Untouched car-only code does this too, at seeds past those tested.
- A snapshot gives `AgentSnapshot.Length` for buses only. A bus is `b` in the console and an orange bus in 3D.

### Data model

```csharp
// Core/Transit, registries owned by World (like Buildings), World.TransitVersion
record Stop(StopId Id, string Name, RoadPoint At, bool Forward, TransitMode Mode);  // Forward: direction served
record Line(LineId Id, string Name, TransitMode Mode, IReadOnlyList<IReadOnlyList<StopId>> Patterns,
            double IntervalSeconds, int Capacity);
enum TransitMode { Bus, Tram, Train, Metro }
class TransitSystem            // stepped by Simulation between Technique.Step and Commuters
  LineRun per line: next departure per pattern, vehicles
  Run: Agent, pattern, next stop index, dwell left, List<Passenger> aboard
  Queue per stop: passengers in (arrival tick, agent ID) order
class Passenger { Agent person; int Size; Journey plan; int leg; double waited; }
```

A stop follows split roads (`RoadPoint.FollowedIn`). Removing its road removes the stop; a line with a missing stop or no route between two is **suspended** and listed as such. `World.AddStop` refuses bridges and tunnels for now, and places closer to a junction's stop line than the vehicle's length plus 2 m.

### Commands

```
stop <name> <x,y> [both] [mode=bus]     side taken from which side of the road the point is on;
                                        both: stops "<name>" each way
remove-stop <name>
stops                                   with the number waiting
line <mode> <name> <stop> <stop>… [return|loop] [every=300] [capacity=70]
                                        return: a second pattern back through the paired stops
remove-line <name>
lines                                   route length, vehicles, carried, left behind, suspended why
```

Starter map and city map each get a bus line with stops.

### Operating rules

- A leg is stop to stop: `PointRouting.Between` with a fixed direction at both ends (new `Directed` variant; no existing caller changes). Check all legs when the line is added.
- Dispatch: at each interval, if the line has fewer than `ceil(2 × round trip / interval) + 1` vehicles, one is added at the first stop and pulls out (`IsPullingOut`, decision 0045/0046).
- Arriving at a stop's point the vehicle leaves the road (as now), dwells: alight, then board in queue order while `load + size ≤ capacity` (a group alone on an empty vehicle always fits), dwell `min(40, 5 + on + 0.5 × off)`. Then it is sent to the next stop. After the last stop it is removed.
- Holding: not before half an interval after the previous vehicle of its pattern left that stop.
- Line vehicles never `GoRound`; on a road change they plan the current leg again. After ten times `GiveUpAfterSeconds` standing they are removed and passengers put down at the last stop.
- `TransitSystem` owns its agents (`remove-agent` refuses, `send` refuses).

### Passengers, routing and choice (2c, 2d)

- `Core/Transit/JourneyPlanner`: Dijkstra over walk nodes, stop platforms and on-board nodes (pattern, index). Edges: walking (seconds × 1.2), boarding (interval/2 × 1.5, plus 60 if not the first), riding (free-flow leg time × 1.2 + 8 s), alighting (0). A stop within 500 m walk. Result: `Journey` of `Walk(from, to)` and `Ride(line, pattern, from, to)` legs.
- `Send` of a person: plan; a journey with a ride is run by `TransitSystem`, else it is a walk. A rider has `Agent.RidingIn` set: it isn't moved by the technique and its position is the vehicle's.
- Line or road changes: plans are checked against `TransitVersion`; waiting and walking passengers replan, riders alight at the next stop and replan.
- Waiting beyond `3 × interval + 300 s`: replan excluding that line.
- `ModeChoice` adds the journey's cost; `CarOwnership` 0.7 by commuter ID. A journey without a ride counts as walking.

### Snapshot

- `AgentSnapshotKind.Bus`; `AgentSnapshot.Length`, `.Line`, `.Load`, `.Capacity`, `.IsAtStop`.
- `SimulationSnapshot.Transit`: `Stops` (id, name, position, heading, mode, people waiting) and `Lines` (id, name, mode, colour index, stop IDs per pattern, segment IDs per pattern for drawing the route, suspended).
- Riders are not sent (their vehicle's `Load` counts them); waiting passengers are sent as people, at most 8 drawn per stop plus the count.
- `RevisionsSnapshot.Transit`.

### Renderers

- Console: stop `H`, bus `b` (before `v` in the glyph order), line count and waiting total on the info line, a colour key; `T` toggles line routes.
- Godot: `TransitLayer` (shelter, sign, waiting people, route ribbons with `T`), bus model in `AgentModels` with length from the snapshot, `LaneTrack`/`AgentDrive` using `Length`; HUD line list. `AgentAnimator` assumes one car length: audit `VehicleLength`, `QueueSpacing`, `ParkedSpacing`.

### Tests

Stops and lines (commands, sides, splits, removal, suspension); dispatch times; capacity and left-behind counts; FIFO order; transfer; dwell; replan after road or line removal; nobody waits for ever; no rider lost (conservation: every passenger is walking, waiting, riding or arrived); mode choice cases; determinism across agent insertion order; a city run with lines where give-ups don't exceed the run without.

### Split between agents

| Task | Owns | After |
|---|---|---|
| 2a | `Agent.cs`, `AgentOptions.cs`, `AgentTechnique*.cs` | stage 1 |
| Contract | `Transit` record types and interfaces, `World.cs`, `Contracts`, `CommandInterpreter.Transit.cs`, `SnapshotBuilder.Transit.cs` | stage 1 |
| Operations | `Core/Transit/TransitSystem*`, directed `PointRouting`, `Simulation.cs` | 2a, contract |
| Planner and choice | `Core/Transit/JourneyPlanner*`, `Demand/*` | contract |
| Renderers | the three renderer projects | contract |

### Risks

- **2a** is the riskiest refactor: keep it alone, behaviour-identical for cars.
- **Gridlock:** long vehicles fill short blocks. The box rule and ring counts must use length; test 16 to 60 m blocks with a line through them.
- **Buses stuck in lay-bys** when the road is full: the claim of 0046 applies; measure the headway actually achieved.
- **Bunching** under load; the holding rule is mild.
- **Performance:** the planner graph grows with lines × stops; plan per departure, cache by (from, to, versions). Commuter assignment stays by distance.
- **Demand:** with 2 to 20 buildings a stop, lines may carry few people; the starter map needs homes and jobs more than 340 m apart to show it.

---

### As built (2b)

Buses run empty. Where this differs from the plan above:

- Line vehicles belong to `Simulation.Transit` (a `TransitSystem`), stepped after the technique; stops and lines are in `World.Transit`. A pair of stops made with `both` shares one name, and `World.AddLine` picks the platform on each side that gives the shortest way.
- There are no passengers yet, so `lines` and `stops` show no carried, waiting or left-behind counts, and the dwell is a fixed 5 s, at the first stop too.
- A stop keeps `DefaultBusLength + 2` m plus the stop-line distance clear of both ends of its road, and is refused on footpaths, bridges and tunnels.
- A line keeps at most `ceil(2 x round trip / interval) + 1` vehicles out, and sends none while one is still at the first stop. A vehicle running early is held up to half an interval. A vehicle whose line is suspended or removed, or that gives up, is removed.
- A line's vehicle never goes round a jam by another way, and waits ten times as long before giving up.
- A bus at a stop is off the road in a lay-by, so it holds nobody up while it dwells, and pulls out when there is room.
- A snapshot's routes are lists of whole segment IDs, so a route is drawn a little past its first and last stops.
- A waiting bus is sent with a place on the road whose lane is one past the kerb lane, which is all the 3D renderer needs to draw it in the lay-by.
- The routes are toggled with `T` in both renderers (`--routes` for a screenshot).

### As built (2c)

- `TransitSystem` keeps the passengers (`TransitSystem.Passengers.cs`); `Agent.RidingIn`, `WaitingAt` and `Size` say where each is. A person on a journey stays `Travelling` throughout, so whoever sent it waits for it to arrive.
- `JourneyPlanner` is one Dijkstra over walk nodes, stop platforms and being aboard, with "has ridden" as part of the state. It gives only the rides; the walks between them are ordinary walks to the next stop. The bus is taken where its cost is less than walking all the way at 1.2 times the time (crossings included).
- A step aboard between two stops costs 1.2 times the free-flow time plus 8 s. The 500 m limit is on each walk to, between and from stops.
- `send` of a person goes through `TransitSystem.Send`; `AgentTechnique.Send` always walks, and ends any journey.
- Those who are aboard when a vehicle is taken away (line removed or suspended, or given up in a jam) are put down at the last stop it called at and choose again, at once rather than at the next stop. Where the line still runs, they don't count on it again for that journey.
- A snapshot leaves riders out (the bus's `Load` counts them) and sends at most 8 of those waiting at a stop, each in its own place along the pavement, with `StopSnapshot.Waiting` and `LineSnapshot.Waiting`, `Carried` and `LeftBehind`.
- A waiting stop has a digit after its `H` in the console and a label in 3D.

### As built (2d)

- `CommuterOptions.Modes` includes `Bus` by default and `CarOwnership` is 0.7. Where the car is the only way allowed, everyone has one.
- The bus is taken only where there is a journey there and one back; its cost is that of the way there, at 1.4 m/s. Walking alone is still compared unweighted, at distance / 1.4.
- A commuter's agent carries its group's size, and the mode is thought about again when stops or lines change.
- A commuter's way by bus may still be a walk when it sets off, if the lines have changed or walking is then as cheap.
- The city map's lines run every 200 s rather than 300. On it, over the first morning, about 109 of 156 groups drive, 23 walk and 24 take the bus.

## Stage 3a: trams

- `RoadKind.Tramway`, `RoadSegment.HasTram` for street track; `TravelModes.Tram`. Commands: `tramway <from> <to> […]`, `road … tram`, `tram <segment> on|off`, `stop … mode=tram`, `line tram …`.
- Trams are `AgentKind.Tram` (30 m, capacity 200, acceleration 1.2, braking 1.4 m/s², top 50 km/h) in `Traffic`: lane 0 only (beside the centre line), no lane changes, turns from it whatever the arrows (not counted as wrong-lane).
- **Halting in lane** (new): `Agent.HaltAt`, a distance on the route the vehicle brakes to and stands at; standing to dwell is `HeldByRed`-like (no give-up), and it is not off the road, so traffic queues or changes lane round it. Buses may later use it.
- Passengers board from the pavement on the stop's side. People crossing to the tram are not modelled.
- A tram takes a junction only with room for its length beyond (no `spare` for following through).
- A signalled junction of tramway and road uses the normal phases. No tram priority yet.
- Snapshot: kind, `HasTram`; renderers draw rails, `t`, `;` for tramway, a tram model (two sections that bend at corners is renderer work).
- Split: (1) contract and kinds; (2) `Traffic` halting and tram rules; (3) transit and planner for the mode; (4) renderers. 2 after 1; 3 and 4 alongside.
- Risks: a dwelling tram on a one-lane street near a junction backs up across it: refuse stops whose tram would stand within its length of a junction; grid jam test with a tram line. Sharp corners: trams keep the car corner speeds.

### As built (3a)

Where this differs from the plan above:

- **Halting** is not an `Agent.HaltAt` distance. A tram's trip ends at its next stop (`Goal`), and on reaching it the tram stays on the road (`Agent.IsHalted`) instead of arriving. `AgentTechnique.DriveOn` gives it the next leg. At the first stop it pulls on to the track and stands; at the last it is removed after dwelling. Trams are not held to half an interval at stops when early, since they would block the road.
- **Modes** are filtered by `RouteCost.Mode`: `TravelModes.Tram` for trams, `Car` for everything else. `TravelModes.Bus` still stands for "public transport" in the commuters' choice.
- A tramway has one lane each way and, like a road, pavements to board from. Stop names are unique across buses and trams.
- A tram stop needs a tram's length of track behind it (both ways for a pair made with `both`), beyond any stop line, and 2 m ahead.
- **Following a tram** needed three changes in `Traffic`, or cars braked far harder than they may, because a tram is long and brakes gently. A tram moves before whatever waits for its back; in a circle of vehicles waiting for one another, one waiting for a tram is the last to be sent first; and a follower takes a tram to stop no further on than the follower itself would from the tram's speed. A vehicle that can't stop at the line behind a tram's back also brakes all it may. None of this applies without trams, and seeded traffic without them is unchanged.
- The console draws a street with track as `"`, a tramway as `;`, a tram as `t` and a tram stop as `h`. The 3D renderer works out the rear section's place itself (`TramShape`), so it isn't checked for touching other vehicles.
- On the starting map the tram runs along the lake's north shore; on the city map it runs in North Street and over its own bridge. On the city map over the first morning 104 of 159 groups drive, 18 walk and 37 ride (before: 109, 23 and 24 of 156), with no trips given up and no hard stops.

For 3b: `TransitMode`, stop and line modes, `AddLineVehicle`, `JourneyPlanner` costs and the snapshot's `TransitModeSnapshot` are the places to add trains. `RoadKind` switches that mean "not a footpath" now mostly mean "drivable or track", so each needs looking at when rail is added.

## Stage 3b: trains

- `RoadKind.Rail`; `rail <from> <to> [x,y[,z]]…`; `AddRoad` refuses a rail and a road or tramway meeting at the same height ("take one over or under"); rail meeting rail joins (a switch); footpaths may cross only at another height. Refuse rail joints sharper than 45 degrees in a route (`Router` for trains forbids them, so no reversing).
- Stops of mode `train` are stations: a platform as long as the train on each track, on the level. `station <name> <x,y>` makes the pair.
- `Core/Transit/RailMover`: trains follow a route of rail segments; accelerate 1.0, brake 1.0 m/s², top 30 m/s; keep braking distance plus 20 m to the tail ahead on their track; a rail node with three or more arms and each platform is **reserved** before the braking point and released when the tail is past. Reserve all that lies between here and the next place a whole train can stand, or none, lowest ID first. That ordering is what prevents deadlock: a train never stands holding one reservation while wanting another.
- Trains are not `AgentTechnique` vehicles (own list in `TransitSystem`, `AgentKind.Train` for the snapshot and IDs).
- Access: station to pavement by a walk edge to the nearest walk point within 100 m, length plus 3 m for each metre of height difference. The walk graph takes these links from the stops, so it is cached by roads and transit versions.
- Split: contract; `RailMover` (new files only); station access and planner; renderers (track, platforms, train model, console `%`, `r`).
- Risks: deadlock at flat junctions (fuzz test with a triangle junction and two lines, long run); trains longer than a segment (all distances are along the route, not the segment); curves drawn with polylines look angular.

### As built (3b)

Where this differs from the plan above:

- **Meeting rules** are in `RoadNetwork.AddSegment`'s caller checks (`RequireSameSort`), so a road, footpath or tramway can't cross, join or end on railway at the same height, and the other way round. A railway also can't bend more than 45 degrees at one point of a polyline. A sharper joint between two segments is allowed, but `RailRouting` takes no train through it.
- **Routing** is its own small search (`Core/Transit/RailRouting`) over segments travelled one way, not `Router`, which has no notion of a turn too sharp to take. `LineLeg` still holds a `Route`.
- **Platforms** are all within one segment, level to 0.5 m, with 10 m to each end of the segment. A line is suspended if a new junction has squeezed one of its stations. A stop's `At` is the middle of the platform; a train stands with its front half its length beyond it.
- **Platforms are not reserved.** Braking distance plus 20 m behind the train ahead is enough at a platform; only nodes with three or more arms are reserved. A junction closer to another than a train's length plus 20 m is taken with it, and the line beyond must be clear up to where the whole train can stand. A junction is taken by one train at a time, whichever way it goes across.
- **Fairness at junctions** was not in the plan. With lowest ID first alone, a line with short headways could keep a crossing to itself for ever. A train that only others' junctions keep waiting now has the next turn on them, before any that asked later. More trains than the junctions can take still queue for minutes; one that has stood 600 s short of a station is taken off and its passengers put out.
- **Access** is not an edge in the walk graph. The way in (`World.EntranceOf`) is the nearest pavement or footpath within 100 m of the platform, worked out when asked. A passenger walks there, then spends the time of the stairs (distance plus 3 m for each metre of height) going straight to the platform, and the same the other way. `JourneyPlanner` adds the same length between the way in and the platform. So the walk graph is cached by roads alone.
- Stations are stops like any other: `stop <name> <x,y> mode=train` adds one side. `station` always adds both.
- Trains are not in the technique's agents; `Simulation.Agents` merges them in by ID. The snapshot sends each train the line it lies along (`AgentSnapshot.OnTrack`), from 100 m behind its back to its front, and the renderers draw it on that.
- On the starting map the line runs along the south edge and over the river on its own bridge; on the city map it runs south of Mill Street. On the city map over the first morning the mode shares are as before the line (104 of 159 groups drive, 18 walk, 37 ride): 10 of the riders who took the bus now take the train each way.

## Stage 3c: subway

- `TransitMode.Metro`: a line on rail whose track is below ground (tunnels follow from height, 0012). No new movement code. Defaults: 90 m, 600, every 180 s.
- Stations underground get the stairs link; `station` accepts a height (`x,y,z`).
- Snapshot: nothing new. Godot: underground station boxes, entrances at the surface, a key to see through the ground (`U`); trains in tunnel already draw as tunnel agents do. Console: `U` for a metro station.
- Risks: `RoadProfile` at tunnel mouths and building rules over shallow track; seeing anything underground in the renderer.

### As built (3c)

Where this differs from the plan above:

- A station is a metro station if its track is more than 1 m below the ground where it is put; `mode=` on `station` or `stop` says otherwise. A metro line takes only metro stations and a train line only train stations, wherever their track is, so a metro may run in the open.
- Trains of both kinds are `AgentKind.Train`; a metro one is 90 m long. The snapshot adds only `TransitModeSnapshot.Metro`, for stops and lines.
- The 3D renderer's **U** fades the ground, roads and junctions and puts away buildings, trees and crossing markings. Track in tunnel is drawn at its true depth (`RoadMeshes.Underground`), and underground stations as halls open at the top. A metro station's way in has a tall red marker.
- On the starting map the metro runs 10 m under downtown and the river. On the city map it runs under the middle, between High Street and Church Street; over the first morning 104 of 159 groups drive, 17 walk and 38 ride (with the train alone: 104, 18 and 37). It carries 75 over the first day, taken mostly from bus 2.

## Left for later

Level crossings, in-lane bus stops and bus lanes, tram and bus signal priority, depots and timetables, fares, crowding in mode choice, choice by observed delays, cycling, one-way streets (see [road-model.md](osm/road-model.md)), shared-space streets.
