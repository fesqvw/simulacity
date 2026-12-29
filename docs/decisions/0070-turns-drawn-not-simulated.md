# 0070. Turns are drawn with their curve, and keep the road's length in the simulation

- **Status:** Accepted
- **Date:** 2026-12-29

It takes up what [0047](0047-turning-back-and-corner-overlaps.md) and [0048](0048-following-round-right-turns.md) left.
0048 stays as it is.

## Context

The owner asked to work on the simulation's limits. One was that vehicles drawn in their lanes overlap inside
junctions, because distances are measured along the middle of the road. The hoped-for fix was to give each movement
through a junction its own curve and length in the simulation.

Part of the overlap turned out to be drawing, not simulation. A snapshot said which road a vehicle was on and which
came next, but not which it had left. So one just past a turn was drawn straight back along its new road, across
the junction. The console close-up drew no curves at all.

"Overlap" below is two cars drawn more than 1 m into each other, at any tick. City and starter are the map
scripts, fuzz is jammed random grids (30 seeds for the options, 120 for the results), and Utrecht is a 2 km OpenStreetMap import with 200 to 2000
cars.

## Options considered

Each was tried against the same baseline, with vehicles measured as drawn along curves.

- **Keep a vehicle's tail in the lane it left until it is clear**, so that one behind that goes another way doesn't
  drive into it (most of what is left). Overlaps 25 to 40 % fewer, but 3 to 8 % fewer arrivals and trips 4 to 9 %
  longer. A shorter tail halves both.
- **Follow farther back by each curve's own shortcut**, in place of 0048's rule. Overlaps hardly changed, and trips
  given up on 25 m grids went up, on some to more than double.
- **Hold a junction until the back is 2 m or 4.5 m farther on.** With 2 m, 25 m grids gave up over 10 times as many
  trips; with 4.5 m they locked up.
- **Decide which movements cross by their curves**, not by the order of their ends round the node. Capacity,
  overlaps (a few per cent either way) and give-ups all moved within noise.
- **Draw along the curves only.** Fewer overlaps and no change to the simulation.

## Decision

- The simulation is unchanged: a turn has no length of its own there. None of the changes to it tried was a clear
  gain; each that removed overlaps cost traffic.
- A snapshot's place on a road says which road it came by and in which lane (`RoadLocationSnapshot.Previous`), so
  any one snapshot is enough to draw a turn from both sides.
- `VehiclePath` in `Simulacity.Renderer.Geometry` lays a vehicle along its lanes and the curves between them
  (`LaneTrack`), its length measured along the way drawn. The console close-up uses it, and the 3D renderer uses the
  road it came by when it has nothing earlier to go on.

## Consequences

Overlapping pairs as the console close-up draws them, with the simulation identical before and after:

| | Before | After |
|---|---|---|
| City, a day with an agent per resident | 179 | 123 |
| City, a day with an agent per four | 27 | 12 |
| Utrecht, 200 / 1000 / 2000 cars | 82 / 1413 / 3385 | 26 / 501 / 1471 |
| Fuzz grids, 120 seeds, by grid | 4732 to 34157 | 3081 to 29912 |
| Starter map | 0 | 0 |

- A normal day on the city map has too few to tell: 2 before, 6 after.
- **Overlaps are not gone.** Vehicles queued just past a right turn can be drawn about 1 m into each other, since
  the curve is shorter than the road it stands for. In a few runs (the city with an agent per resident, 25 m fuzz
  grids) that made pairs last longer although there were fewer of them.
- The rest are mostly one going another way than the vehicle ahead of it in its lane, and vehicles let into a
  junction while the back of the one before is still there. Removing those is a trade of traffic for looks, which
  the owner may want to make; the tail rule is the cheapest.
- Only the last road left is known, so a long vehicle past two short roads lies straight beyond the first.
