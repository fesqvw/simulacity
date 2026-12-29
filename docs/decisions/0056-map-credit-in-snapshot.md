# 0056. The snapshot carries the map's credit

- **Status:** Accepted
- **Date:** 2026-12-29

Decided without the owner, who asked not to be consulted.

## Context

OpenStreetMap data is under the ODbL, which asks for credit wherever a map made from it is shown. The
renderers draw only what a snapshot holds ([0010](0010-snapshot-contents.md)).

## Options considered

- **A fixed line in each renderer**: wrong on maps that owe no credit.
- **An optional string in the snapshot**, from the loaded map.

## Decision

`SimulationSnapshot.Attribution` is `MapInfo.Attribution` of the world's map, or null. The console renderer
shows it at the start of its first line. The 3D renderer shows it in the bottom right corner, and keeps it
when the other text is hidden.

## Consequences

- A saved map keeps its credit, and a new or scripted map has none.
- Editing an imported map keeps the credit.
