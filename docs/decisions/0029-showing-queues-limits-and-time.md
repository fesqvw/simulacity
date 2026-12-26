# 0029. Showing queues, speed limits and the time of day, and removing agents

- **Status:** Accepted
- **Date:** 2026-12-26

This was decided autonomously, as the owner asked for decisions to be taken without consulting them.

## Context

The core has vehicle queues ([0021](0021-vehicle-collision-and-queueing.md)), speed limits ([0022](0022-speed-limits.md)) and a daily clock ([0020](0020-commuters.md)), and can remove an agent, but the front ends showed and offered none of it. The renderer may only use what one snapshot says ([0010](0010-snapshot-contents.md)), and a character is often wider than a vehicle.

## Options considered

- **Held-up vehicles**: a colour alone (invisible without colour), or a letter of their own with a colour.
- **Speed limits**: colouring roads by limit (clashes with the height colours and is invisible without colour), always drawing digits (hides which roads are bridges and tunnels), or a view toggle that draws digits.
- **Time of day**: working it out in the renderer from the tick (it can't know when commuters were switched on), or sending it.
- **Removing a commuter's agent**: refusing it, or teaching the commuter system to cope.

## Decision

- **Snapshot.** All additions are optional, so older data still reads: `RoadSegmentSnapshot.SpeedLimit` (m/s, or null), `AgentSnapshot.CurrentSpeed` (m/s) and `IsBlocked` (both only for travelling agents), and `SimulationSnapshot.Clock` (day from 0 and hour; null while commuters are off, as there is no calendar then).
- **Held-up vehicles** are drawn as `q` in orange, over other agents, so a queue isn't hidden by a moving vehicle in the same character. The info line counts them, and how many of them are stopped (under 0.1 m/s). "Held up" is the core's `IsBlocked` in the last tick: a follower that has settled behind a leader at its own speed doesn't count.
- **Speed limits** are shown while `L` is on: every road with a limit is drawn as the limit in tens of km/h, rounded, `1` to `9`, or `+` above that. Roads without one keep `#`, `=` and `:`. The toggle is view state, like `H`.
- **Info line.** It starts with the day and time, when there is one. The old `Time` is now `Elapsed`, to tell the two apart. What changes most comes first, since a narrow window cuts the end off.
- **`remove-agent <agent>`** takes an agent off the map. It refuses a commuter's agent: the commuter system owns it and would wait for ever for it to arrive. `commuters off` removes them all.

## Consequences

- With `L` on, limited bridges and tunnels look like any other limited road.
- Limits that round to the same ten look alike.
- A single commuter can't be removed. Doing that would need a method on the commuter system.
