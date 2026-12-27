# Importing real cities from OpenStreetMap: exploration notes

## Start here (added 2026-12-27)

Four follow-up notes go deeper, and **where they disagree with the first exploration below, they win**:

- [data-and-licensing.md](osm/data-and-licensing.md): licences, elevation (Copernicus GLO-30, not SRTM), hosts to allow, real city counts
- [import-pipeline.md](osm/import-pipeline.md): bulk load, saved map format, water, buildings, heights, draft decisions
- [road-model.md](osm/road-model.md): one-way, classes, speeds, roundabouts, junctions, tag parsing
- [scale.md](osm/scale.md): measured bottlenecks and the order to fix them

Main corrections: a 10 km square of Utrecht is about 20,000 road segments and 139,000 buildings (far fewer
segments than guessed below), so aim for 2 km first and 5 km as the first city-sized target. Publicly showing
something made from an altered map means offering that map, or the method that reproduces it (ODbL 4.6).

### Implementation order

1. Decide `World.Load` and the saved map file (import-pipeline, drafts A-C).
2. Importer for roads on flat terrain, with a report of what it dropped. Synthetic `.osm` fixtures.
3. Road model: top speed apart from unsigned speed, then one-way, roundabouts, classes and access (road-model).
4. Water, then per-building capacity and buildings, then elevation.
5. Scale: tick fixes and lazy commuter assignment, then static/dynamic binary snapshots, then A* (scale).
6. Lanes, turn restrictions and driving on the left.

Needed from the project owner before testing on a chosen city: allow `download.geofabrik.de` (and
`wiki.openstreetmap.org`, `osmfoundation.org` to verify what is still unverified) in the environment's
network settings, or provide extract files.

Exploration only (2026-12-26). No product code changed, and nothing here is a decision.

**Short answer:** a roads-only import of a small area could be built today with little change to Core. A *useful* city (right one-way streets, speeds, buildings, hills) needs model changes first, and a city of more than a few km across needs a different snapshot and demand design.

## 1. What the model has, and what OSM has

| OSM | Ours today | Mapping | Gap |
|---|---|---|---|
| Node shared by ways | `RoadNode` | Split ways at shared nodes; each piece is a segment, the rest are polyline points | None |
| Closed way (roundabout) | Segment ends must differ | Split in two | None |
| [`highway=*`](https://wiki.openstreetmap.org/wiki/Key:highway) | One kind of road | Phase 1: keep drivable classes only | No road class; no per-kind access, so footways and motorways can't coexist |
| `oneway=*`, roundabouts | All roads two-way | None | **Blocker.** `RoadSegment`, `Router`, `RoadDistances`, split pieces, snapshot, renderer. Vehicle queues are already per direction |
| [`lanes=*`](https://wiki.openstreetmap.org/wiki/Lanes) | One queue per segment and direction | Ignore at first | Capacity of main roads is far too low; jams will be exaggerated |
| `maxspeed=*` | `SpeedLimit` in m/s | Parse km/h and `mph`; default by class and country when missing (implicit values such as [residential zones are not reliable](https://wiki.openstreetmap.org/wiki/DE:Key:highway)) | Vehicles never exceed `DefaultVehicleSpeed` (50 km/h), so a motorway is no faster than a street ([0022](../decisions/0022-speed-limits.md)). No limit per direction |
| [`bridge`, `tunnel`, `layer`](https://wiki.openstreetmap.org/wiki/Key:layer) | Level derived from height against terrain ([0012](../decisions/0012-bridges-and-tunnels-from-height.md)) | Invent heights, see section 2 | `layer` is only the order of crossing features, not a height |
| [`highway=traffic_signals`](https://wiki.openstreetmap.org/wiki/Tag:highway=traffic_signals) (node), give way, stop | No junction control | Drop, or keep as node data later | No signals or priority ([0021](../decisions/0021-vehicle-collision-and-queueing.md)) |
| Turn restriction relations | Any turn allowed | Drop | Router works on nodes, not on turns |
| Water: `natural=water`, riverbanks, multipolygons | `LandType.Water` cells | Rasterise polygons to cells | Streams narrower than a cell; quays (section 2) |
| Sea: [`natural=coastline`](https://wiki.openstreetmap.org/wiki/Coastline) (water on the right) | Same | Coastal extracts have open lines, not polygons. Use prepared [water polygons](https://osmdata.openstreetmap.de/data/coastlines.html) or assemble them (hard) | Do inland cities first |
| `landuse=*`, `natural=wood`, parks | Ground or Water | Use `landuse` only to guess a building's type | No zoning or other land types |
| `building=*` polygons | One cell, three types, fixed capacity ([0018](../decisions/0018-buildings.md)) | Cell of the centroid; type from `building`, `landuse`, shops and offices | No footprints, sheds and schools have no type, and every home holds 20 whatever its size |
| [`building:levels`, `height`](https://wiki.openstreetmap.org/wiki/Simple_3D_buildings) | No height or size | Area × levels → capacity | Needs a per-building capacity |
| Railways, bus routes | None | Skip | No public transport yet |

## 2. Where the geometry rules bite

These are the parts that are not just a missing field.

- **Don't load through `World.AddRoad`.** It joins roads that cross in plan within 1 m of height ([0011](../decisions/0011-roads-meet-at-crossings.md)) and refuses overlaps and near-parallel pieces ([0025](../decisions/0025-junction-heights-and-overlaps.md)). OSM topology is already explicit: a shared node is a junction, anything else is not. A bulk load should use `AddNode`/`AddSegment` and then *report* rule breaks (water, buildings, odd crossings). CLAUDE.md says to change the world through `World`, so this needs a bulk-load method on `World` and a decision record.
- **Bridge and tunnel heights.** Suggestion: end nodes stay on the ground (they are shared with other roads), and interior points are raised or lowered by about 6 m × `layer`. A two-point bridge needs points added. A bridge more than 1 m over the terrain reads as a bridge; a short one may have a few metres of "ground" at each end, which must not be in water.
- **Roads must follow the terrain.** Height is interpolated linearly between polyline points, terrain is bilinear between corners. A long straight way over a hill would be read as a bridge or tunnel. Densify every road at least once per cell and sample the DEM.
- **Water under quays.** A ground road inside a water cell breaks [0012](../decisions/0012-bridges-and-tunnels-from-height.md). Rasterise water first, then turn cells under ground-level roads back to ground.
- **Buildings share cells.** Terraces and pavements put several buildings, or a building and a road, in one 10 m cell; both are refused. Expect to lose or merge many buildings. Smaller cells help but cost cells (limit 1,000,000, [0027](../decisions/0027-input-and-snapshot-limits.md)).
- **Junction detail.** OSM draws dual carriageways and large junctions as many very short segments ([four nodes for one crossroads](https://wiki.openstreetmap.org/wiki/Junctions)). A queue with 'no passing' on such pieces may gridlock. A/B Street [merges short roads and dual carriageways](https://dabreegster.github.io/talks/sotm_2022/slides.html).

## 3. Projection and coordinates

OSM is WGS84 latitude and longitude; we need metres, x east, y north, origin at the map's south-west corner.

- Use a **local projection centred on the extract**. An equirectangular one is a few lines: `x = R·cos(lat0)·Δlon`, `y = R·Δlat`. My estimate of its scale error at 51° N, 5 km from the centre, is about 0.1%.
- **Not Web Mercator**: its lengths are stretched by 1/cos(latitude), 1.6× at 51°.
- No library needed. Store the origin and projection with the map so elevation data and attribution can be matched later.

## 4. Elevation data

| Source | What it is | Licence | Notes |
|---|---|---|---|
| [SRTM 1 arc-second](https://www.usgs.gov/centers/eros/science/usgs-eros-archive-digital-elevation-shuttle-radar-topography-mission-srtm-1) | ~30 m, 60° N to 56° S | USGS: public domain (credit requested) | `.hgt` tiles are raw 16-bit integers, readable with no library |
| [Copernicus GLO-30](https://dataspace.copernicus.eu/explore-data/data-collections/copernicus-contributing-missions/collections-description/COP-DEM) | ~30 m, near global; [surface model including buildings and trees](https://cis2.eea.europa.eu/data/488); under 4 m vertical error (90%) by one page, 6 m by another | Free, with a [prescribed notice](https://www.topolines.app/atlas/elevation-data-licences) (not CC-BY) | GeoTIFF |
| [FABDEM](https://data.bris.ac.uk/data/dataset/s5hqmjcdj8yo2ibzi9b4ew3sn) | GLO-30 with buildings and forest removed | **Non-commercial** (commercial licence from [Fathom](https://www.fathom.global/insight/fabdem-download/)) | Avoid unless the owner accepts that |
| [Terrain Tiles](https://github.com/tilezen/joerd/blob/master/docs/attribution.md) (Mapzen) | Merged sources as web tiles | Mixed; each source has its own credit line | Convenient, more attribution work |

SRTM and GLO-30 are *surface* models, so city blocks show up as bumps. Smooth before use, and set water bodies flat. With 10 m cells, a 30 m DEM is being interpolated anyway. Recommendation: flat terrain first, then SRTM.

## 5. Size limits, with measurements

Throwaway benchmark: jittered grid streets on 10 m cells, Release build, 4 cores, cloud VM. Random buildings. Real street layouts will differ.

| Map | Segments / buildings added / vehicles | Load roads (`AddRoad`) | One route | One tick (1 s sim) | Snapshot (build + serialise) |
|---|---|---|---|---|---|
| 2 km | 760 / 2k / 500 | 0.1 s | 0.8 ms | 2 ms | 0.8 MiB, 0.2 s |
| 5 km | 7.6k / 20k / 2k | 0.5 s | 4 ms | 8 ms | 6.8 MiB, 0.3 s |
| 10 km (largest map) | 31k / 100k / 5k | 1.2 s | 9 ms | 29 ms | **28 MiB, 0.9 s** |
| 10 km, 40 m blocks | 125k / 100k / 10k | 2.3 s | 40 ms | 138 ms | **63 MiB** (limit 64), 1.8 s |

Each row is a single run in a fresh process, so it includes JIT warm-up. Sending 5,000 vehicles off took 39 s, and 10,000 on the dense map 401 s: all of it Dijkstra.

Commuter assignment alone: 2,000 buildings 0.8 s, 8,000 2.4 s, 16,000 5 s (5 km); 10,000 buildings on 10 km 6 s. It lists every home and workplace pair in range and is redone daily and after any change to the world, so 100k buildings would mean hundreds of millions of pairs (extrapolated, not run).

So loading is **not** the problem. In order: snapshot size and rate (sent after every change, and it carries each road's points twice), demand, then routing.

**Real extracts.** I could not get real counts or current file sizes for any city. One data point: the [Cincinnati metro area](https://wiki.openstreetmap.org/wiki/Cincinnati,_Ohio/Statistics) (16 counties, 2018) had 2.96M nodes and 364k ways. My unverified guess for 10 km × 10 km of a dense European city is 50k–150k road segments and 100k–300k buildings, which would not fit a snapshot. Starting target: **2 km × 2 km**, then 5 km.

## 6. Data formats and .NET libraries

| Format | Use |
|---|---|
| `.osm` XML | Built-in `System.Xml` streaming, no dependency. Fine for small areas, very large for cities |
| Overpass JSON/XML | Easy way to fetch one bounding box. The public server has [usage limits](https://dev.overpass-api.de/overpass-doc/en/preface/commons.html) and needs a descriptive User-Agent; don't call it from a product |
| `.osm.pbf` | The compact standard; [Geofabrik](https://download.geofabrik.de) and BBBike publish it. Needs a reader |

| Library | Licence | State | Verdict |
|---|---|---|---|
| [OsmSharp](https://www.nuget.org/packages/OsmSharp) | [MIT](https://github.com/OsmSharp/core/blob/develop/LICENSE.md); needs protobuf-net | Stable 6.2.0 is from 2019; 7.0.0-pre028 from October 2026 | Use for PBF |
| [NetTopologySuite](https://www.nuget.org/packages/NetTopologySuite) | BSD-3-Clause | 2.6.0, March 2025 | Only if multipolygon work gets hard |
| [ProjNET](https://www.nuget.org/packages/ProjNET) | LGPL-2.1-or-later | 2.1.0, August 2025 | Not needed |
| [LibTiff.NET](https://www.nuget.org/packages/BitMiracle.LibTiff.NET) | Not checked | 2.4.660, December 2024 | Only for GeoTIFF elevation |

Measured with OsmSharp 6.2.0 on a synthetic PBF (1.98M nodes, 340k ways, 57 MiB): read and kept all node positions in 1.5 s using about 260 MiB of heap. Parsing is not a concern.

Put the importer in its own project (say `Simulacity.Import.Osm`) referencing Core, so Core gains no dependencies.

## 7. ODbL obligations

OSM data is under the [Open Database Licence](https://www.openstreetmap.org/copyright). This is my reading, not legal advice.

- **Credit** "© OpenStreetMap contributors" and make the licence findable, normally by linking openstreetmap.org/copyright. The [OSMF attribution guidelines](https://osmfoundation.org/wiki/Licence/Attribution_Guidelines) allow games to do this on a splash screen, in the game view, on a credits page or in a menu. For us: a line in the console renderer and simulator when an imported map is loaded, and in Godot's credits.
- **A game or rendered view is a "Produced Work"**: share-alike does not reach our code.
- **A converted map file we distribute is likely a "Derivative Database"**: it must be offered under ODbL, with attribution. Keep imported maps in their own files, with a licence header, and apart from hand-made content.
- Prefer not committing extracts to the repository. A tiny test fixture is fine with a notice, or write synthetic fixtures.
- Elevation credits are separate and go in the same place.

## 8. What blocks an import, in fix order

Sizes: S is a few hundred lines with tests, M about one to two thousand, L more, or a design that has to be settled first.

1. **Bulk load and a saved map format.** Unchecked but validated loading on `World`; map scripts are [not meant for this](../decisions/0013-map-scripts.md). (M, needs a decision)
2. **One-way roads.** (M)
3. **Road class, default limits, access, and vehicle speed above 50 km/h.** (M)
4. **Snapshot: send static map once, then changes and agents.** Replaces [0010](../decisions/0010-snapshot-contents.md). (L)
5. **Building capacity and footprints**, and access to any point on a road. (M to L)
6. **Demand and routing at scale**: bounded or incremental assignment, A* or contraction hierarchies, routing off the command loop. (L)
7. **Lanes and junction control.** Without them imported main roads will jam. (L)

## 9. Staged plan

| Stage | Delivers | Needs | Size |
|---|---|---|---|
| 0. Spike | Drivable roads of a 1–2 km inland area, flat, loaded and drawn; counts of rule breaks and segment lengths | Projection, XML parser, `AddNode`/`AddSegment`; `layer` → heights | S |
| 1. Correct roads | One-way, classes and limits, saved map file, attribution | Blockers 1–3 | M–L |
| 2. Water and buildings | Rasterised water, one-cell buildings with types, capacity from area × levels | Part of 5 | M |
| 3. Terrain | SRTM heights, roads densified onto them | Stage 1 | M |
| 4. Bigger cities | 5 km and up with commuters | Blockers 4 and 6 | L |
| 5. Realism | Lanes, signals, coastlines, public transport | Blocker 7 | L |

Stage 0 is worth doing early: it tests the guesses in section 2 and gives real counts.

## Not verified

- `osmfoundation.org`, `registry.opendata.aws`, `data.bris.ac.uk` and `usgs.gov` could not be fetched from this session, and no OSM data host was tried. Claims citing them, and the other wiki pages cited, rest on search result summaries. Read the OSMF attribution page and the Copernicus notice before shipping.
- No real city extract was downloaded or imported.
- The exact Copernicus notice wording and LibTiff.NET's licence.
