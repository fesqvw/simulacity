# 0048. Following farther back round right turns

- **Status:** Accepted
- **Date:** 2026-12-28

It takes up the overlaps at corners that [0047](0047-turning-back-and-corner-overlaps.md) left.

## Context

Distances are measured along the middle of the road, but a vehicle is in its lane beside it. Round a right turn its way is shorter: by 3.25 m at a right angle with one lane each way, and by 16 m from the third lane into the third lane. So one that has turned and one behind it can be on top of each other though they are the right distance apart along the road. On the city map, 28 pairs overlapped by more than 1 m in a day.

"Overlap" here is measured with each vehicle drawn straight, in its lane, where the data has it, at every tick.

## Options considered

Measured on the city map over a day, and on jammed 5 by 5 grids of 25 to 150 m with 1 to 3 lanes.

- **Turns with their own geometry and length in the simulation.** The real fix: distance along a route would depend on the lanes taken. Every distance, gap, stop line and lane change would change with it, and so would the snapshot and both renderers. Not done.
- **Keep a junction, per pair of movements, until the lanes of the one asking are clear** (worked out from the lane paths). Arrivals on 25 m grids fell by about a third and overlaps on the city map hardly changed.
- **Treat movements whose lane paths touch as crossing.** City overlaps with the following rule: 12 pairs to 9. Grids of 70 m took 8 s longer a trip, and 25 m grids made 10% fewer trips.
- **Stop short of the lane paths of others already going through.** City overlaps down to 7, but trips took 10% longer.
- **Follow farther back round a right turn.** Cheap, and most of the gain.
  - *By the whole shortcut, everywhere*: more trips given up on 25 m multi-lane grids.
  - *Also asking that much more room beyond a junction before entering it*: fuzz tests found hard stops and the green wave saved fewer stops.

## Decision

A vehicle keeps behind one beyond a junction farther than usual by the shortcut of its own right turn there, less 4 m that is left to the gap between vehicles (`AgentTechnique.Turns.cs`). The shortcut is `(in lane offset + out lane offset) × tan(angle / 2)`.

- Only where the roads in and out are both at least 45 m long, the length kept to queue on in [0040](0040-stop-lines-at-wide-junctions.md).
- It falls back at the usual braking and no harder.
- What may enter a junction is unchanged, and so are the snapshot and the renderers.

## Consequences

| City map | Overlapping pairs | Mean trip | Arrivals, given up, hard stops |
|---|---|---|---|
| 1 day, before | 28 | 202.5 s | 329, 0, 0 |
| 1 day, after | 13 | 205.6 s | 329, 0, 0 |
| 5 days, before | 155 | 200.0 s | 1577, 0, 0 |
| 5 days, after | 65 | 201.2 s | 1577, 0, 0 |

- The starting map is unchanged (no overlaps before or after).
- With one lane each way and right angles nothing changes.
- On 25 m grids nothing changes. On 70 and 150 m grids arrivals are within 0.7% of before, and overlaps are barely fewer (up to 4%). Trips given up in 60 seeds went from 12 to 23 on the 70 m grid with 2 lanes, and from 5 to 2 with 3 lanes.
- The worst case seen is the overloaded 50 m grid with 3 lanes: arrivals 54,157 to 53,301 (-1.6%), trips given up 520 to 658, mean trip 156 to 159 s. No grid locked up.
- **Overlaps are not gone.** Most of the rest on the city map are a vehicle going straight on behind one that has just turned right from its lane, or two movements whose lane paths touch without crossing along the road's middle. In the data a vehicle is on the road it turns into as soon as it passes the node, though its lanes turn earlier or later. Removing that needs the turn geometry above.
