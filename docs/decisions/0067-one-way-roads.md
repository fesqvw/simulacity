# 0067. One-way roads

- **Status:** Accepted
- **Date:** 2026-12-29

## Context

The owner asked for one-way streets in the OpenStreetMap import
([0055](0055-openstreetmap-import.md) made them two-way). The simulation had no way to say a road is one-way:
every road had at least one lane each way, and much code assumed it.

## Options considered

- **A direction flag on a segment**: explicit, but a second thing to keep in step with the lanes, and every
  place that reads lanes would have to read it too.
- **No lanes one way**: lanes are already counted per direction ([0037](0037-lanes.md)) and kept in saved
  maps and the snapshot, so 0 says it without a new field.
- For places a one-way street leads with no way back: **leave vehicles to fail**, **refuse the road**, or
  **keep cars from starting and ending there and say so**.

## Decision

- A road is one-way when it has 0 lanes one way; never both. Footpaths, tramways and railways stay two-way.
  The road's points are still its divider, with the lanes to their right, so the closed side is only a
  shoulder and a pavement.
- Vehicles, buses and trams only go the way that has lanes. People walk both ways.
- A route along a road that has since been turned against it is like one along a removed road: the vehicle is
  replanned. One that has not set off may leave the other way from where it stands.
- **Traps.** A road is cut off if vehicles can't get both to it and back from the largest part, by road
  length, of its joined-up network in which everywhere can reach everywhere. Commuters and buildings don't use
  cut-off roads as car access points. The `oneway` and `lanes` commands warn of them, and `roads` marks them.
  Without one-way roads nothing is cut off.
- At a junction, a road that only leads out has no signal phase, light or turn arrow towards it from itself,
  and a left turn gets its own stage only where both roads of the pair bring traffic in.
- A stop can't face against the traffic, and a one-way road takes no pair of stops.
- Commands: `road … oneway` (from the first end to the second), `lanes=2/0`, `lanes <segment> 2 0`, and
  `oneway <segment> [reverse|off]` or `oneway <from> <to> [off]`.
- Saved maps are version 2. Version 1 still loads.
- The snapshot is unchanged in shape: a lane count of 0 says it. The renderers draw arrows.
- **Import.** `oneway=yes`, `1`, `true` or `-1` is honoured, `oneway:motorcar`, `:motor_vehicle` and
  `:vehicle` before it, and roundabouts and motorways are one-way unless tagged otherwise. Lanes are all the
  one way (1 if not said, 2 on a motorway). Roads whose direction changes with the time of day are left out,
  and ones where the directions take turns are two-way. Where buses may go against the traffic is reported,
  not modelled. A one-way piece that lies on no way round (cut at the area's edge, say, or leading only to
  something left out) is made two-way and counted in the report, so an import has no traps.

## Consequences

- Imported towns route and queue the way their streets allow, and trips are longer.
- Traffic on a one-way street uses only its lanes: a street with one lane each way loses nothing, and one
  imported before with a lane each way now has the lanes OSM gives it.
- Roundabouts have no priority of their own yet, so a busy one can lock up
  (vehicles that wait too long give up, [0028](0028-replanning-split-roads-and-jams.md)).
- Not yet: buses and cycles against the traffic, lanes reversed by time of day, turn restrictions.
