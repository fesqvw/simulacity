# OpenStreetMap import: the pipeline

Research and design (2026-12-27), against commit `499cb0f`. No product code changed, and nothing here is an accepted decision. It builds on [../openstreetmap.md](../openstreetmap.md).

## Summary

- A throwaway importer (C#, against the real `Simulacity.Core`) imports 1–2 km of real OSM data in under a second, with **no broken water or building rules** once a few cells under quays are drained and a few buildings are moved or dropped.
- Road topology was cleaner than [the earlier note](../openstreetmap.md) expected: no crossing without a junction and no overlap in either real extract.
- Buildings were less of a problem too: with a fallback to a neighbouring cell, 1 of 404 and 0 of 1,877 were lost. **Capacity is the real problem**: the fixed numbers are wrong by 1.4 to 13 times.
- Roads **must** be densified onto terrain. Without it, gentle synthetic hills turned up to 7 of 47 km of ordinary road into false bridges and tunnels.
- Saved maps: a gzipped binary file is recommended. The snapshot, not loading, is what limits map size.

## 1. Method and data

The OSM hosts (Geofabrik, Overpass, the API) are refused by this environment's network policy. The `pyrosm` 0.29.1 package on PyPI ships two real extracts, which were converted to `.osm` XML with `pyosmium`:

| Extract | Where | Box | Nodes / ways / relations | Character |
|---|---|---|---|---|
| `Helsinki.osm.pbf` | central Helsinki | 1.0 × 1.7 km | 24k / 5.1k / 620 | coast, bridges, tunnels, one-ways, big blocks |
| `test.osm.pbf` | a Finnish town (60.53° N, 26.95° E) | 2.2 × 2.2 km | 14k / 2.7k / 5 | detached houses |

The extracts' age and clipping method are unknown, and the data may be filtered. Terrain was synthetic (no DEM host is reachable). Coastline, multipolygon and terrace cases were also checked with small synthetic files, which gave the expected water cell counts. Two towns in one country are a small sample: dense old towns, motorway interchanges and large rivers are not covered.

The prototype is not kept. It simplified some things that the design below does properly: bridge heights (section 6), no DEM file reader, no PBF, no access tags.

## 2. What broke our rules, and how often

10 m cells, flat terrain.

| Problem | Helsinki | Town | Repair |
|---|---|---|---|
| Road segments after splitting | 1,112 | 378 | |
| Crossing at the same height without a junction | 0 | 0 | report |
| Overlapping segments | 0 | 0 | report |
| Replay of the split segments through `World.AddRoad` (without buildings), in file and shuffled order: refusals / invented junctions | 0 / 0 | not run | |
| Road at ground level in water, before draining | 6 segments | 0 | drain cells (3 cells) |
| Road pieces with a node missing from the extract | 164 | 280 | cut the way there |
| Buildings eligible (of building features) | 404 (450) | 1,877 (2,171) | |
| Centroid cell has a road / a building / water | 6 / 4 / 3 | 19 / 3 / 0 | try other cells |
| Buildings lost after the fallback | 1 | 0 | |
| Buildings dropped for missing nodes (edge of extract) | 48 | 48 | |
| Building footprints under 20 m² / sheds and garages, skipped | 31 / 15 | 290 / 4 | |
| Coastline ends inside the box | 6 ends, up to 17 m short | none | snap to edge |
| Segments without a numeric `maxspeed` | 224 (20%) | 374 (99%) | default by class |
| Level defaulted (no `building:levels` or `height`) | 263 | 1,867 | assume 2 |
| Building type guessed from `building=yes` or unknown | 360 | 969 | landuse, else residential |

The speed and tag rows matter most: class defaults and guesses decide much of the result.

### Cell size

| Cells | Helsinki: at centroid / moved / lost | Town: at centroid / moved / lost |
|---|---|---|
| 5 m | 396 / 7 / 1 | 1,873 / 4 / 0 |
| 10 m | 391 / 12 / 1 | 1,855 / 22 / 0 |
| 15 m | 385 / 18 / 1 | 1,652 / 225 / 0 |
| 20 m | 349 / 50 / 5 | 1,296 / 551 / 30 |

Use **10 m**. 5 m gains little and takes four times the cells (the limit is 1,000,000, [0027](../../decisions/0027-input-and-snapshot-limits.md)). In a synthetic street of 6 m terraced houses, 10 m cells placed 180 of 300 at the centroid and moved the other 120 next door; 15 m cells lost 115.

### Fragments

The road graph is nearly one piece: the largest component holds 98% of road length in Helsinki (8 components, 6 of them under 200 m) and 96% in the town (7, 3 under 200 m). Clipping to a smaller box makes it much worse:

| Box, as a share of each side | 100% | 75% | 50% | 25% |
|---|---|---|---|---|
| Helsinki, largest component (length) | 98% | 90% | 69% | 95% |
| Helsinki, largest one-way strongly connected part (nodes) | 89% | 75% | 49% | 81% |
| Town, largest component | 96% | 86% | 63% | 79% |
| Town, largest one-way strongly connected part | 88% | 75% | 38% | 63% |

So cutting at the boundary strands many roads, and **one-way streets will strand more** (Helsinki has 57 strongly connected parts even uncut). The importer should drop small components, and once one-way exists, fetch a margin around the wanted area before cutting, or make cut one-way roads two-way near the edge.

Buildings can mostly reach the main component: within 100 m (`CommuterOptions.AccessDistance`), 1 of 403 in Helsinki had no access node and 4 opened onto a fragment. In the town, 254 of 1,877 had none within 100 m (988 within 50 m, 4 within 200 m), because access is only at nodes ([0018](../../decisions/0018-buildings.md)) and country roads have few. Access to any point on a road is needed, or the importer should split long segments (say every 100 m).

## 3. Bulk loading a World

`RoadNetwork.AddRoad` is fast enough (31,000 segments in 0.66 s, against about 0.08 s for `AddSegment`) and refused nothing on the Helsinki segments. The case for bulk loading is therefore not speed or observed failures:

- OSM's topology is authoritative: a shared node is a junction. `AddRoad` would invent a junction wherever our guessed heights happen to meet, split segments and change IDs.
- `AddRoad` stops at the first problem of each road. A loader should report all of them.
- A saved map must load exactly as it was saved.

**But violations must not be loaded.** `World.SetLand` and `SetCornerElevations` re-check every road near a change, so one bad road would make unrelated edits fail (the problem [0025](../../decisions/0025-junction-heights-and-overlaps.md) fixed for junctions). The importer repairs or drops; the loader verifies and refuses.

| Check | On load | Who repairs, in the importer |
|---|---|---|
| Grid within 4000 cells a side and 1,000,000 in all, cell size 1–1000 m | reject the file | choose the box |
| Numbers finite and within ±10,000,000; enums known | reject | |
| Node IDs unique; segment ends exist and differ; speed limits in range | reject | split loops |
| Building cell inside the grid, at most one per cell | reject | fallback cells |
| Road at ground level over water | reject | drain cells |
| Building on water, or with a road through it at ground level | reject | move or drop the building |
| Crossing at the same height away from a shared node; overlap; two nodes within 1 cm | warn | drop duplicates, merge coincident nodes, report the rest |
| Component smaller than a threshold | not checked | drop |

The last group is only a warning because `World` can survive it (the roads just don't connect). Quantise heights to what the file stores **before** validating, so a saved map passes again when reloaded.

Cost of the water and building checks at 1,000,000 cells, 31,000 segments and 100,000 buildings: roads against water 0.29 s, buildings (through `AddBuilding`, on random data that refused some) 0.80 s. The crossing check was not timed at that size.

## 4. Saved map format

Binary round trip of land, heights, nodes, segments with points, and buildings. Release build, 4 cores, best of 3 reads in one process (the first read of the small files is up to 70 ms because of JIT). "Load" is reading plus building the `World` through `AddNode`, `AddSegment` and `Buildings.Add`, without validation.

| Format | Helsinki (1.1k segments) | 10 km synthetic (31k segments, 264k points, 100k buildings, 1M cells) |
|---|---|---|
| JSON | 0.64 MiB, 15 ms | 22.4 MiB, 296 ms |
| JSON + gzip | 0.27 MiB, 22 ms | 7.2 MiB, 345 ms |
| Binary | 0.21 MiB, 2 ms | 10.9 MiB, 97 ms |
| Binary + gzip | 0.17 MiB, 4 ms | **6.2 MiB, 148 ms** |
| For scale: one snapshot | 1.3 MiB | **50 MiB**, 0.65 s (limit 64 MiB) |

Binary stored corner heights as `float` and everything else as `double`; JSON stored all as `double`, with cells as base64.

Other options, not measured:

- **Command script** ([0013](../../decisions/0013-map-scripts.md)): goes through `AddRoad`, names ends by position, needs one `height` line per corner, and renumbers. Rejected as 0013 already foresaw.
- **Re-import the OSM file at every start**: no format, but slower, needs the DEM too, and a map would change when the importer does.
- **SQLite or MessagePack**: a new dependency for no need yet.

**Proposal:** gzip around a little binary format. JSON is three times slower to load and no smaller compressed; its one advantage, being readable, can come from a `describe` option on the importer. Keep `double` for x, y, z (`float` is about 1 mm at 10 km, and rules use 1 cm).

```text
(gzip stream)
  magic "SMAP", int32 version = 1
  string metadata (JSON): name, source, attribution, licence, south/west/north/east, projection, importer version
  int32 width, int32 height, double cellSize
  byte[width*height] cells            row by row from the south
  float[(width+1)*(height+1)] heights
  int32 count, nodes:     int32 id, double x, y, z
  int32 count, segments:  int32 start, int32 end, double speedLimit (0 = none), int32 n, n * (double x, y, z)
  int32 count, buildings: byte type, uint16 x, uint16 y
```

New model fields (one-way, road class, lanes, building capacity, signals) each bump `version`; the reader accepts older versions. Segment and building IDs are assigned on load, in file order: a map is a starting state, not a saved game. A reader must check counts against limits before allocating, and reject trailing or missing bytes.

## 5. Projection, clipping, water

### Projection

Local equirectangular about the box's middle latitude φ, using the WGS84 radii of curvature, origin at the south-west corner:

```text
s = sin φ; d = 1 - e² s²                   a = 6378137, e² = 0.00669437999014
mPerDegLat = π/180 · a(1 - e²) / d^1.5
mPerDegLon = π/180 · a cos φ / √d
x = (lon - west) · mPerDegLon;  y = (lat - south) · mPerDegLat
```

Worst length error over 3,000 random 100 m lines, against a geodesic (`geographiclib`):

| Latitude, half-size of map | This | Sphere, R = 6371 km | Web Mercator |
|---|---|---|---|
| 51°, 1 km | 0.02% | 0.33% | 59% |
| 51°, 10 km | 0.19% | 0.50% | 59% |
| 70°, 10 km | 0.43% | 0.83% | 193% |

No library is needed. Store the box and the projection name in the file.

### Box and clipping

- The box comes from `--bbox`, else the file's `<bounds>`. **Not** from the node extremes: extracts include whole ways that stick out (the prototype did this and got an inflated box).
- Width and height are rounded up to whole cells.
- **Roads:** clip each straight piece to the box (Liang–Barsky) and give each cut a new dead-end node. Also cut where a node is missing from the file. A way that leaves and returns becomes several runs.
- **Buildings:** keep those whose centroid is inside; drop those with missing nodes.
- **Water polygons:** no clipping needed; rasterisation is limited to the grid. A ring with missing nodes or an unclosed multipolygon is closed with a straight line and reported (9 building rings and 2 missing member ways in Helsinki; no broken water). A large lake cut by the extract can then be badly wrong, so report its area.

### Water

1. **Coastline** (`natural=coastline`, water on the **right**):
   1. Join ways end to start only; never reverse one.
   2. Clip chains to the box, giving open runs. Closed chains wholly inside are islands (counter-clockwise).
   3. If a run ends inside the box, extend it to the nearest edge, but **fail if that is more than 100 m** (the data is broken).
   4. From each run's exit, walk the box edge **clockwise** to the next run's entry, adding corners passed; repeat until back at the start. Fill the rings.
   5. Take island rings back out. Islands with no open run mean the whole box is sea apart from them.
   6. A box wholly at sea with no coastline in it cannot be detected; take a `--sea` flag.
2. **Areas:** `natural=water`, `waterway=riverbank|dock`, `landuse=reservoir|basin`, as closed ways or `type=multipolygon` relations. Join member ways into rings (either direction), then fill all rings of one feature together with the even-odd rule, which handles holes without trusting `inner`/`outer` roles. Fill each feature separately and take the union. A way used as an outer member is not filled again.
3. **Lines:** `waterway=river|canal` without an area get a band of `width` (default 12 m). Skip `stream` and `ditch`, and anything with `tunnel`. Skip lines that already lie in an area.
4. A cell is water if its **centre** is inside (scanline fill). Water area agreed within 4% across cell sizes. Narrow water (under a cell) can vanish or break up.
5. **Quays:** after roads, turn water cells under ground-level stretches back to ground (3 cells in Helsinki). Report the count; a large one means a missing `bridge` tag.

## 6. Road heights

- A way is a **structure** if it has `bridge` (not `no`) or `tunnel` (not `no` or `building_passage`). `covered=yes` and `tunnel=building_passage` stay on the ground.
- Level = `layer`, defaulting to +1 for bridges and −1 for tunnels, with the sign forced to match. `layer` on a way that is neither is ignored.
- A node touched by any non-structure road is an **abutment** and sits on the terrain.
- Along each chain of structure ways, height is `base + level · 6 m · ramp`, where `ramp = min(1, distance to nearest abutment / R)`. Take distance over the structure graph, so a bridge of several ways works. Add points at the ramp tops and the middle, since a two-node bridge has none.
- `base` should be interpolated between the abutments' terrain heights, clamped to at least the terrain for bridges and at most the terrain for tunnels. **Not tested:** the prototype used terrain + offset, which makes a bridge dip into the valley it spans.
- R = min(50 m, half the chain). The prototype used 12 m, which means 50% slopes. There is no slope rule yet ([0012](../../decisions/0012-bridges-and-tunnels-from-height.md)).
- A structure with no abutment (cut off at the edge) is at full height (report).

With flat terrain, 4.7 km of Helsinki was tagged structure (mostly tunnels), of which 76 m read as ground (the ramps), and no two levels collided.

**Densify every road** to at least one point per cell and sample the terrain at each. Synthetic DEMs of 30 m samples:

| Terrain | False bridge + tunnel, no densifying (Helsinki / town) | 1 point per cell | Points in the map |
|---|---|---|---|
| gentle: 10 m over 600 m | 0 / 7.0 km | 0 / 0 | ×1.6 / ×4.3 |
| hilly: 40 m over 500 m | 1.4 / 21 km | 0 / 0 | same |
| hilly, ±3 m noise | 2.4 / 22 km | 0 / 0 | same |

Half a cell gave the same result with 1.6 to 1.8 times the points of one per cell, so use **one per cell**, then drop points that are within 0.25 m of the straight line between their neighbours (not tested) to limit snapshot size.

**DEM.** Read SRTM `.hgt` (3601 × 3601 big-endian `int16`, first row north, −32768 = void; 1201 × 1201 for 3″), bilinear sample at each corner. Fill voids from neighbours. Smooth with a 3 × 3 median and then a mean, because it is a surface model (with noise, ground roads reached 35–40% slopes). Flatten water: give each water body's corners one level, the lowest shore sample (rivers: the local lowest within 100 m). The DEM is a file the user supplies; flat is the default.

## 7. Buildings

- Features: closed `building=*` ways and building multipolygons. `building:part` is ignored.
- Skip `garage(s)`, `shed`, `roof`, `carport`, `hut`, `greenhouse`, `ruins`, `construction`, `no`, and footprints under 20 m². Area is the outer ring less its holes.
- Type: from `building` (house, apartments, ... → residential; retail, office, school, hospital, ... → commercial; industrial, warehouse → industrial); else `shop`, `office`, `amenity`, `tourism` → commercial; else the `landuse` polygon around the centroid; else residential. Also count POI **nodes** inside a footprint (not tested).
- Placement, **largest first**: the centroid's cell; else another cell whose centre is in the footprint, nearest first; else one of the 8 neighbours; else drop and report the floor area.

### Capacity

Floor area = footprint × levels (`building:levels`, else `height` / 3, else 2) × 0.75 usable; 45 m² a resident, 30 m² a commercial job, 80 m² an industrial job. These are assumed round numbers, not sourced.

| | Helsinki: residents / jobs | Town: residents / jobs |
|---|---|---|
| Fixed by type (20 / 10 / 15, [0018](../../decisions/0018-buildings.md)) | 3,120 / 2,470 | 35,460 / 1,420 |
| From floor area | 6,923 / 32,798 | 8,724 / 2,015 |

The largest building comes to 2,282 people. So imported maps need **per-building capacity** (`Building.Capacity`, optional, defaulting to today's constants). The Helsinki jobs figure leans on `landuse` making most `building=yes` commercial, and should be checked against real statistics before tuning.

## 8. Implementation design

### Projects

```text
src/Simulacity.Core              + Maps/MapData.cs, World.Load, World.Export
src/Simulacity.Maps              MapFile: read and write .smap (references Core)
src/Simulacity.Import.Osm        OSM + DEM -> MapData (references Core; BCL only)
src/Simulacity.Importer          console app: files and options in, .smap and report out
src/Simulacity.Simulator         --map and load accept .smap (by magic), references Maps
tests/Simulacity.Tests           Maps/, Import/ with small synthetic .osm fixtures
```

PBF support later adds OsmSharp to `Import.Osm` only.

### Core

```csharp
public sealed record MapData(LandData Land, IReadOnlyList<NodeData> Nodes,
    IReadOnlyList<SegmentData> Segments, IReadOnlyList<BuildingData> Buildings);
public sealed record LandData(int Width, int Height, double CellSize,
    IReadOnlyList<LandType> Cells, IReadOnlyList<double> CornerElevations);
public sealed record NodeData(int Id, Point3 Position);
public sealed record SegmentData(int StartNode, int EndNode, IReadOnlyList<Point3> Inner, double? SpeedLimit);
public sealed record BuildingData(BuildingType Type, int X, int Y);

public enum MapIssueKind { RoadInWater, BuildingInWater, RoadThroughBuilding, CrossingWithoutJunction, Overlap, NodesTogether }
public sealed record MapIssue(MapIssueKind Kind, Point3 Where, string Message)
{ public bool IsError => Kind <= MapIssueKind.RoadThroughBuilding; }

// World
public static MapCheck Check(MapData data);            // all issues, for the importer to repair from
public static World Load(MapData data, out IReadOnlyList<MapIssue> warnings);
    // ArgumentException for structural faults, MapRuleException (with Issues) for errors
public MapData Export();                               // signals too, once the format has them
```

`Load` sets land and heights first, then nodes, segments, speed limits, then buildings, using the low-level adds, then checks with the spatial index. `Check` returns segment or building indexes with each issue so the importer can fix that item (add `int? Segment, int? Building` to `MapIssue`).

### Import.Osm

```csharp
public sealed record ImportOptions(GeoBox? Box = null, double CellSize = 10, double LayerHeight = 6,
    double RampLength = 50, double MinComponentLength = 200, double MinBuildingArea = 20, bool Sea = false);
public interface IOsmSource { OsmData Read(); }                 // OsmXmlSource; OsmPbfSource later
public interface IElevationSource { bool TryGet(double lat, double lon, out double metres); }  // Flat, Hgt
public static class OsmImporter
{ public static ImportResult Import(OsmData osm, IElevationSource elevation, ImportOptions options); }
public sealed record ImportResult(MapData Map, MapMetadata Metadata, ImportReport Report);
public sealed class ImportReport { public IReadOnlyDictionary<string, int> Counts; public IReadOnlyList<string> Problems; }
```

Stages, each a pure class: `Projection`, `BoxClipper`, `CoastlineAssembler`, `RingAssembler`, `WaterRasteriser`, `RoadGraphBuilder`, `HeightAssigner`, `BuildingPlacer`, `ComponentFilter`. Order: project and clip → water → terrain (flattened) → road graph → heights → drain quays → drop small components → buildings → `World.Check`. Process features in OSM ID order, so output is the same for the same input.

Road graph: keep `motorway`…`tertiary` and their `_link`s, `unclassified`, `residential`, `living_street`, `service`, `road`; drop `area=yes`, `access` or `motor_vehicle` = `no`, and `service=parking_aisle|driveway` (the access and service filters were not tried). Split at nodes used twice or more; split a loop in two; merge nodes within 2 cm; drop repeated points and exact duplicate segments. `maxspeed`: a number (km/h), `N mph`, else a class default.

`Simulacity.Importer`: `importer <in.osm> <out.smap> [--bbox s,w,n,e] [--cell 10] [--dem file.hgt…]`, printing the report. Exit code 1 if nothing can be saved. It prints "© OpenStreetMap contributors (ODbL)", which the metadata carries and the simulator and renderers must show.

XML streaming was enough here (11 MB parsed in under 1 s).

### Tests

Synthetic `.osm` fixtures (no ODbL data in the repository), one behaviour each:

| Area | Cases |
|---|---|
| Projection | south-west corner is (0, 0); 0.01° of latitude and longitude at 51° in metres, within 0.2% |
| Clipping | way leaving and returning gives two runs and dead ends on the edge; missing node cuts the way; corner-to-corner piece |
| Coastline | straight coast each of 4 directions; two runs sharing an edge; island; island-only box; end 10 m short is snapped, 200 m fails |
| Rings | ring from two ways, one reversed; hole; two outers; missing member reported; lake cell count exact |
| Road graph | shared node splits; crossing without shared node doesn't; loop split; coincident nodes merged; duplicate dropped |
| Heights | two-node bridge gets a raised middle and ground ends; three-way bridge stays up across the joins; tunnel under water passes `Check`; `building_passage` stays on the ground; road over a hill on a fake DEM is all ground |
| Buildings | type table; holes subtracted; road, water and taken centroid each fall back; drop counted |
| Components | small island road dropped; large one kept |
| Core | `Export` → `Load` gives equal data; each structural fault and each error kind is refused; warnings don't refuse; a loaded map allows `SetLand` away from roads |
| Maps | round trip; older version; bad magic, truncated, oversize counts refused without large allocations |
| End to end | a small town fixture imports with no issues, saves, loads in the simulator and runs a `send` |

## 9. Suggested TODOs

- Decide bulk loading (`World.Load`, `Check`, `Export`) and the `.smap` format (drafts below).
- Importer stage 1: projection, clipping, road graph, flat terrain, drivable roads; report.
- Water: areas and multipolygons, then coastline, then quay draining.
- Buildings, after per-building capacity exists.
- DEM heights with densifying and water flattening; bridge base interpolated between abutments.
- Access to any point on a road, or split long segments on import.
- Drop small components; handle one-way dead ends at the box edge.
- Snapshot: static map once, then changes (already listed; 50 of 64 MiB at 1M cells and 31k segments).
- Get real extracts (allow `download.geofabrik.de` in the environment, or the owner supplies files) and rerun sections 2 and 6 on a dense old town and a motorway junction.

## 10. Draft decisions (proposals only)

**A. Maps are bulk-loaded through `World.Load`.** It builds with the low-level adds, joins nothing, refuses a map that breaks a water or building rule, and warns about road-topology oddities. Why: OSM topology is authoritative, and every problem can be reported at once. Alternative: replay through `World.AddRoad`, which worked on the test data but can invent junctions and renumber.

**B. Large maps are saved as `.smap`, a versioned gzipped binary file**, with attribution in its header. Scripts ([0013](../../decisions/0013-map-scripts.md)) stay for hand-made maps. Alternative: gzipped JSON, readable but about 2.3 times slower to load.

**C. Import conventions:** local WGS84-radius projection; 10 m cells; 6 m per layer; water by cell centre; quays drained; one building per cell with the fallback above; type and capacity from tags and floor area.

## Not verified

- Real DEMs, the `.hgt` reader, smoothing, water flattening, bridge base interpolation and point thinning.
- PBF reading, access filters, POI nodes, and the 100 m segment split.
- Agents on an imported map: ten simulated hours with commuters ran without errors, but jams and routing success were not measured.
- Extracts over about 2 km. The 10 km figures are from synthetic grids.
