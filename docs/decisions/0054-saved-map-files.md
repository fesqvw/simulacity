# 0054. Saved maps are a versioned, gzipped binary file

- **Status:** Accepted
- **Date:** 2026-12-29

Decided without the owner, who asked not to be consulted.

## Context

[0013](0013-map-scripts.md) made maps scripts of commands and said a large map would need another format. An
imported city must be kept without its source file, load quickly, and carry its credit
([data and licensing](../research/osm/data-and-licensing.md)).

## Options considered

- **A command script**: goes through `AddRoad`, needs a line per height corner, and renumbers.
- **JSON, gzipped**: readable, but in a measurement of a 10 km map three times slower to load and no smaller
  ([import pipeline](../research/osm/import-pipeline.md)).
- **Re-import the source at every start**: no format, but a map would change whenever the importer did.
- **Gzipped binary**: small, fast, and needs nothing outside the base library.

## Decision

- A saved map (`.smap`) is a gzip stream of little-endian values: the magic `SMAP`, a version, the credit
  and source, the grid and heights, then each list of `MapData` ([0053](0053-bulk-loading-a-world.md)) as a
  count followed by its items. It lives in `Simulacity.Core` (`Maps/MapFile.cs`).
- Coordinates and heights are `double`, so a map loads exactly as it was saved.
- A file may come from anywhere: the reader checks the grid against the limits of
  [0027](0027-input-and-snapshot-limits.md), bounds every count, never makes room for more than it has
  read, and rejects short or long files.
- The simulator has `save <file>`; `load` and `--map` tell a saved map from a script by the gzip header.
- A change to the format raises the version. Readers should go on reading older versions.

Scripts stay for hand-made maps, and are still what the starting map is.

## Consequences

- A saved map can't be read or edited by hand.
- A saved imported map holds OpenStreetMap data: whoever passes it on must do so under the ODbL.
