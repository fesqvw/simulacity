# 0062. A vehicle long unable to pull out tries the other way along the road

- **Status:** Accepted
- **Date:** 2026-12-29

It amends giving up and going round in [0028](0028-replanning-split-roads-and-jams.md) and pulling out in [0046](0046-pulling-out-of-driveways-in-jams.md).

## Context

Under overload some vehicles wait a very long time to leave a driveway. One on the road looks for a way round a jam every 30 s, but one still beside it only chose again when limits or roads changed. Choosing the quickest way again (which is by free-flow time) was tried in 0046 and cost a quarter of the arrivals.

## Options considered

- *Leave it.*
- *Every 30, 120 or 300 s of standing beside traffic that does not move, set off in the other direction*, whatever that costs, if it leads to the goal without coming back along the same road.

## Decision

A vehicle (not a line's) that has stood beside standing traffic for 120 s sets off the other way along its road, if that leads to its goal without coming past where it stands (else turning round just brings it in behind what holds it). After another 120 s it looks again. It keeps how long it has waited.

## Consequences

City map with one resident an agent over three days, summed over 8 spreads of departure times:

| | Car only, before | after | All modes, before | after |
|---|---|---|---|---|
| Arrived | 54,626 | 54,891 | 38,417 | 38,431 |
| Given up | 960 | 898 | 107 | 96 |
| Mean trip, s | 1,314 | 1,249 | 724 | 722 |
| Waited over 600 s to pull out | 9,415 | 7,672 | 1,534 | 953 |
| Waited over 1,200 s | 4,314 | 2,344 | 599 | 39 |
| Longest wait, s | 3,249 | 2,503 | 1,657 | 1,309 |

- Long waits are much fewer, and arrivals and give-ups are no worse.
- Before turning back past the same place was ruled out: every 30 s lost 0.6% of car-only arrivals, gave up 14% more and brought 3 hard stops, and every 300 s changed waits little.
- Single runs vary by several percent, so judge changes here over several spreads.
- Without overload nothing changes.
- The longest waits are still around 40 minutes of simulated time, with the city far over capacity. None lasts most of the three days.
