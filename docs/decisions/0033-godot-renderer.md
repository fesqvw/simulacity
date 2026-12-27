# 0033: The Godot renderer and what snapshots gained for it

- **Status:** Accepted
- **Date:** 2026-12-27

## Context

The console was always a first front end ([0003](0003-csharp-dotnet.md), [0014](0014-renderer-view-controls.md)),
and a Godot one was planned. [The exploration](../research/godot.md) showed that Godot 4.8 (.NET) uses our
libraries as they are, and listed what the snapshot lacks for 3D: nothing says whether the static parts
changed, and there isn't enough to move agents smoothly.

## Decision

**A renderer over the pipe.** `src/Simulacity.Renderer.Godot` (`Godot.NET.Sdk` 4.8.0, in `Simulacity.slnx`)
references Contracts and the named-pipe transport, never Core. Like the console renderer it only draws; its
state is the view (camera, height colours, speed limits). The simulator doesn't change how it runs.
`dotnet build` and `dotnet test` need no Godot install.

**Engine-free geometry.** `src/Simulacity.Renderer.Geometry` (plain `net10.0`, references Contracts) holds
whatever can be worked out without the engine, so the tests cover it: coordinates, the terrain surface and
meshes, paths and ribbons, the camera's maths, and telling what changed between snapshots.

**Coordinates.** Simulation (x, y, z) is Godot (x, z, -y), with the origin in the middle of the map, as
Godot uses single precision.

**The terrain** is drawn to follow the simulation's bilinear cells: two triangles for a flat cell, otherwise
four meeting at the middle. Water cells are drawn at their corner heights ([0009](0009-3d-world.md)).

**Layers.** The scene is one camera and a list of `RenderLayer`s, one per concern (lighting, terrain,
scenery, roads, junctions, buildings, agents, text), each given every new snapshot with flags for what
changed. Nodes are made in code; the only scene file holds the root.

**Receiving.** A background task reads the pipe and keeps the newest snapshot, which the main thread takes
once a frame, so a busy renderer never holds up the simulator.

**Additions to the snapshot**, all optional as before ([0010](0010-snapshot-contents.md)):

- `Revisions`: a `World` identifier and separate counters for land, roads and buildings. The identifier is
  new for every `World`, so a restarted simulator and `new` never look unchanged. Signal lights aren't
  counted; they're read from every snapshot.
- `PlaybackSpeed`: simulated seconds per real second, set only on the frames of a `run`. A renderer draws one
  snapshot behind, blending over the ticks between two frames divided by this; otherwise it jumps.
- `AgentSnapshot.OnRoad`: the segment, direction and distance of a travelling agent, so it can follow the
  road between frames rather than cut corners.
- `VehicleLength`.

## Alternatives

- **Godot hosting the simulation:** needs a library split, a thread of its own and a command UI, and ties the
  city's life to the window's. Snapshots stay the only input, so it can be added as another source of them.
- **The renderer comparing the static parts itself:** costs time on every frame of a run and still can't tell
  a restart from no change.
- **Sending each agent's path since the last frame:** bigger, and needs the simulator to remember what it
  last sent. A road location lets the renderer work the path out from the roads it already has.
- **A plain `godot/` folder:** `src/` with the usual project name follows [0006](0006-solution-layout.md).

## Consequences

- A solution build restores Godot's NuGet packages.
- The Godot editor wants `TargetFramework` in the project file and writes `.uid` files beside scripts; both
  are committed.
- Between frames that are far apart (fast runs), an agent may pass several junctions; the renderer then has to
  find the way, or jump.
- Snapshots are still whole JSON documents; `Revisions` doesn't make them smaller.
- Pictures can be taken without a screen or GPU with `scripts/godot-screenshot.sh`.
- Exporting a standalone build isn't set up. Godot needs a solution file in its project folder for that.
