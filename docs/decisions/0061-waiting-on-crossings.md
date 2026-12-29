# 0061. Vehicles still wait on the crossing where stop lines can't move back

- **Status:** Accepted
- **Date:** 2026-12-29

It leaves [0052](0052-stop-lines-behind-crossings.md) as it is.

## Context

At close-set junctions the stop line stays at the mouth, and vehicles waiting at it stand over the crossing. It hinders nobody in the simulation, as people only wait for vehicles that move, but it looks wrong.

## Options considered

Measured on the jammed grids of [0060](0060-crossing-halves.md) with no people: 1, 2 and 3 lanes, and the share of standing vehicles over a crossing.

- **Stop a vehicle short of the crossing once it is refused the junction**, leaving the junction's size alone: 18, 24 and 20% fall to only 17, 22 and 19%. Throughput stays within 1%, but give-ups rise from 1,464 to 1,649, and the 25 m fuzz grids lose 1 to 2%.
- **The same, and decide early enough to stop there**: 10, 21 and 19%. It costs 1 to 2% of trips and brings 18% more give-ups.
- **Don't enter a block with no room between its crossings**: the jams of [0043](0043-easing-jams-at-wide-junctions.md).
- **Leave it.**

## Decision

Nothing changes.

## Consequences

- On a short block there is nowhere clear to stand: between two crossings of one-lane roads there are about 2 m of a 16 m block, and between those of wider roads none. Wider junctions would need room before they could do better.
- It stays a fault of how short blocks are drawn and simulated.
