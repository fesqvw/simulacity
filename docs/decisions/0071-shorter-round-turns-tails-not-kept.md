# 0071. Vehicles are drawn a little shorter round a turn, and tails are still not kept

- **Status:** Accepted
- **Date:** 2026-12-30

It takes up the overlaps [0070](0070-turns-drawn-not-simulated.md) left. 0070 stands.

## Context

The owner asked for two things about vehicles overlapping in junctions:

1. **Drawing only.** A right turn's curve is shorter than the road it stands for. The console and the 3D renderer
   measured a vehicle's length along the curve, so one queued just past a turn could be drawn into the one behind.
2. **Simulation.** 0070 found that keeping a turning vehicle's tail in the lane it left removed 25 to 40 % of the
   overlaps, at 3 to 8 % fewer arrivals. Try it only where the two paths actually part.

Measured as in 0070. A drawn vehicle is now taken to reach from its front to where its back is drawn, not 4.5 m
the way it faces, so the figures differ a little from 0070's.

## Options considered

### Drawing

- **Start to end the curve farther from the node** (32 m past it, or six times the shortcut): slightly fewer
  pairs, but on long grids and in the city they stayed overlapped several times as long.
- **Draw a vehicle's body where the lane track has the simulation's distances behind its front**, so it shortens
  with the curve, to no less than a share of its length. A share of two thirds does best (table below), but changes
  what `VehiclePathTests` requires of a car 2 m past a right turn. A share of 0.93 is about the most that test
  allows, and it was kept rather than change the test.

| Overlapping pairs | Before | Share 0.93 (chosen) | Share 2/3 |
|---|---|---|---|
| City, a day with an agent per resident | 114 | 96 | 65 |
| City, a day with an agent per four | 12 | 6 | 1 |
| Utrecht, 200 / 1000 / 2000 cars | 23 / 428 / 1214 | 22 / 414 / 1154 | 21 / 377 / 995 |
| Fuzz grids, 120 seeds, all | 103,758 | 101,024 | 95,912 |
| Fuzz grids, ticks a pair overlaps, all | 258,011 | 243,650 | 210,468 |
| Starter map | 0 | 0 | 0 |

One car behind another at a standstill, on a right-angled right turn with one lane each way, is drawn 0.6 m into
it before, about 0.3 m at 0.93 and clear at two thirds.

### Keeping the tail

A turning vehicle's tail stayed in the lane it left, for those behind that leave the junction by another arm (or
into another lane), until it was so far past the node. Those going the same way closed up as before. They braked
for it no harder than usual. City and starter maps, Utrecht, and fuzz grids with 15 seeds:

| Tail kept until past | Fuzz arrivals | Fuzz mean trip | Fuzz pairs | City, agent per resident, pairs | Utrecht 2000: arrivals, pairs |
|---|---|---|---|---|---|
| Not kept | 58,731 | | 13,364 | 123 | 3852, 1471 |
| 6.5 m | -2.8 % | +3.7 % | -6 % | 73 | 3480, 1220 |
| 4.5 m | -0.8 % | +1.9 % | -4 % | 74 | 3704, 1253 |
| 4.5 m, another lane counts | -1.3 % | +1.7 % | -3 % | 71 | 3539, 1287 |
| 2.5 m | -0.9 % | +0.9 % | -2 % | 48 | 3700, 1330 |
| 4.5 m, only roads of 45 m or more | -0.6 % | +1.1 % | -3 % | 71 | 3726, 1247 |

The last, the cheapest for what it removes, with 120 seeds: 0.5 % fewer arrivals and 0.6 % fewer pairs over all
grids. The 25 m grids don't change. On the longer ones it removes 0 to 5 % of pairs for up to 1.6 % fewer arrivals
and 3 % longer trips. Give-ups and hard stops stay within noise.

## Decision

- `VehiclePath.Behind` takes the simulation's distance behind the front, and draws the vehicle shorter where the
  curve is, down to 93 % of its length. Where the way drawn is longer than the road, it is measured along the way
  drawn, as before. The 3D renderer shortens a car the same way. It still works from any one snapshot.
- Tails are not kept in the simulation. In the city and in Utrecht it removes a good share of the overlaps (42 %
  and 15 %), but it is over the 1 % of traffic the change had to cost less than: 3 % fewer arrivals in Utrecht with
  2000 cars, and on long grids up to 1.6 % fewer arrivals and 3 % longer trips.

## Consequences

- The simulation is unchanged.
- Overlaps are only a little fewer. Going down to two thirds would remove about three times as many, and needs
  `VehiclePathTests.One_just_past_a_right_turn_still_has_its_back_on_the_way_in` to accept a car drawn shorter than
  3.5 m from front to back. That is the owner's call.
- Utrecht's figures with 2000 cars swing widely between runs that differ little (14 to 75 trips given up), so its
  traffic cost is less certain than the grids'.
- The 3D renderer's change was built but not looked at in Godot.
