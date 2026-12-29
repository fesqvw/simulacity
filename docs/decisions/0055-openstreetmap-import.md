# 0055. Importing OpenStreetMap: roads and paths on flat ground

- **Status:** Accepted
- **Date:** 2026-12-29

Decided without the owner, who asked not to be consulted.

## Context

The first import step ([walking and transit](../research/osm/walking-and-transit.md)) has to turn real
streets into our roads, footpaths, pavements and crossings. OSM holds much that the simulation can't yet
express, has no heights to speak of, and its files are untrusted input.

## Options considered

- **A library for OSM files** (OsmSharp and the like): less code, but a dependency to keep, for two formats
  of which we need a small part.
- **Read them ourselves**: XML with the framework's reader; PBF is a few protobuf messages in zlib blocks.
- **Refuse what we can't express**, or **approximate it and say so**.

## Decision

- `Simulacity.Import.Osm` references only `Simulacity.Core` and makes a `MapData`
  ([0053](0053-bulk-loading-a-world.md)). It reads OSM XML and PBF (zlib or raw blocks) itself, with bounded
  sizes and no DTDs. The same file gives the same map.
- The area is a box in degrees, else the bounds the file states. Metres come from an equirectangular
  projection about the box's middle latitude. The limits of `new` apply to the size.
- What becomes a road or a footpath, and the pavements and crossings, follow the table in
  [walking and transit](../research/osm/walking-and-transit.md). Ways meet only at shared nodes.
- **Approximate and report.** One-way streets are two-way with one lane each way, roundabouts are ordinary
  roads, signals and stop signs are left out. A road with no limit gets one only for motorways (100 km/h),
  trunk roads (80) and living streets (15). The report counts everything dropped or changed, and why.
- **Flat ground.** Only ways tagged as a bridge or a tunnel leave it; `layer` alone does nothing. They climb
  over at most 30 m from where they meet the ground, to 6 m a layer, and a short one to no more than
  3 m or about 1 in 3 of its length, so canal bridges stay low.
- Pieces under 1 m are taken out, loops are split in two, and parts of the network joined to nothing else
  and under 100 m in all are dropped. Larger separate parts stay.

## Consequences

- Vehicles drive the wrong way down one-way streets until those are built, which also has to come before
  bus lines from routes.
- Dual carriageways are two two-way roads, and junctions with them are several small junctions.
- Some real routes are impossible: parts reached only through what was dropped or cut off stay separate.
- The canals aren't there, so their bridges are humps over nothing until water is imported.
- Bridge heights are guesses: where a way passes under a bridge's ramp, it is reported as meeting without
  a junction.
