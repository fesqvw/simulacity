# 0040. Vehicles stop farther back at wide junctions

- **Status:** Accepted
- **Date:** 2026-12-27

It amends the "Junction" point of [0031](0031-junction-rules.md), whose box was 4 m on every road.

## Context

Vehicles stopped 4 m from a junction's node. Where roads with several lanes cross, the junction is drawn much wider than that, with the stop line at its edge, so waiting vehicles stood inside it.

## Options considered

- **Where the rule lives**
  - *Each side works it out*: the renderers can't reference the core, so the two would drift.
  - *In the core, sent to renderers in the snapshot.*
- **Which junctions**
  - *Every junction as far as it is drawn*: also moves the stop on one-lane roads, by 0.25 m at a right angle and several metres at sharp ones.
  - *Only those where some road has more than one lane in a direction.*
- **Short roads between junctions**
  - *Always the full width* (at most 49% of the road): there is much less room to queue, and grids jam.
  - *Keep a length of road to queue on*, and move the line only as far as what is over.
- **Getting out ("don't block the box")**
  - *Room to stand clear beyond the wider box before entering*: each vehicle waits for the one ahead to get far past, and a signal passes much less.
  - *Less room on the far side*: much worse jams.
  - *Ask for the usual room only behind a moving vehicle, on a long way out.*

## Decision

- **Distance.** `Junction.StopDistance(arm, radius)` is the radius, or, at a junction where some road has more than one lane in a direction, as far as the edges of the neighbouring roads reach along the arm, if farther. The edges are 3.25 m a lane plus 0.5 m of shoulder, worked out as the 3D renderer draws the junction's surface. A test holds the two alike.
- **Short roads.** On a road to another junction the line moves back only as far as leaves 50 m of the road. On roads of 50 m or less nothing changes.
- **The box** is that long on every arm, in and out: waiting, letting go at a light, holding until clear, taking close junctions together and finding room beyond all use it. No lane change is made where the vehicle couldn't then brake for the line.
- **Following through.** Behind a moving vehicle, with 80 m or more of road on the way out, no more room is asked for than at a narrow junction.
- **Snapshot.** `StopAtStart` and `StopAtEnd` of a road segment give the distance where it is more than the radius, else 0. The renderers paint the stop line and end the lane arrows there, and otherwise as before.

## Consequences

- With one lane each way nothing changes: traces of seeded grids are identical.
- On roads of 60 m and more, waiting vehicles are behind the line. On shorter roads between junctions, and partly up to about 62 m, they still stand inside the drawn junction.
- A vehicle that follows a moving one through may, if that one then stops, end up standing in the far side of the box.
- Wide junctions pass somewhat fewer vehicles and leave less room to queue. On 4 by 4 grids with 2 and 3 lanes and links of 16 to 150 m, 3 seeds, mean trip times and last arrivals were about as before, but trips given up rose from 0.3% to 0.5% and turns from the wrong lane from about 180 to 1,300 in 194,000 trips. Signals with 150 m links are within a few percent of before.
- Roads with several lanes and 50 to 80 m between junctions are affected most.
