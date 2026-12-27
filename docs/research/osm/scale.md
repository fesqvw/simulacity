# Scaling to city-sized maps

Research only, done on 2026-12-27 against commit `499cb0f` (so with junction rules 0031 and driving
rules 0032). No product code changed. Prototypes ran on a throwaway copy, and nothing here is a
decision. It follows section 5 of [openstreetmap.md](../openstreetmap.md).

## Summary

- **Loading the world is not a problem.** 125,000 segments and 100,000 buildings load in a few seconds.
- What breaks first, in order: **commuter assignment** (20 s and 4 GB of allocations for 40,000
  buildings), **snapshot size** (21 MiB a frame at 10 km; over the 64 MiB limit on a dense map, so
  nothing is sent), **routing** when many set off at once, then **agent ticks**.
- All four have large, fairly cheap fixes. Four tick fixes and a snapshot cache kept all 772 tests
  passing. The tick fixes left vehicle positions identical.

## How it was measured

Release build, .NET 10, 4-core cloud VM **shared with other work** (load average 1 to 27). Treat times
as good to about ±50% and ratios as better than absolute values. Before and after comparisons were run
alternately.

Synthetic maps: jittered square grids on 10 m cells, each road with one bend, every fifth road without
a speed limit and the rest 30 km/h, signals where the fifth roads cross. Flat, no water. Buildings on
random cells: 50% homes, 35% commercial, 15% industrial. Real cities will differ, above all in having
many more polyline points.

| Name | Map | Block | Segments |
| --- | --- | --- | --- |
| 2 km | 2 × 2 km | 100 m | 840 |
| 5 km | 5 × 5 km | 80 m | 7,812 |
| 10 km | 10 × 10 km | 80 m | 31,500 |
| dense | 10 × 10 km | 40 m | 125,500 |

## Measurements at `499cb0f`

### World building

| | 2 km | 5 km | 10 km | dense |
| --- | --- | --- | --- | --- |
| Roads with `World.AddRoad` | 0.1 s | 0.4 s | 1.1 s | 2.4 s |
| Roads with `AddNode`/`AddSegment` | 5 ms | 27 ms | 96 ms | 0.35 s |
| 100,000 buildings with `AddBuilding` | - | - | 1.0 s | 2.5 s |

The heap is about 230 MB for the dense map with 100,000 buildings.

### Routing (`Router.FindRoute`, travel time)

| | 2 km | 5 km | 10 km | dense |
| --- | --- | --- | --- | --- |
| Ends within 2 km of each other | 0.7 ms | 1.6 ms | 2.0 ms | 6.1 ms |
| Any two ends | 0.3 ms | 1.5 ms | 8.8 ms | 40 ms, 8.6 MB allocated |

### Commuter assignment (`CommuterAssignment.Compute`)

| Map, buildings | Time | Allocated |
| --- | --- | --- |
| 2 km, 4,000 | 0.8 s | 0.2 GB |
| 5 km, 20,000 | 7.5 s | 2.0 GB |
| 10 km, 20,000 | 9 s | 2.1 GB |
| 10 km, 40,000 | 20 s | 4.1 GB |

It lists every home and workplace pair within 2 km, then sorts them. It runs when commuters are turned
on, **at every new day even if nothing changed** (measured: 8 s at 10 km with 20,000 buildings), and
after any change to the world, a speed limit included. 100,000 buildings was not run.

### Departures

Each departure is a full `FindRoute`, morning and evening, and departures are spread over one simulated
hour (60 ticks by default). At 10 km with 20,000 buildings (13,900 commuters) the peak was fine: 16 ms a
tick, worst 57 ms. **Extrapolated, not run:** 100,000 buildings give about 62,000 commuters, so about
1,000 departures a tick, or about 2 s of routing per tick.

### Agent ticks (vehicles on trips of up to 2 km)

| Vehicles | 2 km | 5 km | 10 km | dense |
| --- | --- | --- | --- | --- |
| 500 | 2 ms | | | |
| 5,000 | | 14 ms | 25 ms | |
| 10,000 | | 31 ms | 55 ms | 90 ms |
| 20,000 | | | 88 ms | 177 ms |

Allocation is 8 to 24 MB a tick at 10,000 vehicles and up. Many vehicles end up held in these random
trips (up to 85% on the small map), which is a demand and junction matter rather than a cost one.

Where a tick goes (sampled, 10 km, 10,000 vehicles):

| Share | Cause |
| --- | --- |
| 25% | Hashing `Vehicle` objects for the `order` dictionary in `Traffic.Run`, only used to break circles |
| 13% | `Revalidate` checking every remaining step of every route, every tick |
| 13% | `Junction.At` rebuilding every nearby junction, every tick |
| 3% | `RoadNetwork.LengthOf` adding up the polyline on every call (10% of the run with routing) |

### Snapshots

Best of several runs, with the warm-up left out.

| Map, buildings, vehicles | Build | JSON serialise | Deserialise | Size |
| --- | --- | --- | --- | --- |
| 2 km, 2,000, 500 | 14 ms | 6 ms | - | 0.7 MiB |
| 5 km, 20,000, 5,000 | 29 ms | 79 ms | 82 ms | 6.0 MiB |
| 10 km, 50,000, 10,000 | 80 to 250 ms | 130 ms | 180 ms | 21.5 MiB |
| dense, 100,000, 10,000 | 0.5 to 0.8 s | 0.4 s | 0.6 s | **66 MiB, refused** |

- Two thirds of the build is `RoadProfile.Stretches`, recomputed for every segment every time.
- Of the 21.5 MiB, roads are 14.3, land 3.8, buildings 1.8 and agents 1.5.
- The simulator builds a snapshot after every change even with no renderer connected. Only encoding is
  skipped. So `run` cannot keep up at 10 km.

## Prototypes

### Tick fixes (behaviour unchanged)

1. Keep a vehicle's order number in a field instead of a dictionary.
2. Keep `Junction.At` results until the road version changes.
3. Revalidate a route only when it or the road version has changed.
4. Store each segment's length with its geometry.

| | Before | After |
| --- | --- | --- |
| 10 km, 10,000 vehicles | 40 to 55 ms | 25 to 29 ms |
| dense, 10,000 vehicles | 81 to 99 ms | 42 to 50 ms |
| Allocated per tick, dense | 14.2 MB | 8.5 MB |

A checksum of all positions after 90 ticks was equal before and after.

### Snapshot

| 10 km, 10,000 vehicles | Now | Prototype |
| --- | --- | --- |
| Build, with segments, land and buildings cached | 80 ms | 13 ms (dense: 500 to 69 ms) |
| Per frame, agents only, JSON | 21.5 MiB, about 300 ms both ends | 1.7 MiB, 18 ms |
| Per frame, agents only, hand-written binary | | **0.26 MiB, 1.3 ms** |
| Static part, sent once, binary | | 7.1 MiB, 30 ms (dense 13.2 MiB, 80 ms) |

Other options measured, none enough on its own:

- **Source-generated JSON:** serialising was half the time at 5 km but no faster at 10 km.
- **Fastest gzip:** 3.4 MiB, but adds about 90 ms a frame.
- **Parallel stretches:** about 2× at best, and only for the first build.

The binary prototype used 32-bit floats and was not turned back into a whole snapshot.

### Routing

Standalone prototypes over flat arrays built from the same roads, 500 pairs each. All returned the same
costs as Dijkstra (paths were not compared). Times from a quieter run.

| Any two ends | Preprocessing (10 km / dense) | 10 km | dense |
| --- | --- | --- | --- |
| `Router` now | none | 8.8 ms | 40 ms |
| Dijkstra on flat arrays | 0.1 s / 0.1 s | 0.83 ms | 3.6 ms |
| A*, straight-line bound | same | 0.35 ms | 1.7 ms |
| A* with 8 landmarks (ALT) | +0.04 s / +0.13 s | 0.09 ms | 0.36 ms |
| Contraction hierarchies | 0.8 to 1.5 s / 2.4 to 3.0 s | 0.05 ms | 0.09 ms |

Within 2 km, the 10 km map goes from 2.0 ms to 0.11 (flat arrays), 0.03 (A*), 0.02 (ALT). Running
queries on 4 threads gave about 2× throughput on a quiet machine.

- The first factor of 8 to 10 is the data structures: `Router` fills three hash collections that grow as
  it goes, and recomputes segment lengths.
- **A\*** fits easily: straight-line distance divided by the agent's own speed never overestimates.
  Among equal-cost routes it may pick a different one than now, so the tie rule needs keeping or
  restating.
- **ALT** still works when a segment is avoided (jam replanning), as removing roads cannot shorten a
  route. Its tables must be built at the highest speed that will be asked for.
- **Contraction hierarchies** must be rebuilt after every road or limit change, don't directly support
  avoiding a segment, and need one build per cost. Not worth it at these sizes.

### Commuter assignment

A lazy merge: each home node runs its own Dijkstra that stops at the next workplace with free jobs, and a
shared queue always takes the shortest one. It stops searching once a node's residents all have work, or
no jobs are left.

| Map, buildings | Now | Lazy | Allocated, now → lazy |
| --- | --- | --- | --- |
| 2 km, 4,000 | 2.6 s | 0.23 s | 178 → 5 MB |
| 5 km, 20,000 | 10 s | 0.4 s | 2.0 → 0.11 GB |
| 10 km, 20,000 | 10 to 14 s | 1.5 s | 2.1 → 0.36 GB |
| 10 km, 40,000 | 19 s | 1.1 s | 4.1 → 0.39 GB |
| 10 km, 100,000 | not run | 2 to 3 s | ? → 0.85 GB |

Flows, people employed and total person-metres were **equal to the current result** in every case where
both ran. Exact ties between homes are ordered slightly differently, so individual flows still need a
test. In these maps jobs are scarcer than residents, which lets the search stop early. Unemployed
residents far from free jobs are the worst case.

## Recommended plan

| Step | Change | Expected gain | Size | Risk |
| --- | --- | --- | --- | --- |
| 1 | The four tick fixes; no replan at a new day if nothing changed; ignore speed limits when deciding to replan; cache road stretches | Ticks 1.6 to 2× faster; snapshot build up to 6× faster; no daily stall | S | Low. A stale cache: key on versions. Stretches depend on the terrain |
| 2 | Lazy assignment | 6 to 20× faster, 5 to 40× less allocation | S to M | Low to medium: tie order; worst case when jobs are far |
| 3 | Snapshot: static part only when it changes, agents and lights every frame, binary | Frame 21.5 → 0.3 MiB and about 500 → 15 ms; lifts the 64 MiB wall | M to L | Medium: new decision record; reconnects and restarts |
| 4 | Routing on a cached flat graph with A*, then landmarks if needed | 10 to 25× (A*), up to 100× (ALT) | M | Medium: tie behaviour; graph must follow edits and splits |
| 5 | Keep each commuter's route until the roads change | Removes most departure routing after the first trip (not measured) | S | Jam diversions must not be cached |
| 6 | Route a tick's departures in parallel; run assignment off the command loop or spread over ticks | About 2× on 4 cores (routing); no visible stall | M | Determinism: apply results in a fixed order at a fixed tick |

Not recommended now: contraction hierarchies, gzip, and running the traffic step on several threads (its
results depend on the order vehicles are handled).

After steps 1 to 4, a 10 km map with 10,000 vehicles should tick in about 30 ms and send frames of under
1 MiB. That is an estimate from the separate prototypes, not a combined run. The dense map with tens of
thousands of vehicles would still be at 100 ms or more a tick.

### Snapshot design, with the change counters

Change counters for a Godot renderer are being added separately. Step 3 should build on them:

- **One counter each for land, roads and buildings**, not one sum. A building added should not resend
  14 MiB of roads.
- **Signal lights must not count as a road change.** They are in `RoadNodeSnapshot.Signals` and change
  every few seconds. Move them to the per-frame part, or leave them out of the roads counter.
- A speed limit change does change the roads part. A land change can change road stretches, so it
  must resend roads too.
- Counters need a session ID (or must be reset on connecting), as a restarted simulator or `new` starts
  again from small numbers.
- **Keep "draw from any single snapshot" at the interface.** The publisher sends a new renderer the
  static parts first. The receiver keeps them and hands out complete `SimulationSnapshot` objects that
  share the unchanged parts. Renderers then need no change, and compare references or counters to skip
  mesh rebuilds. This replaces the wire format of [0010](../../decisions/0010-snapshot-contents.md), so
  it needs its own decision record.
- The builder should reuse unchanged parts too (step 1), and could skip building when no renderer is
  connected if the publisher asked for snapshots lazily.

## Not measured

- Real OSM street layouts, long polylines, hills, water, bridges or one-way roads.
- Renderer drawing cost, the console renderer at these sizes, and pipe throughput itself.
- A full commuter day at 100,000 buildings, and the cost of an edit (splits, replan) while running.
- `RemoveGone` in `CommuterSystem` removes from a list one at a time, which could turn quadratic when
  an edit retires thousands of commuters.
