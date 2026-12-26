# 0020. Commuters: residents travelling between homes and jobs

- **Status:** Accepted
- **Date:** 2026-12-21

This was decided autonomously, during an experiment in which the owner was away and asked for sensible decisions to be taken without their input. Review it and supersede it if you disagree.

## Context

Buildings have capacities ([0018](0018-buildings.md): 20 residents per home, 10 jobs per shop, 15 per factory) and agents can follow routes ([0017](0017-routing-and-agents.md)). The first demand is residents going from home to a job in the morning and back in the evening. That needs a rule for who works where, a decision about how many agents to run (every resident would be hundreds of agents), a clock, and behaviour when roads or buildings change under people who are mid-day. It must stay in `Simulacity.Core`, and `new Simulation(world)` has to behave as before.

## Options considered

- **Who works where**
  - *Each home picks its nearest job in turn*: depends on the order the homes are visited, and the first home grabs jobs a closer home needed.
  - *Match the nearest home-and-job pairs of the whole city first*: sort every reachable pair by road distance and fill greedily. It is not an optimal assignment (that would be a min-cost flow), but it is simple, explainable, and deterministic with stable tie-breaks.
- **Distance**
  - *Straight line*: ignores rivers and one-way detours.
  - *Along the roads*, between the two buildings' access nodes ([0018](0018-buildings.md)): the cost the router uses, so "reachable" in the plan means a route exists. One bounded shortest-path search per home node, not one per pair.
- **How many agents**
  - *One per resident*: hundreds of agents for a handful of homes.
  - *One per N residents*: a group of up to N residents of one home who work in one place travels as one agent. The plan is still worked out per resident, so employment numbers are exact.
- **Where the logic lives**
  - *A new `ISimulationTechnique` wrapping `AgentTechnique`*: `Simulation.Agents`, `AddAgent` and `SendAgent` would have to learn about it.
  - *An optional layer on `Simulation`*: `Simulation.EnableCommuters` adds a `CommuterSystem` stepped after the technique. The default simulation is untouched.
- **Agents when not travelling**
  - *Idle agents at home and at work*: a renderer would draw a crowd standing on the nodes.
  - *Agents only while travelling*: they are created at departure and removed on arrival, so `Simulation.Agents` is exactly "who is on the road".
- **Replanning**
  - *Only at midnight*: statistics and behaviour lag behind a building the player has just placed.
  - *At midnight and whenever buildings or roads are added or removed* (spotted by a cheap fingerprint of which buildings, nodes and segments exist): the plan follows the world, and groups that still fit the plan keep going. (Since [0026](0026-commuters-follow-the-world.md), any change to the world counts.)

## Decision

- **Module**: `Simulacity.Core.Demand`. It uses only the public API of `World`, `RoadNetwork`, `Router` and `AgentTechnique`, plus `AgentTechnique.RemoveAgent` (new, additive).
- **Assignment** (`CommuterAssignment.Compute(world, options)`): the residents of every residential building are matched to the jobs of commercial and industrial buildings.
  - A building takes part only if `World.AccessNodeOf(id, AccessDistance)` finds a node (default 100 m). A home and a workplace are paired only if the road distance between their access nodes is at most `MaxCommuteDistance` (default 2000 m), which also means a route exists.
  - Pairs are sorted by distance (rounded to a micrometre), then home ID, then workplace ID, and filled greedily with as many residents as the home still has and the workplace still has room for.
  - The result is a list of flows (home, workplace, residents, distance) plus counts: residents, jobs, employed, unemployed, vacancies, and the residents and jobs of buildings with no access node.
  - **Homeless is not reported.** The population is the capacity of the homes, so every resident is housed.
- **Agents per resident**: `ResidentsPerAgent`, default 10. Each flow is split into groups of up to that many residents, one `Commuter` each. A home of 20 residents with two jobs lots of 10 sends two agents. Commuters are `CommuterId`-numbered, and a `Commuter` knows its home, workplace, residents, leg and agent.
- **The day**: a day is `DayLengthSeconds` = 1440 ticks, so 24 simulated minutes at 1 s per tick and one simulated hour is one minute (60 ticks). The clock starts at `StartHour` = 6 when commuting is switched on, so the first departures come about a minute (60 `step`s) later. Commuters leave home from 07:00 and leave work from 17:00, each at its own moment inside a window of `DepartureSpreadHours` = 1 (60 ticks). The moment comes from the commuter's ID (fractional parts of ID × 0.618… and ID × 0.755…), so it is spread out, repeatable and independent of the order things were built in. With the default vehicle speed (50 km/h) a 500 m commute takes 36 ticks. Agents are vehicles by default, `AgentKind` and `AgentSpeed` are options. All of it is in `CommuterOptions`.
- **API**: `Simulation.EnableCommuters(options)` (throws unless the technique is `AgentTechnique`; calling it again starts over), `Simulation.Commuters` (null until enabled), `Simulation.DisableCommuters()` (takes the agents off the road). `CommuterSystem` has `Commuters`, `Assignment`, `Statistics` (residents, employed, unemployed, vacancies, commuters at home / at work / travelling, active agents, day, time of day), `Replan()`, and `Update(deltaSeconds)`, which `Simulation.Step` calls after the technique has moved the agents.
- **Schedule rules**:
  - A commuter at home leaves for work once its morning moment has come, once a day, and only before its evening moment. It leaves from the building's access node and goes to the workplace's.
  - A commuter at work leaves for home once its evening moment has come, once a day.
  - A commuter that can't set off (no access node, no route) stays where it is and tries again an hour (60 ticks) later.
- **Replanning**: at the start of each day and whenever the set of buildings, road nodes or road segments changes, the plan is worked out again. A group that matches the new plan (same home, workplace and group number) stays, with its ID and schedule, and its size is updated. A group that doesn't is **retired**: a retired group at home vanishes at once, and one on the road or at work finishes its trip, goes home straight away, and vanishes. New groups appear at home and set off at once if their morning moment has already passed that day (and it isn't evening yet).
- **Robustness** (nothing in `Update` throws because the world changed):
  - A group whose home is removed is dropped. One whose workplace is removed becomes retired and is put home. A group with no route stays home.
  - An agent that stops on the road because its way was cut (it idles, see 0017) is sent on again, then home, once an hour. After two hours it is removed and its group is put back home, so no agent is ever stuck on the map for good.
  - The agents belong to the system: removing or redirecting them from outside isn't supported.

## Consequences

- Residents and employment numbers are exact, while the number of agents is a tuning knob. `ResidentsPerAgent = 1` gives every resident an agent.
- The greedy matching is not optimal (a home can take a job that would have shortened someone else's commute). It is cheap and understandable; a min-cost flow could replace `CommuterAssignment.Compute` without changing anything around it.
- Every replan runs one bounded shortest-path search per distinct home node, and every tick compares a fingerprint of all buildings, nodes and segments. Both are fine for the starting map. A large imported city will want a change counter on the world and an incremental plan.
- Commuters are teleported home in two rare cases (stuck for two hours, workplace removed). That is a simplification, not a model of what people would do.
- Agents don't see each other yet, so there is no congestion (vehicles queue since [0021](0021-vehicle-collision-and-queueing.md)), and commuters spawn at the access node of their building, not at its door. Cars versus people on foot only changes `AgentKind`.
- The simulator doesn't have a command for this yet (the `commuters` command was added afterwards, see the README and `help`): wiring `EnableCommuters`, `Statistics` and a `step` command or timer into the simulator is a later step. When agents are sent to renderers, the ones from this system are exactly the travelling commuters.
- Shopping, school, trips by other agents and a population that grows or shrinks with housing and jobs are not here. The day length, the hours and the spread are options so those can be tuned later.
