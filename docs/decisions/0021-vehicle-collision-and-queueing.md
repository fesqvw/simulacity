# 0021. Vehicle collision avoidance and queueing

- **Status:** Accepted
- **Date:** 2026-12-21

This was decided autonomously, during an experiment in which the owner was away and asked for sensible decisions to be taken without their input. Review it and supersede it if you disagree. It replaces the "agents pass through one another" limitation of [0017](0017-routing-and-agents.md).

## Context

Agents ([0017](0017-routing-and-agents.md)) followed their routes without seeing each other: commuters leaving the same home ([0020](0020-commuters.md)) drove through each other, and the renderer drew them as one. Vehicles should keep apart and queue. The constraints:

- It stays in `Simulacity.Core` (no Godot, renderer or transport), and deterministic: nothing random, results that depend on distances and IDs only.
- It must scale: thousands of agents, no all-pairs neighbour scan.
- Roads are two-way, so the two directions of a segment never interact.
- Lone agents behave exactly as before, and the way a road disappears under an agent ([0017](0017-routing-and-agents.md), `Revalidate`) keeps working.
- Another change is adding per-segment speed limits, so the speed an agent wants on a step must be easy to change in one place.

## Options considered

- **Finding the vehicle ahead**
  - *Compare every pair of agents*: simple, O(n²).
  - *A spatial grid over positions*: needs a radius, and has to understand which side of a junction a vehicle is on.
  - *Index by lane* (a lane is a segment and a direction of travel): the vehicle ahead is the next one in the lane's order, or, for the front vehicle, the last one of the next lane on its route that has any. Linear in the number of vehicles (plus a sort). Matches the road model: it can't see through a hill or across a river.
- **Movement rule**
  - *Slow to match the leader's speed, with accelerations*: smoother, needs more state, and the 1 s tick is coarse anyway.
  - *Travel as far as speed allows, but never closer than a minimum spacing behind the vehicle ahead*: the follower stops dead and sets off again at once. Simple, can't overlap, no tuning.
- **Order of processing**
  - *In agent order, each seeing the old positions of the others*: order-independent but conservative (the gap at 50 km/h would be the spacing plus a tick's travel, 20 m instead of 6.5 m, so about a third of the capacity).
  - *Front to back, each seeing the new positions of those ahead*: a convoy can keep its spacing exactly. The order has to be defined by something other than agent order.
- **Stopping before a node**
  - *Stop at the end of the segment when the lane ahead is blocked*: simple, but ignores that a vehicle stopped just past the node is closer than the spacing.
  - *Keep the spacing through the node*, as if the route were one long road: the follower stops short of the end by however much is needed.
- **Intersections**
  - *Priority rules, conflict areas, signals*: a project of its own, and needs a decision about what a junction is.
  - *None for now*: vehicles in different lanes ignore each other except where they join the same lane.

## Decision

- **Who is affected.** Only `AgentKind.Vehicle` travelling agents. Idle and arrived agents are parked and don't block anything. People (`AgentKind.Person`) walk on pavements: they don't queue behind each other, and they don't block vehicles or get blocked by them (several people can stand at the same point).
- **Lanes.** A lane is `(segment, direction)`. The lane index is rebuilt from agent state at the start of every step (after every agent's route has been revalidated and repaired), so nothing can go stale when roads are removed, agents are removed or sent elsewhere between steps.
- **Spacing.** A vehicle keeps at least `AgentOptions.MinimumSpacing` between its position and the position of the vehicle ahead, measured along the road. The spacing is `VehicleLength` (default 4.5 m) plus `MinimumGap` (default 2 m), 6.5 m, set through `AgentTechnique(AgentOptions)` and read through `AgentTechnique.Options`. Agents stay points; the length is only used for this.
- **Movement.** Each step a vehicle travels `min(speed × dt, room)`, where `room` is the distance it can go before it would be closer than the spacing to the vehicle ahead. It never moves backwards: if it is already too close (it started on top of another), its room is zero until the other has moved on. There is no acceleration or deceleration: a vehicle stops and sets off again instantaneously, and a whole queue sets off at once when the front clears, as each follower sees the new position of the one ahead. Cars can only be as smooth as the 1 s tick anyway.
- **Who is ahead.** In the same lane, the next vehicle in front. For the front vehicle of its lane, the *last* vehicle of the first lane further along its own route that has any vehicle, looked for no further than the distance it could travel this step plus the spacing. The spacing is kept *through* the node: a vehicle stops short of the end of its segment by however much is needed, rather than at the node. A vehicle ahead that is not on the follower's route is not ahead.
- **Order.** Vehicles are handled front to back: the one with the least distance left on its current segment first, ties by lowest agent ID. In a lane that is the order along it. Where lanes join, the vehicle nearer the node goes first. A vehicle that moves into a lane joins it at the back (it kept its spacing from the one that was last). Nothing depends on the order agents were added in, only on their IDs, which break exact ties. The cost is a sort and one pass over the vehicles.
- **Equal starts.** Vehicles that start at the same place (several commuters leaving one home in the same tick) are on the same lane at the same distance: the lowest ID leads. The others stay `Travelling`, don't move until there is room, then follow. Twenty cars on one spot string out over about twenty ticks.
- **Opposite directions** are different lanes and never interact.
- **Intersections have no rules.** Vehicles crossing a node from different lanes don't give way, and don't see each other. Only vehicles that end up in the same lane are ordered (by the order above). This will look wrong at busy junctions, where vehicles will pass through each other. Priority, conflict areas or signals are a follow-up.
- **Cross-lane staleness.** When a front vehicle looks into the next lane and the vehicle it finds there hasn't moved yet this step, it sees where it was at the start of the step. That is safe (vehicles only move forwards) but conservative: at a node the gap needs a tick's worth of extra room. Within a lane the order makes it exact.
- **Jams.** Nothing in the lane logic can deadlock by itself: every wait is for a vehicle ahead on the route, which waits for the one ahead of it, and so on to a vehicle with nothing ahead of it, or around a loop. A loop completely full of vehicles that all need to go round it stays jammed until one of them arrives somewhere (routes are shortest paths, so they leave the loop at some point). A vehicle with speed zero blocks the lane behind it for as long as it is there. Nothing throws.
- **Speed.** `Agent.CurrentSpeed` is the distance travelled in the last step divided by the step's length (metres per second); it is 0 when held up completely and for agents that aren't travelling. `Agent.IsBlocked` is true for a vehicle that travelled less than it wanted to because of a vehicle ahead. What an agent wants to travel at on a step comes from one private method, `AgentTechnique.DesiredSpeed(agent, step)`, which returns the agent's speed; a per-segment limit is a change to that method (distance carried over to the next segment is rescaled if the speed there differs).
- **Commuters.** `CommuterSystem` treats an agent as stuck only if it has stopped (idle) because its way was cut. A queued vehicle is still `Travelling`, so it is never stuck and nothing changed there. The only consequence is that a commuter in a permanent jam waits for ever instead of being put back home after two hours.
- **Rerouting.** Unchanged ([0017](0017-routing-and-agents.md)): at the start of each step every travelling agent's route is checked and repaired, then the lanes are built. An agent snapped to another segment, or rerouted, joins its new lane at distance 0 and queues like a spawn.

## Consequences

- Queues form behind slow or stopped vehicles and clear when the front moves. Commuters leaving a home together form a convoy instead of a blob.
- Throughput is not calibrated: the spacing is a standstill gap and there is no time headway, so a lane can carry a vehicle every 6.5 m even at 50 km/h (about two a second), far above real roads. The instantaneous stop and start also means a queue discharges all at once, faster than reality. A speed-dependent gap is the way to fix both.
- Junctions are the biggest gap. Without priority rules, crossing streams pass through each other, and vehicles merging into one lane are ordered by distance, not by who has right of way. Two vehicles can also share a node and the road crossing it with no interaction.
- The per-tick cost is one sort and a pass: 5000 vehicles step in about 10 ms (a debug build). The lane dictionary is rebuilt every step, which allocates; a change counter and reuse would avoid that if it shows up.
- `Agent.CurrentSpeed` and `Agent.IsBlocked` give renderers and statistics what they need (queue length, average speed) later. Nothing is sent in snapshots yet.
- People aren't modelled with their own space, and don't interact with vehicles at crossings. That is for the public-transport and pedestrian work.
