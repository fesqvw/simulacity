# 0050. Public transport: lines, stops, timed departures and passengers who choose

- **Status:** Accepted
- **Date:** 2026-12-28

Decided without the owner, who asked not to be consulted. It builds on walking ([0049](0049-walking.md)); rail is [0051](0051-rail.md). The build plan is [research/public-transport.md](../research/public-transport.md).

## Context

The owner asked for buses and other public transport. It needs places to board, services that run, vehicles that fill up, and people who decide whether to use them.

## Options considered

- **A line**
  - *Stops visited in a circle by the same vehicles*: needs turning round at each end and a fleet to manage; bunched buses stay bunched.
  - *One or two directed patterns, with a new vehicle sent off at intervals and removed at the end*: no turning round, frequency is exact at the first stop.
- **Stopping**
  - *In the lane*: realistic, but needs new halting rules, and a dwelling bus blocks a one-lane road.
  - *In a lay-by off the road*: a trip from point to point, which vehicles already do (arrive, then pull out, [0045](0045-trips-start-and-end-along-roads.md)).
- **Passengers**
  - *Counts at stops*: cheap, but no one has a destination.
  - *The agents themselves*, a commuter group staying together.
- **Finding a journey**
  - *Timetable search (RAPTOR)*: there is no timetable, only intervals.
  - *Dijkstra over walking, boarding and riding*, with half the interval as the expected wait.

## Decision

- **Stops** belong to the world, have names, and are a place on a road with a side, so they serve one direction. `stop ... both` makes a pair, one each side.
- **Lines** have a mode, one or two patterns (an ordered list of stops), an interval in seconds and a capacity. A vehicle is sent off from the first stop of each pattern every interval, up to a limit of vehicles per line.
- **Buses** are vehicles with their own length (12 m), capacity 70. They follow the same lane, junction and signal rules as cars. Stops are lay-bys: a bus at a stop is off the road, then pulls out. A line's vehicles keep their route and don't look for another in a jam.
- **Dwell** is 5 s plus 1 s for each person boarding and 0.5 s for each alighting, at most 40 s.
- **Passengers** walk to a stop, queue in order of arrival, board if their whole group fits, ride, and walk on or change. After waiting three intervals plus 5 minutes they choose again without that line. Walking is always a way, so nobody is stuck.
- **Mode choice.** Each commuter group takes the cheapest of car (if it has one: 70% do), walking and public transport, in seconds: walking ×1.2 and waiting ×1.5 for transit, 60 s for each change, 200 s for the car. It is deterministic, and uses free-flow times, not the jams of the day.
- **Commands** name stops and lines by name, never by ID, so map scripts don't depend on numbering.

## Consequences

- Buses, trams and trains share stops, lines, passengers and routing.
- Buses in lay-bys never block traffic, but can be held in them by a jam. In-lane stops can come with trams' halting.
- No timetables, fares, crowding preference, or learning from delays.
- With no depot a line's vehicles appear and disappear at its ends.
- A group of up to 10 travels as one, so loads are lumpy.
