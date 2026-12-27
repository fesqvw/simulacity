# OpenStreetMap import: data and legal

Research only (2026-12-27), following [openstreetmap.md](../openstreetmap.md). No product code changed, nothing here is a decision, and the licence sections are a reading of the texts, not legal advice.

Marks: **[V]** read or run in this session, from the source linked. **[S]** web search summary only; the page could not be opened.

## Short answers

- **Attribution:** credit "© OpenStreetMap contributors", say the data is under the ODbL, link <https://www.openstreetmap.org/copyright>. A map file we give to others must itself be under ODbL.
- **Elevation:** use Copernicus GLO-30. Its exact notices are below, it downloads from here, and LibTiff.NET (BSD-3-Clause) reads it.
- **Size:** a 10 km square of a European city has about 20k–30k road segments (drivable and service roads, after splitting) and 130k–155k buildings. The earlier guess of 50k–150k segments was too high for roads.
- **Access:** no OSM extract host is reachable from a Claude session with the current network settings. Sample extracts on GitHub and PyPI, Overture Maps on S3 and elevation on S3 are.

## 1. ODbL and OSMF obligations

### What the licence text says [V]

From the [ODbL 1.0 text](https://raw.githubusercontent.com/spdx/license-list-data/main/text/ODbL-1.0.txt) (SPDX copy; canonical page <https://opendatacommons.org/licenses/odbl/1-0/>):

| Section | Obligation |
|---|---|
| Definitions | A *Derivative Database* is a database based on the data (translation, adaptation, any alteration, or a substantial part copied into a new one). A *Produced Work* is an image, sound, text and the like made from it. A *Collective Database* keeps the data unmodified beside independent data, and is not derivative |
| 4.2 | Publicly conveying the database or a derivative: only under ODbL; include the licence or its URI; keep existing notices; if a file cannot carry a notice, put it where users would look |
| 4.3 | Publicly using a Produced Work: a notice reasonably calculated to tell viewers that the content came from the database and that it is available under ODbL |
| 4.4 | A publicly used derivative database is share-alike. This also applies when only a Produced Work made from it is public |
| 4.5 | A Produced Work is not itself a derivative database; including the data in a collection does not make the rest of the collection share-alike |
| 4.6 | Whoever publicly uses a derivative, or a Produced Work from one, must offer recipients either the derivative database or a file of all the alterations (or the method), at no more than reasonable cost, free if online |

4.6 is the one the earlier note missed. If we ever publish a video, screenshot or hosted game made from an imported and altered map (moved heights, dropped buildings), we must be able to offer that map or the importer that reproduces it from a named extract. Publishing the importer source and naming the extract and its date is the cheap way.

### The attribution notice [V]

From the [openstreetmap.org/copyright page source](https://raw.githubusercontent.com/openstreetmap/openstreetmap-website/master/config/locales/en.yml) (`copyright.legal_babble`): credit OpenStreetMap by displaying the attribution notice **and** make clear the data is under the ODbL. Linking the copyright page is generally enough for the second; "if you are distributing OSM in data form, please name and link directly to the license(s)"; where links are impossible, print the URL. Placement rules are delegated to the OSMF guidelines.

### OSMF guidelines [S]

- [Attribution Guidelines](https://osmfoundation.org/wiki/Licence/Attribution_Guidelines): games and simulations may credit on a start-up splash screen, in the game view, on a credits page, in a menu or in another suitable place. "© OpenStreetMap contributors" and "© OpenStreetMap" are acceptable.
- [Substantial guideline](https://osmfoundation.org/wiki/Community_Guidelines/Substantial_-_Guideline): a one-off extract of fewer than 100 features is not substantial; roughly, a village map is below the line and a town map is not.
- [Trivial Transformations guideline](https://osmfoundation.org/wiki/Licence/Community_Guidelines/Trivial_Transformations_-_Guideline): purely mechanical recasting of the data is treated as trivial, provided the original stays openly available.

Open the three pages before shipping.

### What that means for us

| Thing | Treat as | Do |
|---|---|---|
| Importer source code | Not OSM data | Nothing |
| Saved imported map file | Derivative Database | Header with credit, licence URI, extract source and date. ODbL if distributed |
| Console renderer view, Godot game, screenshots | Produced Work | A visible line or credits entry: "Map data © OpenStreetMap contributors, ODbL, openstreetmap.org/copyright" |
| Snapshot sent over the pipe | Conservatively, part of the database | Carry the attribution string in the snapshot, so any renderer can show it |
| Simulation code, models, hand-made maps | Independent | Keep in separate files from imported data |
| Heights added to an imported map | Alteration of the derivative, plus Copernicus terms | Both notices |

## 2. Elevation

### Copernicus GLO-30 (recommended)

Verified from `INFO/eula_F.pdf`, which ships inside every tile folder ([example](https://copernicus-dem-30m.s3.amazonaws.com/Copernicus_DSM_COG_10_N52_00_E005_00_DEM/INFO/eula_F.pdf)) [V]. Free, worldwide, reproduction, distribution and modification allowed. Article 6:

- Unmodified data: "© DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved."
- Modified data (ours, once resampled): "produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved"
- Any licence or legal notice covering distribution must also say: "The organisations in charge of the Copernicus programme by law or by delegation do not incur any liability for any use of the Copernicus WorldDEM-30"
- Do not imply endorsement, and pass the same obligations on to anyone who receives the data.

Facts from the [bucket readme](https://copernicus-dem-30m.s3.amazonaws.com/readme.html) and the files [V]:

- One cloud-optimised GeoTIFF per 1° tile: float32 metres, 1024×1024 tiles, DEFLATE with floating-point predictor 3. Longitude spacing widens above 50° (2400 columns at 52° N).
- URL: `https://copernicus-dem-30m.s3.amazonaws.com/Copernicus_DSM_COG_10_N52_00_E005_00_DEM/Copernicus_DSM_COG_10_N52_00_E005_00_DEM.tif`. No key. `tileList.txt` lists tiles; ocean has none; a few countries are not released in the public set.
- Sizes: 27.1 MB (N52 E005), 32.7 MB (N51 W001).
- It is a surface model: buildings and trees are included.

### Terrain Tiles (`.hgt`, no library needed)

`https://s3.amazonaws.com/elevation-tiles-prod/skadi/N52/N52E005.hgt.gz`: 2.8 MB, 25.9 MB unpacked, 3601×3601 big-endian int16 [V]. But it is a **merge of sources**, not plain SRTM: the [data sources page](https://github.com/tilezen/joerd/blob/master/docs/data-sources.md) lists EU-DEM for most of Europe and others per country [V]. Credits are per source ([attribution.md](https://github.com/tilezen/joerd/blob/master/docs/attribution.md)) [V], for example:

- "Europe terrain data produced using Copernicus data and information funded by the European Union - EU-DEM layers;"
- "United States 3DEP (formerly NED) and global GMTED2010 and SRTM terrain data courtesy of the U.S. Geological Survey."

`skadi` objects carry no header naming their sources (GeoTIFF tiles do: the Utrecht one says `eudem`) [V], so the safe course is the whole list. The data dates from 2016–2017 and is not regularly updated.

### SRTM from USGS

Public domain, credit requested: "SRTM data courtesy of the U.S. Geological Survey" (quoted in attribution.md above) [V]. `usgs.gov` downloads need an Earthdata login and were not tried. FABDEM remains non-commercial [S].

Over the Utrecht box, Copernicus reads -16 to 32 m (median 2.1) and `skadi` -16 to 45 m (median 2) [V]. In a flat city nearly all of that variation is buildings and cuttings, so smooth, or start flat.

## 3. Library licences

Licences from the NuGet `.nuspec` and the repository licence file [V].

| Package | Stable | Licence | Depends on | Note |
|---|---|---|---|---|
| [OsmSharp](https://www.nuget.org/packages/OsmSharp) | 6.2.0 (latest 7.0.0-pre028) | [MIT](https://github.com/OsmSharp/core/blob/develop/LICENSE.md) | protobuf-net ≥ 2.3.7 (3.1.25 for 7.0 pre) | Read the real Utrecht PBF (1.16M nodes, 179k ways) in 2.2 s |
| [protobuf-net](https://www.nuget.org/packages/protobuf-net) | 3.4.68 | [Apache-2.0](https://github.com/protobuf-net/protobuf-net/blob/main/Licence.txt) | protobuf-net.Core | |
| [BitMiracle.LibTiff.NET](https://www.nuget.org/packages/BitMiracle.LibTiff.NET) | 2.4.660 | [BSD-3-Clause text](https://github.com/BitMiracle/libtiff.net/blob/master/license.txt), with libtiff, libjpeg and ComponentAce notices | none | Read the Copernicus tile in 0.9 s; min and max equal Python's tifffile |
| [NetTopologySuite](https://www.nuget.org/packages/NetTopologySuite) | 2.6.0 | BSD-3-Clause | System.Memory | |
| [ProjNET](https://www.nuget.org/packages/ProjNET) | 2.1.0 | LGPL-2.1-or-later | System.Memory | Not needed |

All but ProjNET are permissive: binaries we distribute must include their copyright notices. LibTiff.NET prints warnings for GeoTIFF's extra tags, so set a quiet `TiffErrorHandler`, and read the georeferencing tags (33550, 33922) or derive it from the tile name.

## 4. Getting data

### Sources

| Source | What | Limits and sizes | From this session |
|---|---|---|---|
| [Geofabrik](https://download.geofabrik.de) | Daily PBF per country and region | Utrecht province about 95 MB, Netherlands 1.3 GB [S] | Refused |
| [BBBike](https://download.bbbike.org/osm/bbbike/), [extract.bbbike.org](https://extract.bbbike.org) | City PBFs and custom boxes | Not checked | Refused (download) |
| [Overpass](https://overpass-api.de) | Query one box and tag set | About 10,000 queries and 1 GB a day, a few slots per IP (429 beyond); send your own User-Agent [S] | Refused |
| [OSM API 0.6](https://api.openstreetmap.org) | Editing API, `/map?bbox=` | 0.25 square degrees and 50,000 nodes per call [V] ([settings.yml](https://raw.githubusercontent.com/openstreetmap/openstreetmap-website/master/config/settings.yml)). Not for bulk use | Refused |
| [Water polygons](https://osmdata.openstreetmap.de/data/coastlines.html) | Prepared sea polygons | Not checked | Refused |
| [Overture Maps](https://docs.overturemaps.org) on S3 | OSM-derived roads and buildings as GeoParquet | `release/2026-12-16.0`: segments 73 GB, buildings 278 GB; row groups covering a city read in under 30 s [V] | Reachable |
| Copernicus, Terrain Tiles on S3 | Elevation | Above | Reachable |

Refusals were proxy 403s (or failed name resolution for `WebFetch`) and were not worked around.

**What to use.** For real imports, download a Geofabrik or BBBike extract by hand and point the importer at the file. Cut a box from it first (`osmium extract`), or filter while reading. Overpass suits an occasional one-box fetch; the OSM API only reaches about 1 km: the highways and buildings of a 2 km square of Utrecht already hold 96k nodes.

**Hosts to allow**, in the environment's network settings, if Claude sessions should fetch or check these themselves:

1. `download.geofabrik.de` (the one that matters)
2. `overpass-api.de`, `download.bbbike.org`
3. `osmfoundation.org`, `opendatacommons.org`, `www.openstreetmap.org` (to read the guidelines)
4. `osmdata.openstreetmap.de` (coastal cities, later)
5. Optional: `api.openstreetmap.org`, `extract.bbbike.org`, `wiki.openstreetmap.org`, `dataspace.copernicus.eu` (the last two were not tried)

### File sizes, Utrecht [V]

The whole extract, about 10 km × 10.4 km: PBF 11.8 MB, `.osm` XML 322 MB (24.8 MB gzipped). Only highway and building ways with their nodes, rewritten without metadata:

| Square | 1 km | 2 km | 5 km | 10 km |
|---|---|---|---|---|
| `.osm` XML | 3.6 MB | 12.8 MB | 57 MB | 114 MB |
| PBF | 0.2 MB | 0.8 MB | 3.4 MB | 6.9 MB |

## 5. Real counts

### Utrecht from raw OSM [V]

Source: [`utrecht_netherlands.osm.pbf`](https://github.com/valhalla/valhalla/blob/master/test/data/utrecht_netherlands.osm.pbf) in Valhalla's test data. Its newest way is from October 2015, so today's city has more. The 1, 2 and 5 km squares are centred on the Dom tower (52.0907 N, 5.1214 E); the 10 km square on the middle of the extract.

- *Drivable*: motorway to living_street and their links. Service roads and footways are shown separately.
- *Segments*: ways cut wherever a node is shared within the same set, and at way ends.

| | 1 km | 2 km | 5 km | 10 km |
|---|---|---|---|---|
| Highway ways, all kinds | 770 | 2,384 | 9,579 | 22,339 |
| Drivable ways | 240 | 836 | 4,206 | 10,312 |
| Drivable + service ways | 293 | 1,155 | 5,245 | 13,073 |
| Drivable + service nodes | 657 | 2,508 | 12,922 | 36,385 |
| Drivable segments | 312 | 1,185 | 6,138 | 14,883 |
| Drivable + service segments | 389 | 1,648 | 7,910 | 19,958 |
| All-highway segments | 1,291 | 4,038 | 18,012 | 41,765 |
| Drivable + service polyline points | 1,143 | 4,600 | 22,926 | 60,884 |
| Drivable + service km | 21 | 90 | 513 | 1,472 |
| Median segment (m) | 42 | 41 | 50 | 49 |
| Segments under 10 m | 18% | 16% | 9% | 8% |
| Buildings | 3,202 | 13,343 | 68,556 | 139,249 |
| Distinct 10 m cells under building centres | 2,456 | 9,185 | 43,618 | 91,681 |
| ...also free of a ground-level road | 2,203 | 8,308 | 40,592 | 85,973 |
| Traffic signal nodes | 9 | 56 | 252 | 515 |

Two other 2 km squares (western and north-western suburbs) gave 1,172 and 908 drivable + service segments, and 9,209 and 10,897 buildings.

What this says about our model:

- **One building per 10 m cell loses 30–45% of Dutch buildings** (69% placeable at 1 km, about 60% beyond). Median footprint is 48 m² at 5–10 km.
- `building:levels` or `height` is on **0.1%** of buildings here, so capacity from levels needs a default.
- `maxspeed` is on 15% (centre 1 km) to 43% (10 km) of drivable and service ways, so class defaults carry most roads. `lanes` is on under 9%. `oneway` is on 26–50%.
- Of those ways, 180 of the 10 km square's are roundabouts, 4% bridges and 1% tunnels.
- Building types are mostly `house`, `yes` and `apartments`; `yes` is 29–42%.

### Other cities, from Overture [V]

Release 2026-12-16.0, [`transportation/segment`](https://docs.overturemaps.org) and `buildings/building`, assigned to squares by bounding-box centre. Centres: Paris 48.8566, 2.3522; Manhattan 40.7580, -73.9855; Phoenix 33.50, -112.07. Overture ends segments at most road junctions and merges ways otherwise, so segment counts are close to, but not the same as, an OSM split. "Drive" includes links.

| City, square | Drive segments | Drive + service | All, with paths | Buildings | Distinct 10 m cells |
|---|---|---|---|---|---|
| Utrecht 2 km | 1,007 | 1,566 | 6,318 | 14,057 | 9,624 (68%) |
| Utrecht 5 km | 5,475 | 9,037 | 33,958 | 71,788 | 45,771 (64%) |
| Utrecht 10 km (extract middle) | 13,004 | 24,196 | 75,374 | 155,464 | 102,656 (66%) |
| Paris 1 km | 197 | 311 | 3,768 | 1,351 | |
| Paris 2 km | 827 | 1,175 | 13,608 | 6,260 | 5,744 (92%) |
| Paris 5 km | 4,428 | 7,253 | 71,321 | 33,081 | 31,353 (95%) |
| Paris 10 km | 17,207 | 30,168 | 224,541 | 131,852 | 120,798 (92%) |
| Manhattan 2 km | 518 | 849 | 6,456 | 3,359 | 3,105 (92%) |
| Manhattan 5 km | 2,545 | 4,272 | 30,289 | 15,301 | 13,595 (89%) |
| Manhattan 10 km | 11,072 | 21,324 | 126,580 | 79,399 | 69,289 (87%) |
| Phoenix 2 km | 296 | 2,040 | 4,968 | 2,593 | 2,579 (99%) |
| Phoenix 5 km | 2,101 | 11,553 | 28,123 | 18,077 | 17,977 (99%) |
| Phoenix 10 km | 9,173 | 40,908 | 99,439 | 70,053 | 69,684 (99%) |

- Cross-check: in the same 2 km Utrecht square, OSM 2015 gave 1,648 drive + service segments and 13,343 buildings; Overture 2026 gives 1,566 and 14,057.
- OSM supplies 91–99% of these buildings; the rest are Microsoft's machine-detected ones.
- Height or floor count is present on about 52–74% of Paris and over 94% of Manhattan and Phoenix buildings, against under 10% in Utrecht. Coverage varies by city.
- Footways and paths multiply the segment count by 4–12 in Utrecht, Paris and Manhattan. Keeping them out matters.

### Against the current limits

The [earlier benchmark](../openstreetmap.md#5-size-limits-with-measurements) row "31k segments, 100k buildings" (28 MiB snapshot, limit 64 MiB) is about a real 10 km city with service roads. So a **5 km square** (7k–12k segments, up to about 70k buildings) is comfortably within today's loading limits, and 10 km is at the edge of the snapshot, before road densification adds points. A 10 km map at 10 m cells is exactly the 1,000,000-cell limit.

Sample extracts found [V]:

| File | Where | Contents |
|---|---|---|
| Utrecht, 11.8 MB | Valhalla `test/data` (above) | Whole city, 2015 |
| `monaco-latest.osm.pbf`, 445 KB | [planetiler test resources](https://github.com/onthegomap/planetiler/blob/main/planetiler-core/src/test/resources/monaco-latest.osm.pbf) | 2021; 2,379 highway and 1,183 building ways |
| `monaco.osm.gz`, `andorra.osm.pbf` | [GraphHopper `core/files`](https://github.com/graphhopper/graphhopper/tree/master/core/files) | Old; Andorra 2013 |
| `Helsinki.osm.pbf`, `test.osm.pbf` | [pyrosm 0.29.1 on PyPI](https://pypi.org/project/pyrosm/) | Central Helsinki about 1 km × 1.7 km, 685 KB |

## 6. Test fixtures

1. **Hand-written `.osm` XML for unit tests.** A few dozen elements per case: shared node, crossing without one, roundabout, one-way, `maxspeed` in mph, bridge with `layer`, multipolygon, a way leaving the box, a missing node. We write them, so no ODbL, and each names what it tests. This is most of the testing.
2. **One or two tiny PBFs** made from those XML files, to cover the binary reader, also ours.
3. **Optionally one real crop** of a few hundred metres, committed for a smoke test. It will exceed 100 features, so put it in its own folder with a `LICENSE` file (ODbL URI, credit, source, date). Do this only if real-data surprises justify it.
4. **No city extracts in the repository.** A test reads the path in an environment variable (say `SIMULACITY_OSM_EXTRACT`), returns early when it is unset, and asserts broad things: it loads, counts are in range, rule breaks are reported rather than thrown. Developers fetch the Utrecht file above (pin the commit) into a git-ignored folder.
5. **Elevation:** synthesise a small GeoTIFF or `.hgt` in the test from a formula, so no notices and known answers.

## Still not verified

- The OSMF guideline pages, the ODbL canonical page and the Overpass and Geofabrik usage terms (hosts not reachable).
- Current Geofabrik or BBBike city extract sizes, beyond the search figure above.
- Overture's own licence and attribution terms, and whether it keeps every tag we need (`oneway`, `maxspeed` are modelled differently). It was used here for counting only.
- Terrain Tiles' exact source mix for a given `.hgt` tile.
