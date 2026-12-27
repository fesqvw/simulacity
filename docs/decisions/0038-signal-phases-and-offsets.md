# 0038. Lane-aware junction rules, left-turn stages and green waves

- **Status:** Accepted
- **Date:** 2026-12-27

## Context

Roads have any number of lanes with turn arrows ([0037](0037-lanes.md)), but junction rules ([0031](0031-junction-rules.md)) only knew arms, left turns had no protected time, and signals could not be timed against each other.

## Options considered

- **Lanes in conflicts**
  - *Arms only, as before*: no vehicles from one arm could ever cross, although with lanes they can.
  - *A point for every lane round the node*: the same chord test, one point finer.
- **Left turns**
  - *A stage for each arm in turn*: always protected, but long cycles even where few turn.
  - *A left-turn stage for an opposite pair, only where one of them has a lane just for turning left*: vehicles going on or waiting in a shared lane can't block it, and junctions without such lanes are unchanged.
- **Timing a corridor**
  - *Offsets typed by hand*: possible with `offset=`, but tedious to work out.
  - *A command that works them out from travel times.*
  - *Junctions with different cycles in one wave*: they drift apart, so there is no wave.

## Decision

- **Movements** carry the lane they come in by and the lane they leave by. Counter-clockwise round the node each arm has a point for every lane: those out from kerb to centre line, then those in from centre line to kerb. Two movements conflict if their chords cross or they end in the same lane of a road. Movements from the same lane of the same arm never do. U-turns and trips starting or ending at the node are as in 0031. With one lane each way this is exactly the rule of 0031.
- **Left-turn stage.** With `left=` above 0, a phase made of two opposite arms, at least one with a lane whose only arrow is left, has a left-turn stage before its through stage. Each stage has its own 3 s amber and 2 s all red. Left-only lanes of the pair are green in the left stage and no other. Every other lane follows the through stage and yields as before. A phase of a single arm has no left stage: its left lanes follow its green. Never-red short links ([0034](0034-close-junctions-and-rings.md)) stay never red in every lane.
- **Offset.** The place in the cycle is (time - offset) modulo the cycle, so a later offset starts everything later.
- **Green wave.** `greenwave n1 n2 n3… [km/h]` gives the nodes the green and left times of the first that has signals (or the default), and refuses if their cycles would then differ. The first node keeps its offset. Each other offset makes the corridor's through stage start when a vehicle would arrive: the travel time along the quickest route at the given speed (or a vehicle's own), within speed limits, less the difference in where that stage begins in each junction's cycle, rounded to a whole second. Speeds are in km/h, and nodes are written `n1` or `x,y` here so that a bare number can only be the speed.

## Consequences

- A wave works one way, the way the nodes are listed. Traffic the other way gets whatever the offsets leave it.
- Travel times ignore queues, stopping and slowing for turns.
- Offsets are worked out once. Changing roads, lanes, arrows, limits or signals afterwards needs `greenwave` again.
- Left stages lengthen the cycle and so every red. With both pairs at 45 s green and 20 s left the cycle is 150 s.
- A road whose lanes all turn left, but which is one of a pair, shows its "straight on" light green while none of its lanes is.
