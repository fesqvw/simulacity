# 0019. Agents in snapshots, and the commands to add, send and run them

- **Status:** Accepted
- **Date:** 2026-12-21

This was decided autonomously, during an experiment while the owner was away. The owner can overturn any part of it with a new decision.

## Context

[0017](0017-routing-and-agents.md) gave the core agents that follow routes through the road network, and said that nothing yet sends their positions to the renderer. This wires them into the front end: the snapshot ([0010](0010-snapshot-contents.md), extended for buildings by [0018](0018-buildings.md)), the simulator's commands ([0004](0004-console-front-end.md)) and the renderer ([0014](0014-renderer-view-controls.md)). The open questions were:

- What does a snapshot say about an agent, and how does it carry the simulated time?
- How does a command name a road node, given that map scripts must not depend on node IDs (CLAUDE.md, [0013](0013-map-scripts.md))?
- When does the simulator publish while time advances, and can it run in real time without a second thread, since it reads commands with a blocking `ReadLine`?
- How does the renderer draw something that moves over a map where a character is already 5 to 40 m wide?

## Options considered

- **The agent in the snapshot**
  - *Everything the core knows* (route, destination, speed, progress): lets a renderer draw routes, but ties renderers to how the core plans, and makes every snapshot bigger.
  - *Only what's needed to draw it*: ID, kind, position (x, y and z), heading and state. Enough to draw a glyph now and a 3D model later, and it costs about 100 bytes an agent.
- **Elapsed time in the snapshot**
  - *`ElapsedSeconds`*: simplest to show, but an older sender that has no such field would read as time 0 at tick 50.
  - *`TickSeconds`, with a default of 1*: the renderer computes time as `Tick × TickSeconds`. The only tick length ever used before this was 1 s, so older data reads correctly.
- **How commands name nodes**
  - *Node IDs only*: a map script that adds agents would break whenever its roads were renumbered.
  - *Node IDs, or a position `x,y[,z]` where a node already is*: the same notation as `road`, so map sections stay independent of node numbers. Unlike `road`, an agent command never adds a node, because an agent standing on a spot with no road isn't useful. It reports that there is no node there.
- **Publishing while time advances**
  - *After every tick*: smooth, but a 1000-tick `step` would serialise the whole map (land and roads dominate the JSON) a thousand times, to be shown for an instant.
  - *Once at the end of a `step`*: cheap, and as `step` already worked. For `step`, nobody is watching the frames between.
  - *For `run`, every few ticks at a capped rate*: smooth enough to watch, and bounded however fast the clock runs.
- **Real-time running**
  - *A timer or background thread that steps the simulation*: needs locking around the interpreter, which is single-threaded by design, because commands and ticks would race.
  - *A blocking `run` command in the existing loop*: the simulator can't take commands while it runs, but it's simple and there are no races. Ctrl+C stops it, through a cancellation token, instead of exiting.
- **Drawing**
  - *Heading arrows or a unit shape*: the heading is sent but a character can't show it well at map scale.
  - *One character per agent*, `p` and `v`, in the same style as the building letters: it works without colour, with colour added for a terminal.

## Decision

- **Snapshot.** `SimulationSnapshot` gets two init properties after `Buildings`, so existing constructions and older JSON still work:
  - `Agents`: a list of `AgentSnapshot(Id, Kind, Position, Heading, State)`, sorted by ID. `Position` is the same x, y, z in metres as the road nodes. `Heading` is radians counter-clockwise from east, in (-π, π], as in 0017. `Kind` is `AgentSnapshotKind` (`Person`, `Vehicle`) and `State` is `AgentSnapshotState` (`Idle`, `Travelling`, `Arrived`). They mirror the core's `AgentKind` and `AgentState` under different names, since the front ends import both namespaces, like `BuildingKind` against `BuildingType`. A missing or null list reads as empty.
  - `TickSeconds`: the simulated time one tick covers, default 1. The simulator sends `Simulation.TickSeconds`. `Tick` was already there.
  - It is still length-prefixed JSON ([0010](0010-snapshot-contents.md)). Adding agents doesn't change how often snapshots are sent: still after every change, and the snapshot is still complete by itself.
- **Commands** (the simulator is still the only thing that changes the simulation):
  - `agent <person|vehicle> <node>` adds an idle agent at a road node. The kind is case-insensitive, like land and building types. Agents get IDs `a1`, `a2`…, in order.
  - `send <agent> <node>` sends an agent to a node along the shortest route (0017). It reports the length of the route, or fails if there is no road route, leaving the agent as it was. Sending an agent to the node it is at arrives it at once.
  - `agents` lists each agent with its kind and what it is doing: where it's heading, how far along it is, and its position.
  - `<node>` is `n1` (the letter is optional) or a position `x,y[,z]` where a node is. `<agent>` is `a1` or `1`.
  - `step [n]` is unchanged, apart from its reply, which is now the tick, the simulated time and the number of agents. It publishes once, after the last of its steps.
  - `run <seconds> [speed]` steps for that many seconds of simulated time (rounded up to whole ticks, at most a day), waiting between frames so that it takes `seconds / speed` of real time. Speed is a multiple of real time, from above 0 to 1000, and defaults to 1. It publishes after every tick at 1×, and at higher speeds it groups ticks so it publishes at most about ten times a second (`speed × 0.1 s` of simulated time a frame), plus a last frame. Ctrl+C while it runs stops it, publishes what has been stepped, and reports `Stopped after`, which is not a failure. Ctrl+C at the prompt still exits.
  - `run` is only available when typed. A map script that runs it fails, which also keeps the clock out of map scripts. A map script *can* `step`, but the starting map doesn't, so the city begins at tick 0 with its agents already sent and not yet moving.
  - There is no `remove-agent` or `pause`. The core has no way to remove an agent (0017 doesn't offer one), and stopping a `run` with Ctrl+C is the pause. Both can come when needed.
- **The renderer** draws a person as `p` and a vehicle as `v`, one character at the agent's position, over everything else, including nodes and bridges. Where a person and a vehicle share a character the vehicle shows. An agent in a tunnel is drawn like any other, so the map shows where it is but not that it's underground. It has a key line under the map in the same style as the buildings' (person in yellow, vehicle in cyan, with dark text, brighter than the height and building colours), and its info line gains `Time h:mm:ss` and `Agents: N (M travelling)`. The area around the map is one line taller for the extra key. `H` still turns the height colours off, and agents keep their own colours with them. The renderer still never references `Simulacity.Core`.
- **The starting map** gets an agents section ([0013](0013-map-scripts.md)): two people and four vehicles, each sent somewhere over the bridge, through the tunnel, over the hill or across downtown. They are given routes by position, and don't move until the clock does.

## Consequences

- A renderer can draw any single snapshot with its agents. Draw rates are a decision for the sender, which `run` makes cheap by capping them; `step` skips the frames between.
- The simulator is unresponsive while `run` is running, apart from Ctrl+C. If that gets in the way, the loop will need to read commands on another thread, and the interpreter will then need to guard the simulation against being changed while a tick runs.
- `run` doesn't make up for time spent publishing or stepping, so a slow publish makes it run slower than the speed asked for. Fine for watching, but not a clock to rely on. The simulation itself is exact, because a tick is a fixed 1 s ([0017](0017-routing-and-agents.md)).
- A `p` or `v` can hide the road, building or node under it, so some of the map is covered at a glance while agents are on it. Zooming in separates them. The agent count and time on the info line don't depend on that.
- Agents don't see each other yet, so two can share a character and a spot ([0017](0017-routing-and-agents.md)). (Vehicles keep apart since [0021](0021-vehicle-collision-and-queueing.md); people can still share a spot.)
- The snapshot's size now grows with the agents. A city with many thousands of them would justify sending positions alone between full snapshots, which would be a new decision.
- `AgentSnapshotKind` and `AgentSnapshotState` have to be kept in step with the core's, which `SnapshotBuilder` enforces with an exhaustive switch that throws on an unmapped value.
