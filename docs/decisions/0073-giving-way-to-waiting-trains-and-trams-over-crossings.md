# 0073. Trains give way only to those that have waited long, and trams cross railways

- **Status:** Accepted
- **Date:** 2026-12-30

Decided without the owner, who asked for trains and trams to be improved. It replaces the turn rule of [0066](0066-sharing-rail-junctions.md) and the "no trams across railways" point of [0065](0065-level-crossings.md).

## Context

Trains queued when headways were under about 40 s, and trams could not cross a railway.

Measuring what waiting trains waited for showed that the junctions' size was not the main limit. A train that had waited at all went before every later one that would get in its way. In a busy layout that soon stopped trains that could have gone, those behind them filled the line that the first one was waiting for, and throughput fell to less than at a longer headway.

## Options considered

- **Capacity**
  - *Block signalling along the track, or shorter claims*: trains already follow by braking distance, and claiming later made no measurable difference.
  - *No turns at all*: much more traffic, but with a train every 15 s some stood 600 s and eight were taken off.
  - *A turn only after a wait*: 15 to 45 s all did well.
- **Trams over crossings**: they are vehicles already, which stop for barriers and go on to the tracks only with room to get off. What was missing was room for their 30 m.

## Decision

- A waiting train is given way to only once it has waited 30 s. The turn still ends at 90 s and lapses for 30 s.
- Tramways and roads with tram track may cross a railway. They need 70 m each side of the crossing (40 m for other roads), so that a tram waiting at what follows stands clear of the tracks.
- On such a road, crossings closer than 40 m share barriers (25 m elsewhere).
- A tram stop beyond a crossing is 32 m or more past the tracks, since a tram halts in its lane.

## Consequences

On the triangle of junctions used in the tests, four lines, over 4,000 s:

| Every | Trains sent | Mean time held up | Longest stand |
|---|---|---|---|
| 15 s | 346 → 664 | 210 → 46 s | 129 → 29 s |
| 20 s | 540 → 742 | 121 → 48 s | 143 → 58 s |
| 30 s | 542 → 809 | 106 → 24 s | 128 → 54 s |
| 40 s | 511 → 721 (800 due) | 98 → 14 s | 130 → 50 s |
| 45 s | 712 → 712 (all) | 1 → 2 s | 24 → 13 s |

A sweep from every 12 s to every 75 s over 15,000 s took no train off.

- Below about 40 s in this layout, trains still queue. Two lines share each platform, so that is a train every 20 s on a track.
- One platform takes a train about every 30 s (one line, no junctions: every 25 s lengthens a 233 s trip to 393 s). That is the 5 s stop, clearing 80 m at 1 m/s² and the next train drawing up, so more needs more platforms, which stations don't have yet.
- Routes still take no account of barriers.
