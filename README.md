# Simulacity

A city simulation: roads, buildings, land and the people and vehicles moving through them.

> **Status:** a restart that is now playable in the console: a 3D map with roads, bridges and tunnels, buildings, and people and vehicles that follow routes, queue and commute. Commuters drive, walk, or take a bus, tram, train or subway; other transport, and everything else under *Planned features*, is not built yet. The previous attempt is still in the git history (commits before `9e0210f`).

## Vision

Simulate a city at a level of detail where the overall behaviour (traffic, growth, how land gets used) comes from how its individual parts interact.

### Planned features

- **Transport**
  - Foot
  - Car
  - Bus
  - Train
  - Tram
  - Subway
- **Buildings**
  - Residential
  - Industrial
  - Commercial
  - *(optional)* Special industry
- **Land**
  - Ground
  - Water
- *(optional)* **Utilities**
  - Water
  - Electricity

### Ideas to explore

- Import real cities from OpenStreetMap and simulate them.
- Compare simulation techniques on the same city:
  - a classic city-wide (aggregate) simulation
  - a purely agent-based simulation

## Documentation

Project documentation is in [`docs/`](docs/README.md):

- [`docs/TODO.md`](docs/TODO.md): what's next
- [`docs/decisions/`](docs/decisions/README.md): design decisions and why they were made

## Getting started

Simulacity is written in C# / .NET, and a Godot front end is planned. You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
dotnet build   # build everything
dotnet test    # run the tests
dotnet test -c Release    # ...several times faster, as CI does: the traffic fuzz tests are heavy
```

The simulation runs as two programs, each in its own terminal:

```sh
# Terminal 1: the simulator. Type commands here ('help' lists them).
dotnet run --project src/Simulacity.Simulator

# Terminal 2: the renderer. It only draws what the simulator sends.
dotnet run --project src/Simulacity.Renderer.Console
```

You can start them in either order. The renderer waits for the simulator, and reconnects if the simulator restarts. Only one simulator can run at a time: a second one says so and stops ([decision 0076](docs/decisions/0076-one-simulator-per-pipe.md)).

The simulator starts with the **starting map**, [`maps/starter.txt`](maps/starter.txt): 1600 m × 800 m with a downtown grid, a river with a bridge and a tunnel, a lake, a hill and an interchange ([decision 0013](docs/decisions/0013-map-scripts.md)). The map is a script of simulator commands, in sections. To try out a new feature, add a section for it. Pass `--map <file>` to start with another map script, or `--empty` for an empty 640 m × 320 m map:

```sh
dotnet run --project src/Simulacity.Simulator -- --empty
```

The renderer draws the map from above, with north at the top: `.` ground, `~` water, `#` road, `=` bridge, `:` tunnel and `o` node. It starts at one row per 10 m cell. Move around with **WASD** or the **arrow keys**, zoom with **`+`** and **`-`**, and press **`F`** to fit the whole map ([decision 0014](docs/decisions/0014-renderer-view-controls.md)). The land is coloured by height, from dark green for the lowest ground to light grey for the highest, with a key under the map. Press **`H`** to turn the colours off ([decision 0015](docs/decisions/0015-height-as-colour.md)).

Zoom in to 2.5 m per row or closer and the map is drawn to size ([decision 0068](docs/decisions/0068-console-close-up.md)): roads as wide as their lanes, with pavements (`░`), middle lines and zebra or lit crossings (`w` walk, `d` don't); vehicles in their lanes and as long as they are, filled with their letter, with an arrow at the front and their line's name in the middle; buildings filling what the roads leave of their cell; stops and stations by name, with how many wait; rail and tram track; and each lane's signal light (`g`, `x`). At 1.25 m per row or closer it also shows lane dividers, stop lines and turn arrows. The closest is 0.625 m per row. It needs a terminal that shows box-drawing and arrow characters.

Press **`L`** to show roads that have a speed limit as the limit in tens of km/h (`3` is 30 km/h, `+` is above 90). Held-up vehicles are drawn as an orange `q`, and the line above the map shows the day and time while commuters are on, and how many vehicles are held up ([decision 0029](docs/decisions/0029-showing-queues-limits-and-time.md)). `remove-agent a1` removes an agent, except one whose commuter is on a trip. Vehicles take turns at junctions, giving way by priority, and `signals <node> [green seconds|off]` puts traffic lights on one, drawn as `S`, `g` and `x` (a road under 30 m between two signals stays green) ([decision 0031](docs/decisions/0031-junction-rules.md)). Vehicles speed up and brake gradually, keep a following distance that grows with speed, and see an amber light before red ([decision 0032](docs/decisions/0032-acceleration-braking-and-headway.md)). Vehicles under way re-plan when a speed limit changes, and in a jam they look for a way round and eventually give up ([decision 0028](docs/decisions/0028-replanning-split-roads-and-jams.md)).

For example, on an empty map, to dig a river and build a road across it on a bridge:

```text
land water 30 0 33 31
road 200,160 440,160 290,160,8 350,160,8
roads
```

This turns a column of cells (300–340 m from the west edge) into water. It then builds a road from a node on the west bank to one on the east bank, which rises to an 8 m deck over the water. A road's ends can be nodes (`n1`) or positions in metres (`x,y`, or `x,y,z`). A position uses the node already there, or adds one.

A road can't cross water at ground level, so `road 200,160 440,160` would be refused. Where a road is more than 1 m above the ground or water it becomes a bridge, and more than 1 m below it a tunnel, with no extra command ([decision 0012](docs/decisions/0012-bridges-and-tunnels-from-height.md)). Roads, footpaths, tramways and railways can reach 1,000 m beyond the edges of the map, at heights up to 10,000 m either way; anything farther is refused, from a command or a saved map ([decision 0075](docs/decisions/0075-unusable-stops-and-off-map-roads.md)).

Roads that cross at the same height are joined at a new junction node, and the roads they cross are split there ([decision 0011](docs/decisions/0011-roads-meet-at-crossings.md)). A road that passes more than 1 m above or below another, like the bridge above, doesn't meet it. Continuing the example, this adds two roads on the ground west of the river that cross at a new junction:

```text
road 50,100 250,100
road 150,40 150,200
```

A road can have a speed limit for vehicles: `road 100,100 500,100 limit=30` adds one at 30 km/h, `limit s3 50` sets one on an existing segment and `limit s3 none` clears it. `roads` shows them. People on foot aren't held to a limit ([decision 0022](docs/decisions/0022-speed-limits.md)).

Every road has a pavement on both sides unless `pavements=none`, `left` or `right` says otherwise (`road 100,100 500,100 pavements=left`), seen from its first point; `pavements s3 none` changes a segment. `footpath 100,60 500,60` adds a path for people only, which joins roads and other paths as roads join each other, but which vehicles never use. The renderer draws footpaths as `,` ([decision 0049](docs/decisions/0049-walking.md)).

Vehicles and people give way to each other where people cross. At a junction without signals, and at a zebra (`crossing 150,100`, or `crossing n3 zebra`), a person steps on once every approaching vehicle can stop, and vehicles stop for them; after 10 s of people vehicles get a turn. A signalled junction gives each road a walk light while another phase has green, and `crossing 150,100 signals` adds a push-button light. A point on a road splits it there; `crossing n3 off` removes a marked crossing. Where every road of a junction is long enough, vehicles stop behind its crossings. Both renderers mark every crossing: the 3D one with zebra stripes, or with dashed lines and red or green walk lamps; the console with `z`, or `w` (walk) and `d` (don't walk).

Buildings are residential, commercial or industrial, and each takes one cell of dry ground: `building residential 12 5` adds one, `buildings` lists them and `remove-building b1` removes one. They can stand beside a road, but not on water or on a road at ground level, so `road` and `land` are refused if they would put a road or water under a building ([decision 0018](docs/decisions/0018-buildings.md)). The renderer draws them as `R`, `C` and `I`, with a colour key under the map.

People and vehicles are agents. Vehicles drive along the roads; people walk on pavements and footpaths, and cross a road only where roads meet, where a footpath meets it, at a marked crossing or round its end. `agent person 100,100` puts one on the road node at that position (or `n1`), `send a1 300,300` sends it to another node by the shortest route (for a person, the shortest way on foot), and `agents` lists what each one is doing. Nothing moves until time passes: `step 20` advances 20 s of simulated time (at most 86400 at once), and `run 60 10` runs 60 s of it in real time at 10 times speed, sending the renderer a new picture every tenth of a second at most, until it's done or you press Ctrl+C. The renderer draws people as `p` and vehicles as `v` over everything else, and shows the simulated time and the number of agents above the map. Agents are in the starting map, and start moving when you `step` or `run` ([decision 0019](docs/decisions/0019-agents-in-snapshot-and-commands.md)).

Residents can commute: `commuters on` sends the residents of the homes to jobs in the shops and factories by the shortest road route, and back again, once a day. Each trip starts and ends on the road outside the building, not at a junction ([decision 0045](docs/decisions/0045-trips-start-and-end-along-roads.md)). A day lasts two hours of simulated time and starts at 06:45, so the first commuters set off after 75 steps (`run 900 30` shows the morning). Each takes the cheapest way: walking, driving with a few minutes added for getting to and from the car, or the bus where there is one there and back (walking to it counting a little more, and waiting more still). Seven in ten have a car, and someone with a car walks no farther than 1,200 m rather than drive ([decisions 0049](docs/decisions/0049-walking.md) and [0050](docs/decisions/0050-public-transport.md)). A group travels as one, and takes that many places on a bus. `commuters` shows how many residents are employed, how many jobs are vacant and how many commuter groups are on the road and how many walk, drive and ride, and `commuters off` stops it. Commuters are agents that exist only while they travel, so they appear on the map as people (`p`) or vehicles (`v`) on their way. The starting map turns them on ([decision 0020](docs/decisions/0020-commuters.md)).

Buses run on lines between stops ([decision 0050](docs/decisions/0050-public-transport.md)). `stop Market 250,197` puts a stop on the side of the road you name it on (`both` makes a pair, one each side), and `line bus 1 Homes Market Works return every=180` runs a bus every 180 s along those stops and back (`loop` goes round, and with neither it goes one way; `capacity=` sets how many a bus will carry). `stops` and `lines` list them, and `remove-stop` and `remove-line` take them away. A later edit can leave a stop or station somewhere it couldn't be added, such as beside a new junction, on a new level crossing, on a road made one-way against it or raised into a bridge, or with its track or its way in gone ([decision 0075](docs/decisions/0075-unusable-stops-and-off-map-roads.md)). The lines that call there are then suspended: the command says so and why, `lines` shows it, their vehicles are taken off and passengers choose again. They run again once the stop can be used. Buses appear at the first stop, wait at each in a lay-by beside the road and drive in the same traffic as everything else. A person sent somewhere takes the bus where that is quicker than walking all the way: it walks to a stop, queues in order of arrival, boards if there is room, rides, changes if need be and walks on. Getting on and off makes a bus wait longer (1 s a person on, 0.5 s off, 40 s at most), and someone kept waiting for three intervals and 5 minutes chooses again without that line. `stops` and `lines` show who is waiting, carried and left behind; the console shows the number waiting after each `H`. The console draws stops as `H` and buses as `b` in their line's colour, and **T** shows each line's route as its number; the 3D renderer draws shelters, numbered buses in the line's colour, a list of the lines and, with **T**, their routes.

Trams run like buses but on rails ([stage 3a](docs/research/public-transport.md)). `road ... tram` lays track in a street, one track each way beside the centre line, `tram s3 on` or `off` adds and removes it, and `tramway 100,100 400,100` builds track of its own that only trams use. `stop Elm 290,97 mode=tram` puts a tram stop and `line tram 3 Elm Forge` runs a line (`capacity=200` unless you say). A tram stops in its lane, so traffic behind it waits or, with a second lane, goes round. The console draws track in a street as `"`, a tramway as `;`, tram stops as `h` and trams as `t`; the 3D renderer draws rails, platforms with a T-shaped sign and two-section trams that bend at corners.

Trains run on railway of their own ([stage 3b](docs/research/public-transport.md)). `rail 40,80 1260,80` lays it, one track each way; railway joins railway as roads join each other, and a road or footpath drawn across it at the same height gets a level crossing: barriers shut it before a train comes, and vehicles drive on to it only with room to get off again ([decision 0065](docs/decisions/0065-level-crossings.md); it needs 40 m of road each side, or 70 m of tram track, since trams cross too ([decision 0073](docs/decisions/0073-giving-way-to-waiting-trains-and-trams-over-crossings.md)), and `crossings` lists them; the console draws `X`, or `!` while shut). `station Junction 1010,80` puts a platform beside each track, on level railway within 100 m of a pavement or footpath, and `line train S Southgate Junction return` runs a line (every 300 s and `capacity=400` unless you say). Trains are 60 m long, speed up and brake at 1 m/s² to 108 km/h, keep their distance, and take a junction only when they can clear it, together with any whose way through it does not cross theirs ([decision 0066](docs/decisions/0066-sharing-rail-junctions.md)), so they never meet. Passengers walk to the station's way in, take the stairs to the platform, ride and walk on. The console draws railway as `%`, stations as `T` and the whole of each train as `r`; the 3D renderer draws ballast, sleepers and rails, platforms with canopies and stairs, and trains of three carriages.

The subway is railway in tunnel ([stage 3c](docs/research/public-transport.md)): give rail heights below the ground, as in `rail 150,470,-10 1180,470,-10`. `station Oak 250,470,-10` on it makes a metro station (`mode=train` or `mode=metro` says which), with 90 m platforms, and `line metro M Oak Abbey return` runs 90 m trains of five carriages every 180 s, holding 600. Nothing else differs from a train line; the stairs down are longer. The console draws railway in tunnel as `-` and metro stations as `U`. In the 3D renderer a metro station's way in has a red marker on the pavement, and **U** (or `--underground`) looks through the ground at the track, the station halls and the trains.

### Real streets from OpenStreetMap

`import` loads an area of an [OpenStreetMap](https://www.openstreetmap.org) file, in XML (`.osm`) or PBF (`.osm.pbf`) form ([decision 0055](docs/decisions/0055-openstreetmap-import.md)):

```text
import utrecht-2km.osm bbox=52.0817,5.1068,52.0997,5.1360
save utrecht.smap
```

The box is south, west, north, east in degrees (leave it out to take the bounds the file states), and `cell=<m>` changes the 10 m cells. It takes roads, footpaths, pavements, marked crossings, water and buildings ([decision 0072](docs/decisions/0072-importing-water-and-buildings.md)), on flat ground with bridges and tunnels, and prints what it left out or changed. **One-way streets** are kept, roundabouts and motorways included; a piece with no way back, such as one cut at the edge of the area, becomes two-way and the report says how many. **Not yet:** buses against the traffic, turn restrictions, roundabout priority, traffic signals, heights and public transport. [Getting a file](docs/research/osm/walking-and-transit.md#getting-the-test-area) shows how to download an area. Both renderers show "© OpenStreetMap contributors" for an imported map.

`save <file>` writes the current map (not the agents or the clock) to a compact file that `load` and `--map` read back ([decision 0054](docs/decisions/0054-saved-map-files.md)). To start the simulator with an import, use `--import <file> [--bbox s,w,n,e]`.

The terrain can be shaped with `height` (one corner, or a rectangle of corners) and `hill`. `load <file>` runs a map script (`#` starts a comment at the start of a line or after a space), `new <width> <height>` starts an empty map of up to a million cells ([decision 0027](docs/decisions/0027-input-and-snapshot-limits.md)), and `help` lists every command.

`maps/city.txt` is a larger example: a small city with twelve sets of traffic lights, a three-lane High Street with a green wave, turn lanes, two bus lines, and commuters crossing a river. Load it with `dotnet run --project src/Simulacity.Simulator -- --map maps/city.txt`.

Roads can be one-way (`road ... oneway`, `oneway s3`, or 0 lanes one way; [decision 0067](docs/decisions/0067-one-way-roads.md)): vehicles go only that way, people walk both ways, and both renderers draw arrows. Roads can have any number of lanes each way (`road ... lanes=3`). Cars choose the lane for their next turn in advance and change lanes on the way. `turnlanes` sets which way each lane may turn, `signals <node> <green> left=<s> offset=<s>` adds a protected left turn and shifts the cycle, and `greenwave` times a row of lights together.

## The 3D renderer

A second renderer draws the same simulation in 3D with [Godot](https://godotengine.org) ([decision 0033](docs/decisions/0033-godot-renderer.md)). It needs the Godot 4.8 .NET editor. Run it beside the simulator, in either order:

```sh
dotnet run --project src/Simulacity.Simulator
dotnet build && godot --path src/Simulacity.Renderer.Godot
```

Left-drag, **WASD** or the arrows move; right or middle drag, **Q**/**E** and **R**/**V** turn and tilt; the wheel or **`+`**/**`-`** zoom. **F** fits the map, **H** toggles height colours, **L** speed limits, **T** line routes, **U** looks underground, **F1** the controls, **I** all text, and **Esc** quits.

## Project layout

| Path | What it is |
| --- | --- |
| `src/Simulacity.Core` | The simulation |
| `src/Simulacity.Import.Osm` | Turns OpenStreetMap files into maps |
| `src/Simulacity.Contracts` | The interface for sending state to renderers |
| `src/Simulacity.Transport.NamedPipes` | That interface over named pipes |
| `src/Simulacity.Simulator` | Console app: takes commands and runs the simulation |
| `src/Simulacity.Renderer.Console` | Console app: draws the simulation |
| `src/Simulacity.Renderer.Godot` | Godot project: draws the simulation in 3D |
| `src/Simulacity.Renderer.Geometry` | Meshes and movement for the 3D renderer, without Godot |
| `scripts` | Screenshots, recordings and CI checks for the 3D renderer |
| `maps` | Map scripts, including the starting map |
| `tests/Simulacity.Tests` | Tests |

See [decision 0006](docs/decisions/0006-solution-layout.md) for why it's laid out this way.
