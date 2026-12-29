# 0053. Whole maps are bulk-loaded, joining nothing

- **Status:** Accepted
- **Date:** 2026-12-29

Decided without the owner, who asked not to be consulted.

## Context

The only way to build a world was road by road. `World.AddRoad` joins roads that cross at the same height
([0011](0011-roads-meet-at-crossings.md)), refuses overlaps ([0025](0025-junction-heights-and-overlaps.md))
and stops at the first problem of each road. An imported or saved map already says which roads meet, must
load as it is, and should report everything wrong with it at once.

## Options considered

- **Replay through `AddRoad`**: keeps one way in, but invents junctions wherever guessed heights happen to
  meet, splits segments and renumbers.
- **Let callers use `AddNode` and `AddSegment`**: nothing checks the rules, and one broken road later makes
  unrelated edits fail.
- **A bulk load on `World`** that adds everything as given, then checks all of it.

## Decision

- `MapData` holds a whole map as plain data: land, nodes, segments, buildings, signals, crossings, turn
  arrows, stops, lines and where it came from. Things refer to each other by index; IDs are given on loading.
- `World.Load(data)` joins nothing: segments meet only where they name the same node. `World.Check(data)`
  gives every problem without loading, and `World.Export()` takes a world out again.
- **Errors refuse the whole map**: a road at ground level in water, a building in water or with a road
  through it, rail sharing a node with a road or path, and a rail bend sharper than a train takes. Whoever
  made the data repairs it or leaves things out.
- **Warnings don't**: segments that cross or touch at the same height with no node, segments lying along
  each other, and nodes in one place. The world copes: they just aren't joined.
- Where the data came from (`MapInfo`: a credit and a source) is part of the world, so it is saved with it
  and can be shown.

## Consequences

- A loaded world can hold roads that `AddRoad` would have refused, such as two crossing without a junction.
- Stops are loaded where the data says, without the clearance checks of `AddStop`, as roads edited after
  a stop was made may already break them.
- Agents, commuters and the clock are not part of a map: a map is a starting state, not a saved game.
