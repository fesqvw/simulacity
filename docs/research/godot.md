# Godot front end: exploration

Exploration only, done on 2026-12-26 against commit `6424869`. Nothing in the product changed; the
experiments ran on a throwaway copy of the repository. It informs a later decision record, and isn't one.

Each claim is marked **[tested]** (run here: Linux x86_64, .NET SDK 10.0.116, headless) or **[read]**
(from the linked source, not verified here). Unmarked statements are analysis.
`docs.godotengine.org` was not reachable, so documentation links point at its source on GitHub.

## Summary

- **Godot 4.8 (.NET build) can use our `net10.0` libraries as they are.** No change to Core, Contracts or
  the transport was needed. This answers the check asked for in decision 0003.
- A headless Godot app connected to the running simulator over the named pipe and built a terrain mesh
  from each snapshot, both from the editor binary and from a Linux export.
- Recommended first step: a Godot **renderer over the pipe**, referencing only Contracts and the
  transport. The simulator stays as it is.
- The snapshot is enough for a rough 3D view. It lacks what a good one needs: road widths, building sizes,
  change counters for the static parts, and what's needed to move agents smoothly.
- C# can't be exported to the web. Android and iOS are experimental.

## Versions

- **[tested]** 4.8 stable: the editor (`Godot_v4.8-stable_mono_linux_x86_64.zip` from the
  [GitHub release](https://github.com/godotengine/godot/releases/tag/4.8-stable)) reports
  `4.8.stable.mono.official.6b1d9928d`. [`Godot.NET.Sdk` 4.8.0](https://www.nuget.org/packages/Godot.NET.Sdk/4.8.0)
  is on NuGet, dated 2026-12-10. NuGet also lists 4.9.0-dev.1.
- **[read]** 4.8 raised the .NET requirement from 8 to 10
  ([write-up](https://indietooling.com/posts/godot-4-8-stable), secondary source). Its project generator
  targets `net10.0`
  ([`ProjectGenerator.cs`](https://github.com/godotengine/godot/blob/4.8-stable/modules/mono/editor/GodotTools/GodotTools.ProjectEditor/ProjectGenerator.cs)).
- **[tested]** `GodotSharp` 4.8.0 only supports `net10.0`. Forcing the Godot project to `net8.0` fails with
  NU1202 and NU1201. So Godot and our libraries need to move framework versions together.

## What was tested

A `Node3D` project in a `godot/` folder next to `src/`, with `Sdk="Godot.NET.Sdk/4.8.0"` and references to
Core, Contracts and Transport.NamedPipes:

| Check | Result |
| --- | --- |
| `dotnet build`, inheriting `Directory.Build.props` (nullable, warnings as errors) | 0 warnings, no editor needed |
| Added to `Simulacity.slnx`, then `dotnet build`, `dotnet test`, `dotnet build -c Release` | All pass (730 tests) |
| Headless run while the simulator did `run 3` | Received ticks 0 to 3 (runtime .NET 10.0.16) |
| Terrain mesh from the starting map (160 × 80 cells) with `SurfaceTool`, Debug build | 20 to 40 ms |
| Core used inside Godot, hosting `CommandInterpreter` with its own `IStatePublisher` | Starting map loaded, `step 100` took 60 ms |
| Linux release export, then run headless against the simulator | Works, about 158 MB with the bundled .NET runtime |

Traps found:

- **[tested]** **Export without a solution file looks like it worked.** With no `.sln`/`.slnx` in the Godot
  project folder, the export logged `C# file but no solution file exists`, ended "completed with warnings"
  and wrote a binary with no C# in it. Either format fixed it. CI has to check the output (for example that
  the `data_*` folder holds our DLLs), not only the exit code.
- **[tested]** The SDK moves build output to `godot/.godot/mono/temp/`. `.gitignore` needs `.godot/`.
- **[tested]** `dotnet sln add` maps the Godot project to `Debug` in the solution, because it has no
  `Release` configuration (it has `Debug`, `ExportDebug` and `ExportRelease`).

## Using `IStateReceiver`

- **[read]** The scene tree isn't thread-safe; other threads hand work over with `CallDeferred`
  ([thread-safe APIs](https://github.com/godotengine/godot-docs/blob/4.8/tutorials/performance/thread_safe_apis.rst)).
- **[tested]** Godot installs a `GodotSynchronizationContext`, so a plain `await foreach` in `_Ready`
  runs its body on the main thread.
- That's simple, but the loop then only reads when the main thread gets to it. The publisher disconnects a
  renderer that doesn't take a snapshot within about a second, and the simulator waits during that time. A
  scene load or a big mesh rebuild could trip it.

So **[tested]**: run the receive loop with `Task.Run`, keep only the newest snapshot in a field
(`Interlocked.Exchange`), and take it in `_Process`. Skipped snapshots cost nothing, since each one is
complete. Cancel the token in `_ExitTree`. Interpolation (below) needs the last two instead of one.

`ConnectionChanged` fires on a background thread, so it too must hand over to the main thread.

## What the snapshot lacks for 3D

Godot is y-up with -z forward, so simulation (x, y, z) becomes Godot (x, z, -y).

| Area | What's there | What's missing or has to be worked out |
| --- | --- | --- |
| Terrain | Corner heights, cell kinds | Enough for a mesh. No water level: water cells are drawn at their corner heights (0009). Tunnel portals need holes or cut-outs, on a 10 m grid |
| Roads | 3D polylines, ground/bridge/tunnel stretches, speed limit | No width, lanes or class. Junction surfaces must be built by the renderer. "Ground" allows 1 m either way (0012), so roads must be draped on the terrain or lifted to avoid clipping, matching how the mesh splits each cell into triangles |
| Bridges | Stretches with heights | Deck thickness, piers and railings can be invented by the renderer |
| Buildings | Kind and cell | No height, footprint, facing or occupancy. A box per kind will do at first |
| Agents | Position, heading, kind, state, speed, blocked | No pitch (from the height change), vehicle length (4.5 m in `AgentOptions`, not sent), or which segment it's on |
| Time | Tick, tick length, day and hour | How fast simulated time runs against real time |
| Changes | Everything, every time | Nothing says whether land, roads or buildings changed |

**Rebuilding meshes.** Rebuilding terrain for every snapshot costs far more than a frame. The renderer can
compare `Land`, `Roads` and `Buildings` with the previous ones. Better: send counters. `World` already
keeps change versions (0026), though only their sum is public and none is sent. Counters would need to
be unique across simulator restarts and `new`, or be reset on reconnecting.

**Many agents.** One node per agent won't scale far. **[read]**
[`MultiMesh`](https://github.com/godotengine/godot-docs/blob/4.8/tutorials/performance/using_multimesh.rst)
is meant for thousands of instances.

**Smooth movement.** Snapshots arrive once a second at `run` speed 1 and about ten times a second at higher
speeds (0019). The renderer should:

- draw one snapshot behind, interpolating position and heading by agent ID between the last two;
- estimate the playback rate from arrival times;
- jump instead of interpolating after a `step n`, a tick going backwards, a new map or a reconnect.

Straight-line interpolation cuts corners, and badly at high speeds (tens of metres or more per snapshot).
Fixing that needs each agent's segment and distance along it, or the path it covered since the last tick.
Godot's physics interpolation follows its own physics ticks, so it doesn't do this for us.

**Precision.** **[read]** Godot uses single-precision coordinates by default, and its docs put the
[recommended limit for a first-person game](https://github.com/godotengine/godot-docs/blob/4.8/tutorials/physics/large_world_coordinates.rst)
at 2048 to 4096 m. A city camera is more forgiving, but `new` allows maps tens of kilometres long, so the
renderer should put its origin at the map's centre.

## In-process or named pipe

| | Named pipe (renderer only) | In-process (Godot hosts the simulation) |
| --- | --- | --- |
| Changes needed | None | `CommandInterpreter` and `SnapshotBuilder` move out of the Simulator exe into a library (referencing the exe works, but is untidy) |
| Commands | Typed in the simulator, as now | Need a UI or console in Godot |
| Cost per update | Build, serialise, pipe, deserialise | Build only; the simulation needs its own thread once ticks get slow |
| Crashes and reloads | Each side restarts alone | Editor or game restarts lose the city |
| Platforms | Desktop | Desktop, Android, iOS |

**[tested]** Cost of one snapshot on a synthetic road grid (Release, 4-core VM, outside Godot; rough,
and timings varied with garbage collection):

| Map, segments, agents | JSON size | Build | Serialise | Deserialise |
| --- | --- | --- | --- | --- |
| 160 × 80, 256, 100 | 0.13 MB | 6 ms | 3 ms | 4 ms |
| 256 × 256, 1352, 1000 | 0.68 MB | 18 ms | 14 ms | 50 ms |
| 512 × 512, 5304, 5000 | 2.9 MB | 28 ms | 140 ms | 30 ms |

The pipe is fine for today's maps. At city scale (such as an OpenStreetMap import), ten full JSON
snapshots a second won't be. Splitting static and moving data (already a TODO item from 0019) helps both
options; in-process only removes the serialisation.

Keep the split in CLAUDE.md either way: the drawing code takes `SimulationSnapshot` and never touches Core.
Then in-process hosting is another source of snapshots, not another renderer.

## Export and platforms

- **[read]** C# projects export to Windows, Linux and macOS; Android and iOS are experimental
  ([C# platform support](https://github.com/godotengine/godot-docs/blob/4.8/tutorials/scripting/c_sharp/index.rst),
  [Android](https://github.com/godotengine/godot-docs/blob/4.8/tutorials/export/exporting_for_android.rst),
  [iOS](https://github.com/godotengine/godot-docs/blob/4.8/tutorials/export/exporting_for_ios.rst)).
  iOS exports only from macOS.
- **[read]** **No web export for C#**
  ([web export](https://github.com/godotengine/godot-docs/blob/4.8/tutorials/export/exporting_for_web.rst);
  the [4.8 export plugin](https://github.com/godotengine/godot/blob/4.8-stable/modules/mono/editor/GodotTools/GodotTools/Export/ExportPlugin.cs)
  lists no web platform). Work towards it exists
  ([PR 106125](https://github.com/godotengine/godot/pull/106125), seen only in search results).
- **[read]** The SDK turns on NativeAOT for iOS (`Sdk/iOS.props` in the NuGet package). Our snapshot JSON
  uses reflection, which AOT and trimming commonly break. It only matters if iOS ever serialises snapshots;
  untested.
- **[tested]** Export templates are a separate download of about 1.1 GB, and must match the editor version.
- On Linux and macOS the pipe is a socket file under the temp directory, so the simulator and the renderer
  must see the same `TMPDIR`. Sandboxed or containerised builds may not. Windows, macOS, Android and iOS
  were not tested at all.
- Real rendering (GPU, frame rate, how it looks) was not tested: headless mode uses a dummy renderer.
- **[read]** The editor can fail to reload C# assemblies
  ([issue 78513](https://github.com/godotengine/godot/issues/78513)). Keep background threads and static
  caches out of `[Tool]` scripts.

## CI

The repository has no CI yet.

1. **Compile and test**: `dotnet build` and `dotnet test` with the Godot project in the solution. It needs
   only the .NET 10 SDK and NuGet **[tested locally]**.
2. **Smoke test** (optional): run the Godot editor binary headless against the simulator, as done here, and
   fail on a timeout or a missing snapshot line.
3. **Export** (on release only): download the editor and templates, or use
   [`chickensoft-games/setup-godot`](https://github.com/chickensoft-games/setup-godot) with `use-dotnet` and
   `include-templates` **[read]**, run `--headless --export-release <preset> <path>`, and check the output
   holds our DLLs. `export_presets.cfg` has to be committed.

## Staged plan

Sizes are relative: S is a few files, M a feature like the console renderer's agents, L several of those.

| Stage | Content | Size |
| --- | --- | --- |
| 1 | Decision record. `godot/` project in the solution, pipe receiver, terrain and water mesh, orbit/pan/zoom camera | S |
| 2 | Roads as ribbons with bridge and tunnel styling, buildings as boxes, agents as simple meshes, time and connection on screen | M |
| 3 | Snapshot change counters so meshes rebuild only when needed; agent interpolation; `MultiMesh` | M |
| 4 | Junction surfaces, bridge piers, tunnel portals, corner-following movement (more snapshot fields) | L |
| 5 | Only if wanted: host the simulation in Godot, with commands and editing by mouse (library split, own thread, UI) | L |

Keep mesh geometry (ribbons, draping, interpolation) in a plain `net10.0` library where possible, so the
existing tests can cover it without the engine.

## Open questions

- Is Godot to stay a viewer, or become the game where the player builds? It decides stage 5.
- Where the project lives: `godot/` (tested) or `src/Simulacity.Renderer.Godot/`, which follows 0006's naming.
- Road width and building height: simulation data (classes, footprints) or renderer styling to begin with?
