# 0068. The console renderer draws the map to size when zoomed in

- **Status:** Accepted
- **Date:** 2026-12-29

## Context

The console renderer drew one character per thing: a road was a line one character wide, and a vehicle one letter. The closest zoom, four rows per cell ([0014](0014-renderer-view-controls.md)), only spread those characters out. The user asked to zoom in further and see more detail. The snapshot already says how many lanes a road has, their turn arrows, where vehicles are along them and how long they are.

## Options considered

- **Add more detail to the one drawing**: each thing would need a rule for every scale, and the overview, which reads well, would change.
- **A second drawing for close scales**: the overview stays as it is, and the close one fills shapes measured in metres.
- **Work out junctions and stop lines again in the console**, or **use `Renderer.Geometry`**, which the 3D renderer already uses for them and which depends only on the contracts.
- **ASCII only**, or **box-drawing, block and arrow characters**: ASCII has too few characters that can be told apart to show pavements, lines, stripes and track.

## Decision

- From **3 m per row** the map is drawn by `DetailView`: everything is filled or lined at its size in metres, and a character shows what covers its middle. From **1.5 m per row** it adds lane dividers, stop lines and turn arrows. Coarser scales are drawn by `MapView` as before.
- Zooming goes to **0.625 m per row** (or four rows per cell, if that is closer), still around the middle of the view.
- The console renderer references **`Renderer.Geometry`** for the road layout, crossings and lane sizes, so both renderers put them in the same places. It still never references `Core`.
- Close up it prints **UTF-8** box-drawing, block and arrow characters. Colour adds to them but isn't needed to tell them apart.
- The layout is kept between snapshots while their land and road revisions stay the same, and only the screen lines that changed are written again.

## Consequences

- A terminal or font without these characters shows the close-up view badly; the overview is still plain ASCII.
- A vehicle in the middle of a turn is drawn along the two roads, not along a curve, and its back reaches straight past the start of its road.
- Buildings are drawn in their cell less what roads and paths cover, so one beside a road looks narrow.
- New things in a snapshot have to be drawn twice in the console, in both drawings.
