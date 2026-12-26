# 0025. A junction takes the existing road's height, and near-parallel roads count as overlapping

- **Status:** Accepted
- **Date:** 2026-12-26

This was decided by Claude while fixing bugs from the [2026-12-21 review](../reviews/2026-12-21-code-review.md). It changes one rule of [0011](0011-roads-meet-at-crossings.md) (where the node's height goes) and sharpens another (what "lie along" means). The rest of 0011 and [0016](0016-road-index-and-self-crossings.md) still holds.

## Context

0011 put a meeting node halfway between the two roads' heights. That moved roads that were already there by up to 0.5 m, after all the checks on water and buildings ([0012](0012-bridges-and-tunnels-from-height.md), [0018](0018-buildings.md)) had been made: a bridge could drop to ground level over water or through a building, and a pass-over could become a crossing with no junction. After that, unrelated changes to the land were refused.

Overlaps were only refused between exactly parallel pieces, so a road within the snap distance of another at a tiny angle was accepted and never joined.

## Options considered

- **The node's height**
  - *Halfway, then check the result*: keeps 0011, but refuses ordinary roads, such as a shore road meeting a low bridge.
  - *The existing road's height*: what is already built stays put, and only the new road adjusts.
- **Roads nearly along each other**
  - *Any stretch within the snap distance*: every crossing is that close for at least 2 cm, so this would refuse crossings.
  - *A minimum length of closeness for pieces that aren't exactly parallel*.

## Decision

- A new node where the new road meets an existing one takes the **existing road's height**. A road that meets itself still gets halfway.
- A node that already exists, including the new road's own ends, keeps its height, so a T-junction can still bend the existing road. **Every piece that changes height to reach a node is checked** before anything changes. The road is refused if the piece would run at ground level through water or a building, or would meet a road within the height tolerance anywhere but a node they share. It's also refused if one node would join roads more than 1 m apart.
- Pieces that aren't exactly parallel **lie along each other** if they stay within the snap distance for **1 m**, or for the whole of the shorter piece (if that is more than 4 cm). Exactly parallel pieces overlap beyond the snap distance, as before.
- One place gets one node, however often a road visits it, its own start and end included.

## Consequences

- Adding a road never moves an existing road except where its end is set on one at another height, and then only if that breaks no rule.
- The new road can be refused for what a junction would do to it, though its own shape is fine. Giving it the same height as the road it meets avoids that.
- Roads can't cross or fork at less than about a degree. A future slip road or merge would need its own rule.
- Heights still change along whole straight pieces next to a junction. There is no maximum slope yet.
