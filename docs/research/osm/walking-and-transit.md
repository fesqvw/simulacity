# OpenStreetMap import: walking and public transport, and the order of work

Written 2026-12-29. The other notes predate footpaths, pavements, crossings, buses, trams, trains and the
subway ([0049](../../decisions/0049-walking.md)-[0051](../../decisions/0051-rail.md)). Where they say
"no public transport yet" or give an order of work, this note replaces them. The tagging rules here are
from general knowledge of OSM's conventions: `wiki.openstreetmap.org` can't be opened from a Claude
session, so check a rule against real data before relying on it.

## First test area

A 2 km square of central Utrecht, centred on the Dom tower (52.0907 N, 5.1214 E):

```text
south 52.0817, west 5.1068, north 52.0997, east 5.1360
```

That is 2.00 km by 2.00 km, or 201 × 201 cells of 10 m. It has a medieval centre, canals, separately
mapped pavements and cycle paths, dual carriageways and the main station, so it exercises the awkward
cases early.

## How OSM maps onto walking

| OSM | Ours | Rule | Step |
|---|---|---|---|
| `highway=footway`, `path`, `pedestrian` (lines), `steps`, `track`; `cycleway` or `bridleway` with `foot=yes` or `designated` | Footpath | Not with `foot=no` or private access. Areas (`area=yes`) are dropped: we have no squares | 2 |
| A vehicle road closed to motor vehicles but open on foot | Footpath | | 2 |
| `sidewalk=both/left/right/no` (and `sidewalk:left`, `:right`, `:both`) | Pavements | Seen along the way's node order, as ours are from start to end | 2 |
| `sidewalk=separate` | No pavement | The separate `footway=sidewalk` ways are imported as footpaths | 2 |
| No `sidewalk` tag | Both sides; none on motorways and trunk roads | | 2 |
| `footway=crossing` way sharing a node with the road | Footpath; the shared node is a crossing | Ours already: a footpath meeting two roads at a node makes a crossing | 2 |
| `highway=crossing` node on a road | Crossing on a node, splitting the road | `crossing=traffic_signals` (or `crossing:signals=yes`) gives a push-button light, `unmarked` or `no` nothing, else a zebra | 2 |
| Footway crossing a road with no shared node | No crossing | They pass through each other at the same height; counted in the report | 2 |
| Steps, stairs on bridges | Footpath | No slower, no rule for wheelchairs | 2 |

Walking in OSM is often mapped twice: a road tagged nothing, with `footway=sidewalk` ways beside it.
Both are then imported, so there are two places to walk. That is harmless for routing, but draws two
pavements. A later pass can clear a road's pavement where a sidewalk way runs beside it.

## How OSM maps onto public transport

None of this is imported yet.

**Stops.** `public_transport=stop_position` is a node on the road or track, which gives our `RoadPoint`
directly; the direction comes from the route that uses it. `highway=bus_stop` and
`public_transport=platform` stand beside the road: snap to the nearest road within about 15 m, on whose
right side they stand (in right-hand traffic). Our stops must be clear of junctions by the length of the
vehicle, so many will need moving along the road, or refusing, in a dense centre.

**Lines.** A `type=route` relation with `route=bus`, `tram`, `train` or `subway` lists stops in order
and then the ways, one relation for each direction, grouped by a `route_master`. That maps to our line of
one or two patterns (a pair of relations with the same `ref` and reversed ends). Intervals are rarely
tagged (`interval=*`), so default by mode. A line cut by the box keeps its longest run of stops inside.
Our vehicles take the shortest way between stops, not the relation's ways, so routes can differ; that
needs via points, or the line stored as segments.

**Tram track.** `railway=tram` is mapped as one way per track, usually on top of or beside the road's way.
A track that runs along a road within a few metres becomes tram track in that road (`road ... tram`); one
on its own becomes a tramway. Pairs of tracks must be merged into our one double track.

**Rail.** `railway=rail` is also one way per track, with points (`railway=switch`) splitting it often.
Ours is double track in one segment, with no turn over 45° and stations needing 60 to 90 m of level track
clear of the segment's ends. So parallel tracks have to be merged, yards and sidings (`service=*`) dropped,
and short pieces joined. `railway=level_crossing` is refused by our model
([0051](../../decisions/0051-rail.md)): either put the rail or the road on a short bridge, or build level
crossings. `railway=subway` with `tunnel=yes` is rail below ground, and already a metro in our terms.

## Order of work

1. **Bulk load and a saved map file** ([0053](../../decisions/0053-bulk-loading-a-world.md),
   [0054](../../decisions/0054-saved-map-files.md)).
2. **Importer: roads, footpaths, pavements and marked crossings on flat terrain**, with a report
   ([0055](../../decisions/0055-openstreetmap-import.md)).
3. **What real streets need:** one-way roads, then roundabouts, road classes with default limits and
   priority, access by kind, junction clusters and signals from OSM ([road-model.md](road-model.md)).
   One-way comes before public transport, as bus routes follow one-way streets.
4. **Public transport:** bus stops and lines from route relations, then tram track, then rail, which
   needs the merging of parallel tracks and a decision on level crossings.
5. **Water** (canals and rivers), then **buildings** with a capacity of their own, then elevation.
6. **Scale:** tick fixes, lazy commuter assignment, static and dynamic snapshots, A* ([scale.md](scale.md)).
7. Turn restrictions, turn lanes, driving on the left.

## Measured

The test area from the Valhalla extract below (11.8 MB of PBF, the whole city), on 2026-12-29:

- 2,335 nodes and 2,909 segments: 1,539 pieces of road (73.5 km) and 1,370 of footpath (40.9 km), 555
  junctions, 67 bridge and 26 tunnel pieces. No segment has more than one lane each way, as 446 one-way
  ways are two-way for now.
- Reading 1.1 s, importing 0.26 s, loading 0.1 s. Saved, 77 KB.
- A snapshot is 2.0 MiB of JSON and takes 35 ms to make, too much to send 10 times a second: step 6.
- 626 agents under way ran 1,800 ticks in 1.3 s.
- 15 separate parts for vehicles (the largest has 92% of the road length), so about one random trip in five
  by car finds no route.

## Getting the test area

Neither host is reachable from a Claude session (2026-12-29), so run one of these elsewhere.

Overpass (save the query as `utrecht.ql`):

```text
[out:xml][timeout:120];
(
  way["highway"](52.0817,5.1068,52.0997,5.1360);
  way["railway"](52.0817,5.1068,52.0997,5.1360);
);
(._;>;);
out body;
```

```sh
curl -sS --data-urlencode data@utrecht.ql -o utrecht-2km.osm https://overpass-api.de/api/interpreter
```

Or from Geofabrik, cut with [osmium](https://osmcode.org/osmium-tool/):

```sh
curl -LO https://download.geofabrik.de/europe/netherlands/utrecht-latest.osm.pbf
osmium extract -b 5.1068,52.0817,5.1360,52.0997 -s complete_ways utrecht-latest.osm.pbf -o utrecht-2km.osm.pbf
```

Then, in the simulator (give the box, as Overpass output states none):

```text
import utrecht-2km.osm bbox=52.0817,5.1068,52.0997,5.1360
```

Without access, the older extract in
[Valhalla's test data](https://github.com/valhalla/valhalla/blob/master/test/data/utrecht_netherlands.osm.pbf)
(newest way from October 2015) covers the same square.
