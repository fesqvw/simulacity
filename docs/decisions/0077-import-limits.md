# 0077. Limits on an import, and reporting what is left out

- **Status:** Accepted
- **Date:** 2026-12-31

Decided while carrying out the owner's request to fix what a review found, without asking about the numbers.
Extends [0055](0055-openstreetmap-import.md) and [0072](0072-importing-water-and-buildings.md).

## Context

An imported file is untrusted. PBF blocks were bounded but the file as a whole was not, a long way took
quadratic time, and some things were left out without the report saying so.

## Options considered

- **One cap on the file's size**: simple, but a small compressed file can unpack to anything, and what an
  import costs depends on what is in it more than on its size.
- **Caps on what is kept and on the work done**, each far above real data.
- **Over a cap, leave the thing out** or **refuse the file**.

## Decision

- `OsmLimits` holds the caps. A way of more than 10,000 nodes (OpenStreetMap allows 2,000) or a multipolygon of
  more than 20,000 ways is left out and reported. Everything else refuses the whole import, with a message that
  names the limit, as half a map would be no use:
  - kept: 10 million nodes, 2 million ways listing 20 million nodes, 200,000 multipolygons listing 2 million
    ways, 10 million tags of 200 million characters;
  - PBF blocks unpacking to more than 4 GiB, XML over 4 GiB or nested deeper than 100;
  - 10,000 km of roads and paths in the area, 2 million pairs of them near enough to meet or 300 million pairs
    of their straight pieces (the world compares whatever lies near together);
  - a count of the steps taken working out which cells water, buildings and land use cover.
- Steps that were quadratic in the length of a way or an outline are no longer, or are bounded: a thinned road
  keeps a point at least every 500.
- The report also counts buildings centred outside the area, outlines not closed, with too many loose ends or
  enclosing nothing, water and waterways outside the area or too small for a cell, marked crossings with no road
  either side, lanes over 4, pieces with no length, and what the reader skips.

## Consequences

- A 12 MB extract of Utrecht and its province uses at most about a tenth of each cap: 887,000 nodes, 1.3 million
  listed nodes, 814,000 tags, and for 10 × 10 km of it 1,400 km of road, 61,000 nearby pairs and 10 million
  steps of area work. Its maps are the same as before.
- A file made to do harm can still take tens of seconds and a gigabyte or two before it is refused.
- A country's extract may be over the caps even for a small box, as everything in the file is read: cut the
  area from it first.
- The caps can be changed only in code.
