# 0032. Vehicles speed up, brake and keep a time headway

- **Status:** Accepted
- **Date:** 2026-12-26

Decided without the owner, who asked not to be consulted. It replaces the "Movement" point of [0021](0021-vehicle-collision-and-queueing.md), amends the signals of [0031](0031-junction-rules.md) with an amber, and the setting off of 0021 and 0031 where there is no junction.

## Context

Vehicles reached any speed at once, stopped dead, and followed 6.5 m behind each other at any speed. A lane carried 4,600 vehicles an hour at 30 km/h and 15,000 at 100 km/h; real lanes carry about 1,500 to 2,200.

## Options considered

- **Car following**
  - *IDM*: smooth and well calibrated, but made for small time steps. At 1 s it can overshoot and overlap, so it would need sub-steps and still a hard clamp.
  - *Gipps or Krauss (a safe speed)*: made for steps of about a second, with a bound that can be proved.
- **Time**: keep the 1 s tick, or sub-step. A safe speed worked out for whole steps is exact at 1 s, so sub-steps would only cost time.
- **Lights**: brake hard, run the red, or add an amber.
- **Arriving**: brake to a halt at the destination, or turn off the road at speed.

## Decision

- **Speed.** A vehicle keeps a speed between steps and travels `speed * step`. It gains at most `AgentOptions.Acceleration` (2.5 m/s²) and loses at most `AgentOptions.Deceleration` (3.5 m/s²). Infinite values with no headway give the old movement, which the tests of queueing and junction logic use.
- **Stopping.** The distance needed to stop is worked out for whole steps (`Driving`), so a vehicle that may go no faster than that never has to brake harder than `Deceleration`, and lands on the stop line.
- **Following.** A vehicle keeps `MinimumSpacing + speed * AgentOptions.TimeHeadway` (1.5 s) behind the one ahead, and can always stop behind it if that one brakes all it may. It brakes no harder than usual just to win back its headway. Below 1 m/s it closes up to the spacing. Because the one ahead may turn off or arrive, it also follows the last vehicle in each lane further along its route that it must see.
- **Limits.** A vehicle slows before a lower limit, so that it is within it on the slower road. A limit lowered under it is braked for.
- **Junctions.** A vehicle takes a junction, or finds it can't, at the last step from which it can still stop 6.5 m (the spacing) short of the node. The stop line is still 4 m short. It stops at the full spacing if a vehicle from another arm is turning into the same road. Nobody takes a junction to turn in front of a vehicle that can no longer stop behind.
- **Amber.** Each phase is green, then 3 s amber, then 2 s all red. On amber or red a vehicle that can stop at the line does, giving up the junction if it had taken it. One that can't goes on. A snapshot shows amber as not green.
- **Setting off.** Where there is no junction, a vehicle stays off the road while pulling out would make one that is coming brake harder than usual. After `JunctionPatienceSeconds` those that can still stop leave it room.
- **Arriving** is not braked for: the vehicle turns off the road. People are unchanged.
- **Blocked.** `IsBlocked` means held below the speed the vehicle would have had on an empty road, so speeding up or slowing for a limit doesn't count. A step of no time no longer resets `WaitingSeconds`.

## Consequences

- Saturation flow of one lane, measured from a standing queue (vehicles an hour; through a signal per hour of green plus amber):

  | Speed limit | Before, link | Link | Priority crossroads | Signal, 30 s green | Real world, about |
  |---|---|---|---|---|---|
  | 30 km/h | 4,600 | 1,580 | 1,580 | 1,530 | 1,400 to 1,800 |
  | 50 km/h | 7,700 | 1,820 | 1,800 | 1,850 | 1,800 to 1,900 |
  | 100 km/h | 15,400 | 2,080 | 1,930 | 2,180 | 2,200 to 2,400 |

  Real figures are from memory of the Highway Capacity Manual (a base saturation flow of 1,900 cars per hour of green per lane, motorway capacity up to 2,400), not looked up.
- With a quarter of the capacity, jams are worse and more trips are given up. On a 12 by 12 grid of two-lane streets with 5,000 vehicles all setting off at once, 60 gave up (10 before), and the last arrived after 1,000 s (500 s before).
- A tick with 5,000 vehicles took 7 to 10 ms in a release build, against about 6 ms before.
- Braking is harder than 3.5 m/s² when: a vehicle arrives (it leaves the road at speed); roads, signals or an agent's route are changed under it; the step length changes; or, where lanes merge with no junction (only a U-turn at a node with two road ends), the merging vehicle gets ahead at the last moment (once in about 27 million moves in random traffic).
- Junctions too close together to stop between are still taken on the first one's light (0031).
- No slowing for bends or turns, no lane changing, and every vehicle accelerates and brakes alike.
