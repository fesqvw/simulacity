# 0047. Turning back safely, and why vehicles overlap at corners

- **Status:** Accepted
- **Date:** 2026-12-28

It amends replanning in [0028](0028-replanning-split-roads-and-jams.md) and falling in where lanes run together in [0043](0043-easing-jams-at-wide-junctions.md) and [0046](0046-pulling-out-of-driveways-in-jams.md).

## Context

- Fast vehicles on tight grids still sometimes stopped dead ([0044](0044-top-speed-and-setting-off-again.md)). Most cases traced were at a node with no junction, where one turning back came into a lane:
  - One going straight on didn't see one turning back into its lane while the other was farther from the node, even if it was faster and got there first.
  - A new speed limit could turn a fast vehicle back just short of the node, with another standing just round the turn.
- With each vehicle drawn straight, in its lane, where the data has it, some overlap at junctions.

## Options considered

- **Seeing one that turns back**
  - *List everyone for everyone at every node without a junction*: changes following everywhere.
  - *List those going straight on only into lanes that someone is turning back into.*
- **Turning back on a new limit**
  - *Never replan into a U-turn*: loses good routes.
  - *Only when it can still stop short of the node*, and otherwise choose again later.
- **Overlaps at corners**
  - *Keep a junction until the tail is clear of it*: on 25 m grids, less than half the arrivals and far more give-ups.
  - *Ask for more room through right turns*: less gets through, and it doesn't cover turns seen part way.
  - *Leave them.*

## Decision

- Where some vehicle is turning back into a lane, those going straight into it are listed too, and the two fall in behind one another by distance to the node.
- A new speed limit turns a vehicle back where there is no junction only if it can stop the minimum spacing short of the node. Otherwise it keeps its route and chooses again at a later step.
- Overlaps at corners are left. Positions are on the road's centre line and distances are measured along it, but a vehicle drawn in its lane takes a shorter way round a right turn: at a wide junction two that are 15 m apart along the road can be on top of each other. Removing that needs turns with their own geometry and length.

## Consequences

- The driving fuzz tests now allow no hard stops. With six times their seeds, hard stops went from 22 to 6; give-ups from 803 to 810 of about 1.2 million trips.
- The city and starter maps behave exactly as before, with and without limit changes.
- Hard stops can still happen: a few remain with more seeds (not traced), and a road removed or a new destination can still turn a fast vehicle back.
- Over a day on the city map, 28 pairs still overlap by more than 1 m, all between different roads at junctions, none in one lane. Most are by right turns out of the 50 m turn pockets, whose stop line is inside the wide road ([0040](0040-stop-lines-at-wide-junctions.md)).
