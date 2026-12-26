# 0028. Agents under way: new limits, split roads and jams

- **Status:** Accepted
- **Date:** 2026-12-26

Decided without the owner, who asked not to be consulted. It replaces the "current segment is gone" rule of [0017](0017-routing-and-agents.md) for segments that are split, amends the last consequence about re-planning in [0023](0023-agents-use-speed-limits.md), and replaces the "wait for ever" outcome of jams in [0021](0021-vehicle-collision-and-queueing.md), [0020](0020-commuters.md) and [0024](0024-vehicle-order-and-merging.md).

## Context

Vehicles kept the route they had when a speed limit changed. An agent whose segment was split by a new road jumped to the nearer end of it. Vehicles in a full ring, or behind one that never moves, waited for ever.

## Options considered

- **Spotting limit changes**
  - *`World.Version`*: already there, but painting land would make every vehicle plan again.
  - *A counter for speed limits alone*: one comparison per vehicle per tick.
- **Split segments**
  - *Search for the road under the agent's position*: no bookkeeping, but it can't tell which road was split from one passing close by, or keep the rest of the route.
  - *The network remembers what replaced each split segment*: exact, at the cost of a few IDs per split.
- **Jams**
  - *Priority rules that keep junctions clear*: prevents some jams, but not a stalled vehicle, and needs a junction model.
  - *Reroute only*: does nothing where there is no other way.
  - *Give up only*: simple, but throws away trips that had another way.
  - *Reroute, then give up*.

## Decision

- `RoadNetwork.SpeedLimitVersion` goes up when a limit changes. A travelling vehicle whose route is older finishes its current segment and takes the route that is then quickest.
- `RoadNetwork` keeps the pieces of every split segment. An agent whose segment was split is moved to the piece under it (the nearest, within 1 m or so), with the remaining pieces and its old route ahead. If that piece has since been removed, 0017's rule applies.
- `Send` to a travelling agent finishes the current segment (or piece) even when a later part of the old route is gone, instead of jumping to an end.
- A vehicle is *standing* in a step if traffic held it to less than 1 mm. `Agent.WaitingSeconds` counts consecutive standing time.
- Every `AgentOptions.RerouteAfterSeconds` (30) of waiting, a vehicle at the front of its lane takes a route from the end of its segment that avoids the next one, if there is any. It may turn back the way it came.
- After `AgentOptions.GiveUpAfterSeconds` (120) a vehicle leaves the road: it is `Idle` at the nearer end of its segment with `Agent.GaveUp` set. Only the longest waiting one goes (lowest ID on a tie), and then none for 10 s, so the rest of the jam can move into the gap.
- A commuter whose agent gives up is put back home at once, as after its two hours of being stuck. Sending the agent again would rebuild the jam.

## Consequences

- No jam lasts for ever, and nothing random was added.
- A queue behind a vehicle that never moves empties one vehicle every 10 s after two minutes.
- Giving up loses the trip: a commuter given up in the morning doesn't work that day, and one in the evening arrives home instantly. A count of these would be a useful statistic.
- A detour can be much longer than waiting would have been.
- A limit change makes every travelling vehicle run a route search in the next tick.
- The split history only grows. A very long editing session could prune entries no agent can still be on.
