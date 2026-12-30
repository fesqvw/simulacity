# TODO

## Now: project foundations

- [x] Reset the repository
- [x] Write the README, CLAUDE.md and the docs structure
- [x] Choose the language and runtime: C# / .NET ([0003](decisions/0003-csharp-dotnet.md))
- [x] Choose the first front end: a console simulator that takes commands, and a separate console renderer ([0004](decisions/0004-console-front-end.md), superseded by [0014](decisions/0014-renderer-view-controls.md))
- [x] Decide how the simulator sends state to the renderer: through an interface, using named pipes first ([0005](decisions/0005-render-channel.md))
- [x] Decide how the renderer is started: by hand, in a second terminal ([0005](decisions/0005-render-channel.md))
- [x] Choose the simulation approach: a shared world, with agent-based simulation first ([0008](decisions/0008-simulation-approach.md))
- [x] Choose how the map and geometry are represented: a road graph with polyline segments, and a land grid ([0009](decisions/0009-3d-world.md))
- [x] Set up the .NET solution: core, contracts, named-pipe transport, simulator, renderer and tests, targeting `net10.0` ([0006](decisions/0006-solution-layout.md))
- [x] Document the build, test and run commands in the README and CLAUDE.md

## Next: first playable slice

- [x] Decide what the simulator sends to renderers: full snapshots of land, terrain and road polylines, as JSON ([0010](decisions/0010-snapshot-contents.md))
- [x] Define a starting map with a bit of everything, as a command script the simulator loads at startup (`maps/starter.txt`, [0013](decisions/0013-map-scripts.md)). Add a section to it for each new feature
- [x] Let the renderer move around big maps: WASD or arrows, `+`/`-` to zoom, `F` to fit ([0014](decisions/0014-renderer-view-controls.md))
- [x] Show terrain height in the console renderer, as colour bands with a key (`H` turns them off, [0015](decisions/0015-height-as-colour.md))
- [x] Simulator commands to add roads, paint land and set terrain height (`node`, `road`, `remove`, `roads`, `land`, `height`)
- [x] Land grid and road graph (intersections and polyline segments) in `Simulacity.Core`, owned by `World`
- [x] Make the world 3D: z elevation on every point, and a terrain heightmap on the land grid ([0009](decisions/0009-3d-world.md))
- [x] Decide what happens when a road runs over water at ground level: it is refused, and water is crossed on bridges or in tunnels, worked out from height ([0012](decisions/0012-bridges-and-tunnels-from-height.md))
- [x] Split segments where a new road crosses an existing one at the same height. Roads at different heights pass over or under each other ([0011](decisions/0011-roads-meet-at-crossings.md))
- [x] Add a spatial index for road pieces, so adding a road doesn't check every segment ([0016](decisions/0016-road-index-and-self-crossings.md))
- [x] Handle a road that crosses itself, and decide whether two nodes in the same place should be merged: they aren't merged, the road is refused (0016)
- [x] Make the simulator's `node` command refuse to add a node where one already is (0016)
- [x] Render the map: land, roads, bridges, tunnels and nodes, top-down and scaled to fit the console (`MapView`)
- [x] Fix the bugs confirmed in the 2026-12-21 review ([review](reviews/2026-12-21-code-review.md), decisions [0024](decisions/0024-vehicle-order-and-merging.md)-[0027](decisions/0027-input-and-snapshot-limits.md))
- [x] Apply the low-risk simplifications from the review; the rest would change behaviour, public API or tests

## Later

- [x] Buildings: residential, industrial, commercial ([0018](decisions/0018-buildings.md))
- [ ] Larger building footprints (a width and height in cells) (0018)
- [x] Access to a point along a road, for commuter trips (0045)
- [ ] Tune building capacities once there is an economy (0018)
- [x] Use the spatial index (0016) for the building-vs-road checks (0018)
- [ ] Walking and public transport, in stages ([plan](research/public-transport.md), 0049-0051):
  - [x] 1a: footpaths and pavements
  - [x] 1b: people walk on pavements, drawn beside the road
  - [x] 1c: crossings where vehicles give way
  - [x] 1d: commuters walk short trips
  - [x] 2a: vehicles of different lengths
  - [x] 2b: bus stops and lines
  - [x] 2c: passengers walk, wait, ride and change
  - [x] 2d: commuters choose car, walk or bus
  - [x] 3a: trams
  - [x] 3b: trains
  - [x] 3c: subway
- [x] Level crossings, and much less train queuing at flat junctions (0065, 0066)
- [x] Busy rail junctions keep moving, and trams cross railways (0073)
- [ ] A platform takes about one train every 30 s; route choice ignores barrier delays; lane changing ignores the tracks (0065, 0073)
- [ ] Rail draws riders from buses more than from cars (3b, 3c)
- [ ] A commuter group of up to 10 is drawn as one figure, so a stop can say "15 waiting" and show three; someone left behind twice counts twice; no fuzz test with passengers aboard (2c, 2d)
- [ ] check-motion.py labels buses as people; some bus fuzz agents give up at pitch 25 (0.5%); car-only fuzz seeds 240 and 324 have hard stops; watch for the screenshot hang on quit (2a, 2b)
- [ ] With many people crossing, vehicles finish 25-38% fewer trips on the jammed grids; vehicles stand on crossings on short blocks; pedestrian lamps can be hidden behind signal gantries (0052, 0060, 0061)
- [x] Routing and agents in Core: shortest-path routes, agents moving along routes, fixed 1 s tick ([0017](decisions/0017-routing-and-agents.md))
- [x] Show agents: in the snapshot, with `agent`, `agents`, `send`, `step` and `run` commands, drawn by the renderer ([0019](decisions/0019-agents-in-snapshot-and-commands.md))
- [x] Commuters: residents are assigned to jobs and travel between home and work on a daily schedule, with a `commuters` command, on in the starting map ([0020](decisions/0020-commuters.md))
- [ ] Optimal home-to-job assignment (min-cost flow) (0020)
- [ ] Show only travelling agents in the renderer, and mark homes and workplaces busy or empty (0020; the time of day is shown, 0029)
- [ ] Shopping, school and other trip purposes, and population growth tied to housing and jobs (0020)
- [x] Vehicles queue behind each other and keep a minimum spacing; people don't block ([0021](decisions/0021-vehicle-collision-and-queueing.md))
- [x] Speed limits on segments and travel-time routing, vehicles only, with `limit` and `road ... limit=` ([0022](decisions/0022-speed-limits.md)); vehicles obey them and route by time ([0023](decisions/0023-agents-use-speed-limits.md))
- [x] Intersection priority and conflict rules: give way, signals, no passing through at junctions (0021, [0031](decisions/0031-junction-rules.md))
- [x] Stop small rings and close signalled junctions jamming ([0034](decisions/0034-close-junctions-and-rings.md))
- [ ] Roundabout priority and shared signal phases for junction clusters (0034)
- [ ] Find the hard stops on very tight grids, about once in 600,000 moves (0032, 0034)
- [x] A larger example map with many signalled junctions (`maps/city.txt`)
- [x] Commuters start and end on the road outside their buildings ([0045](decisions/0045-trips-start-and-end-along-roads.md))
- [x] Fewer give-ups pulling out of driveways under heavy overload (city map, one resident per car: 327 to 22) (0046)
- [x] Vehicles stuck at a driveway try the other way, so long waits are rarer (0062)
- [ ] Turning across the road into a driveway ignores oncoming traffic (turning out gives way, 0046); very short segments have no access point (0045)
- [x] Speed limits above 50 km/h count ([0044](decisions/0044-top-speed-and-setting-off-again.md))
- [x] Most hard stops from vehicles turning back at high speed limits (0047)
- [ ] Two hard stops remain in 480 fuzz seeds per case (fast grids, seeds 418 and 410); removing a road or changing a destination can still turn a fast vehicle back (0047, 0063)
- [x] Any number of lanes per direction, with buildings kept clear of the road's width ([0037](decisions/0037-lanes.md))
- [x] Draw lanes and turn arrows in the console renderer, and much closer zoom (0068)
- [ ] Console close-up: turning vehicles follow the two straight roads; buildings beside roads look narrow (0068)
- [x] Turn lanes and lane preselection ([0039](decisions/0039-lane-choice-and-changing.md))
- [x] Draw vehicles in their lane and smooth lane changes in the 3D renderer
- [ ] A few drawn overlaps remain (city map: 9 pairs, 2 over 1 m); holding back to avoid them lets a drawn vehicle drift further from the data
- [x] Fewer overlaps behind vehicles turning right at junctions (city map: 28 pairs a day to 13) (0048)
- [x] Draw turning vehicles round their curve, in the console close-up and from any one 3D snapshot (0070)
- [x] Draw cars at 4.0 × 1.7 m, smaller than the room the simulation gives them (0074)
- [ ] Some overlaps in junctions remain; accepted for now, as the fixes tried in the simulation cost traffic (0070, 0071)
- [x] Stop vehicles at the stop line of wide junctions ([0040](decisions/0040-stop-lines-at-wide-junctions.md))
- [ ] Blocks under about 60 m between wide junctions still have vehicles waiting inside them; the fixes tried jammed grids (0043)
- [x] Bring give-ups and wrong-lane turns on jammed multi-lane grids back down ([0043](decisions/0043-easing-jams-at-wide-junctions.md))
- [x] A vehicle that has not set off reroutes from its start node (0044)
- [x] Through traffic carries straight on past a left-turn pocket, and `turnlanes` takes a road by position ([0041](decisions/0041-through-lanes-carry-straight-on.md))
- [x] Make protected lefts cheap: stages only for those waiting to turn ([0042](decisions/0042-left-turn-stages-on-demand.md))
- [x] Signal turn phases, offsets and a `greenwave` command ([0038](decisions/0038-signal-phases-and-offsets.md))
- [ ] Better junction throughput (0031)
- [x] Smoother driving: acceleration and braking, and a speed-dependent following gap, so throughput is realistic (0021, [0032](decisions/0032-acceleration-braking-and-headway.md))
- [x] Slow for turns and sharp bends, and brake on arrival ([0036](decisions/0036-slowing-for-turns-and-arrivals.md))
- [ ] Slow for smooth curves; vary acceleration per vehicle (0032)
- [x] Fewer give-ups under heavy overload: waiting to set off is allowed much longer (0043)
- [ ] Brake-aware merging where there is no junction (0032)
- [ ] Check the jam give-up timers on saturated networks: 60 of 5,000 vehicles gave up on a test grid, against 10 before (0028, 0032)
- [x] Show queues in the renderer and in statistics, using `Agent.CurrentSpeed` and `IsBlocked` (0021, [0029](decisions/0029-showing-queues-limits-and-time.md))
- [x] Give up on, or reroute around, a permanent jam, since commuters in a full ring wait for ever (0020, 0021)
- [x] Re-plan vehicles when a speed limit changes mid-trip (0023)
- [ ] Count vehicles that gave up in a jam, and show them in `agents` or the renderer (0028)
- [ ] Pedestrian interaction at crossings (0021)
- [ ] Per-kind road access, so no cars on footpaths (0017, 0022)
- [ ] Road classes with default limits, and limits per direction or per stretch (0022)
- [x] Carry speed limits in the snapshot and show them in the renderer (0022)
- [ ] Move `run` off the blocking command loop if the simulator needs to take commands while running (0019)
- [ ] Send agent positions alone between full snapshots once agent counts are large (0019)
- [x] A `remove-agent` command (Core has `AgentTechnique.RemoveAgent` now) (0019)
- [x] Spatial index for `FindNearestNode` and routing (0016, 0017)
- [x] Make agents on a split segment stay on their piece instead of snapping to the nearer end (0017)
- [x] Use the spatial grid for land and height checks on roads (0012, 0016)
- [x] Bridges and tunnels: only derived from road height against terrain, never stored ([0012](decisions/0012-bridges-and-tunnels-from-height.md))
- [ ] Bridge clearance and maximum road slope, once building has a cost (0012)
- [ ] Very shallow crossings near a node can leave centimetre slivers that overlap or meet without a junction: needs node snapping across nearby pieces (0025)
- [ ] Let Ctrl+C interrupt a long `step`, as it does `run` (0027)
- [ ] Spline road segments for smooth curves, as a second segment shape alongside polylines ([0009](decisions/0009-3d-world.md))

## Godot front end

Notes: [research/godot.md](research/godot.md). Decision: [0033](decisions/0033-godot-renderer.md).

- [x] 3D renderer over the named pipe: terrain, roads, bridges, tunnels, junctions, signals, buildings, vehicles, people, HUD
- [x] CI: build, test, Godot smoke test and export check
- [x] Carry each agent's next segment, so turns are drawn from the start ([0035](decisions/0035-next-leg-in-snapshot.md))
- [x] Keep every vehicle drawn, including those waiting to pull out
- [x] Stop arrived cars rolling on into their parking spots
- [x] Park and queue beside the road at a dead end, not past it
- [x] Stop Godot hanging on quit after a replay with few frames drawn (software Vulkan): it now draws 30 frames first; why the engine deadlocks is unknown
- [x] Tunnels get cuttings and arched portals, and distant vehicles get dots
- [x] The tunnel portal stands where the data's tunnel begins, with a mound over the shallow stretch
- [x] A car waiting beside the road is no longer blocked by one that pulled out in front of it (starter map, a7)
- [ ] Cars waiting in a row beside one spot are drawn up to 19 m from the data until they close up
- [x] Follow the simulation's braking in the 3D renderer instead of faking it (0036)
- [ ] Chunk terrain and building meshes for city-sized maps; lit windows at night
- [ ] Try it with a real GPU, mouse and keyboard, and on Windows and macOS

## OpenStreetMap import

Plan: [research/osm/walking-and-transit.md](research/osm/walking-and-transit.md), with [research/openstreetmap.md](research/openstreetmap.md) behind it.

- [x] Bulk load and saved map files (0053, 0054)
- [x] Importer: roads, footpaths, pavements and marked crossings on flat ground, with a report; credit shown (0055, 0056)
- [x] Vehicle top speed apart from the speed on unsigned roads (0044)
- [ ] Try the Utrecht test area on current data (needs the download hosts allowed)
- [x] One-way roads, in the simulation and the importer (0067)
- [x] Far more traffic through one-way streets: routes go round queues (1,000 cars on Utrecht: 1,900 to 4,150 arrivals) (0069)
- [ ] 4,000 cars still jam Utrecht: entry control for large loops is next; routing round queues is off by default in Core until its rare hard stops are fixed; roundabout priority (0067, 0069)
- [ ] Road classes, junction clusters and signals in the importer; buses against one-way traffic
- [ ] Public transport from route relations: bus, then tram, then rail
- [x] Water, and buildings with their own capacity (0072)
- [ ] Elevation (0072)
- [ ] Narrow canals between close quays break up at 10 m cells; sea coastlines aren't read; an untagged road over water makes a dam (0072)
- [ ] City-sized imports: switching commuters on or editing stalls for seconds, snapshots resend every building; floor area per resident and job needs tuning (0072)
- [ ] Faster ticks and commuter assignment; static and dynamic snapshots (2 MB each on the 2 km area); A* routing
- [ ] Turn restrictions, turn lanes, driving on the left
- [ ] Offer altered map data under ODbL if anything made from it is shown publicly

## Other
- [ ] *(optional)* Utilities: water, electricity
- [ ] *(optional)* Special industry

## Lessons from the previous attempt

These are things to keep in mind, not tasks.

- The geometry model was reworked several times ("feeling it does not make sense"). Settle the geometry and topology model early, in a decision record.
- Road intersections (bounding boxes, a spatial index such as a BVH, segment intersection) were the next hard problem. Plan for it.

## Review phase (paused)

Fix clear bugs; bring judgement calls to the owner.

- [x] OpenStreetMap importer, and Agents, Routing, Walking and Demand: fixed, tested and on `main`
- [x] Renderers, simulator and pipes, and world, transit and saved maps: fixed and merged on the work branch
- [ ] Run the full tests on the branch with both of those merged, then push to `main`
- [ ] Check that the starting-map repro no longer sticks: `step 25`, `tramway 140,60 200,180`, `step 16` ("There is no segment s16"); add a test for a road split behind a vehicle at the very start of the next one
- [ ] Review the test suite (stopped before reporting)
- [ ] Mark 0065 as partly replaced by 0073

Judgement calls waiting for the owner, with the reviewer's recommendation:

- Import: PBF has no overall size cap (cap kept nodes and tags); ways of 100,000 nodes hit quadratic steps (cap at about 10,000); buildings centred outside the area and outlines with over 2,000 loose ends are dropped silently (report them)
- Later edits can leave bus and tram stops on a railway or where `AddStop` would refuse (suspend the lines)
- `World.Load` only warns about level crossings `AddRoad` would refuse (keep the warning for now)
- A second simulator takes over the pipe (refuse or warn); a pipe that can't be created crashes on exit (report it at startup)
- Road points far off the map are accepted and can exhaust the 3D renderer's memory (limit them in Core)
- `AgentAnimator` is too tangled (split parking first); the driving code is hard to follow (leave for now)
- Commuters without a car drive when a walk is cut, and one still at work at midnight skips a morning (keep for now)
- Possible slow spots, not measured: pulling out, level crossings and passenger queues (profile first)
