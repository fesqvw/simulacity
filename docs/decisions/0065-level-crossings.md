# 0065. Level crossings: worked out from the geometry, with barriers interlocked with the trains

- **Status:** Accepted; trams may now cross railways ([0073](0073-giving-way-to-waiting-trains-and-trams-over-crossings.md))
- **Date:** 2026-12-29

Decided without the owner, who asked for the limits of the simulation to be worked on. It replaces the "no level crossings" point of [0051](0051-rail.md).

## Context

A road and a railway had to be at different heights, so every place they met needed a bridge or a tunnel.

## Options considered

- **How a crossing is stored**
  - *A node shared by road and railway*, splitting both: every junction, walking and platform rule would have to tell the two kinds of arm apart, and platforms would be cut short.
  - *Worked out from the geometry*, like bridges ([0012](0012-bridges-and-tunnels-from-height.md)): nothing new is stored and neither segment is split.
- **What keeps trains and road users apart**
  - *Timing only* (a warning long enough for anyone to get off): a queue beyond the crossing would break it.
  - *An interlock*: the train may not pass until the barriers are down and the tracks are seen to be clear.

## Decision

- Where a road or footpath meets a railway at the same height, that is a level crossing. It is refused where trams would cross, at under 30 degrees, or with less than 40 m of road (10 m of footpath) each side before an end of the segment.
- A train asks for a crossing 20 s of running before it needs to stop short of it. The lights flash, the barriers are down after 4 s, and the train may pass 6 s after closing if nothing is on the tracks and nothing is too close to stop.
- Vehicles and people stop for a shut crossing. A vehicle drives on to the tracks, open or not, only with room to get wholly off them, so none stands there. A train likewise passes only with room, and any junctions, to get clear.
- A crossing stays open for at least 15 s. After 90 s shut, trains that haven't asked yet wait until it has been open again.
- Crossings of one road closer than 25 m share barriers.
- Stops, stations, and places where vehicles and people set off or stop are kept clear of the tracks.

## Consequences

- Road and rail can share a plain. Waiting at a barrier is never counted as a jam.
- A road with level crossings carries less traffic the more trains there are.
- No trams across railways, no half barriers, no warning sounds, and lane changes aren't aware of the tracks (the interlock still keeps trains away from anyone left on them).
