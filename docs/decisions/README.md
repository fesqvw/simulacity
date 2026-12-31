# Decision records

Each file records one decision: the context, what was decided, and the consequences.

## How to add one

1. Copy [`TEMPLATE.md`](TEMPLATE.md) to `NNNN-short-kebab-title.md`, using the next number.
2. Fill it in, starting with status `Proposed`.
3. Set it to `Accepted` once agreed.
4. Add it to the index below.

Don't edit an accepted decision to change it. Write a new record and set the old one to `Superseded by NNNN`.

## Index

| # | Decision | Status |
| --- | --- | --- |
| [0001](0001-record-decisions.md) | Record decisions in `docs/decisions/` | Accepted |
| [0002](0002-start-over.md) | Start the project over from scratch | Accepted |
| [0003](0003-csharp-dotnet.md) | Use C# and .NET | Accepted |
| [0004](0004-console-front-end.md) | Console front end: a simulator that takes commands, and a separate renderer | Superseded by 0014 |
| [0005](0005-render-channel.md) | Send state to renderers through an interface, using named pipes first | Accepted |
| [0006](0006-solution-layout.md) | Solution layout and target framework | Accepted |
| [0007](0007-map-geometry.md) | Map and geometry: a road graph with polyline segments, and a land grid | Superseded by 0009 |
| [0008](0008-simulation-approach.md) | Simulation approach: a shared world, with agent-based simulation first | Accepted |
| [0009](0009-3d-world.md) | A 3D world, so roads can cross on bridges and in tunnels | Accepted |
| [0010](0010-snapshot-contents.md) | Snapshots: the full drawable state, as JSON, after every change | Accepted |
| [0011](0011-roads-meet-at-crossings.md) | Roads meet where they cross at the same height | Accepted |
| [0012](0012-bridges-and-tunnels-from-height.md) | Water is crossed on bridges or in tunnels, worked out from height | Accepted |
| [0013](0013-map-scripts.md) | Maps are command scripts, and the simulator starts with a starting map | Accepted |
| [0014](0014-renderer-view-controls.md) | The renderer can move its view around the map | Accepted |
| [0015](0015-height-as-colour.md) | The console renderer shows height as colour bands | Accepted |
| [0016](0016-road-index-and-self-crossings.md) | A spatial index for roads, roads that cross themselves, and nodes in the same place | Accepted |
| [0017](0017-routing-and-agents.md) | Routing over the road graph, and agents behind a minimal simulation-technique interface | Accepted |
| [0018](0018-buildings.md) | Buildings take one cell, stay off water and roads, and are drawn as letters | Accepted |
| [0019](0019-agents-in-snapshot-and-commands.md) | Agents in the snapshot, simulator commands to add and move them, and drawing them | Accepted |
| [0020](0020-commuters.md) | Commuters: residents travel between homes and jobs on a daily schedule | Accepted |
| [0021](0021-vehicle-collision-and-queueing.md) | Vehicles queue behind each other and keep a minimum spacing | Accepted |
| [0022](0022-speed-limits.md) | Speed limits on road segments, and routing by travel time | Accepted |
| [0023](0023-agents-use-speed-limits.md) | Vehicles obey speed limits and route by travel time | Accepted |
| [0024](0024-vehicle-order-and-merging.md) | Vehicles move after those they follow, and give way where lanes merge | Accepted |
| [0025](0025-junction-heights-and-overlaps.md) | A junction takes the existing road's height, and near-parallel roads count as overlapping | Accepted |
| [0026](0026-commuters-follow-the-world.md) | Commuters follow every world change and keep hold of their agents | Accepted |
| [0027](0027-input-and-snapshot-limits.md) | Limits on command input and snapshot size | Accepted |
| [0028](0028-replanning-split-roads-and-jams.md) | Agents under way: new limits, split roads and jams | Accepted |
| [0029](0029-showing-queues-limits-and-time.md) | Speed limits, queues and time of day in the renderer, and `remove-agent` | Accepted |
| [0030](0030-land-changes-check-nearby-roads.md) | Land and height changes only check the roads near them | Accepted |
| [0031](0031-junction-rules.md) | Junction rules: taking turns, priority and traffic signals | Accepted |
| [0032](0032-acceleration-braking-and-headway.md) | Vehicles speed up, brake and keep a time headway | Accepted |
| [0033](0033-godot-renderer.md) | The Godot renderer and what snapshots gained for it | Accepted |
| [0034](0034-close-junctions-and-rings.md) | Close signalled junctions and small rings | Accepted |
| [0035](0035-next-leg-in-snapshot.md) | Snapshots carry each agent's next road leg | Accepted |
| [0036](0036-slowing-for-turns-and-arrivals.md) | Vehicles slow for turns and brake before arriving | Accepted |
| [0037](0037-lanes.md) | Roads with any number of lanes, and turn arrows | Accepted |
| [0038](0038-signal-phases-and-offsets.md) | Protected left turns, signal offsets and green waves | Accepted |
| [0039](0039-lane-choice-and-changing.md) | Choosing and changing lanes | Accepted |
| [0040](0040-stop-lines-at-wide-junctions.md) | Stop lines at wide junctions (amends 0031) | Accepted |
| [0041](0041-through-lanes-carry-straight-on.md) | Through lanes carry straight on where lanes are added | Accepted |
| [0042](0042-left-turn-stages-on-demand.md) | Left-turn stages are called only when needed | Accepted |
| [0043](0043-easing-jams-at-wide-junctions.md) | Easing jams at wide junctions | Accepted |
| [0044](0044-top-speed-and-setting-off-again.md) | Top speed apart from unsigned roads, and rerouting before setting off | Accepted |
| [0045](0045-trips-start-and-end-along-roads.md) | Trips start and end at points along roads | Accepted |
| [0046](0046-pulling-out-of-driveways-in-jams.md) | Pulling out of driveways in jams | Accepted |
| [0047](0047-turning-back-and-corner-overlaps.md) | Turning back, and overlaps round corners | Accepted |
| [0048](0048-following-round-right-turns.md) | Following farther behind round right turns | Accepted |
| [0049](0049-walking.md) | Walking: pavements, footpaths and crossings where vehicles give way | Accepted |
| [0050](0050-public-transport.md) | Public transport: lines, stops, timed departures and passengers who choose | Accepted |
| [0051](0051-rail.md) | Trams, trains and the subway: tracks are segments of the road network | Accepted |
| [0052](0052-stop-lines-behind-crossings.md) | Stop lines move back behind crossings only where every road has room | Accepted |
| [0053](0053-bulk-loading-a-world.md) | Whole maps are bulk-loaded, joining nothing | Accepted |
| [0054](0054-saved-map-files.md) | Saved maps are a versioned, gzipped binary file | Accepted |
| [0055](0055-openstreetmap-import.md) | Importing OpenStreetMap: roads and paths on flat ground | Accepted |
| [0056](0056-map-credit-in-snapshot.md) | The snapshot carries the map's credit | Accepted |
| [0060](0060-crossing-halves.md) | A crossing opens to vehicles half by half | Accepted |
| [0061](0061-waiting-on-crossings.md) | Vehicles still wait on the crossing where stop lines can't move back | Accepted |
| [0062](0062-setting-off-the-other-way.md) | A vehicle long unable to pull out tries the other way along the road | Accepted |
| [0063](0063-replanning-without-hard-stops.md) | A new way is taken only if the vehicle can still stop on it | Accepted |
| [0065](0065-level-crossings.md) | Level crossings | Accepted (partly replaced by 0073) |
| [0066](0066-sharing-rail-junctions.md) | Trains that don't cross share a junction | Accepted |
| [0067](0067-one-way-roads.md) | One-way roads | Accepted |
| [0068](0068-console-close-up.md) | A close-up view in the console renderer | Accepted |
| [0069](0069-routes-go-round-queues.md) | Routes go round queues | Accepted |
| [0070](0070-turns-drawn-not-simulated.md) | Turns are drawn as curves, not simulated as paths | Accepted |
| [0071](0071-shorter-round-turns-tails-not-kept.md) | Vehicles drawn shorter round turns; tails not kept | Accepted |
| [0072](0072-importing-water-and-buildings.md) | Importing water and buildings | Accepted |
| [0073](0073-giving-way-to-waiting-trains-and-trams-over-crossings.md) | Giving way to waiting trains, and trams over crossings | Accepted |
| [0074](0074-cars-drawn-smaller.md) | Cars are drawn smaller than the room they take | Accepted |
| [0075](0075-unusable-stops-and-off-map-roads.md) | Unusable stops suspend their lines; roads stay near the map | Accepted |
| [0076](0076-one-simulator-per-pipe.md) | One simulator per render pipe | Accepted |
| [0077](0077-import-limits.md) | Limits on what an import reads | Accepted |
