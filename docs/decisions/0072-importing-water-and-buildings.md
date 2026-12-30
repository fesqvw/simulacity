# 0072. Importing water and buildings from OpenStreetMap

- **Status:** Accepted
- **Date:** 2026-12-30

Decided while carrying out the owner's request to import water and buildings, without asking about the details.
Extends [0055](0055-openstreetmap-import.md) and changes where [0018](0018-buildings.md) says capacity comes from.

## Context

The import had roads and paths only. Real streets have canals under their bridges and many more buildings, of
many sizes, than the simulation had seen. Our land is 10 m cells that are either ground or water, a building takes
one dry cell with no road through it, and a road on the ground can't be in water ([0012](0012-bridges-and-tunnels-from-height.md)).

## Options considered

- **Capacity**: the fixed numbers per building (20 residents, 10 or 15 jobs) give central Utrecht about 200,000
  residents. *One building per footprint* loses the size of large blocks. *A capacity of its own, from floor area*,
  needs one more number on a building and in saved maps.
- **Water against quays**: *drain every cell a ground road touches* (needed anyway) leaves narrow canals as dashes.
  *Smaller cells* cost four times as much everywhere. *Move the water aside* keeps them mostly whole.
- **Commuter demand**: keeping every home-and-workplace pair took 56 s and 3.9 GB. *Cap the buildings or pairs*
  would change who works where. *Match in rings of growing distance* gives the same answer.

## Decision

**Reading.** The importer also reads multipolygon relations (XML and PBF), waterway lines, and building and land
use areas. It reads a file three times (relations, ways, nodes).

**Water.**
- Areas tagged `natural=water`, `waterway=riverbank` or `dock`, or `landuse=reservoir`: a cell is water if its
  middle is inside, by the even-odd rule, so islands stay dry. Outlines that the file has only part of are closed
  by joining the nearest loose ends.
- River and canal lines (and streams or ditches that state a `width`): water within half the width, and along the
  line itself. Where a road or path runs through a cell on the line, the water moves to a free cell beside it.
  Covered, tunnelled and intermittent water is left out.
- Then **every cell where a road or path runs on the ground is drained**, so the world's rule holds. Bridges and
  tunnels are still worked out from height and keep the water.
- Footpaths with a negative `layer` and no tunnel, such as wharves, are dropped: on flat ground they would fill
  the canal.

**Buildings.**
- Sheds, garages, roofs and the like, and footprints under 30 m², are left out.
- The type comes from the `building` value, else `shop`, `office` or `amenity`, else the land use round it, else
  residential.
- A footprint takes each free cell whose middle it covers. One that covers none takes its own cell or a free one
  next to it. Small ones that share a cell make one building.
- Its **floor area** (footprint times `building:levels`, else height / 3, else 2) is shared among its cells.
  `Building.Capacity` is that area at 50 m² a resident, 40 m² a commercial job and 80 m² an industrial one. These
  are placeholders. Buildings made by command keep the numbers of 0018. Saved maps go to version 3, which holds
  the capacity; 1 and 2 are still read.

**Commuters.** `CommuterAssignment` matches within 125 m, then 250 m and so on to the longest commute, leaving out
homes and workplaces that are full. The flows are the same as from all pairs at once. At the start of a day with no
change to the world it keeps the plan and only goes over the groups.

## Consequences

Measured on 2 × 2 km of central Utrecht (201 × 201 cells, 2,909 segments), Release build, 4 sandbox cores shared
with other work, so times are rough:

| | |
|---|---|
| Buildings | 10,887 footprints, 13,575 sim buildings (9,836 homes, 3,024 commercial, 715 industrial) |
| Demand | 46,005 residents, 21,797 jobs, about 6,500 commuter groups, at most about 1,850 on the way at once |
| Read and import a 12 MB city-wide PBF | 5 to 10 s |
| Commuter plan | about 7 s and under 0.3 GB (was 56 s and 3.9 GB with the same buildings) |
| Ticks | 300 ticks of the morning peak in under 4 s, the worst tick under 0.2 s |
| Start of a day | about 1.5 s (choosing how each group goes) |
| Snapshot | 2.5 MB of JSON (2.0 MB without water and buildings), about 40 ms to build and 50 ms to serialize |

- **Switching commuters on, and any edit while they are on, stalls for several seconds** on a map this size. An
  incremental plan would fix that.
- Snapshots carry every building every time, which limits how many frames a second a large map can send.
- **Narrow canals between close quays are still broken in places**: a 10 m cell can't fit between lines 15 m apart.
  Smaller cells (`cell=5`) help at four times the cells.
- A road over water with no bridge tag becomes a dam.
- Demand is only as good as the floor area: most buildings don't say how many floors they have, and a shop with
  flats above is all one or the other.
- Heights are still flat, and coastlines (`natural=coastline`) are not read, so the sea isn't water.
