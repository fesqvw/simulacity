# OpenStreetMap import: the road model it needs

Research and design only (2026-12-27, against commit `499cb0f`). No product code changed and nothing here is a decision. It expands blockers 2, 3 and 7 of [the exploration notes](../openstreetmap.md).

**Main findings**

- One-way roads, road classes and access are straightforward additions. Turn restrictions need the router to know which segment it arrived by.
- **Signals on a dual-carriageway crossing lock up today's junction rules** when the gap between the carriageways is 9 to 25 m, even in light traffic (measured, section 8). Never showing red on the links inside the junction cured it in the experiment. A milder form happens on `main` today, with two-way roads and two signalled crossroads 8 to 20 m apart.
- **Roundabouts already give the ring priority** by accident of the "carries straight on" rule, but they **lock solid** under heavy load. Refusing entry while the ring is half full cured most cases.
- Speeds above 50 km/h need a vehicle's top speed to be separate from its speed on a road with no limit. Done that way, only 2 of 772 tests fail.

## 1. About the sources

`wiki.openstreetmap.org` is not reachable from this environment. Tagging rules below are marked:

- **[code]**: read in the source of a router that consumes OSM: [OSRM car profile](https://github.com/Project-OSRM/osrm-backend/blob/master/profiles/car.lua), its [way handlers](https://github.com/Project-OSRM/osrm-backend/blob/master/profiles/lib/way_handlers.lua), [obstacles](https://github.com/Project-OSRM/osrm-backend/blob/master/profiles/lib/obstacles.lua) and [restriction parser](https://github.com/Project-OSRM/osrm-backend/blob/master/src/extractor/restriction_parser.cpp); GraphHopper's [maxspeed](https://github.com/graphhopper/graphhopper/blob/master/core/src/main/java/com/graphhopper/routing/util/parsers/OSMMaxSpeedParser.java) and [foot access](https://github.com/graphhopper/graphhopper/blob/master/core/src/main/java/com/graphhopper/routing/util/parsers/FootAccessParser.java) parsers.
- **[data]**: [legal_default_speeds.json](https://github.com/westnordost/osm-legal-default-speeds/blob/master/demo/distribution/legal_default_speeds.json), generated from the wiki's [Default speed limits](https://wiki.openstreetmap.org/wiki/Default_speed_limits) page (revision 2951812, 2026-02-04).
- **[search]**: a web search summary of the wiki page linked. Not read first hand. Re-check before relying on it.

## 2. Parsing rules

### 2.1 One-way roads and roundabouts

| Tags | Meaning | Source |
|---|---|---|
| `oneway=yes`, `1`, `true` | Only in the way's node order | [code]; [search](https://wiki.openstreetmap.org/wiki/Key:oneway) says `true` and `1` are discouraged |
| `oneway=-1` | Only against the node order. Reverse the points at import | [code] |
| `oneway=no` | Two-way, also overriding the implied cases | [code] |
| `highway=motorway`, `junction=roundabout`, `junction=circular`, no `oneway=no` | Implied one-way, in node order | [code]. `motorway_link` is **not** implied. `circular` is [disputed](https://wiki.openstreetmap.org/wiki/Tag:junction=circular) [search] |
| `oneway=reversible` | Changes direction by time of day. Drop the way and count it | [code] (OSRM does the same) |
| `oneway=alternating` | Both directions take turns. Treat as two-way and count it | [search](https://wiki.openstreetmap.org/wiki/Tag:oneway=alternating) |
| `oneway:motorcar`, `oneway:motor_vehicle`, `oneway:vehicle` | Override `oneway` for cars, in that order of precedence | [code] |
| `oneway:foot`, `oneway:bicycle=no`, ... | People on foot ignore `oneway` | [code] (car profile reads none of these) |
| `highway=mini_roundabout` (node) | An ordinary junction for us. Not verified | - |

A roundabout is usually a closed way, or several ways each tagged `junction=roundabout`. Split closed ways at every node another way uses, and at one extra node if needed, since a segment can't start and end at the same node.

### 2.2 Road class and access

Vehicle classes, from OSRM's speed table [code]: `motorway`, `trunk`, `primary`, `secondary`, `tertiary` (each with `_link`), `unclassified`, `residential`, `living_street`, `service`. Treat `road` as `unclassified`.

Foot classes, from GraphHopper [code]: `footway`, `path`, `steps`, `pedestrian`, `living_street`, `track`, `residential`, `service`, `unclassified`, `road`, `cycleway`, `bridleway`, `platform`, and `tertiary` to `trunk` with links. Not `motorway`, and nothing with `motorroad=yes`. `sidewalk=yes|both|left|right` also allows walking.

Drop: `highway=proposed|construction`, `area=yes`, `impassable=yes`.

Access for cars: take the first tag present of `motorcar`, `motor_vehicle`, `vehicle`, `access` [code].

- Allowed: `yes`, `permissive`, `designated`, or no tag.
- Refused: `no`, `agricultural`, `forestry`, `emergency`, `psv`, `bus`, `taxi`, `military`, `official`.
- Destination-only: `private`, `destination`, `delivery`, `customers`, `permit`, `residents`. OSRM keeps these but only lets a route start or end there. **Proposal:** treat them as allowed, except `highway=service` with `private`, which is dropped.
- `;`-separated values: take the most permissive.

For people, the same with `foot` then `access` (standard [access precedence](https://wiki.openstreetmap.org/wiki/Key:access), not checked here).

Barrier nodes (`barrier=bollard`, `gate`, ...) block cars unless access tags say otherwise [code]. Simplest: drop the car flag from the shortest piece that ends there.

### 2.3 Speed limits

Order of precedence per direction: `maxspeed:forward` / `maxspeed:backward`, then `maxspeed`, then `maxspeed:type` or `source:maxspeed`, then the country default for the class. [code]

| Value | Parse as |
|---|---|
| `50` | km/h |
| `30 mph` | × 1.609344 |
| `10 knots` | × 1.852 |
| `walk` | about 7 km/h (OSRM 7 for `de:living_street`, GraphHopper 6) |
| `none` | No limit. Accept only on `motorway`, `trunk`, `primary` and links; elsewhere treat as missing |
| `signals`, `variable`, `50;30`, anything else unparsable | Missing |
| below 4.8 km/h | Missing (GraphHopper) |
| `DE:urban`, `GB:nsl_single`, `FR:rural`, ... | Implicit code: look up `cc:type` in a table, else by the part after the colon (`urban` 50, `rural` 90, `trunk` 110, `motorway` 130) [code] |

`maxspeed:conditional` and vehicle-specific keys (`maxspeed:hgv`): ignore.

**Country defaults** (km/h unless said; [data]). The extract doesn't say which country it is in, so the importer needs a `--country` argument (US and Canada need the state or province).

| Country | Urban (`residential`, or `lit`/sidewalk) | Rural | Motorway | `living_street` |
|---|---|---|---|---|
| DE | 50 | 100 | none (130 advisory) | walk |
| FR | 50 | 80 | 130 | 20 |
| GB | 30 mph | 60 mph, dual carriageway 70 mph | 70 mph | - |
| NL | 50 | 80 | 130 | 15 |
| ES | 30 (2+ lanes each way 50; no sidewalk 20) | 90 | 120 | 20 |
| IT | 50 | 90 | 130 | - |
| AU | 50 | 100 | - | - |
| US-CA | 25 mph | 55 mph | - | - |
| US-TX | 30 mph | 60 mph | - | - |

The urban/rural choice is a heuristic in the data too: `living_street`, `residential` or `lit=yes` count as urban. Copy the few rows needed into the importer rather than shipping the file, which is CC BY-SA 2.0. The library itself is BSD-3 (Kotlin, so not usable from C# directly).

For motorway `none`, use 130.

### 2.4 Signals, stop and give way

| Tags (on a node) | Meaning | Source |
|---|---|---|
| `highway=traffic_signals` | May be on the junction node, or on each approach way short of it | [search](https://wiki.openstreetmap.org/wiki/Tag:highway=traffic_signals) |
| `traffic_signals:direction=forward/backward` (else `direction`) | Which direction of the way must stop | [code] |
| `highway=stop`, `highway=give_way` | On the approach way at the line, affecting `direction=forward/backward` | [search](https://wiki.openstreetmap.org/wiki/Direction_of_point_features_on_ways) |
| `highway=stop` on the junction node, maybe with `stop=all` | All-way stop | [search](https://wiki.openstreetmap.org/wiki/Stop_sign) |
| `stop=minor` | Only the minor roads stop | [code] |
| No `direction` | OSRM guesses from distance: a stop within 20 m of a junction faces it | [code] |
| `crossing=traffic_signals`, or signals far from any junction | Pedestrian crossing light. Ignore | [search](https://wiki.openstreetmap.org/wiki/Tag:highway=traffic_signals) |

**Snapping rule (proposal).** For a control node on an approach way, walk along the way in its direction to the first node with 3 or more road ends, no further than 30 m, and attach the control to that arm. Signals found nowhere within 30 m are dropped and counted. This matters: `Junction.At` returns nothing for nodes with fewer than 3 arms, so a signal left on an approach node would silently do nothing.

### 2.5 Lanes

`lanes` is the total for both directions; `lanes:forward` and `lanes:backward` split it; without them split evenly [search](https://wiki.openstreetmap.org/wiki/Key:lanes). On a one-way road all are forward. Missing: 1 per direction, except `motorway` 2. Mappers often misuse `lanes`, so clamp to 1 to 6. `turn:lanes`: ignore.

### 2.6 Turn restrictions

A relation with `type=restriction` [code]:

- Keys: `restriction`, `restriction:motorcar`, `restriction:motor_vehicle`, `restriction:vehicle`. Skip the relation if `except` (`;`-separated) names any of `motorcar`, `motor_vehicle`, `vehicle`.
- Values: `no_*` forbids the from→to turn; `only_*` forbids every other turn from `from` at `via`. Ignore `no_*_on_red` and unknown values.
- Members: `from` way, `via` node **or** one or more ways, `to` way. Only `no_entry` may have several `from`, only `no_exit` several `to`; expand them into pairs, and skip the relation otherwise.
- `restriction:conditional` (time of day): ignore.
- A `from` or `to` way continues past the via node: after splitting, use the piece that touches the via node. If both pieces do (the way passes through), the value (`no_left_turn` ...) and the geometry pick one; skip and count if unclear.
- Via ways (mostly U-turns across a dual carriageway): skip and count at first.

## 3. Model changes

Everything is optional with a default that keeps today's behaviour.

### 3.1 One-way

`RoadSegment.OneWay` (bool; allowed direction is start→end). `RoadNetwork.SetOneWay` bumps a counter, or reuses the route-invalidating one (rename `SpeedLimitVersion` to `RouteVersion`), so vehicles replan. Split pieces inherit it, like the limit.

| File | Change |
|---|---|
| `Roads/RoadElements.cs`, `Roads/RoadNetwork.cs` | Field; `Piece`, `PlanPieces`, `AddPieces`, `AddSegmentUnchecked` carry it |
| `Routing/Router.cs` | Vehicles don't expand a one-way segment from its end. People do |
| `Demand/CommuterAssignment.cs` (`RoadDistances`) | Today it checks home→work only. With one-ways, require work→home too (a second search on reversed edges), or commuters get stranded for 2 h before being put back |
| `Buildings/BuildingRules.cs` (`NearestAccessNode`) | A node must be enterable and leavable. At import, keep only the largest strongly connected set of vehicle roads |
| `Roads/Junction.cs` | An exit-only arm has no approach: give it no signal phase and no light, and ignore it in `carriesOn`. Today it would get green time for nobody |
| `Agents/AgentTechnique*.cs` | Lanes are already per direction. `GoRound` can no longer turn back on a one-way (it uses the router, so nothing to do). Test `Send` while travelling and `Revalidate`'s snap to the nearer end |
| Contracts, `SnapshotBuilder` | `RoadSegmentSnapshot.OneWay` (init-only, as [0029](../../decisions/0029-showing-queues-limits-and-time.md) did) |
| `CommandInterpreter`, `MapView`, Godot | `road ... oneway`, `oneway <segment> on/off`, `roads` listing, an arrow symbol; `maps/starter.txt` section |

Existing tests: none should change.

### 3.2 Class and access

`RoadSegment.Class` (`RoadClass?`, null = today's road) and `RoadSegment.Access` (flags `Foot | Vehicle`, default both). `RouteCost` or `FindRoute` takes the agent kind and filters edges. Foot-only segments must not count as vehicle junction arms (`Junction.At`), or every footpath makes a junction with rules. That is the main trap: filter arms by vehicle access.

Also affected: split pieces, `RoadDistances` and `NearestAccessNode` (vehicle commuters need a vehicle node), snapshot, renderer (draw footways differently), command and map script.

Priority: add the class rank to `Junction.PriorityOf` ahead of speed, because an imported town has 50 km/h on both the main road and the side street. All-null classes rank equal, so existing behaviour and tests are unchanged.

### 3.3 Speeds above 50 km/h

Today `Agent.DefaultVehicleSpeed` caps every limit ([0022](../../decisions/0022-speed-limits.md)). Three designs, each tried on a throwaway copy with the whole test suite (baseline 772 pass):

| Design | Failing tests |
|---|---|
| Raise the default vehicle speed to 130 km/h | 7. Also makes every unsigned hand-drawn road a 130 road |
| The same, and count no limit as 50 km/h | 28 (tests with explicit speeds over 50 on unsigned roads) |
| **Two speeds**: unsigned road → `Speed` (50); limited road → min(`TopSpeed`, limit), `TopSpeed` = 130 by default, or the speed if one was given | **2** |

The two failures of the third design are `AgentSpeedLimitTests.A_limit_above_the_vehicles_speed_does_not_speed_it_up` and `StarterMapTests.The_vehicle_sent_over_the_river_bridge_is_on_the_deck_after_driving_there` (the 80 km/h road now really is 80). Both are expected changes.

Files: `Agent.cs` (`TopSpeed`; keep "was a speed given" rather than comparing with the default as the prototype did), `AgentTechnique.cs` (`DesiredSpeed`, `FindRoute`, `GoRound`), `RouteCost.cs` (travel time takes both speeds), `Router.cs` docs, a new decision superseding part of 0022. Also update the starter map's expectations. A per-direction limit (`maxspeed:backward`) is rare: store one limit, take the lower, count the cases.

### 3.4 Signals, stop and give way

- `RoadNetwork` stores a control per `JunctionArm`: `None`, `GiveWay`, `Stop`. Splits move it to the new piece at the same node; removing a segment removes it.
- `PriorityOf` puts controlled arms behind uncontrolled ones. `Stop` also needs the vehicle to reach zero speed at the line before it may take the junction: one flag on `Agent`, cleared when it takes it. `JunctionPatienceSeconds` still applies.
- Signals stay a property of the node, but imported crossings need a **cluster** (3.7).
- Imported signals have no timing in OSM: use the default 20 s.
- Command and map script: `giveway <node> <segment>`, `stop <node> <segment>`; snapshot and renderer: a sign per arm.

### 3.5 Roundabouts

`RoadSegment.Roundabout` (from `junction=roundabout|circular`).

- **Priority:** ring arms go first, whatever the limits. Today they already win through `carriesOn` when the ring bends gently at each node; in the experiment an explicit rule changed no result at all. Still add it: tight or uneven rings can exceed the 45° test.
- **Entry cap:** a vehicle may not enter a ring while the vehicles on it, plus those holding an entry, reach `0.5 × ring length / MinimumSpacing`. This is a few lines in `TakeJunctions`, counted once per step. It needs the ring's identity: connected roundabout segments, worked out from the network. Patience must not override it.

### 3.6 Turn restrictions

`RoadNetwork` keeps `(from segment, via node, to segment, only?)`. Splits rewrite `from`/`to` to the piece touching the via node; removal drops the entry.

The router's state becomes (node, arriving segment) **at restricted nodes only**, so cost stays near today's. `FindRoute` must accept the segment the agent is arriving by, at all four callers: `Send`, `ReplanForSpeedLimits`, `Revalidate` and `GoRound`, or a replan turns where it may not. `RoadDistances` can ignore restrictions. Command: `ban <from segment> <node> <to segment>`, shown as text.

### 3.7 Short segments and dual carriageways

OSM draws a dual-carriageway crossing as [four nodes with short links between them](https://wiki.openstreetmap.org/wiki/Junctions) [search]. What today's rules do with a link of length d:

- d < 8 m (twice `JunctionRadius`): the two junctions are taken at once or not at all. Safe.
- d ≥ 8 m: each node is separate, with its own signals. A vehicle turning left waits at a red on a link that holds one or two cars, and blocks the crossing stream that blocks its own green. Gridlock.
- Priority junctions (no signals) were fine at every d tried.

**Proposal: junction clusters.** A set of junction nodes joined by segments shorter than 30 m, where at least one node has signals. Links inside never show red; approaches from outside show red as now. All nodes in a cluster must share one phase plan and one clock (compute phases from the cluster's outer arms). The experiment only tested the never-red half, on a symmetric crossing where the four plans happen to agree.

Alternative: merge each cluster into one node at import, as [A/B Street does](https://dabreegster.github.io/talks/sotm_2022/slides.html). Simpler for the simulator, but loses the drawn shape and the turn restrictions' members. Not tried.

This is not only an import problem (second table in section 8).

Short segments on a plain road (2-arm nodes) need nothing: there are no rules there, and the spacing is kept through nodes.

### 3.8 Lanes

Today a lane is (segment, direction), so a two-lane motorway carries half what it should. Design: `LanesForward`/`LanesBackward` on the segment, `LaneKey` gains a lane index, a vehicle picks the lane with the most room on entering a segment and stays in it. The hard parts are the junction rules (vehicles from one arm no longer "follow one another" in `Conflicts`), merges where lane counts drop, and jam handling. It needs its own decision. Do it last.

### 3.9 Left-hand traffic (found on the way)

`Junction.Conflicts`, `PriorityOf` and roundabout direction assume traffic keeps right. Roundabout direction comes from OSM, but in GB, AU or JP the conflict table is wrong: a right turn there crosses traffic. Fix: a network-wide driving side that mirrors bearings in `Junction.At`. Small, and needed before any left-hand import.

## 4. Implementation order

Each line is one commit with tests. S is under about 300 lines, M 300 to 1,500, L more.

| # | Commit | Size | Needs |
|---|---|---|---|
| 1 | Top speed separate from unsigned-road speed (decision record) | S | - |
| 2 | `OneWay` in network, splits and router, with commands (decision record) | M | - |
| 3 | One-way in commuters and building access | S–M | 2 |
| 4 | One-way in junctions (no phase for exit-only arms), snapshot, console renderer, starter map | S | 2 |
| 5 | Roundabout flag, ring priority, entry cap | S–M | 2 |
| 6 | Junction clusters: links never red, shared phases | M | 2 |
| 7 | Importer project: tag parsing as pure functions (sections 2.1 to 2.3), tested on tiny hand-written XML | M | - |
| 8 | Road class and foot/vehicle access, priority by class (decision record) | M | - |
| 9 | Give way and stop per arm; importer snaps signals and signs to arms | M | 8 |
| 10 | Turn restrictions (decision record) | M | 2 |
| 11 | Driving side | S | - |
| 12 | Lanes (decision first) | L | - |

1 to 7 give a drivable imported town. 5 and 6 matter before any real extract is loaded, or the first thing seen will be gridlock.

## 5. What the importer should count and report

Reversible and alternating ways dropped; limits defaulted versus tagged; signals and signs that found no arm; restrictions skipped, by reason; nodes outside the strongly connected set; inner links of 8 to 30 m between junctions; roundabouts and their circumference.

## 6. Suggested TODOs

- Vehicle top speed separate from speed on unsigned roads.
- One-way roads (network, router, commuters, access, junctions, renderers).
- Roundabouts: ring priority and entry cap (gridlock today under heavy load).
- Junction clusters for signals (happens today with hand-made maps: two `signals` crossroads 8 to 20 m apart on one road).
- Road classes and foot/vehicle access; give way and stop; turn restrictions; driving side; lanes.
- Allow `wiki.openstreetmap.org` in the environment and re-check the rows marked [search].

## 7. Not verified

- No OSM wiki page was read directly, and no real extract was parsed.
- `highway=mini_roundabout`, barrier handling in detail and foot access precedence are from general knowledge or one router.
- Country rows not listed in 2.3 were not looked at.

## 8. Experiments

Throwaway copies of `Simulacity.Core` outside the repository, patched with a one-way flag (router only), a switch for ring priority, one for never-red inner links and one for the ring cap. Release build, 1 s ticks, default `AgentOptions`, arms of 200 m, no speed limits (vehicles at 50 km/h). Each arm spawns vehicles for 900 s at the given rate, 50% straight, 25% left, 25% right; run ends at 1,500 s. One random seed, synthetic geometry: read the numbers as "locks or doesn't", not as capacity.

"Gave up" is [0028](../../decisions/0028-replanning-split-roads-and-jams.md)'s limit of 120 s standing.

**Dual carriageway crossing (four nodes), arrived / spawned**

| Vehicles/h per arm | 200 | 350 | 500 |
|---|---|---|---|
| Single-node crossroads, priority or signals | all | all | all |
| Four nodes, priority, d = 3 to 25 m | all | all (1 gave up at 9 and 14 m) | all |
| Four signals, d = 3 m | all | all | all (mean trip 95 s against 53 s for one node) |
| Four signals, d = 9 m | 168/198 | 55/350 | 34/498 |
| Four signals, d = 14 m | 183/198 | 72/350 | 54/498 |
| Four signals, d = 25 m | all | all | 195/498 |
| Four signals, links never red, d = 9, 14, 25 m | all | all | all (mean trip 44 s) |

**Roundabouts, 700 and 900 vehicles/h per arm** (all 498 arrived at 500). "4 nodes": each approach is one two-way road. "8 nodes": separate one-way entry and exit, as OSM draws splitter islands. Arrived out of 696 / 895:

| Radius, nodes | Rules of 0031: 700 | Cap 0.5: 700 | Rules of 0031: 900 | Cap 0.5: 900 |
|---|---|---|---|---|
| 8 m, 4 | 48 | 666 | 37 | 782 |
| 12 m, 4 | 58 | 696 | 38 | 847 |
| 20 m, 4 | 129 | 696 | 71 | 845 |
| 30 m, 4 | 186 | 696 | 436 | 844 |
| 8 m, 8 | 610 | 620 | 638 | 627 |
| 12 m, 8 | 694 | 696 | 124 | 854 |
| 20 m, 8 | 696 | 696 | 213 | 865 |
| 30 m, 8 | 696 | 696 | 253 | 862 |

A cap of 0.75 helped only on rings of 20 m radius or more. The smallest 8-node ring stayed poor either way: its links are shorter than the spacing.

Vehicles that did not arrive either gave up or were still queued at the end, so the cap's remaining losses are ordinary oversaturation.

**Today's code, two-way roads only.** Unpatched Core: two signalled crossroads d metres apart on one road, six arms of 200 m, each vehicle to a random other arm, vehicles spawned for 900 s, run until empty.

| d | 6 m | 8 m | 10 m | 14 m | 20 m | 25 m |
|---|---|---|---|---|---|---|
| 150/h per arm: last arrival | 942 s | 2,491 s | 2,491 s | 2,491 s | 1,291 s | 944 s |
| 350/h per arm: gave up of 517 | 0 | 50 | 27 | 105 | 37 | 0 |
| 350/h per arm: last arrival | 1,228 s | 4,391 s | 4,891 s | 3,491 s | 2,391 s | 1,792 s |

Nobody stays stuck for ever, but the queues take many times longer to clear, and vehicles standing behind a red light don't count as waiting ([0031](../../decisions/0031-junction-rules.md)), so giving up is slow to break them.
