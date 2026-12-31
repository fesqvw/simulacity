# CLAUDE.md

This file gives Claude Code guidance for working in this repository.

## Project

Simulacity is a city simulation (transport, buildings, land, optionally utilities). See [`README.md`](README.md) for the vision and feature list.

It's written in **C# / .NET**, with a Godot front end planned for later ([decision 0003](docs/decisions/0003-csharp-dotnet.md)). Keep the simulation core free of any Godot or rendering dependency, so a Godot project can reference it. The first front end is two console apps ([decision 0014](docs/decisions/0014-renderer-view-controls.md), which supersedes 0004):

- **The simulator** reads commands, owns and runs the simulation, and is the only thing that changes its state.
- **The renderer** only draws the state the simulator sends it. It never runs simulation logic or changes the simulation. Its only state of its own is its view (which part of the map is on screen, and the scale), moved with WASD/arrows, `+`/`-` and `F`, whether height colours are on (`H`, [decision 0015](docs/decisions/0015-height-as-colour.md)), whether lines' routes are shown (`T`), whether the 3D one looks through the ground (`U`), and whether speed limits are shown (`L`, [decision 0029](docs/decisions/0029-showing-queues-limits-and-time.md)).

The simulator sends state through an interface, never by calling a transport directly ([decision 0005](docs/decisions/0005-render-channel.md)). The first implementation uses named pipes, and Godot will use the same interface later. The renderer is started by hand, so either program can start first: the simulator must run fine with no renderer connected, and the renderer must wait for the simulator if it isn't running yet. Keep the interface in a shared library that has no Godot or transport dependency.

The project is **starting over from scratch**. The earlier attempt (C# / .NET 10 console app with spline-based road geometry and a console renderer) still exists in git history before commit `9e0210f`. Look at it for reference when useful, but don't restore code from it unless asked.

## Documentation workflow

All project knowledge goes in `docs/`. Keep it current as part of the work, not afterwards.

- **`docs/TODO.md`**: the working backlog.
  - Check it at the start of a task to see where the task fits.
  - Tick items off (`- [x]`) when they're done, and add new items you discover.
  - Keep it short. Remove long-finished sections once they no longer help.
- **`docs/decisions/`**: decision records, one file per decision.
  - Write one whenever a choice is made that is hard to reverse or that someone would later ask "why?" about (tech stack, architecture, data model, simulation approach, conventions).
  - Name files `NNNN-short-kebab-title.md`, numbered in sequence, and start from [`docs/decisions/TEMPLATE.md`](docs/decisions/TEMPLATE.md).
  - Add each new record to the index in [`docs/decisions/README.md`](docs/decisions/README.md).
  - Don't rewrite an accepted decision. To change it, write a new one and mark the old one `Superseded by NNNN`.
  - If a decision is the user's to make, propose it as `Proposed` and ask, rather than marking it `Accepted` yourself.

## Conventions

- Don't commit build output, IDE files or local settings. Extend `.gitignore` when a new toolchain adds any.
- Keep commits focused, with messages that say what changed and why.
- Commit as the project owner, not as Claude: set `git config user.name "Abel Vexina Wilkinson"` and `git config user.email "fesqvw@hotmail.com"` in the repository before the first commit of a session.
- Don't add attribution to commit messages or pull request descriptions: no `Co-Authored-By` line, no `Claude-Session` link, no "Generated with Claude Code" footer and no session link.
- When the build, test or run commands are set up, document them in the **Commands** section below and in the README.

## Project layout

See [decision 0006](docs/decisions/0006-solution-layout.md) for the full rationale.

- `src/Simulacity.Core`: the simulation. It references nothing else in the solution. Never add a Godot, renderer or transport dependency to it. `World` holds the land, roads and buildings; `Simulation` owns a `World` and steps one technique ([decision 0017](docs/decisions/0017-routing-and-agents.md)). Folders: `Geometry`, `Land`, `Roads`, `Buildings`, `Transit` (stops, lines, the buses, trams and trains that run them, `RailMover`, which moves the trains, journey planning and passengers), `Routing`, `Walking` (where people walk, worked out from the roads), `Agents` (the agent-based technique, with vehicle queueing, acceleration and braking, lanes and lane changing, speed limits, junction rules and signals) and `Demand` (commuters) and `Maps` (a whole map as data, bulk loading and saved `.smap` files, [decisions 0053](docs/decisions/0053-bulk-loading-a-world.md) and [0054](docs/decisions/0054-saved-map-files.md)).
- `src/Simulacity.Import.Osm`: turns OpenStreetMap XML or PBF into a map ([decision 0055](docs/decisions/0055-openstreetmap-import.md)). References only `Simulacity.Core`. Its tests use made-up files (`OsmFixture`); don't commit OpenStreetMap data.
- `src/Simulacity.Contracts`: `IStatePublisher`, `IStateReceiver` and `SimulationSnapshot`. Also free of Godot and transport dependencies.
- `src/Simulacity.Transport.NamedPipes`: the named-pipe implementations of the Contracts interfaces.
- `src/Simulacity.Simulator`: the simulator console app. `CommandInterpreter` holds the commands.
- `src/Simulacity.Renderer.Godot`: the 3D renderer (Godot 4.8 .NET, [decision 0033](docs/decisions/0033-godot-renderer.md)), one layer class per concern in `Layers`. Like the console renderer, it must never reference `Simulacity.Core`.
- `src/Simulacity.Renderer.Geometry`: the 3D renderer's meshes, animation and text, free of Godot so tests cover it.
- `scripts`: `godot-screenshot.sh`, `godot-record.sh` (records movement and checks it against the data) and `ci/`. They take the Godot binary from `GODOT`. `.github/workflows/ci.yml` runs on pushes to `main` and on pull requests.
- `src/Simulacity.Renderer.Console`: the renderer console app. Must never reference `Simulacity.Core`. `MapView` draws a snapshot as text, through a `MapViewport`; closer than 3 m per row `DetailView` draws it to size instead, using the road layout in `Renderer.Geometry` ([decision 0068](docs/decisions/0068-console-close-up.md)); `HeightShading`, `BuildingColours` and `AgentColours` colour it, and `InfoLine` writes the line above the map.
- `tests/Simulacity.Tests`: xUnit tests.
- `maps`: map scripts, copied next to the simulator. `maps/starter.txt` is the starting map the simulator loads ([decision 0013](docs/decisions/0013-map-scripts.md)). When you add a feature, add a section for it there; `StarterMapTests` checks every command in it succeeds. Name road ends by position, never by node ID.

A road with 0 lanes one way is one-way ([decision 0067](docs/decisions/0067-one-way-roads.md)): code for vehicles asks `RoadSegment.CanDrive(forward)`, and never assumes a lane each way. Change the world through `World.AddRoad`, `World.AddBuilding`, `World.SetLand` and `World.SetCornerElevation(s)`. They keep the rules: roads join where they cross at the same height ([decision 0011](docs/decisions/0011-roads-meet-at-crossings.md)), water is only crossed on bridges or in tunnels, which are worked out from height and never stored ([decision 0012](docs/decisions/0012-bridges-and-tunnels-from-height.md)), a building takes one dry cell with no road through it at ground level ([decision 0018](docs/decisions/0018-buildings.md)), and a road or footpath meeting a railway at the same height is a level crossing, worked out from the geometry with neither segment split ([decision 0065](docs/decisions/0065-level-crossings.md)). A road segment is a road (with pavements on both sides, one or neither) or a footpath, which vehicles never use ([decision 0049](docs/decisions/0049-walking.md)): code for vehicles asks for `RoadNetwork.RoadsAt` or `SegmentsAt(node, TravelModes.Car)`, not every segment at a node. `RoadNetwork.AddSegment` and the `LandGrid` setters skip those rules.

Shared build settings (`net10.0`, nullable, warnings as errors) are in `Directory.Build.props`. Don't repeat them in project files.

A `SimulationSnapshot` is the full drawable state of the world (land, terrain heights, roads as polylines split into ground, bridge and tunnel stretches with their kind and whether they have tram track, buildings, agents, stops and lines, speed limits, held-up vehicles, signal lights, crossings, the time of day and the tick), sent as length-prefixed JSON after every change ([decision 0010](docs/decisions/0010-snapshot-contents.md), extended by [0018](docs/decisions/0018-buildings.md) [0019](docs/decisions/0019-agents-in-snapshot-and-commands.md) [0029](docs/decisions/0029-showing-queues-limits-and-time.md) [0031](docs/decisions/0031-junction-rules.md) [0033](docs/decisions/0033-godot-renderer.md) [0035](docs/decisions/0035-next-leg-in-snapshot.md) [0037](docs/decisions/0037-lanes.md) [0038](docs/decisions/0038-signal-phases-and-offsets.md) [0039](docs/decisions/0039-lane-choice-and-changing.md) [0040](docs/decisions/0040-stop-lines-at-wide-junctions.md) [0041](docs/decisions/0041-through-lanes-carry-straight-on.md) [0042](docs/decisions/0042-left-turn-stages-on-demand.md) [0045](docs/decisions/0045-trips-start-and-end-along-roads.md) and [0056](docs/decisions/0056-map-credit-in-snapshot.md), the credit of an imported map). The simulator builds it in `SnapshotBuilder`. Renderers must be able to draw from any single snapshot.

## Commands

```sh
dotnet build                                          # build the solution
dotnet test                                           # run all tests
dotnet test -c Release                                # ...several times faster, as CI does
dotnet run --project src/Simulacity.Simulator         # run the simulator with the starting map (reads commands from stdin)
dotnet run --project src/Simulacity.Simulator -- --empty   # ...or with an empty map (or --map <file>)
dotnet run --project src/Simulacity.Simulator -- --import <file.osm[.pbf]> --bbox <s,w,n,e>   # ...or with real streets
dotnet run --project src/Simulacity.Renderer.Console  # run the renderer (in another terminal; WASD/arrows, +/-, F, H, L, T)
dotnet build && godot --path src/Simulacity.Renderer.Godot   # run the 3D renderer (Godot 4.8 .NET)
```

Build and test before committing. The build treats warnings as errors.
