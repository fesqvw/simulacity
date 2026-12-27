# 0041. Through lanes carry straight on where the number of lanes changes

- **Status:** Accepted
- **Date:** 2026-12-27

It amends where a movement leads in [0039](0039-lane-choice-and-changing.md).

## Context

Lanes are numbered from the centre line and the number was kept from road to road. Where two lanes widened to three for a left-turn pocket, through traffic ran into the pocket and had to move over. At the junction, both through lanes then led into the same lane of a two-lane exit, so they couldn't go together.

## Options considered

- **Which side lanes are gained and lost on**
  - *Stored on the node or segment*: something more to set, keep through splits and send.
  - *Worked out from the turn arrows ahead*: nothing to keep up to date.
- **Lanes lost at a node with two roads**
  - *Look back at the junction behind for an empty left lane*: depends on the other arms of that junction, for little gain.
  - *Always on the kerb side*, as before.

## Decision

- **Pocket lanes** (`Junction.PocketLanes`) are the leftmost lanes into a junction with a left arrow and no through arrow, beside a lane that goes through.
- **Gaining lanes** without a junction: as many of the new lanes as lead into a pocket at the next junction go on the left, and lane numbers move up by that. The rest go on the kerb side.
- **Losing lanes** without a junction: the kerb lanes end, as before.
- **Going through a junction** into fewer lanes, pocket lanes aren't counted, as far as that is needed: from left, through and through-right into two lanes, lanes 1 and 2 lead into 0 and 1. Into as many lanes or more, the number is kept. Left and right turns are as before.
- `turnlanes` also takes a road named by the nodes at its two ends, so that map scripts needn't use segment numbers.

## Consequences

- With one lane each way nothing changes.
- The renderers needed no change: they draw the lanes the snapshot gives, so a vehicle drifts across by a lane just past the node.
- Arrows set on a lane for left and through together make no pocket.
- On the city map as it was, mean trip time is unchanged (248.6 s over a day, no wrong-lane turns or give-ups, before and after).
- A High Street of two lanes with a third only in the last 50 m before each of its six signals was tried. Mean trip time fell from 322 s to 270 s with this change, against 296 s for two lanes without pockets and 249 s for the three lanes it has, so the map keeps three.
- Most of what a pocket lane costs there is the left-turn stage it brings. Without `left=8`, the means were 220 s with 50 m pockets, 240 s with two lanes and 195 s for the map's three lanes.
