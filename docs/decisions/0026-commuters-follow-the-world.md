# 0026. Commuters follow every world change and keep hold of their agents

- **Status:** Accepted
- **Date:** 2026-12-26

This amends parts of [0020](0020-commuters.md). It was decided without consulting the owner, who asked for that.

## Context

The 2026-12-21 review found three ways commuting went wrong. The plan was only redone when the set of buildings, nodes or segments changed, so a terrain change that took away a building's access node was missed until midnight. A commuter speed of 0 was accepted and left commuters on the road for ever. A commuter's agent sent elsewhere with `send` made the commuter arrive at work wherever it stopped.

## Options considered

- **Spotting changes**
  - *Add terrain to the fingerprint*: small, but scans the whole map every tick, and the next thing the plan depends on can be missed again.
  - *A counter bumped by `World`'s methods*: cheap, but the simulator changes `World.Roads` directly (`node`, `remove`, `limit`).
  - *A counter in each of the land grid, road network and building registry, summed as `World.Version`*: cheap, and nothing can get round it.
- **Redirected agents**
  - *Refuse `send` for commuters' agents*: clear, but needs ownership of agents, and takes away a way to experiment.
  - *Treat arriving anywhere but the node the commuter sent it to as not having arrived*: a few lines, and reuses the handling for stuck agents.

## Decision

- `World.Version` goes up on every change to land, terrain, roads (speed limits included) and buildings. The commuter plan is redone on the next tick after it changes, and at the start of each day.
- `CommuterOptions.AgentSpeed` must be above 0.
- A commuter remembers the node it sent its agent to. An agent that stops anywhere else is treated like a stuck one: sent to its destination again, then home, at most once an hour, and put back home after two hours.

## Consequences

- The per-tick scan of every building, node and segment is gone.
- Changes that can't affect the plan, such as painting land or setting a speed limit, now cause a replan too. It keeps the groups that still fit, so only the cost of the replan is added, at most once a tick.
- A redirected commuter finishes the detour, then carries on. If it was resent less than an hour before, it waits at the detour until the hour is up.
- Anything else that caches things worked out from the world can compare `World.Version`.
