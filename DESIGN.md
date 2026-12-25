# Experiment3DEngine — design draft

Status: draft 2, 2026-12-24. Decisions taken so far are listed in section 16, remaining questions in section 17.

## 1. Purpose

A shared foundation for several isometric 3D game ideas, good enough to prototype each idea quickly and find out which one is fun. It is not a general-purpose engine: it sits on top of Godot and only adds what these games have in common.

The candidate games:

- **A — Reverse tomb raider:** museum heists (stealth) and tomb exploration (traps, puzzles).
- **B — Snow shovelling:** clear snow around a house; energy and money economy; gadgets.
- **C — Mythos adventure:** investigation and action in the spirit of Arkham Horror LCG, with original content.
- **D — Steam plant builder:** build and run a multi-floor steam power plant, with demons.
- **E — Haunted opera house:** build, modify and defend an opera house.

### Goals

- One world model that all five games can use.
- Worlds that change at runtime: digging, building, limited destruction, snow, sand, liquids, gas.
- Real-time play that can switch to turn-based play and back.
- A simulation that can be tested without starting the engine.
- Fast iteration: a new idea should become a playable sandbox in days.

### Non-goals

- Large open worlds. Target is building scale: up to 128 × 128 × 32 cells, large enough for a plant hall full of big machines.
- Full structural physics (collapse, rigid-body debris).
- Multiplayer.
- Photorealism.

## 2. What each game needs

| System | A | B | C | D | E |
|---|---|---|---|---|---|
| Multi-floor cell world | yes | yes | yes | yes | yes |
| Runtime building by the player | little | little | no | core | core |
| Limited destruction | some | no | some | some | some |
| Granular fill (snow, sand) | sand traps | core | no | coal, ash | no |
| Liquids and flooding | traps | meltwater | some | water, leaks | some |
| Gas and temperature | gas traps | temperature | fog | core | some |
| Pipe and machine networks | no | no | no | core | some |
| Stealth perception (sight, sound, light) | core | no | some | no | some |
| Turn-based mode | maybe | no | yes | no | maybe |
| Enemy and creature AI | guards | no | monsters | demons | intruders |
| Economy | points | core | no | core | core |

Every system is needed by at least two games except pipe networks, which game D depends on almost alone. That makes networks the last system to build.

## 3. Architecture

Three layers, with dependencies pointing only downwards:

1. **Game** — rules of one specific game: economy, items, story, win conditions.
2. **Sim** — the shared foundation: world, materials, simulation, entities, navigation, perception, time. Plain C#, no Godot types, deterministic.
3. **Presentation** — Godot: meshes, camera, animation, UI, audio, input. Reads the Sim state and sends commands to it; never changes it directly.

Reasons for the split:

- The Sim can be unit-tested and benchmarked from the command line.
- Determinism (same inputs, same result) makes bugs reproducible and saves reliable.
- Changing engine later means rewriting only the presentation layer.

The Sim runs at a fixed tick; Godot renders at display rate and interpolates between ticks.

## 4. World model

### Grid

- Square cells, **1 m cubes**, Y up, grouped into **16³ chunks** that are created on demand.
- Square rather than hex because every game is architectural: walls, rooms, pipes and machines want right angles.
- True 3D rather than a heightmap because of multiple floors, pipes above walkways and snow that buries a house.

### Layers per cell

| Layer | Content | Notes |
|---|---|---|
| Solid | material id and shape | the structure: walls, floors, ground |
| Faces | material id per low X, Y and Z face | thin walls and thin floors between cells |
| Fill | material id and amount 0–255 | snow, sand, water; a cell can be partly full |
| Gas | concentration 0–255 per gas type | smoke, steam, poison; shares the cell with fill; allocated per chunk and gas only where there is gas |
| Temperature | difference from the world's ambient temperature, in 1/32 °C | drives melting and boiling; allocated per chunk only where something is warm or cold |

- **Shapes** of a solid: full block, half-height slab, ramp, stair. Slabs give half-metre steps.
- **Partial fill** covers "half-covered in snow" without needing non-cubic cells. A cell holding a slab can still hold fill above the slab.
- **Thin walls and floors** sit on the faces between cells rather than filling a cell. A wall is drawn about a quarter of a metre thick with posts at corners, so it looks solid without costing floor space. Each cell stores the faces on its low X, low Y and low Z side, so every face has exactly one owner.
- A window is a wall with the face missing at chest height; a doorway is a gap two cells high. Doors, windows, switches, paintings and vents are **face entities**: entities placed on a cell face with the same addressing as thin walls (the low X, Y or Z face of a cell), either in the opening itself or on one side of it (see section 7). A door goes into a doorway gap; the wall around it stays ordinary face material.
- Blocks remain for ground, rock, stairs and anything genuinely massive.

### Materials

A table of material definitions, referenced by id and saved by name:

- kind: solid, granular, liquid or gas
- appearance: colour now, texture and mesh set later
- destructibility and hit points
- physical parameters: angle of repose, heat conductivity, gas buoyancy and dissipation
- phase changes as data: a temperature, the material it turns into, and an exact ratio (snow melts 4 : 1 into water, water boils 1 : 8 into steam, steam condenses 8 : 1 into water)

Games add their own materials to the table.

**Gratings** (`MaterialDef.Grated`, off for every material unless said). A thin floor of such a material carries people, things and movers like any other, stops what is thrown, and no hand reaches through it. For light, sight, sound, gas and heat it is not there, nor is it a roof against the sky. Liquids run through, and so does granular fill that `Sifts` (ash and sand do); snow and rubble lie on it. A blast hits it and goes on. Thin walls of it are the same. A block or half block is an ordinary one. `MaterialTable.Grating` is one of iron; it is not in the default table, because every save lists that. It is drawn as bars at floor height, with beams 0.18 m deep (a grated wall still as a full one). In a world whose table has no grated material nobody asks.

**Railings** (`EntityDef.ReachOver`) are entities on the face at the edge of a cell, one cell high. Nobody walks through one, falls or is pushed over it, or leaps it; but one sees, throws and works over it, and fill runs under it. With `Openable` and `PassableWhenOpen` it is a gate. It stands on a floor on either side (`BuildForm.InWall`), where a door needs a frame.

## 5. Changing the world

Every change goes through a small command interface on the world: set solid, set or add fill, damage a cell. No other code writes to the cell arrays.

Each command marks the affected chunk as changed, and three consumers pick that up:

- the mesher rebuilds the chunk's mesh,
- navigation updates walkability around the cell,
- the material simulation wakes the neighbouring cells.

Destruction is "damage reaches hit points, the cell is replaced" — by nothing, by rubble as granular fill, or by a damaged variant. There is no collapse: a floating block stays where it is. If a game needs it, a simple "unsupported blocks fall" rule can be added per material later.

## 6. Material simulation

Cellular automata on the fill, gas and temperature layers, at a fixed tick of about 10 per second.

- **Granular** (snow, sand, ash, coal): falls if the cell below has room; otherwise slides to a lower neighbour when the height difference exceeds the material's angle of repose.
- **Liquid** (water): falls, then evens out with its horizontal neighbours. This gives flooding and draining.
- **Gas**: evens out with its six neighbours, biased up or down by the gas's buoyancy, so smoke gathers under a ceiling and heavy gas pools on the floor. Full solids, thin walls and thin floors block it; a door opening lets it through, unless a door or window entity in it is shut (section 7). Each gas is independent of the others and of the fill below it.
- **Temperature**: neighbouring cells exchange heat in proportion to their difference and to the least conductive thing between them (air 40, stone 3, a wooden wall 1, in 1/256 per step), so walls insulate and a closed room holds its heat. Heat sources pin a cell to a target temperature. Conductivity 1 is still much for a thin wall beside a fire: at a difference of 750 °C it lets 3 °C through per step, 29 °C a second. `Insulation` (1 to 256, on materials and on doors and windows; `insulation=` in a level) divides it. What is then due in parts of a unit is let through on every so many-th step, evenly spread and exact for a steady difference. The default 1 changes nothing. Where the division comes out even, the wall is the same as one of that lower conductivity, also in this: from a quarter of a degree on it lets through at least one unit (1/32 °C) per step. So at a few degrees a little more insulation can let a little more through (conductivity 3, 3 °C: 0.56 units per step with insulation 2, 1 unit with 3).

What was built for gas and temperature (`ThermalSim`, `GasSim`, joined in `Atmosphere`, stepped right after the material step):

- **Ambient.** The world has one ambient temperature (default −5 °C). Cells store their difference from it, so an untouched world needs no storage and a change of weather is one assignment.
- **Cover.** One definition says what closes a column against the sky (`World.CoverAt`): a full block closes its own cell, so what falls lands in the cell above; a half block and a thin floor close everything below them but leave their own cell open, so what falls lands in that cell, on top of them. Precipitation, thaw, evaporation, the outdoors test and fill resting or falling all use it, and gas and heat treat the underside of a half block like a floor. A throw upwards obeys it as well: `World.HighestOpenAbove(from, rise)` says how high something thrown from a cell gets before a ceiling stops it, and `MaterialSim.DepositThrown` lands a scoop in a neighbouring column from that height, so nothing thrown indoors ends up on the roof and no heap grows through a ceiling.
- **Outdoors.** A cell with nothing above it that covers it is open to the sky (`World.IsExposedToSky`, cached per column). There heat relaxes towards ambient and gas blows away at a per-gas rate. Heat and gas that leave the box around all existing chunks, or the simulation bounds, are lost.
- **Phase changes** are data on the material and convert whole quanta, so `source × yield + result × units` is constant: 4 snow → 1 water above 0 °C, 1 water → 8 steam above 100 °C, 8 steam → 1 water below 60 °C. The rate grows with the distance from the phase point. Meltwater appears on top of or beside the snow and then flows as any water does; a rest of snow smaller than one quantum vanishes and is counted. Freezing of standing water is not implemented yet.
- **Thaw.** When the ambient temperature is above a fill material's melting point, the simulation lets the weather act on a few random columns of the weather area per step (`Simulation.ThawColumns`, default 32), using the same random source as precipitation. Each hit melts the surface fill by as much as the whole area's share of time, so the speed of the thaw does not depend on the number of columns, only its graininess. `Simulation.AmbientRate` scales what the sky does by an exact fraction (a third as fast, four times as fast, not at all) without touching what a fire melts; what is due is kept in exact books, with the part below a whole quantum carried from hit to hit, so even tiny rates melt whole units at the right average. The rate is kept in lowest terms with neither part above a million (`Simulation.MaxAmbientRatePart`; finer fractions are rounded to that, which caps the rate at a million times and makes anything below about a millionth zero), and the books are kept in 128 bits, so no rate, area or temperature the setters accept can overflow or leave a save that does not load. The ambient temperature can be set in fractions of a degree (`World.AmbientCelsius`, `AmbientTemperatureUnits`). Snow under a roof is out of the weather. A material can also name an `Evaporate` rule that the weather applies the same way (puddles drying; off by default). Indoors, snow melts as soon as the heat of a fire reaches it, without having to be awake.
- **Cooling wakes gas.** A cell that gets colder, or a drop of the ambient temperature, makes resting steam there condense.
- **Gas decay.** A gas can have a `Decay` rate at which it thins everywhere, so smoke clears from a closed room; the default is none.
- **Sparse.** Both keep a list of cells to look at: those that changed last step and the neighbours that share a pair with them, in a fixed order. No source, no gas and nothing away from ambient means no work at all.
- **Exact.** Gas only moves between cells in integer amounts (stored with eight extra bits so it can even out over long distances); it disappears only by the rules above.
- **Not a mesh change.** Neither layer marks chunks dirty or raises `Changed`. A view polls `World.GasVersion` / `TemperatureVersion` and reads `World.GasCells()` to draw gas as particles or volumes.
- Heat sources and gas emitters are saved with the world, like temperatures and gas. A view reads them from `ThermalSim.Sources` and `GasSim.Emitters`.

### Where two fill materials meet

A cell holds one fill material, lying on the bottom of the cell. A liquid and a granular material therefore cannot interleave within a cell: water over a thin layer of sand, or under a thin layer of snow, would have to hang in the air above it. One principle covers what happens where they meet, all of it exact: **each ends up lying on something** (the ground, a full cell, or liquid it floats on), and nothing is ever swapped into a place where it hangs.

- **Landing.** Weather and thrown material land on a surface of another material as on ground: rain comes to lie in the cell above snow, snow or sand in the cell above a pond.
- **Liquid on granular runs through it.** Liquid too shallow to flow (less than 8 units) that lies on snow or sand moves at once to the nearest place lower down where it comes out of the grains, underneath them or beside them: meltwater appears on the ground at the edge of a snowfield, rain at the foot of a sand heap, condensation on the bare floor beside the snow. The search goes through the grains nearest first (64 cells) and then along the layer under the liquid in the four directions (64 cells each). It always ends lower than it began, so it comes to rest. A deeper body of liquid flows over the grains as over ground, runs off their edges, and the film it leaves runs through. Only where there is no way out (a hollow filled with snow from wall to wall) does shallow liquid stay on top.
- **Cold snow takes water up first.** A granular material may name a liquid it soaks up while it is cold (`MaterialDef.Soak`): 1 water on snow below 0 °C becomes 4 snow, the exact reverse of melting, so rain on a frozen snowfield freezes into it.
- **Ground can take up liquid** (`MaterialDef.Drain`, a solid; off by default). Ground of such a material takes `Drain / 32` units a material step out of each cell of liquid lying on it, also through snow or sand up to 16 cells deep, so a thaw in a walled yard does not end as a lake. A film trickling down through snow or sand (less than 8 units) it takes at once: otherwise the first cells to melt bare would become wells for the meltwater of all the snow round them. On watertight ground that still happens, as the water has to stand somewhere. What it takes leaves the world and is counted in `MaterialSim.Drained` (saved). Of the default materials only `soil` drains (3: a hand-deep puddle is gone in under half a minute). A basin, a cellar or a street that should flood is built of anything else.
- **Snow floats** (`MaterialDef.Floats`). It lies on a pond without moving the water, which keeps its level. If the liquid is what the material melts into and is above the melting point, whole quanta melt into it on contact, at the melt ratio (4 snow to 1 water), so the pond rises by exactly the meltwater.
- **Sand sinks, once there is enough of it.** Granular material that does not float goes down through a cell of liquid when there is at least as much of it as of the liquid: it then stands on the bottom of that cell at least as high as the liquid stood, and the liquid is pushed out, sideways through the grains into the water around it, or on top if there is no room. So in shallow water a heap grows from the bottom and the water around it rises by exactly the water it replaced; in deep water sand goes down a full cell at a time and the surface rises by exactly its volume. Less than that waits on the surface without spreading. The price of one material per cell is that a thin layer of sand under water cannot exist: sand is either still on the surface or has taken the water's place.

What this does not do: liquid does not pass sideways through grains at its own level (a puddle beside a snowbank stays beside it), and a deep pool standing on snow in a hollow of the snow's surface stays there until the snow under it has gone.

### Continuing from a save

Which resting cells a step looks at decides the order things move in, so a save holds, besides the cells, the clock and the work list of each simulation and the simulation's tick and random source. They are stored as named state blocks (`World.AttachState`), which a game can use for its own records too. Each block carries a layout version of its owner's.

Loading is all or nothing. The whole file is read and checked first, and every owner of a state block prepares its block without changing anything; a truncated or damaged file, a bad block or a block from a newer version of its owner fails there and leaves the world and every simulation exactly as they were. Only then is the world replaced, the blocks of the new file made the current ones, the simulations told (`World.Reloaded`), the prepared state put in place, and everybody told that it is (`World.Loaded`). A block nobody knows is kept and saved again. N steps, save, load, M steps gives the same world, byte for byte, as N + M steps, and saving right after loading gives the file again.

A file says completely what state the world is in. On `Reloaded` every owner goes back to its defaults (clocks at 0, no heat sources, no gas emitters, the random source at its seed, ambient rate 1, and for files older than version 3 the default ambient temperature), and a block of the file then replaces them; so a file without state blocks (versions 1 to 3) gives the same world whatever was running before. Settings that are not saved (weather, weather area, bounds) stay as the game set them.

- **No load inside a load.** From the moment the world is emptied until all blocks are in place, a handler that loads another file gets an `InvalidOperationException` and changes nothing; the first load is completed. `World.Loaded`, raised once everything is in place, is the first moment for it.
- **Attaching late.** An owner attached while a load is being put in place (from a `Reloaded` handler) gets the block of the file being loaded. A waiting block that its owner refuses on attaching stays kept, once, and the owner is not registered; the same if putting it in place fails.
- **Failures after the point of no return.** Once the world has been replaced, every `Reloaded` and `Loaded` subscriber and every block gets its turn even if one of them throws; the failures are thrown together afterwards as an `AggregateException`, with the world and all other owners in the loaded state.
- **Canonical bytes.** Nothing in a file depends on how the world got there: gas layers are kept in order of material, and the simulations wake a loaded world only when their work list is first needed, so a file that brings the work lists creates no chunk that the saved world did not have (state blocks are collected before the cells are written, for the case that the waking happens on saving).
- **No unloadable saves.** Every value a loader rejects is out of reach of the public API in a running world (rates and weather books are limited as above, the network ledgers saturate at the loader's limit).
- **Agents follow the same rule.** Entities, agents, teams and the turn-based state are saved the same way (section 7). A file that holds no agents (one from before agents were saved, or one written by a simulation without any) leaves no agents, no teams but the player's, and real time; `Simulation.AgentsRestored` is raised then too. A game that wants to put a new level under a party already playing does that itself, by spawning the party again after loading.

Performance approach:

- Only cells that changed recently, and their neighbours, are processed. Settled regions cost nothing.
- Amounts are integers, so the result is exact and deterministic and mass is conserved.
- Heat and gas keep their work list as bits, 16 cells along X to a row, in the chunks themselves, and work through it row by row in the order Y, Z, X. What does not change within a step (walls, floors, doors, cells full to the brim, the sky above) is worked out for a whole row at once; chunks know their neighbours, so no cell has to be looked up. The cells themselves are still changed one after the other in that order, because each sees what the one before it left. The order is part of the rules: a save plays on the same only if it is kept, and `AirPassTests` holds it to the bit.
- `Sim.Bench air` measures heat and gas alone, case by case, with a checksum of what came out. A change that is only meant to be faster must leave the checksums as they are.

### Weather

`Simulation.Weather` is a list of fill materials falling onto the weather area, each with a rate and an amount per hit: snow, rain (water), ash, sand. `Snowfall` and `SnowPerHit` are shorthands for the snow entry.

### Networks (game D, later)

Pipes, shafts and wires are **not** simulated as cell fluids; that would be slow and hard to make behave. They are a separate graph:

- nodes are machines and junctions, edges are pipe runs,
- each segment carries pressure, temperature and flow,
- the graph touches the cell world only at defined points: a leak emits steam into the gas layer, a furnace heats its surroundings, a drain takes in water.

#### What is built

`NetworkSim` (`Sim/Networks/`), reached as `Simulation.Networks`. It is created on first use and stepped with the materials, 10 times a second; a game that never touches it pays nothing. Everything a game adds is data in a `NetworkCatalog`: media, segment kinds, node definitions.

- **Media** are what flows: water, steam, heat, rotation, electricity. Amounts are whole units. A medium may name a world material: a fill (water), one unit being 1/255 of a cell, or a gas (steam, smoke), one unit being one unit of concentration.
- **Segments** are pieces of one **kind** (steam pipe, water pipe, wire, shaft) sitting in cells. A kind says which medium it carries, how much one segment holds (pipes have volume, wires and shafts have none), the most a network hands over per step, a loss per segment per step in thousandths, and how fast an open end leaks. Several kinds can share a cell. A segment joins a same-kind neighbour only if both allow that side, so pipes can run side by side without joining.
- **Networks** are the connected groups of segments. They are kept up to date edit by edit: adding a segment merges the smaller network into the larger, removing one searches only the network it was in (and not even that at the end of a run). What was in the pipes is shared out by size on a split and added up on a merge. A step never looks at segments.
- **Valves and switches:** any segment can be closed. It stays where it is, with the same sides, but connects to nothing until it is opened again.
- **Nodes** are machines as recipes. A node has ports, each an input, an output or a store of one medium, and runs up to so many cycles a step; one cycle takes every input's amount and makes every output's amount. No inputs makes a producer, no outputs a consumer, a lone store a tank or battery. A boiler is "10 water + 15 heat → 21 steam", an engine "4 steam → 3 rotation", a generator "3 rotation → 2 electricity", a lamp "3 electricity". Ports plug into whatever segment carries their medium in their cell and follow along as segments come and go. Nodes can be switched off, throttled and given a priority.
- **The step:** open ends leak; intakes take from the world; each network balances; nodes run their cycles; outlets emit. In a network, producers fill what consumers ask for, then the pipes, then storage; storage covers a shortfall. When supply is short, higher priority is served in full first and equals share in proportion. Port buffers decouple the networks, so a change travels down a chain at one machine per step, and a blocked outlet or a dark lamp backs up all the way to the source.
- **Readings:** per network the content, supply, demand, delivery, loss, leak, share of demand met and a pressure from 0 to 1000 (fill level where the network can hold something, otherwise how well supply covers demand); per node the cycles run, buffer levels and flow through each port; per segment its sides, connections, open ends and network; a ledger per medium of everything lost, leaked, spilled, taken from and emitted into the world.
- **The cell world** is touched only through `INetworkEnvironment`, with two calls: take a medium from a cell, emit a medium into a cell. The default one moves fill for media that are a fill material (an intake pumps a flooded room dry, an outlet or a broken pipe floods one) and gas for media that are a gas (a broken steam pipe fills the room with steam, a vent draws smoke out); what does not fit stays in the pipe, so every unit is accounted for. Media without a world material go to two callbacks, or are vented if there are none.
- **Heat:** a node definition can say that the node needs its heat cell to be at least so warm to run (a boiler needs a fire under it), and that it is a heat source of a given temperature while it runs (a radiator on a hot-water loop, a furnace). The source is registered with the thermal simulation for as long as the node ran on the last step and removed when it idles or is taken away. Several nodes may heat one cell: it stays a source while any of them runs, at the highest of their temperatures.
- **Damage:** a full solid placed on a segment destroys it, unless its kind may be embedded (wires in a wall); digging the solid out does not bring it back. A destroyed segment leaves its neighbours with open ends that leak pipe content into the gap until a segment is put back or the end is sealed. Removing a segment on purpose caps the ends. Only kinds with volume leak.
- **Exact and repeatable:** whole numbers only; made = used + held + ledger, checked every step in the tests. Loss in thousandths is spread so the units add up over time. Everything runs in order of id.
- **Saving:** the whole state is a named block (`networks`) in the world file, kinds, media and node definitions by name; the block's version is the layout number (3 now; the first layout, block version 1, still loads). Loading is in two stages, because a save depends on two things. *Structure* is checked when the file is loaded, before the world is touched: byte count, counts, ids, free lists, side masks, flags, amounts, and that segments and networks agree (each network one connected piece of one kind). A cut, damaged, too long or newer block fails the load like any other bad block and leaves world and networks as they were. *Definitions* have to be in the catalog first, so the checked state waits and is put in place on the next step, or when the game calls `LoadPendingState()` after registering its definitions; edits before that are refused. A save continues exactly, world coupling included.
- **A catalog that does not match a save never stops the simulation.** Putting the state in place cannot fail; it adapts, and books every unit that no longer fits as spilled: a pipe, buffer or store that now holds less is cut down to what fits, a port that is gone or carries something else loses its content, a node whose definition no longer exists is dropped with what it held (`NodesDroppedOnRead`), and segments of a kind the catalog does not know are dropped, whole networks at a time, with what their pipes held (`SegmentsDroppedOnRead`). Dropping was chosen over failing because the block is read inside `Simulation.Step`: an error there would repeat on every step and stall materials, heat and gas along with the pipes, for the sake of pipes the game can no longer simulate anyway. The price is that loading with the wrong catalog and saving again loses those pipes for good, so a game that cares checks the two counters after `LoadPendingState()`. (A first-layout save does not say what its kinds carried, so the content of a dropped network is not booked there.) Should putting the state in place ever fail in a way the structure check ought to have ruled out, the networks are emptied and `LoadProblem` says why; stepping goes on.
- **Cost** (`Sim.Bench`): 5 000 segments in 50 networks with 200 nodes take about 0.013 ms per step without allocating; cutting a 100-segment run about 0.02 ms, mending it 0.001 ms.

Temperature, pressure, one-way valves, shafts with momentum and the machines of a steam plant are in section 29; kinds that do not ask for them behave as described here. Nodes that are entities with a footprint are machines, and belts carry goods (section 30).

Not yet: flow limits per segment rather than per network.

## 7. Entities

Everything that is not terrain: characters, creatures, machines, items, doors, traps.

- Entities live in a list, not in cells. Each has a position, a footprint and a set of components (health, inventory, AI, and so on).
- Characters move continuously between cells in real time, but always belong to one cell for rules purposes.
- Static entities (machines, furniture, doors) register the cells or faces they block, so navigation and line of sight see them.
- Reference size: a person is 1 cell wide and 2 cells tall.

### What is built

Characters are still `Agent`s in the `Simulation`; everything else that is not terrain is an `Entity` in `World.Entities` (`Sim/Entities.cs`, `EntityDefs.cs`, `Inventory.cs`, `Interaction.cs`, `WorkOrders.cs`). There are no components yet: a type is a record of data, an instance is a placement plus a small state bag.

- **Types as data.** `EntityDefTable` (per world, like the material table) holds `EntityDef`s: size in cells, whether it is face-mounted, what it blocks (movement, sight, sound loss in metres), whether it opens and is passable when open, whether it can be carried and what it weighs, container slots and capacity, its verbs with duration and action-point price, free-form properties, an initial state, how much gas and heat get past it while it is shut, and optionally a heat source, a gas emitter or a light it keeps registered while placed (and switched on; a light also while carried), and what carrying it does to how easily its bearer is seen and heard (`CarriedVisibility`, `CarriedLoudness`, section 10). The default table has door, window, key, chest, lamp and switch; games add their own.
- **Instances.** A stable id (never reused), a placement and a state bag of named values (flag, number or text; `open`, `locked`, `on` and `key` are the names the foundation reads). `Get` falls back to the type's properties. Placement is one of: in cells (lowest corner plus quarter-turn rotation, which swaps the X and Z extent), on a face (cell, axis, and side: in the opening, or on the lower or higher side of a wall), held by an agent, inside a container, or nowhere.
- **Index and events.** Lookups by cell and by face are one dictionary probe; every list comes in order of id. `Added`, `Removed`, `Moved`, `StateChanged` and `BlockingChanged` let a view follow; loading a save raises only `Reset`.
- **Things that are no boxes.** `EntityDef.Shape` lists the cells a type takes up, from its lowest corner, if that is not all of its `Size`; they turn with it. What it leaves free one walks through and builds in. No wall or floor runs through it, so where it reaches from storey to storey there has to be an opening, and nobody builds one through it afterwards. `Foundation` names the cells that need something under them, if that is not the lowest row: the bed of an engine whose wheel hangs in a pit. One works around these.
- **Work places.** `EntityDef.WorkPlaces` says where something is done, for things so large that it matters: a name, the cell of the thing it is about, and for which verbs and jobs (`WorkPlace.For`). Who has to do it stands beside that cell, at that height, so a bearing 2 m up wants a platform and a ladder. `From` names the cells to stand in, if not every side will do. A fault can name a place (`FaultDef.Place`, section 29). What no place names is done from around the foot, and types without places are as they always were.
  - *Out of reach:* an order that fails for it says `Reason.WorkPlaceOutOfReach`.
  - *To ask:* `Simulation.WorkPlacesOf(thing, by)` lists the places with a state: `Reached`, `NoFooting` (it wants a platform) or `NoWay` (it wants a ladder), for one agent or for anybody who works. `WorkPlacesOutOfReach()` is the check for a whole level, `Building.WorkPlaces(def, cell, rotation)` the same for something that does not stand there yet, for the building cursor; building refuses nothing for it. All three look for the ways anew: not for every frame.
- **Who did it.** `Entities.Changed` is raised for the same things as `Added`, `Moved`, `StateChanged` and `Removed`, right after them, also if a listener of those fails, with an `EntityChange`: what happened, to which entity, and `By`, the agent whose doing it was, or null for nobody. Of an agent's doing are what a verb's handler and a job's `Complete` and `Done` change, the doors it opens in walking, `Drop` and `Give`; NPCs are agents like others. Everything else is nobody's: a rule of a scenario, a system, fire, the game. The agent is noted in the piece of news when the change is made and not looked up when it is told, so it stays right for news that is told later. While an event of entities, cells, work, turns, noises or agents coming and going is told nobody is acting, so what a handler changes is the game's doing, however directly it follows from an agent's; a handler that sees it differently says `World.DoAs(change.By, ...)`. (So it is with a piece built, removed or broken too. Handlers of other events that a call raises there and then, such as those of the rules toolkit, of a piece damaged or of a blueprint, count as part of what the agent does.) The scenario's entity events carry the same agent; what a rule changes still names the agent of the event the rule answers to. Events about cells do not say who.
- **In the way.** Navigation, sight, light and sound ask `World.Blockers`, which is null until a blocking entity is placed, so a world without entities runs the old code paths unchanged. A cell entity that blocks movement makes its cells unstandable; one that blocks sight makes them opaque. On faces: a closed door stops sight, takes its sound loss off a sound (instead of the wall's) and counts for navigation as passable at an extra path cost; a locked door is passable only for a mover the lock rule accepts; a window stops bodies and some sound but not sight. Doors are never passed diagonally. The check for walled-in goals uses the same step test as the search, so a room behind a closed door is reachable and one behind a locked door is refused at once.
- **Gas and heat.** The gas and temperature simulations ask the same `World.Blockers` on every face they cross, behind the same null check. A type says what share of the usual gas flow gets past it while shut (`GasPassage` in 1/256: the default door leaks 4, a window seals) and how much heat (`HeatConductivity`, like a thin wall's material: door 3, window 4, open air 40). An open door is no different from no door. Gas only squeezes through more slowly, so it is still conserved exactly. Opening, closing, placing or removing such an entity wakes both simulations at its faces. Cell entities do not hold gas or heat back.
- **Lamps.** `Simulation.Lights` is a light map made at first use — when a game asks for it or when the first entity with a `LightRadius` is placed. Such an entity keeps a light there while placed and on; the lights follow from the entities when a save is loaded. Its ambient level starts at 255 (daylight), so placing a lamp does not darken a world; a game that wants night sets `Lights.Ambient`. That level and the lights a game adds itself are saved with the world, under the same ids (block `"lights"`, only once there is a light map), because NPCs see by them; a file without the block means daylight and no such lights. `Lights.Version` goes up whenever levels may have changed, for views that keep them. (A `LightMap` a game constructs itself starts at the ambient level it is given, 0 if none.) NPCs see by this map unless `Npcs.Light` is given another; with no light map at all everything counts as lit.
- **Carried lamps.** A thing with a `LightRadius` also shines while somebody has it in hand and it is on, from the cell of the bearer's head and shoulders; in a bag it is dark, and so is what a taken-out agent holds. `Simulation.Shines(entity)` says whether it does, for a view that draws the flame. There is one path for placed and carried lights (`RefreshEffects`, asked whenever anything about an entity changes; `LightOf` says how much light a thing gives in its state), and a carried one then goes along with `Agent.Cell` by itself, whoever changes it: a step, a teleport, a load. Nothing about it is saved, as it follows from entities and agents. `Lights.LightAt` counts carried lights, `Lights.FixedLightAt` does not. Heat and gas are only for things that are placed. A torch that burns (`EntityDef.BurnsInHand`, section 25) takes the same path: `LightOf` gives it the light of its flame for as long as it burns. `Lights.Version` goes up with every cell a lamp-bearer walks, so a view that rebuilds everything on a new version should limit how often it does.
- **Doors in motion.** An agent opens (and, with the key, unlocks) a door at the moment it sets out through it; in turn-based mode the step costs the door's `open` (and `unlock`) action points on top, priced when the order is given. Doors stay open. NPCs go by the same rules: every search they make (routes, where to flee, where to stand next to a target, where to spread out) is made for the agent in question, so they open doors, are stopped by locks and pass with the key; two agents with only a shut door between them are not next to each other. The lock rule is a hook (`EntityStore.UnlockRule`); the default is "carries something whose `key` value equals the lock's".
- **Inventory.** Carriable entities lie in a cell, hang on a face, or are held or contained. Limits are slots and weight (contents included) on agents (`CarrySlots`, `CarryCapacity`) and container types. `Simulation.Drop` and `Give` add reach and turn rules to the bare moves of the store.
- **Interaction.** `Interact(agent, entity, verb, with)` acts on the spot if the entity is in reach; `OrderInteract` walks to the nearest spot in reach and spends the verb's duration first. Reach is: beside it with nothing solid between (no wall, closed door or window), on it if it does not block, beside its face on the side it is mounted on, or holding it (or its container). Built-in verbs: open, close, lock, unlock, take, put, toggle. A game registers handlers for its own verbs, or for one type, in `Simulation.Verbs`; a verb a type lists that has no handler just raises `Interacted`.
- **Terms for verbs** (`Sim/VerbTerms.cs`). `Simulation.Verbs.SetTerms(verb, terms)`, or for one entity type, gives a verb the game's own `Label`, `Note`, `Refusal` and `Cost`, each a function of the agent, the entity and the item used. What the terms for the type leave out comes from those for the verb.
  - A *refusal* is a `Reason`, in the game's words if it likes (`Reason.TooHeavy.Saying("too heavy for her")`; reasons are equal by name, whatever they say). It is asked when an order is given, when the agent has got there and when the time is over, and by `Interact`; so it also ends an order given before it came to hold. It comes before the verb's own conditions and can only add to them. `new Reason("no medic").Hiding()` refuses in the same way and besides keeps the verb out of `ActionsOn`, for something this agent is not even to be offered. (For `open` that closes the way through the door as well, as any refusal does; to keep only the menu entry out, filter the menu.) NPCs give the same orders and are bound the same way.
  - The *cost* (`WorkCost`: seconds and action points) is given what the type says and may change it. **It is settled when the order is accepted**: that number is in `WorkOrder.Cost` and in the save, is spent and paid, and does not change with the agent's skill or anything else on the way. `Interact`, which takes no time, pays the price of the moment. Less than 0 or not a number counts as 0. Verbs have no loudness of their own; noise stays with the handler.
  - *Doors.* Agents that walk through a door open (and unlock) it by these verbs, so the terms for them hold there too: whoever may not open a door finds no way through it, and the points are part of the price of the step, which is settled with the route.
  - *Menus.* `ActionsOn(agent, entity)` lists every verb of the type that is not hidden, with label, note, cost and the reason it is refused, `ActionOn` tells about one. For the built-in verbs that includes their own conditions (locked, too heavy, no key); of a handler of the game only the terms can tell. Reach, turn and too few points are not looked at.
  - *Failing.* If one of these functions throws, an order is not given and nothing has changed; an agent already at work drops the job (without `WorkFailed`), one walking to a door stops; the caller gets the exception. An NPC tries again after a pause. The functions may do what handlers may, with one exception: no file is loaded while one of a game's functions is asked a question in the middle of something else (`World.Ask`): the terms for a door while somebody looks for a way, the lock rule, `WayCost`, `ThrowSpeed`, `PushSpeed`, `StepsOver`, `BodyWeight`, `RidePoints` of a lift, and what building asks (`Unlocked`, `Rule`, `TakeDownRule`, `CostOf`, `Funds.Has`). A search or an order to a group cannot go on in another world, so `LoadInto` throws there, before anything has changed. The same goes for one that has itself asked again without end. What they do to the agent that is looking holds: if it has left, stands elsewhere, has got another order, or its turn, its points or the mode have changed, the way found is not used and the order is refused (`Cancelled`, or what fits better, such as `AgentAway`), or the agent stops where it is if it was on its way. Before a door that is still shut an agent stands in its cell: a new order starts from there, also one that a handler gives as the door is unlocked. Once it is open the agent is on its way through, so an order given on hearing that starts behind it. If it is told the same way again, the answer holds and it goes on (or stops, if refused). A step always ends: an agent that is sent elsewhere again and again without getting anywhere stops, and its job ends with `Cancelled`; orders that ask the terms that give them again without end throw.
- **Work orders.** Walking to a spot and then working in timed units is one mechanism, open to games as `JobDef` (section 23): choosing the nearest valid standing spot, timing, action points, stopping when the agent can no longer work. Shovelling and interacting are the two jobs the foundation builds on it.
- **Fill and thrown snow at doors.** A shut door or a window holds fill back as a thin wall does: snow does not slump through it and water stands against it, and pours through, all of it, when the door opens. A shovel does not reach through one, and a thrown scoop does not pass one.
- **Throwing under a roof.** A scoop is heaved onto a bank up to two cells above the dig, but it enters the landing column from below whatever covers that column, the dig or the thrower at that height (`World.CoverAt`: full block, half block, thin floor). Snow shovelled indoors or under a porch never ends up on the floor above; with nowhere to put a scoop the job ends and the snow stays.
- **Containers and locks.** What is inside a locked or shut container cannot be taken, however deeply it is nested: every container on the way out is asked. Weight counts against every container around the thing put in. A container being removed takes nothing more in.
- **Dropping.** A thing that blocks movement is put down in a free cell beside the agent that it could have stepped to, never under its feet or in the way of another agent's step, or not at all.
- **Handlers.** A handler of any event of the simulation or the entity store may spawn agents, move the agent concerned or change entities; the loops that raise them go by index and re-read what a handler may have changed. An order for an entity ends the moment the entity, or the item to use on it, is removed.
- **Saving.** Entities with state and inventories are the state block `entities`. Agents (position, route, order under way, action points, team, settings), the factions and the turn-based state are the block `simulation.agents`; a simulation with no agent, team or turn writes that block as a single byte, and such a block leaves the agents of the game it is loaded into alone, as a file from before agents were saved does. Both blocks use the validating form of `World.AttachState`: the whole block is read and checked first (counts, ranges, references between entities, agents and orders, containment cycles, the exact length), and a bad one fails the load with nothing changed. A save taken mid-walk or mid-interaction continues exactly. Loading matches agents by id and keeps the objects a game already holds; agents the file does not know are dropped (`Agent.Gone`). The agent block has version 2, which holds ids; in version 1 an agent's id was its position in the list. Version 3 adds what a job costs; a job from an older file gets its price at its next step. Version 4 adds how easily an agent is seen and heard (as anybody in older files).

**A shut hatch** in a floor or ceiling (an entity on a Y face that blocks) holds water, snow and sand as well as gas and heat; open or broken it lets them through. (Until section 32 fill fell through it.)

Not yet: components (health, AI), entities that move by themselves, pushing, doors that close again, floor hatches as something to walk on or fall through, vertical hatches tested against gas and heat, lamps that are carried. Identical items stack as goods (section 30).

## 8. Time: real-time and turn-based

One model serves both modes: **every action costs time units.**

- In real-time mode the clock runs continuously and actions take their duration.
- In turn-based mode the clock advances only as the active character spends time units; everyone else, and the material simulation, advance by the same amount.
- The player controls a party. In real time an order goes to the whole selected group, and each member takes its own spot around the destination. In turn-based mode each member acts individually.
- A trigger (being spotted, a ritual starting) switches modes. Movement, AI and simulation code are the same in both.

This also gives pause and fast-forward for free, which the builder games want.

### As built (first version)

`Simulation.Mode` is `RealTime` (default, unchanged) or `TurnBased`; `EnterTurnMode()` / `LeaveTurnMode()` switch, and `ModeChanged`, `RoundStarted`, `TurnStarted`, `TurnEnded` let a UI follow along. The rules live in `Sim/Simulation.Turns.cs`.

- **Rounds and turns.** A round gives each agent that takes part (everybody unless the game chooses, section 23) one turn, ordered by `Agent.Initiative` (highest first), then by creation. `EndTurn()` passes on; after the last agent a new round starts. Only `ActiveAgent` accepts orders.
- **Action points** stand in for time units for now. Each agent gets `MaxActionPoints` (default 12) at the start of a round. A step costs `Nav.StepPoints`: 2 orthogonal, 3 diagonal, multiplied by `Nav.MoveCost` of the cell entered and rounded — so 12 points are six clear steps, and snow at 100/255 doubles the price. A scoop costs `ShovelActionPoints` (default 4).
- **Orders are priced when given** and cut down to what can be paid for: a move stops on the last affordable cell, a shovelling job stops when the next scoop is too dear. The way to a job that is too far for this turn is cut in the same way; the order ends there. Points come off as each step or scoop happens. Unfinished orders are not carried into the next round, except those whose way leads through a lift (section 24).
- **One agent per cell.** A move may pass through other agents but never ends on a cell one holds (where it stands, or where it is about to stop). Entering turn-based mode lets agents finish the step they are on and walks overlapping ones apart, free of charge. In real time allies keep off each other but walk through one another if waiting is no use (section 23); others may overlap in transit.
- **Motion is still continuous.** `Step()` runs every frame in both modes and the acting agent walks exactly as in real time; nobody is ever left between cells when a turn ends.
- **The world waits while the player thinks.** Snow, sand, water and weather advance only on ticks during which somebody is acting (`ActionInProgress`), plus `RoundSettleSteps` material steps (default 10, one second) between rounds. This departs from "everyone advances by the time spent" above: it is simpler, and idle ticks change nothing, so the outcome depends only on the orders given.
- **For the UI:** `ReachableCells(agent)` gives every cell the agent can end on with its remaining points and the cost of each; `PathCost(agent, goal)` gives the price of a route regardless of what is left. `PreviewMove(agent, goal, out route)` gives the answer an order would get now and the way it would take (`MoveRoute`: cells, points after each, how far this turn gets, seconds of walking), in both modes. `PreviewWork` and `PreviewInteract` tell the same of an order to work or to use something: its answer, and the way to the place it would be done from. (The menu, `ActionsOn`, does not look for ways: it says what could be done there, not whether one gets there.) For whatever the mouse points at, `SearchTurnRoutes(agent)` keeps one search for all goals and can spread it over several frames; orders use the same search, so the way shown is the way walked. Where the way leads through a lift (section 24), the route ends beside the stop and `MoveRoute.Ride` says what comes then. In turns the route has its action points, and `MoveRoute.LaterTurn` says that the goal is reached in a later turn, the order going on by itself. An order that is only too far to walk does not go on: it ends where the points do. `PathCost` and `ReachableCells` are about walking only.

## 9. Navigation

The grid is the source of truth for movement. Godot's navigation mesh is not used, because the world changes constantly.

- A cell is **standable** if there is support below, 2 cells of headroom and fill below a threshold.
- Moves: to a neighbour on the same level, up or down one slab step, along ramps and stairs, and through explicit links such as ladders and doors.
- Search: A* with per-cell costs — deep snow is slow, gas is dangerous, guarded areas are avoided.
- Updates are local: an edit only recomputes walkability near the changed cell.
- The same search answers the turn-based question "which cells can I reach with the time I have left".
- If a game ends up with many agents heading to the same places, add shared flow fields then.
- Built: `Agent.WadeBonus` raises the fill depth one agent can wade through (boots). Every route, reachable set and step check for an agent uses its own limit. It makes deep fill passable, not faster — `Nav.MoveCost` is the same for everybody — and never opens a cell that is full or has fill above it.
- Built: **costs of the game's own** (`Simulation.WayCost`, a function of agent and cell): what it is worth, in cells of walking, not to go into a cell. A burning kitchen, thin ice, a street in view of the enemy. `float.PositiveInfinity` is never. Known traps (section 28.3) are the same mechanism, and the two add up.
  - *Where it counts.* In every search: orders, jobs (also for which side of a thing one works from), groups, NPCs, previews, the way to a lift, in real time and in turns. It changes where people walk, not how fast they are or what a step costs in action points. `ReachableCells` and `PathCost` go by the way that would be taken; a cell they never enter is reachable as the end of a way, not as a part of it.
  - *Never means never by themselves.* Who is sent right into such a cell goes. (The cell beside a lift where one gets on is a cell on the way: nobody was sent there.) Who stands in such cells already may go on through them until out, by the way with the fewest of them, and does not go back in. Without that nobody could leave a room that has caught fire.
  - *When a way is planned anew.* Before each step the next cell is asked for again, so nobody walks into what has become forbidden meanwhile, however long they have stood behind a friend at a door or waited for a lift; they look for another way from where they are, and stop there if there is none. In turns a step that is not taken for this reason, though paid for with the order, costs nothing. All other changes are the game's to tell: after `WayCostsChanged()` everybody who is on their way looks for the best one again on reaching their next cell, or on setting out if they stand waiting. The engine cannot see what the function reads, and asking for all cells of all ways in every tick would cost more than it is worth.
  - *The function* has to be quick, change nothing, and answer alike for the same state of the game. It is not saved; the game sets it at every start. Who still has to look again is (optional block `simulation.ways`). Without it a search and a step cost nothing more, in time or memory.
- Built: **what a search costs.** `Nav` holds the rules: who can stand where, who can step from where to where, what it costs. A search comes by every cell from up to sixteen sides, so it does not ask these rules each time but notes once per cell what they say (`NavCells`, used by `FindPath`, by turn mode's search and by the one through movers). Where a door or anything else hangs on a face, the rule itself is asked every time. A game's own rule may change the world while it is asked: if anything one walks on or past has changed by then (`World.WayVersion`, `MaterialTable.Version`), everything noted is looked at afresh; a rule that only answers costs nothing extra. Whoever adds something that decides where one can walk and tells no cell of it has to call `World.NoteWayChange`, as the ice does; the search for a sound's way goes by the same number. Notes last for one search. Only their memory is kept for the next, 56 KB per chunk that searches have come by, for 256 chunks at most, so up to 14 MB per world; no way depends on what was asked before or on a load, and `FindPath` allocates nothing but its answer. A new rule for steps goes into `Nav` and into `NavCells`; `NavCellsTests` compares both, ties included. What a cell costs or forbids one agent beyond the ground (known traps, a game's own costs) is asked for in the loops of the searches, never noted and not part of the steps; so a change of it needs no `NoteWayChange`, nor does one of `Agent.Leap`, which is read at every step. A rule asked in the middle of a search may search itself, but not with the `TurnRoutes` that is asking: that throws. `Sim.Bench nav` measures the cases.
- Built: **leaping over a cell** (`Agent.Leap`, a `LeapRules`; null, the default, for nobody). A way may then go from a cell to one two cells further, straight on, over whatever is between: a gap, a missing tread, a known trap, a cell the game puts a cost on. The body has to pass above it, with no wall, no door and nothing standing in the way; up or down it is at most what two steps of a stair are. Never over two cells, never at an angle.
  - *Ways.* A leap is a step like any other in all searches, with its own cost (`Cost`, in cells of walking, at least 3) and its own price in turns (`Points`, whatever it lands in). A route has two cells next to each other in its list that are not neighbours: `Nav.IsLeap(from, to)` tells a view so. The cell leapt over costs nothing and sets nothing off.
  - *In the air* (`Agent.InLeap`: from, over, to, progress) it takes `Seconds`, whatever the pace, with `Height` above the straight line; X, Y and Z are where the body is. The agent counts as being in the first cell until half way and then in the second, as when walking, so a plate there goes off just before the feet touch it. Nobody turns round in the air: an order given then counts from where they land. One given before the leap has begun counts at once, except in turns, where the step has been paid for. If the leap cannot begin after all, because something has changed since the order, its points are given back.
  - *If something changes meanwhile.* What they have leapt from may break, they no longer need it. If the floor on the far side goes, they get there and fall. If the far side is shut (a wall, a closing slab), they fall into the gap, or are back where they were if that is shut too; if the gap itself is, they come down where they were. People fall only where the game has falling on (section 24).
  - *Landing* is heard as a footstep, `Loudness` times as loud, once, when the feet are down; then `Simulation.Leapt` is told. Nothing is heard of the cell half way.
  - *Saved* in the optional block `simulation.leaps`, both the ability and a leap in progress. Without anybody who can leap there is no block, and a search asks one question more per cell looked at.
  - *Not covered:* a run-up, leaping further than one cell or down from a height, leaping onto or off something on the move, being caught by somebody.
- Built: **ladders and steep stairs** (`EntityDef.Climb`, a `ClimbRules`; null, the default: one does not climb it. `Sim/Climbing.cs`). They are entities, a piece of any height in one cell or on one wall, and pieces that go on from one another are one way.
  - *A ladder* leads from its cell to the one above, through whatever gap there is in the floor. It hangs on a wall or on the side of a machine (`FaceMounted`), or stands free in its cell. One gets on and off to every side that is open, at the bottom, at the top and in between. *Steep stairs* (`Slopes`) rise one metre per cell in the direction they are turned to, are one cell wide and are entered at their two ends only. Ordinary stairs of slabs rise half a metre per cell.
  - *What it costs*, by data: `Cost` cells of walking and `Points` in turns for each metre up or down. A storey of 4 m from foot to head at the usual pace: ordinary stairs 9 cells long, 18 points; `ClimbRules.SteepStairs` 5 cells, 22 points; `ClimbRules.Ladder` no cell, 28 points and 4.4 s.
  - *Loads.* Who carries more than `MostWeight`, or anything `EntityDef.Unwieldy`, does not get on, nor does an agent with `CanClimb` off; the way then leads round or there is none. `Simulation.WhyNotClimb` says which. Who is on it already gets off again, either way, whatever has been put into their hands. The crew (section 30) takes only as much of a pile as the way allows, and so goes more often.
  - *A perch* (`Nav.IsPerch`) is a cell where only a ladder or steep stairs hold somebody. One can be sent there and stop there, but nobody works from one (using something in passing is allowed if there is no other place), groups and people who step aside do not choose it, nobody leaps from or onto it, or cuts a corner there. What is let go of on a ladder lies below it.
  - *A hatch* is a thing in the opening of a floor. With `EntityDef.Carries` one stands and walks on it while it is shut. Who comes along a ladder opens it, for its price, or finds it locked, as with a door; also who steps onto the ladder sideways, out of a duct, right under it. One that is opened under somebody lets them down like a ladder that goes, unless there is a ladder under it.
  - *Meeting on it.* Who is on it goes first: an ally who wants to go the other way waits at the end, `LadderWait` ticks at most, then they pass through each other as at a door (section 23).
  - *Taken away under somebody* they fall, where the game has falling on, or are put down on the nearest ground. Who is taken out just then lies at the bottom when they are brought back. Building does neither: a ladder with somebody on it is not taken down, nor a shut hatch somebody stands on.
  - *Lifts:* a ladder may end at a stop, go along in a cabin or hang on the wall of the shaft. A lift that comes up takes its climber along, one that comes down waits over their head. Pieces that stand in the way of a lift stop it, as anything does.
  - *Saved* in the optional block `simulation.climbs`: a step in progress (`Agent.InClimb`) and who cannot climb. Without either there is no block; a world without anything to climb on (`World.Climbs` is null) asks one question more per cell.
  - *In a level* `run=4` lists four pieces at once, upwards from the first: `object ladder 5,1,3 face=e run=4`, `object steps 2,1,3 facing=e run=4`.
  - *Not covered:* fighting on a ladder, climbing with one hand, ladders that are carried about and leant on something.
- Built: **crawling** (`Agent.Crawl`, a `ClimbRules`; null, the default: such places are walls to them. `Sim/Crawling.cs`). A *low place* (`Nav.IsCrawlway`) is a cell with ground and with something right above it, so that nobody can stand there: a duct, the bilge under the plates of an engine room.
  - *Ways* lead into, through and out of low places squarely, never at an angle; only what is at the height of the opening is in the way. Each cell costs `Cost` cells of walking and `Points` in turns (`ClimbRules.Crawling`: 3 and 6).
  - *Loads.* With more than `MostWeight` (5) or anything `Unwieldy` one does not get in; who is in there gets out with whatever they have. `Simulation.WhyNotCrawl` says why not. The crew takes as much as the way allows.
  - One can be sent there and work there. Groups and people who step aside do not choose it. The eyes are at 0.6 m (`Simulation.IsCrawling`).
  - *A body one cell high.* Whoever crawls is in that one cell and no other (`Simulation.HeadOf`): for gas, heat and flames, blasts, debris, what flies and rolls, traps, sight and hearing, movers, the light of the lamp they carry, and for building over them. What asks where a body is goes by `HeadOf` and never by the cell above the feet.
  - *Meeting there* is as on a ladder: who is in it goes first. A gangway in which one can stand needs nothing of its own, however narrow: friends who meet wait a moment and pass through each other (section 23), also past somebody who works there.
  - *Saved* in the optional block `simulation.crawls`, only if somebody can. For everybody else nothing new is asked.

## 10. Perception and AI

Perception is computed from the grid, so it reflects changes immediately:

- **Everyday routines:** *WorkCells* (shovel a list of cells clear, nearest first; a cell is done when it can be walked on, not when it is empty, because the last of a deep drift keeps sliding in from next door, and the behaviour has nothing to do once every listed cell is walkable; passing over those it cannot get at and those that get no emptier while it shovels: it goes round the cells in order of distance, and only when every one left has been tried in vain does it rest and start over, so any number of walled-in cells do not keep it from one it can reach; a scoop is not thrown onto a cell of the same list, nor onto one somebody else is clearing, while there is another landing, and before it comes to that it goes over the digger's shoulder, so that several workers clear a field of deep snow instead of filling each other's cells), *StayWhile* (go to a place and stay while a condition holds: shelter, a post during an alarm), *Acknowledge* (stop and turn to somebody who comes near and in view, with a pause before the next time and a hook for what is said). They are the game-agnostic versions of what the first game wrote for its neighbours.
- **Acting through the brain:** behaviours never order the agent directly. `brain.MoveTo`/`MoveBeside` walk, `brain.Shovel(cell)` and `brain.Interact(entity, verb, with)` work; each is called at every think and answers with a status (`MoveStatus`, `WorkStatus`: done, working, moving, pending, failed). Because the brain knows what it ordered, a change of behaviour stops the walk *and* the work of the previous one (`brain.Stop()` does the same on request), and a job that came to nothing is retried only after a pause. `Interact` reports done once, when the verb was carried out; a job on a thing ends when the thing is removed.
- **Gaits:** `Npcs.SetGait(agent, Walk | Run | Sneak)` works for any agent, the player's included. It sets the agent's speed and footstep loudness from a per-agent `GaitProfile` (by default running is 1.6 times as fast and loud, sneaking half as fast and 0.3 times as loud; `SetGaitProfile` gives an agent its own), so nothing else in the simulation knows about gaits. A behaviour names its gait (`UseGait`) or sets one as it goes (`brain.SetGait`); the NPC walks again when that behaviour ends. An agent given a profile has its speed and loudness from the profile in every gait; one without has them from a derived profile only while it runs or sneaks, gets its two walking values back exactly when it walks again, and is then forgotten — at a walk they are the game's to change (a wound, a load). An agent no profile can be derived for (speed 0) keeps walking. Gaits and profiles are saved, with whose they are. A profile also says how easily the agent is seen in each gait (`WalkVisibility`, `RunVisibility`, `SneakVisibility`, 1 unless set).
- **Control:** `brain.Control` is `Ai`, `Passes` (switched off: it does nothing, and in turn-based mode its turns are passed for it — what `Enabled = false` means) or `External` (the game gives the orders and ends the turn itself, as for a player's agent). `brain.Reset()` makes a brain as new — nothing perceived, calm, no behaviour running, every order and request dropped — keeping what it was given. An NPC that is teleported lets go of what belonged to the place it left (requests, ways that proved closed, a rest after failing; behaviours are told through `Relocated`) and keeps what it knows; a teleport to a neighbouring cell cannot be told from a step.
- **Sight:** ray walk through cells; blocked by solids, reduced by gas and darkness.
- **Sound:** spreads outward through open cells and loses strength through walls.
- **Light:** a level per cell from light sources; matters for stealth and for mood.

Behaviour starts as state machines per creature type (patrol, investigate, chase, flee), with a scoring step for choosing between goals. Behaviour is defined per game; the foundation provides perception, pathing and the action queue.

### What is built

Sight, light and sound are pure functions and small services over the world (`Sim/Perception.cs`, `LightMap.cs`, `Sound.cs`), sharing one definition of what is in the way (`Occlusion.cs`). Gas and darkness do not reduce sight yet; darkness enters through the noticeability score instead.

- **Occluders:** full solids, the lower half of a slab, snow and sand up to their surface, thin walls and thin floors. Missing faces (doorways, windows, stairwells) and water let sight and light through.
- **Line of sight** (`HasLineOfSight`) is an exact grid walk between two continuous points. The end points are put in a fixed order first, so the answer is the same in both directions. A line that passes exactly through a cell edge or corner is only clear if every way round that edge is clear, so walls or blocks that merely meet at a corner cannot be peeked through — the same rule as no corner-cutting in navigation.
- **Field of view:** a horizontal wedge around the agent's facing with a range; looking up and down is not limited. `CanSee` is the single-target test (wedge, range, then line of sight). `VisibleCells` lists every cell whose centre passes the same test, either all open cells or only standable ones: the answer for fog of war. It is not the answer to what an NPC would detect — that looks at a head and a body, measures from the feet and knows about light — so a vision cone is drawn from `NpcBrain.WatchedCells` instead (below), which is detection itself asked cell by cell. Eyes are 1.6 m above the feet. At range 20 this costs about 0.5–1.5 ms for a 120° wedge and 1–4 ms for a full circle.
- **Light** (`LightMap`): an ambient level plus point lights (cell, radius up to 32, intensity). A light reaches the cells it has a clear line to, falling off linearly to zero at its radius; levels add up to at most 255. Each light keeps its own field; a world change within its reach marks only that light stale, and the field is begun anew at the next question, each cell of it worked out when it is first asked for. So 20 cells asked for after a change cost some 2 µs at any radius; every cell of the field (a view) about 0.2 ms at radius 8, 2–3 ms at radius 16. No answer depends on what was asked before. A light somebody carries goes stale at every cell walked; for it each cell asked about is looked at by one line of sight, with the same result, and a field is only begun once a good part of it has been asked for. 20 guards walking about 128 × 128 × 32 with torches of radius 10 cost the same 0.018 ms a tick as without them; with every level around each of them read at every change (what a view might do) it is 0.5 ms (`Sim.Bench`).
- **Noticeability** for stealth: `(1 − (distance / range)²) × (0.1 + 0.9 × light / 255)`, and 0 without a clear view. Games feed it into a suspicion meter.
- **Sound** (`Sound.EmitSound`, `HearingAt`, `Hearers`): loudness is measured in metres of reach. Sound takes the cheapest path from cell to cell: 1 per metre, plus 8 for each thin wall and 10 for each thin floor it goes through; full solids stop it. So a noise is heard round corners and through doorways, faintly through a wall, and not at all through rock. The search is bounded by the loudness and a radius cap.
- All of it is deterministic: no randomness, fixed iteration orders, and whole-number costs for sound.

Doors and windows are face entities (section 7): a closed door blocks sight and light and muffles sound by its own amount, a window only stops some sound. A light goes stale when a door within its reach opens or closes.

Not yet: gas reducing sight, and a lower body (crouching behind a low wall: that is another shape for sight and navigation; see "How noticeable somebody is" in section 10 for what there is).

**Looking somewhere.** `OrderLook(agent, cell | thing | agent)` turns somebody on the spot, at once and free of cost in both modes, whoever's turn it is, and also while they work: `Agent.Facing` is what their field of view and all that comes of it go by. (Hearing knows no direction.) They follow what moves, a thing in somebody's hands or in the air as well. It ends when they set out for somewhere or are pushed along, or when what they look at is gone for good; told on the way, they turn on arriving. With `hold: true` it lasts while they walk too, sideways or backwards, until `LookAhead(agent)`: somebody with a hose, a guard who does not let a prisoner out of sight. An NPC's own turning (`brain.Face`) gives way to it. `Agent.Look` tells a view what it is; saved in the optional block `simulation.looks`.

### What is built: AI

Computer-controlled agents live in `Sim/Ai/`, game-agnostic and assembled from data. Nothing runs, and nothing costs anything, until a game calls `Simulation.EnableNpcs(seed)`.

- **Factions:** every agent has a `Team` (0, the player's, by default). `Simulation.Factions` holds the relation table (`Define`, `TryFind` to look a team up without creating it, `Names` and `Relations` to list them): same team is ally, others neutral until set hostile or allied, one-way if wanted. Agents on the player's team are never driven by a brain.
- **Archetypes:** an `NpcArchetype` is a kind of NPC as data — a `SenseConfig`, a list of behaviours with their settings, a shout loudness. `Npcs.Add(agent, archetype, parameters)` gives an agent a brain with its own copy of those behaviours. The optional `NpcParameters` are that one NPC's own settings — waypoints, post and facing, wander centre and radius, leader, a list of cells, a subject — and take the place of what the archetype's behaviours are configured with, so one "guard" archetype serves any number of guards on different routes; they can be replaced while the NPC runs and are saved with the brain.
- **Brain:** at every think each behaviour reports a score and the highest runs. The built-in ones score a fixed priority when they have something to do — Flee 120, Pursue 100, Investigate 50, GoToAndInteract 10, Follow 3, Patrol and Wander 2, Idle 1 — so a guard is just `[Patrol, Investigate, Pursue]` and a visitor `[Wander, Flee]`. A game can change the priorities or write its own `Behaviour` with any utility function.
- **Behaviours:** *Idle* (stand, or return to a post and face a direction), *Patrol* (waypoints with waits and facings, looping or back and forth, skipping unreachable ones), *Wander* (random spots in a region with pauses), *Investigate* (go to the brain's point of interest, look around, let it go), *Pursue* (chase with the route renewed as the target moves; out of sight, go to the last known position, search around it, give up and forget), *Flee* (until a safe distance away, head for a spot it can walk to that is farther from the enemy and that the enemy could not reach first; spots from where the way goes on are preferred, which keeps it out of dead ends shorter than its look-ahead of about nine cells), *Follow* (stay within a few cells of another agent), *GoToAndInteract* (walk up to a cell the game supplies through a function and call the game's hook there — the placeholder for doors, levers and machines).
- **Sight:** each NPC has a view wedge and range. For every enemy, `Perception.Noticeability` (distance and the light the enemy stands in, head or body visible) fills an awareness meter from 0 to 1; out of view it drains. At 0.4 the NPC turns *suspicious* and goes to look at where it glimpsed something; at 1 the enemy is *detected*. With the default gain that takes half a second at 4 m in full light and about ten times as long in the dark. A detected enemy stays known, with its last known position, until a behaviour gives up, 30 s pass unseen, or the two teams stop being hostile (peace, or a change of sides, ends a pursuit at the next look). Very close enemies (1.5 m) are noticed whichever way the NPC faces. How well an NPC sees in the dark is its own: `SenseConfig.DarkNoticeability` (0.1 by default, the share of noticeability left without light) and `MinLight` (a light level below which it sees nothing beyond arm's reach). `brain.NoticeabilityAt(cell)` and `brain.WouldSee(cell)` ask the same of somebody standing in the middle of a cell, by the very same points (`NoticeabilityOf` is that function at the agent's own position), and `brain.WatchedCells` lists every standable cell where the answer is yes with its strength: what a drawn cone must show. `NpcFollowupTests` puts an agent into every cell of several scenes and compares; a few milliseconds at range 20, so asked when the NPC moves or turns, not at every tick.
- **Reaction time:** between recognising an enemy (or being told of one) and acting on it an NPC takes `NpcArchetype.ReactionSeconds` (0.5 s by default; 0 for none). The enemy is known at once — `TargetSpotted`, the alert level, the shout — but *Pursue* neither sets off nor raises `Caught` until the time is over, and since it is counted at the NPC's looks, and never at a look in the tick it began, neither spotting and catching nor hearing a shout and setting off fall into one tick (turn-based: an NPC told at the start of its turn acts on its next, as one that spots somebody on its turn does). `Percept.ReactionLeft` and `brain.Reacting` expose it.
- **Told or seen:** a percept says whether the enemy is `Visible` now, `Detected` (known) and `Sighted` (seen by this NPC itself since it came to know of it). `TargetSighted(npc, enemy, wasTold)` is raised the first time an NPC has a known enemy in view — for a guard alerted by a shout or `Reveal`, that is the moment it first sets eyes on the intruder.
- **Stimuli and expectations:** `Npcs.RaiseStimulus(cell, kind, strength, sightRequired)` makes something at a cell the interest of every NPC that can see it now (view wedge, clear line, conspicuous enough for the light there against `SenseConfig.StimulusThreshold`) or, unless sight is required, hear it, so *Investigate* responds as to a noise; nothing is kept for later. Every stimulus is news, also at the place of an earlier one; an interest that nothing lets go of (an NPC without *Investigate*) is forgotten after `SenseConfig.MemorySeconds`, as an enemy not seen again is. That time is counted from the last think at which a behaviour busy with it kept it (`brain.KeepInterest()`; *Investigate* does while it runs and gives up by its own clocks), so a memory shorter than the way does not turn a guard round halfway; nothing else renews it, and an NPC without *Investigate* forgets after that time wherever it walks. A stimulus raised from a handler of `StimulusNoticed` waits until the one being passed round has been and is raised straight after; at most 32 follow one in that way, and within such a chain an NPC does not notice again what it has just noticed. For things that stay to be found, `brain.Expect(name, cell, asExpected)` states how a place should be through a plain function of the game's: whenever that NPC sees the cell and the answer is no, it takes an interest once (`ExpectationBroken`), and again only after it has seen the place put right. An expectation stated during a look is first checked at the next. What each NPC has noticed is saved by name; the functions are stated again after loading. Darkness is noticed by an expectation too, though a dark place is too dark to be seen: `Expect(..., inDark: true)` is judged as if the place were in full light, for a lamp that ought to be on, and `brain.ExpectLight(name, cell, atLeast)` for a place that ought to be lit (64 of 255 by default). What counts there is `FixedLightAt`, without carried lights, or a guard's own lantern would hide from it that the lamps are out. Guards may be given different levels under one name: news is only taken over from one who judges by the same level, so a keen guard and a dull one each go by their own eyes and do not contradict each other; stating another level for a guard is another question, and what it knew by the old one is forgotten.
- **Shared knowledge:** `NpcArchetype.Tells` says how an NPC passes on to its team what it finds out of order: `Telling.ByRadio` (all know at once; the simplest), `Telling.ByShout(loudness)` (a noise of the kind `Report`, which has to be heard and draws nobody to the place), `Telling.OnMeeting(metres)` (both tell each other, with a clear line between them), or several of these. Null, the default, keeps to itself; `new Telling()` can be told but tells nobody. `Npcs.Tell(from, to)` is for means of the game's own. Expectations of the same name mean the same thing to all of the team. Each NPC keeps its own knowledge with the time it was seen, and takes over whatever is newer than its own: so a thing is found once (`ExpectationBroken`, for the finder), others are told (`NewsTold`: who, by whom, what, broken or right again), take no interest and find nothing when they see it, and hear in the same way that it was put right. A guard knocked out before it could tell takes it along; one that missed something said over the radio, because it was taken over, taken out, on another team or on the player's, or is new, catches up at its first look when it is back. It then hears all of its team before it says anything itself, and so does one that meets several at once: old news it brings along is out of date before it can be passed on. A shout says that a thing was put right just as it says that it is not. For any other expectation than one of light the engine cannot tell that two guards mean different things by one name; they then go on correcting each other. `brain.KnowsBroken(name)` asks. Everything told is in place before the first event about it is raised.
- **How noticeable somebody is** belongs to each agent, as two factors with 1 for anybody. `Simulation.VisibilityOf(agent)` is `Agent.Visibility` × that of its gait × `CarriedVisibility` of everything in hand; it multiplies noticeability, up to 1, and at 0 the agent is not seen at all. `LoudnessOf(agent)` is `Agent.Loudness` × `CarriedLoudness` of everything carried, bags included; it multiplies the footsteps (`FootstepsOf`, in metres) and noises made with `Simulation.MakeNoise(agent, loudness)`, but not `EmitNoise`, which is for what does not depend on who did it. The agent's two are the game's to set and are saved; the rest is worked out when asked, so an item taken up counts at once and nothing overwrites anything else. There is no stance in the engine: what crouching changes for the NPCs is speed, steps and visibility, and that is a gait with a profile. `brain.NoticeabilityAt(cell, who)`, `WouldSee(cell, who)` and `WatchedCells(result, who)` answer for a certain agent as it is now, the lantern in its hand included as if it stood there (its light, taken from where it is, falls on the cell in question): that is what to draw while the player moves this one. The overloads without an agent are about anybody.
- **Hearing:** `Simulation.EmitNoise(position, loudness, source)` queues a noise; NPCs it reaches through `Sound` get it with its location and investigate. Walking agents emit a footstep noise per cell entered, as loud as `Agent.FootstepLoudness` (default 5 m, 0 is silent); NPCs only take note of their enemies' footsteps, and ignore noises their allies make. An NPC with a shout loudness calls out when it detects an enemy by sight: allies who hear it know of the enemy and where it was, without having seen anything (and do not pass it on) — but only those whose own team is hostile to the one named: an alarm never makes an enemy of a neutral or of a team-mate. All who are near enough share one search for the sound (`Sim/SoundSearch.cs`): it heads for the first of them, and what it has followed serves the next, so a crowd never costs more than spreading the sound everywhere once, and under open sky next to nothing. If a handler changes what is in the way while the noise is being heard, the rest hear the world as it is by then, also from a file saved in between.
- **Alert level** per NPC: calm, suspicious (has a point of interest or a half-filled meter), alert (knows of an enemy). Events on `Simulation.Npcs` for games and UI: `AlertChanged`, `TargetSpotted`, `TargetSighted`, `TargetLost`, `StimulusNoticed`, `ExpectationBroken`, `NewsTold`, `Acknowledged`, `GaveUp`, `NoiseHeard`, `BehaviourChanged`, `WaypointReached`, and `Caught` when a pursuer stands next to its target — what happens then is the game's business. `Simulation.NoiseEmitted` reports every noise.
- **Both time modes.** In real time each NPC looks and thinks every 6 ticks, staggered by agent id, and walks by ordinary move orders. In turn-based mode NPCs keep watching while anybody acts (their clock stops with the world's) and take one look worth a whole turn when their own turn starts, so an enemy standing in view is noticed over the rounds even if nobody moves; noises still waiting are heard at the start of the next turn; how long the player thinks changes nothing. They think only on their own turn, move as far as their action points allow, think again where they stop, and end the turn when nothing more can be done (a brain that is switched off passes at once; one under external control waits for the game); a turn counts as 2 s for waits and searches. A handler may switch modes, for example on `TargetSpotted`.
- **Budgets:** at most 2 path searches per tick in real time — walks and jobs (`Shovel`, `Interact`) alike — further requests queue first come first served; a walk that found no route is not retried for 2 s. An NPC's search may look at 400 cells plus `PathEffort` (4) per square cell of straight-line distance, so a goal that is near but cannot be reached costs a small search instead of the full 20 000 cells (`Simulation.OrderMove` takes the limit as an optional argument). At most 4 noises are propagated per tick, and a noise costs nothing unless a listener who cares is within its straight-line reach. At most 64 noises wait: a walker's newer footstep replaces its older one, a full queue drops its oldest footstep, and a noise older than half a second is dropped unheard. To stand beside something (`NpcBrain.MoveBeside`) an NPC tries the nearest free side and then the others, pausing 2 s once all have failed; a patrol none of whose waypoints can be reached rests 5 s between rounds of trying.
- **Handlers** of any of these events may spawn agents, add and remove brains, change relations or switch time mode; a walk a brain had asked for is dropped when the brain is switched off or removed or its agent joins the player's team. An order given from outside to an NPC whose brain is still in charge lasts only until its next think — switch the brain off to take over.
- **Determinism:** NPCs are visited in order of agent id; wander targets, search spots and look-around turns come from one xorshift generator seeded in `EnableNpcs`; no wall clock.
- **Cost** (`Sim.Bench`, release build): 50 NPCs patrolling a 128 × 128 building with four intruders about take 0.05 ms per tick on average (99th percentile 0.7 ms, worst 3 ms — a tick with two long path searches); all 50 hunting, 0.06 ms (worst 6 ms, when many set off across the map at once).

- **Wading:** wherever NPCs choose a cell themselves (beside a target, a random spot, a place to look, a place to flee to) they use their agent's `WadeBonus`, as its move orders do.
- **Saving:** the service attaches a block `"npcs"` to the world (`World.AttachState`): factions and relations, its clock and random state, noises not yet delivered, and every brain keyed by agent id — its archetype *by name*, percepts, interest, alert level, the running behaviour, each behaviour's state and any path request still queued. Archetypes, lights and settings are not in it; agents with their teams are saved by the simulation itself (`simulation.agents`, section 7), which holds the factions too, so that a game with teams but no NPCs keeps them. A game registers its archetypes (`Npcs.Register`; `Add` registers a name that is still free) and loads the world; the brains are put back together at the first step or first look at them, so it does not matter whether agents load before or after. Names must be unique among archetypes in use, or saving throws. A behaviour's state is saved by default as its non-public fields of simple types (numbers, bool, enums, strings, cells, agents by id), which covers the built-in ones; a custom behaviour holding anything else overrides `SaveState`/`LoadState`. A saved run continues exactly (tested tick for tick, in real time and in turn-based mode with an NPC in the middle of its turn). The block is loaded in the two phases `World.AttachState` asks for: the whole block is read and checked first (structure, counts, ranges, enum values, references within the block) and a block that is cut short, too long, damaged or from a newer program fails the load with the world, the agents and the director exactly as they were. Committing cannot fail and puts factions, clock, random state and counters in place at once, so the director is consistent straight after the load: a noise made before the first step is queued behind the saved ones and heard as in an unbroken game. Only agents (by id) and archetypes (by name) are looked up later. Text whose length cannot be read, and state of the engine's own behaviours that does not read to its last byte, are refused in that first phase too. What a game's behaviour wrote is taken as it comes — it may have its own form, or have changed hooks between versions of the game — and a behaviour that cannot read it starts afresh. A file with an `npcs` block brings the director back by itself (`Simulation.OnDemand.cs`, like the light map): a simulation that never called `EnableNpcs` has one after the load, a damaged block fails the load before there is one, and the brains wait in it until the game has registered their archetypes (stepping before that is refused, as ever). The block's own version names its layout; block version 1 holds the two layouts written before (they start with a byte saying which), version 2 the same content without that byte, and version 3 adds what this round brought (the state of the turn under way; reaction time, the tick it began in and sighting per percept; per brain its parameters, control, gait, job and noticed expectations; the gait table); version 4 adds the visibility per gait, the time and state of what is known and whether an NPC is up to date with its team, and noises of the kind `Report`; version 5 adds who is still to hear a noise, the light level a thing known is judged by, and lets a team have any number. A noise is heard by one NPC after the other: a file saved in `NoiseHeard` or any other event on the way holds those still to come, and for the one just told that it has been, so that after loading each of them hears it once and takes its interest; version 6 adds how far the step had got in which such a file was saved. The first `Step` of the loaded game finishes that step before it begins its own, so everybody hears from where they stood and not from a step further on, looks and thinks when they would have, and the game is the unbroken one to the last byte (`SavedWhileHearingTests`). This holds from the first footstep of a step to the last noise heard in it; for the rest of a step see section 13. All earlier ones still load. Whatever the checks refuse cannot be reached through the public API: `EmitNoise`, `RaiseStimulus`, relations, parameters and gait profiles throw for numbers that are not finite and for unknown kinds, and timings an archetype gets wrong are kept in range. When a file replaces the world (`World.Reloaded`) the director first goes back to how `EnableNpcs` made it — no brains, clock 0, its seed's random state, nothing waiting — and the file's block, if it has one, is put over that; registered archetypes stay.
- **The game's code inside the AI:** an event handler, and equally a behaviour's own `Score`, `Enter`, `Exit` or `Update` or the function of an expectation, may do anything to the NPC it is called about or to any other: remove it, `Reset` it, take it over (`Control`, the player's team), save, or load a file. After every such call the engine goes on only if the brain is still the same and still in charge: a brain taken over in `TargetSpotted` or `BehaviourChanged` does not think in that tick, looks no further (other enemies and expectations wait until it is in charge again), does not stop the agent the game has just given an order, and in turn-based mode does not end the turn that is now the game's. A file loaded from a handler ends whatever the director was doing in that step; the game plays on from the file at the next. A behaviour that calls out in the middle of its `Update` asks `brain.IsRunning(this)` before it acts on (*Patrol* does after `WaypointReached`). A behaviour is no longer the running one when its `Exit` is called, so an `Exit` that hands the NPC over or resets the brain is not called twice and the behaviour is left all the same; `BehaviourChanged(old, null)` says so in both cases. Handed over in `Exit`, the NPC gets its usual gait back, while its walk is left to whoever took it over. A brain taken over, reset or removed in `NoiseHeard` takes no interest in what it heard, and one taken over in `TargetSpotted` does not shout. The director's own handlers of `TurnStarted`, `Interacted` and `Scooped` run before the game's, whenever the game subscribed, so a save made in such a handler already knows the turn, the verb and the scoop (for one that goes on exactly: `AtSavePoint`, section 13). Every pair of a place that calls out and a thing the game may do there (save, load, throw, reset, take over, remove, add) is played in `NpcCalloutPairsTests`. What a handler adds waits its turn and is capped: a noise made on hearing one is heard in the next round, a stimulus raised on noticing one follows it (32 at most), an expectation stated at a look is checked at the next. `Remove` takes a brain out of the path queue too. Random play with handlers that do all of this at random runs as a permanent test (`NpcRandomPlayTests`), including save, load and N + M.
- **What is refused where it is set**, so that it cannot reach a save the loader would refuse or a step that would throw: a shout loudness that is not a finite number and a name that is not well-formed text (archetypes, expectations, teams) throw where they are given; a parameter list is copied when it is checked; an agent of another simulation is refused by `Add`, `SetGait` and `SetGaitProfile`; a heading that is no number is ignored by `brain.Face`; footsteps of an agent whose loudness is no number are silent, and endless ones as loud as a number gets. A job on a thing (`brain.Interact`) keeps its target and item by id: used up by the verb, the job still reports `Done` once; gone otherwise, or with a verb there is none of, nothing of the request is kept. A finished job nobody asks about at the next think is dropped, so its `Done` is not handed to a later request for the same thing. The rule for a behaviour is therefore: ask at every think from the first request until the answer is `Done` or the job is given up; one that asks only now and then misses the answer and has the verb carried out again. `Add` checks the parameters before it removes the brain there was; a leader or subject that is not an agent of a simulation is refused. A cell may be anywhere an int reaches (`Teleport` takes any), so the loader takes any too and the footstep check counts in 64 bits.
- **Turn-based saves:** the block also says whether the turn under way had been begun by the director (its thinks counted from 0) and whether what waited at its start had been heard, so a game saved anywhere in a turn continues exactly: no second helping of `TurnSeconds`, no noise lost. A turn the director has itself ended counts as not begun in a save (one made in a handler of `TurnEnded` or `RoundStarted`), so the loaded game gives whoever is active a turn and ends it instead of waiting for ever.

Not yet: NPCs reacting during somebody else's turn (overwatch), group tactics beyond not crowding one cell, flight that looks further ahead than its small budget, and telling the team about enemies by the same means as about things (an enemy is called out by `ShoutLoudness` only).

## 11. Rendering and camera

- Each chunk becomes two meshes, one for structure and one for fill, so moving snow or water does not rebuild buildings. `MeshTracker` tells a viewer which of them a change affects. Rebuilding has a time budget per frame and starts nearest to the camera. Hidden faces between solid cells are skipped.
- **A moving surface** is cheap to redraw, because a sea that rises by a hair changes the mesh of every chunk it covers. Cells whose neighbours all stand at the same height and in the same colour are flat (`FillMesher.IsFlat`) and are drawn together as rectangles; a rectangle has a point on its border wherever the cell beside it has one, so it is exactly the surface that small faces would make, without cracks, also between chunks. Snow and sand lying level gain from it as well. Levels without fill nearby, rows deep under water and rows of air are ruled out at once. The mesher keeps its working memory (some 300 KB per thread), and `ChunkMesher.BuildFill(into, …)` uses the memory of a mesh again, so nothing is allocated. `WorldView` hands a mesh to Godot only if its `Fingerprint` is another one than that of what is shown. `Sim.Bench -- sea` measures it.
- **The grid must not show.** Cells are a helper for physics and logistics, not an art style. Everything visible is derived from the cells but drawn as continuous shapes.
- Orthographic camera that orbits freely: pan, zoom, turn and tilt.
- **Gas** (`GasView`, `gas.gdshader`) is drawn as volumes: one small 3D texture per chunk that holds gas, marched through in a shader with drifting noise. It polls `World.GasVersion` about ten times a second and glides between states. Lookups respect walls and floors, so gas does not shine through them. `HeatView` marks heat sources and has a debug overlay of temperatures; the sandbox has tools for both.
- **Fire** (`Game/FireView.cs`, how it looks: `FireStyle`) draws flames, sparks, light, char and embers for whatever burns, from the state of `Sim.Fire` ten times a second; events only add puffs of steam, smoke and ash. All flames are one draw call, and their colour streams upwards in a pattern laid over the picture, not over the single flame, so that many burning cells are one fire. Lights that are close together become one; the strongest few cast shadows, the others shine through walls. No flame comes out behind the walls and shut doors beside it: it stands off from them, and where there is not room enough it is slimmer. A door charred on one side is black on that one, open or shut, if the view is told how to find it (`NodeOf` and `AtRest`, both in `EntityView`).
- **Ice** (`Game/IceView.cs`, `IceStyle`) is painted onto the water or ground that is drawn anyway: lids from thin and clear to thick and white, sheets on the ground, cells full of ice, and cracks and floating pieces where it gives way. Its edge follows a smoothed share of ice around, not the cells. Both views use `CellPaint`: values per cell in one small texture per chunk, for a shader that works out the place from the depth buffer.
- **Surfaces** (`Game/SurfaceLook.cs`): the one material of `WorldView`. Materials named in `SurfaceLook.Grains`, so far soil, get a grain that runs on over cells. Meshes hold no material, so the shader knows it by the hue of the vertex colour. A grain can also be `Laid`: bricks, tiles, chequered floor, boards, plaster or tread plates, drawn by `patterns.gdshaderinc`; no texture files. At most eight materials, each of its own hue.
- **Floor cutaway:** while the party leader is indoors, everything above their storey is hidden, but only for the building they are in: all that is under the same roof. Other buildings, and terrain or snow outside, stay whole; what the cut slices gets a dark cap. One value, `Cutaway`, describes what is hidden, and meshes, gas, characters and mouse picking all take it, so that what is drawn is what is clicked. It concerns the camera only, never what characters see.
- **Cut open upright:** for halls of several floors and narrow rooms, where the cut by floors shows one storey at a time. `Cutaway.Front` holds a `Section`: a plane across X or Z, and all columns on the camera's side of it are left out from top to bottom, with the walls right at it.
  - `WorldView.OpenRoom` puts it at the near end of a room, so that only the wall goes; `OpenInFrontOf` right in front of a person, and it walks with them. Without an axis it stands across the shorter one, so that one looks along the length of the room.
  - What is sliced gets the same dark cap. Machines the plane runs through are shown whole. Views need nothing of their own as long as they ask `Cutaway`; who reads `Y` or `Area` themselves has to look at `Front` too.
  - To see it: `storeys.tscn`, key V.
- **Walls by view:** of the party's storey only the thin walls in front of something are lowered to knee height. An outer wall with nothing of the building behind it, as seen from the camera, stays up to the ceiling, so what hangs on it is seen.
  - `Cutaway.Side` (`ViewSide`) holds the quarter the camera looks from; the default `Any` lowers all walls. `Footprint.IsBackWall` decides from the ground plan alone: behind the wall means the whole quarter away from the camera, one and a half wall heights deep. So walls at a courtyard, or in the corner of an L with a wing behind it, are lowered. A straight piece of outer wall is judged as a whole; inner walls are always lowered.
  - The side changes at most four times per turn of the camera, about six degrees after it has crossed an axis (`ViewSides.Follow`), so looking along an axis does not make walls flip. The change is hard, without a transition.
  - Blocks are not lowered, so a building of solid blocks looks the same from every side. Somebody outside, right behind a wall left standing, is hidden by it, as they are behind any building; V in the sandbox switches between this and all walls up.
  - `WorldView.OpenBuildingAround` does this by default; `WallsByView = false` lowers all walls.
- Fill surfaces (snow, sand, water) are drawn as one smooth spline surface through the column heights, with the same height and normal on both sides of every cell and chunk border. Drops steeper than settled snow can hold (such as roof edges), and walls, split it into an upper and a lower edge with a cut face between them. Hollows are shaded and crests brightened, so a dug path stands out.
- Liquids and grains (snow, sand) are two such surfaces. To grains the surface of a liquid is ground: they taper out over it, so a shore is a slope and melting snow lies in soft patches. Water between banks, up to two cells wide, stays open: there the edge of the grains is pulled down in the middle (`FillMesher.Squeeze`), as on a cleared staircase. Snow or sand less than 6 cm thick on water that narrow only colours it (`FillMesher.IsDustedDitch`), so a few flakes do not close a ditch. On open water and on slush it lies as snow. The liquid stays level. A film of up to 0.2 m of liquid on snow is drawn as wet snow of the height both have together, although it lies in the cell above however little snow is left; up to 0.4 m it rises to where the liquid really stands. Rays (`GridRaycast`) meet the same heights.
- What is still falling is not drawn until something carries it. Snow or sand lying on another material is drawn right on top of it, although in the grid it starts at the bottom of its own cell (snow on a pond that does not fill its cell); mouse picking follows the same rule (`FillSurface`). Thin snow drapes over steps lower than half a cell. With snow on both sides half steps are covered too, the more the thicker it lies. On a staircase snow follows the slope of the treads and evens it out from half a metre of depth on. A step cleared of snow shows whole treads between two short banks. In the viewer the surface hangs down a little along chunk borders, because neighbouring chunks are redrawn at different moments.
- Nothing is drawn in the plane of a floor's top. A floor hangs 12 cm into the cell below it, and a full cell ends in the same plane, so under a floor, slab or block the surface stops 6 cm lower, inside the floor (`FillMesher.LidGap`), and a slope towards a higher pile does not come up through the floor either. An edge shared with a cell in the open is as high as it is there, so there is no seam; a steep heap beside it may lift the two through the rim of a floor. The ice on such a surface follows it (`IceView`), and the floor above, whose top is where the cell ends, is not frozen. A floor laid on a block hides the top of that and leaves its own sides out. The simulation, rays and `FillSurface` know nothing of this.
- A run of half-metre steps is drawn as a staircase with four treads per cell, and characters follow the treads. Free edges of blocks are rounded.
- Characters are figures of about 1.7 m built from soft low-poly shapes (`Game/CharacterModel.cs`), dressed by data (`Outfit`) and carrying a tool chosen by data (`HeldTool`). They are animated in code: hands and feet are placed and the joints follow, so steps keep pace with the actual movement, feet find the treads of stairs and hands stay on tools.
- **Props** are built in code: `ModelBuilder` (`Game/ModelKit.cs`) collects rounded boxes, discs, lofts and letters and merges them into one mesh with one surface per material. A model is a function that returns a `Node3D` with its origin on the ground, facing +Z, and takes its colours as parameters. Those of game B are in `Game/SnowProps.cs`.
- **Entities** (`Game/EntityView.cs`) get one node each, in step with the store, the cutaway and loading. `EntityModels` maps a type name to an `EntityModel`: a function that builds the shape, and moving parts (`Motion`) that each read a goal from the state and glide there, so a movement can be turned round half-way and stands right at once after a load. Types without a model show as a plain box with their name. Equal shapes share their meshes. Doors, windows, chests, keys, switches and lamps are in `Game/EntityProps.cs`, with colours and forms as data (`Furnishing`: cosy, museum, boiler); an entity's own `style` and `tint` values override them, and `hinge` and `swing` (`low` or `high`) say how a door hangs, otherwise it follows from the walls around it.
- **What is on its way between cells** (`Game/MoverView.cs`: `AddChild(MoverView.Create(sim, worldView, entityView))`, and `AgentView.Carrier = movers.Under`). At a stop a mover is part of the chunk meshes. For the way its body and the fill on it are written into a small world of their own and drawn by the same mesher under the same cutaway, so it looks the same standing and moving; that mesh is built anew only when `Mover.Version` or the cut at its cells changes. The picture changes over when the chunk meshes have caught up (`WorldView.IsCurrent`, sped up by `Hurry`), so nothing blinks or shows twice. `EntityView.Displace` draws carried and falling things away from their cells, and an `AgentView` goes with its carrier exactly and eases only its own steps. In the sandbox J adds two lifts and a ferry.
- **What hoists hang on** (`Game/HoistView.cs`, shown in `Game/hoists.tscn`): `AddChild(HoistView.Create(sim, worldView))` draws ropes, wheels, counterweight, the drum on the shaft and a frame, all from where the movers are. `Shows` is for fog of war, `Beside` says where a counterweight hangs, `Headroom` how high the ropes come together. What each part looks like stands in a `HoistLook`, the third argument: plain wood and iron by itself, `SteamProps.Hoists` for the steam plant (lattice posts, an iron cage, a winch in its bearings; `hoists.tscn -- --iron`). `Frame = null` leaves out posts and beam. A driven hoist has a wheel above the beams that faces the drum, and the drum lies in line with its shaft: along X where a winch was built with rotation 0 or 2, else along Z. The machine `winch` carries a bare drum until a hoist takes its force from it. Two lamps on a post at the drum (`HoistLook.Lamps`) tell why a cage does not come: red while the winch gets too little to turn, green while it gets enough.
- **Traps, throws and leaps** (shown in `Game/traps.tscn`, "The temple of traps"). `FlightView.Create(sim, things)` draws what flies and rolls, `TrapView.Create(sim, worldView, () => party)` spikes, what pours in, the holes darts come from and dangerous ground, all only as far as the party knows; `things.Shows = e => !traps.Conceals(e)` keeps hidden plates and wires hidden. `ThrowArc` draws a `ThrowPlan` while one aims, `LeapPose` the leap, `TrapProps` has models for single things (plate, wire, boulder, dart, stone, lever, portcullis, planks). `MoverView.Dust` lets heavy slabs raise dust; `EntityModel.KeepsWall = false` hides a thing together with a lowered wall. None of them knows the scene: its rules are `Game/TempleGame.cs`, the rest of it `TempleHud` and `TrapsMain`. `TempleGame.Advice` says from the state alone what to try next and what thing or marker it is about, and a test plays at random and wins from wherever that led.
- **Entities in a cut building:** what is in a hidden cell is hidden. In and on a wall left standing everything is drawn as usual. Doors and windows in a lowered thin wall are cut at the same height, with the same dark cap; in walls of solid blocks they stay whole, as the blocks do. What hangs on a lowered wall goes with it, unless it has verbs: then a narrow piece of the wall stays behind it, so that it can be found and clicked.
- **Ground markers** (`Game/GroundMarker.cs`) show a place in any game. A shader paints a bright outline between two dark ones onto whatever lies inside the marker's volume, so it follows snow and steps, and stays readable on snow, grass and dark floors in every look. It is painted by position alone, so level tops of things standing in it are painted too; `Reach` limits its height.
- **Cell overlays** (`Game/CellOverlay.cs`) paint any set of cells, optionally with a value per cell: a fill and one soft outline around the whole area, on whatever is drawn at the feet there, over several storeys, following the cutaway. Straight edges lie on the cell borders, corners are round and steps become slopes, so the grid does not show; only next to the pointed cell (`Focus`) are borders hinted at. Colours and strengths are data (`OverlayStyle`). `GroundRoute` draws a way as a dashed line with a ring at its end.
- **Pointing** (`Game/Pointer.cs`) tells for any game what is under the mouse: the character or the thing in front, the point of the world that was hit, and the cell somebody would stand in there. Only what is drawn counts, so cut walls and hidden characters are not in the way. The game says which figures and things there are, and decides what a click does. `ChoiceMenu` offers several things to do.
- **Turn mode** (`Game/TurnView.cs`, `Game/TurnHud.cs`) shows reachable cells, the way and price to the pointed cell, points left and the order of turns. It reads the simulation's state and works something out only when that has changed, so it is right at once after a load.
- **Sight** (`Game/SightView.cs`, `Game/SightHud.cs`) shows what characters with a brain watch, how alert they are and where they believe somebody to be. A cone holds exactly the cells in which `NpcBrain.NoticeabilityOf` would notice somebody standing in the middle. `VisibleCells` answers a slightly different question (middles of cells, not heads and bodies) and is not used for it. The game decides who shows a cone.
- **Fog of war and darkness** (`Game/FogView.cs`) are two switches. Fog covers what the party never saw and dims what it does not see now, from `VisibleCells`, worked out in portions when somebody enters another cell or something changes near by. Darkness shows the simulation's `LightMap`. Their soft edges stop at walls, floors and closed doors. `Shows` tells whether a character or a movable thing is to be drawn, and `SaveWith` keeps what was seen in the save. `TurnView.Conceals` keeps ground the party does not know out of the reachable cells and routes (`FogView.Knows`). The view holds the box around all chunks, up to `MaxCells`; in a wider world only a part around the party.
- Still to come: per-game modular meshes and materials in place of flat colours.
- Lighting, fog and post-processing do most of the atmospheric work, since the camera angle is fixed.
- **Looks are data.** A `Look` (`Game/Look.cs`) describes background gradient, ambient light, sun, fog, tone mapping, colour adjustment, ambient occlusion and weather in the air. `LookRig.AddTo(scene, look)` shows it and setting `LookRig.Look` swaps it while running. Presets: `neutral` (sandbox), `winter` (game B), `night` (a dark interior). Lamps and other local lights belong to the level, not to the look. In the sandbox, L or `--look-preset=name` switches.
- **Glow and shine** are off unless a look asks for them. `Look.Glow` puts a halo around what is brighter than white. `Look.Shine` gives polished metal something to mirror, a made-up room of tall windows and lamps in the sky map; without it metal in a dark room is nearly black. Both together cost about 0.4 ms at 2560 × 1440.
- **Shadows** use one map for the whole view. Godot fits it to the range between the near and far plane of an orthographic camera and ignores the light's own shadow distance, so `IsoCamera` keeps those planes tight around the scene: it measures the height range of all meshes four times a second.

### The screen kit

All games write on the screen with the same parts, so that they read alike and only the mood differs. `Ui.Use(UiStyle.Heist, this)` comes first in a scene's `_Ready`; it puts the style into Godot's default theme, so plain labels, buttons, menus and tooltips have it too.

- **A style is data** (`Game/UiStyle.cs`): colours by meaning (`UiColours`: panel, text, dim, accent, good, warn, bad, walk, aim), the corner radius and a title font. Marks drawn in the world take their colours from `Ui.Colours` as well. Words are in Barlow in all games, titles in the game's own letters. There are four sizes of words (`Ui.Small`, `Body`, `Large`, `Title`) and no others.
- **Where things stand:** the next goal top left, the state of the world top middle, what just happened under it (`Toast`; `Toast.Beside` names the panels it must not lie over), the people one leads bottom left, what can be done bottom right (`ActionBar`), what a click would do beside the mouse. `TurnHud.Room` keeps the order of turns between the two lower corners.
- **`ActionBar`** shows each `GameAction` as a button with an icon, its name and its key; hovering explains it. A button and its key call the same method. Lists of keys belong in the help only.
- **`Sheet`** is a page over the darkened game with buttons for the answers. **`GameMenu`** is the pause menu on Escape: save, load, help, start again, settings, other games; it asks before leaving or starting again when something would be lost (`NothingToLose`), and F8 asks the same question. `Save` tells whether it worked, best through `SaveFile.Write`, which keeps the old save until the new one is whole. **`StartScreen`** (`start.tscn`, the main scene) lists the games of `GameEntry.All`.
- **Sizes:** the picture is laid out for 1600 × 1000 and grows with the window; `UiSettings` keeps the player's size of words, window and sharpness of the 3D picture in `user://settings.cfg`. A player's window takes most of the display. Scripted runs (`Ui.Scripted`) keep 1600 × 1000 and never read or write the settings. The largest size of words leaves 1391 × 870 to lay a screen out in; `--words=2` tries that in any run.
- Controls of the kit never take the keyboard, so keys always go to the game. Fonts are under the OFL, icons (`UiIcons`) from Lucide under the ISC licence; both licences are in `Game/ui`.
- Checks: `res://start.tscn -- --menus` clicks through the settings into a game; `--picture=/path.png` shows the start screen in the window a player gets.

## 12. Assets

- **Prototyping:** generated block meshes plus free CC0 kits (Kenney, Quaternius, KayKit) and Mixamo animations.
- **Props from code:** most things that stand around are built from simple solids (`Game/ModelKit.cs`, `SoftMesh.cs`), one file per theme: `SnowProps`, `MuseumProps`, `OperaProps`, `PlantProps`, `MysteryProps` (study, cult and tomb), `TombProps` (expedition, scales and grave goods). The gallery scene shows them side by side in every light: `godot-mono --path Game gallery.tscn`.
- **Steam plant, 1870 to 1920** (`Game/SteamProps*.cs`, rooms in `SteamHall.cs`, materials in `Stuff.cs`): dark and warm, bottle green, oxblood, brass, brick. Machines are `SteamModel`s: `Show(signs, dt, puffs)` puts every moving part where it belongs. `SteamSigns` are values by name (speed, fire, air, smoke, level, pressure, door, damper, opening, stroke, and faults), so a new condition needs a part that listens and no other change. One is meant to read a machine by eye: governor balls for speed, the colour of the fire for air, a jerk at the dead centres for `loose_big_end`, steam at the rod for `leaking_gland`, smoke and then a glow for `dry_bearing`. All faults go through `SteamSigns.Seen`: nothing up to 0.2, a first small sign at 0.3, unmistakable at 0.5. The screens of the steam game are `UiStyle.Steam` with the frame in `UiDeco.cs`. `steamsheet.tscn` shows all of it without a simulation (number keys and N for the conditions, TAB for hall or yard). In a game: `SteamProps.Register(models)` after `PlantModels.Register`, and a `SteamView` beside the `MachineView`; it reads `Machines.Faults`, networks and shafts and tells the models. Two rules: foundations, frames and bearings never move, whatever ails a machine, and each sign has one cause (steam at the piston rod is the packing and nothing else).
- **Many floors** (`Game/SteamIron.cs`): walks of open grating with real bars, railings, stairs, ladders, posts, a crane, the ribs of a ship; one storey is 4 m (`SteamIron.Storey`), walks take whole cells, a railing 1 m. Machines as high as a house are in `SteamProps.Great.cs`: `StandingEngine` makes a mill engine with a wheel through two floors or a ship's engine from the same parts, `TallBoiler` is fired on the first floor and drops its ashes on the ground. So that one still sees people and gauges from the usual camera (about 30 degrees down): walks are grating and never plate, at most 3 m deep towards the viewer, and what one reads sits at the front of a machine above the walk before it.
- **Dials.** A green arc shows where the hand should stand (`Dial(..., good:)`), so that one can tell from afar without a number. It must be where the machine really works: the old boiler at 2.3 to 3.8 of its 7 bar.
- **Vacuum.** `condensing_engine`, `condensing_turbine`, `surface_condenser`, `air_pump` and `electric_air_pump` have models one cell high. The condenser's dial shows the pipe before it. A pipe that holds a vacuum is drawn full while it does its work, not pale as an empty one. `steamsheet.tscn -- --level --vacuum [--ail]` runs both engines on real networks.
- **The large machines** (`SteamProps.Large.cs`) are made to the cells and work places of `Sim/Machines/LargeMachines.cs`: `flywheel_engine` is a trunk engine (its rod swings inside a hollow piston, for there is little height between shaft and cylinder), and a pair of toothed wheels takes its shaft down to the port half a metre lower; `tall_boiler` has a drum on top, tubes one sees from the walks, and a second dial below for the stoker. Tubes with water in them never glow. When it bursts it leaves a wreck of its own. `storeys.tscn` shows both (`--skip=SECONDS --yaw= --pitch=` for pictures).
- **Belts** (`SteamProps.Belts.cs`): `belt_drive`, `great_belt` (shafts along Z, on at +Z), `line_belt` and `storey_belt` (upright, shafts along X). The far pulley turns with the shaft that drives (sign "drive"), the red one with the driven shaft ("Turn"), the leather with the driving one, so one sees it slip: the red wheel lags and brown smoke comes ("slips"). Its opening shifts it by a fork from the red fixed pulley to the black loose one. "slipping_belt" makes it sag and flap; broken it is no wreck, it lies on the floor ("thrown").
- **The way of the smoke** (`SteamProps.Draught.cs`, `Furnace`, `Chimney`): a kind of pipe can have shapes of its own (`PipeLook.Meshes`), so the flue is a square brick duct. A shaft can have stands (`PipeLook.Stands`): a bearing on the floor under every second piece, and a case of gears where it turns a corner or another joins it. One reads a fire from afar by its chimney: `SteamModel.SmokeTone` is a light haze at 0.1, grey at 0.3, dark at 0.6, black at 1. Near by one reads it at the grate: dark red and smoking at the door with too little air, orange when right, pale with too much ("air", 0.5 is right). The slide beside the grate and the plate at the foot of the chimney stand as far open as the damper is.
- **`steamsheet.tscn -- --works`** is a plant that really runs on networks, with everything no level has yet. Try new models there: it shows whether they meet their pipes.
- **The slide engine** (`SteamProps.Slide.cs`): `slide_engine` 3×2×1, steam at −X below, exhaust up at the first cell, shaft from the MIDDLE cell towards +Z. A wheel stands across its shaft, so an engine that is long along X gives its shaft at the side. The wheel (1.84 m) runs in a pit that is only hidden by the floor: solid ground, no room beneath.
- **Where power leaves** (`SteamProps.Out.cs`): `power_shaft` 1×2×1 (shaft at −X, half a metre), `power_belt` 2×3×2 (shaft at −X in the FRONT row, wall at the back), `power_line` 2×2×1 (wire in the first cell). The plant sells turning and electricity, never steam, and who uses it is never shown. A dial with two hands: red is wanted (the node's `Opening`), black delivered (`LastCycles`), both of `MaxCycles`. The sign "mark" (1 to 6, set by the game through `SteamView.SignsOf`) hangs up a painted sign with a colour and a shape; `MarkTone` gives the colour for cards. `PowerPole` and `Wires` carry the line on.
- **Around the feed water** (`SteamProps.Feed.cs`): the meter's hand of `town_main` goes round, the thermometer of `exhaust_heater` shows how warm its water is.
- **Around a level** (`SteamScenery.cs`): what is only looked at, never in the simulation. `Washhouse(west, east, north, south)` puts a street of setts, two rows of houses, a coal wagon and a drying ground around that rectangle; all moves with these four numbers. Only the north and west sides are high, since the camera looks from the south. The setts lie 6 mm over the map's own floor and leave the rectangle free.
- **Pictures** wait until the graphics card is ready: on a busy machine the first second after a start is black.
- **Per game:** a modular kit on the 1 m grid, bought or modelled in Blender. Generated 3D models can fill gaps but need cleanup.
- **Consistency:** one shared shader and colour palette per game makes mixed sources look like one world.
- **Audio:** ElevenLabs for voices and effects, Epidemic Sound for music.

## 13. Saving

- One compressed binary file per world: chunks, entities, simulation state, clock.
- Materials and entity types are stored by name, so saves survive tables being reordered or extended.
- A version number in the header, with upgrade code when the format changes. Version 4 adds named state blocks that anything attached to the world can register (`World.AttachState`); version 5 gives each block a layout version of its own and stores the ambient temperature in 1/32 °C. All earlier versions load.
- The same format serves hand-built levels; the in-game debug editor is the first level editor.

**Saving because something happened** (a checkpoint when somebody is caught, an autosave when a turn begins). One rule for all games: do not save in the handler, ask for the next save point there.

```csharp
sim.Npcs.TargetSpotted += (_, _) => sim.AtSavePoint(() => WorldSerializer.Save(sim.World, file));
```

`Simulation.AtSavePoint` does it as soon as the step under way is over (at once if none is), and a game saved there goes on exactly. With several steps in a frame it comes after its own step, not after all of them; in turn-based mode likewise after the step in which the turn began, or at the end of the `EndTurn` that the game called itself. If the game itself does something between two steps (sets off an explosion, raises a stimulus, resets an NPC, changes a stat, builds a level), its handlers run before that call is over: what they ask for is done as the next step begins. For that, every place of the engine that raises an event, or calls the game's code in the middle of its own work, stands inside `World.Telling()` (or `World.As`); a new event has to as well, and `SavePointHandlerTests` listens to every public event there is. Functions of the game that only answer a question (a price, a condition, who may unlock) are no place to save from.

- Several are done in the order they were asked for. What they ask for themselves comes at the same save point, up to `MaxChainedSavePoints` (100) times; the rest is dropped and `Step` throws.
- One that throws keeps nobody else from their turn; whoever called `Step` gets it afterwards, also after a step that failed itself.
- They may load a file, but not call `Step`. Whatever the game before the load had asked for is void.
- What waits is the game's code and is not saved.

A file written directly in a handler loads and is sound, and news not yet told is in it as the single sections say. But it holds a step that has begun, and **the rest of that step is not made up for**: agents and NPCs that had not had their turn in it, the clock's tick, systems that had not run, except those of `AfterWorld`. (Only a file written while noises are made or heard has the rest of its step made up for as a whole, section 10.) The game goes on well from it, but not the same.

## 14. Technology and layout

- Godot 4.8, .NET edition; C# throughout.
- Target: macOS first, shipped as a standalone app, Steam later.

```
Sim/          shared foundation, plain C# library
SnowDay/      rules of game B, plain C# library on top of Sim (level, day cycle, economy, test bot)
Heist/        rules of a museum heist, the second game: verbs, guards, alarm, bots
Opera/        rules of a haunted opera house, the third game: the forecast of what is seen, the evening, It, bots
Levels/       levels as text and scenarios as JSON, among them the heist's and the opera's
Sim.Tests/    unit tests for the foundation and for game rules
Sim.Bench/    benchmark of the foundation at 128 × 128 × 32 (`dotnet run -c Release --project Sim.Bench`)
              (what drawing costs: `godot-mono --path Game cutbench.tscn -- --height=64 [--free]`, a full level with a moving cut)
Game/         Godot project: presentation. start.tscn lists all games (the main scene), snow.tscn is game B, sandbox.tscn the foundation sandbox, heist.tscn the heist, tomb.tscn the tomb, opera.tscn the opera
DESIGN.md     this document
```

Debug builds are optimised as well (`Directory.Build.props`): whoever starts the game from a shell or the editor plays a Debug build, and unoptimised code takes two to six times as long, fire, smoke and searches most of all. To step through code with a debugger, build with `-p:Optimize=false`. Asserts and `#if DEBUG` stay as they are.

Each game keeps its rules in its own plain C# library next to `Sim/`, so they can be tested and played by a bot without the engine. `Game/` only shows state and passes on input.

Run the game with `godot-mono --path Game`, the sandbox with `godot-mono --path Game sandbox.tscn`, the tests with `dotnet test` in `Sim.Tests/`.

## 15. Milestones

Each milestone ends in something that runs.

1. **World sandbox** — done. Chunked grid, mesher, camera with cutaway, click-to-edit, save and load.
2. **Party** — done. Thin walls and floors, smooth fill surfaces, free camera, a party of three with click-to-move pathfinding across floors and stairs, cutaway that follows the leader.
3. **Materials** — partly done. Snow and sand fall, pile up and slide; water falls and levels; snowfall; indoor walls drop to knee height around the party. Gas and temperature are still to come.
4. **Game B prototype** — first loop done. Two fixed levels, the first a house with garden path, gate, pavement and bus stop. Each morning Dad digs from the front door to the bus stop before the 08:00 bus; every scoop costs energy, resting indoors restores it, missing the bus means waiting for a later one (every 20 minutes) and losing wages, upkeep is charged daily, and money buys a bigger shovel or thermos. Overnight the old snow sags, new snow falls and the plough banks up the pavement. A test bot plays a full week in the unit tests. Gadgets (salt, snow blower, boots) and paid jobs for a neighbour and the post office add choices; the job board (`SnowDay/Jobs.cs`) knows nothing about snow, so that it can move to a shared library. Days follow a week (`SnowDay/Calendar.cs`): no bus on weekends, blizzards that snow all morning, thaw days with sinking but heavy snow (the engine's thaw at a slower rate, with snow that seeps away instead of leaving water), and a forecast the evening before. Levels are objects without state (`SnowLevel`: house, streets with their plough times, clients); after two weeks the family moves from the small house to the corner house, taking money and tools along. There the long front drive leaves time for a job, while the short side gate opens onto a street that is ploughed only at 07:20. The neighbours are NPCs (`SnowDay/Neighbours.cs`): without an offer open they dig their own path, on working days they stop waiting for a promise at 07:20, and once the way is free they go for a stroll; in a blizzard they stay in; they greet Dad once a day. Still to come: jobs after work, sound.
5. **Stealth and turns** — sight, sound, light, guard behaviour, the mode switch. Enables A and C.
6. **Building and networks** — placing machines and face entities, pipe graph. Enables D and E. The pipe graph is built (section 6); placing things as a player and drawing them are not.

## 16. Decisions

Taken on 2026-12-24:

- **Engine:** Godot 4.8 with C#.
- **Party:** more than one character. Click to move; as a group in real time, individually in turn-based mode.
- **Camera:** free orbit, not fixed 90° steps.
- **First game:** B, snow shovelling.
- **Cell size:** 1 m. Coarseness is solved visually by blending neighbouring cells, not by a finer grid.
- **Walls:** thin, on cell faces, drawn thick. They do not occupy a cell.
- **Look:** the block structure should disappear as far as possible; one look per game on top of that.
- **Scale:** up to 128 × 128 × 32 cells.
- **Working mode:** the foundation is built by AI; the human directs and playtests. No investment in hand-authoring tools beyond the debug editor.

Taken on 2026-12-25:

- **Height:** every game makes real use of it, not only the steam plant. A level says what its height is for, so that going up or down is a decision in play and not scenery. What there is for it: floors, stairs, ladders, gratings, crawling and work places at a height (sections 4, 9 and 30), and a building cut open upright to look into it.

## 17. Open questions

1. **Occluding walls.** Indoors, the thin walls of the building the leader is in drop to knee height (key V switches back to full walls); other buildings and fences keep their walls. Open point: whether only the walls facing the camera should drop.
2. **Characters blocking each other.** Decided: in turn-based mode one character per cell; in real time allies hold back for each other for a moment and then pass (section 23).
3. **Level content.** Decided: fixed levels, written as scripts (`SnowDay/SnowLevel.cs`).
4. **Game B balance.** Tuned with the bot: day 1 reaches the bus around 07:30; without upgrades most of days 4–7 are late, with them there is always at least 20 minutes to spare. The `SnowBalance` tests print and check the curve. Open point: how much slower a human is than the bot, to be found by playtesting.

## 18. The order of a tick, and named zones

**One tick** (`Simulation.Step`) always runs in this order, which replays depend on:

1. The tick number advances.
2. Systems in `BeforeAgents`.
3. Agents, in order of id, which is the order they were added: movement, then work.
4. NPCs.
5. Systems in `AfterAgents`.
6. On a world step only (every sixth tick of advancing time): weather, thaw, networks, liquid sources (section 32), materials, air; then systems in `AfterWorld`.
7. What was asked for with `AtSavePoint` (section 13). The step is over by then.

A *system* is anything added with `Simulation.AddSystem(name, phase, order, run)`: a subsystem of the engine or a game's own rules. Within a phase systems run by ascending order number, and in the order they were added where numbers are equal. Systems the engine brings along that come into being only when needed (the structure system, section 19) stand before all added ones of the same phase and number, so their place does not depend on when they were created. This is the one place to hook into the step; new subsystems do not add their own call to `Step`. Systems are not saved: whoever adds one adds it again when the simulation is created, in the same order.

**One clock.** `Simulation.Time` is simulated time in ticks: every tick in real time; in turn-based mode the ticks during which somebody acts, and the time the world settles between two rounds. It never runs while a player thinks, and it is saved. Each system is given its share as `StepInfo.Elapsed`: 1 on an ordinary tick, 0 while a player thinks, 6 for each world step of settling (and always 6 in `AfterWorld`). A system that counts time adds up `Elapsed` and nothing else, so that ten seconds mean the same to an effect, a timer and a collapse.

**Between rounds** the world settles for `RoundSettleSteps` world steps at once. Each is steps 2, 5 and 6 above, without a new tick number, agents or NPCs. A system may not call `Step`; a turn it ends ends when its phase is over.

**Zones** (`World.Zones`) are the named regions of a world: one or more boxes of cells, with tags and free extra data. The engine attaches no meaning to them; levels define them, and games, triggers and AI refer to them by name. `Zone` is the only type for named regions. They are saved with the world (section 21).

## 19. Destruction, construction and structural support

`StructureSim` (`Sim/Structure/`), reached as `Simulation.Structure` and created on first use. It supersedes the sentences on destruction in sections 5 and 1 ("no collapse"): there is a simple collapse rule now, off unless a world turns it on. Nothing in it knows about any game.

A **piece** (`Piece`) is the block or half block of a cell, or the thin wall or floor on one of its three low faces. Every call takes a piece.

**Damage.** `Damage(piece, amount, kind)` with the kinds blunt, dig, blast and heat. A material says how much of each kind gets through, in percent (`MaterialDef.Vulnerability`; default 100, 100, 100 and 0 for heat); what counts is `amount × percent / 100`, rounded down. It adds up on the piece until its hit points are reached: `MaterialDef.HitPoints` for a full block, half for a half block, a quarter for a thin wall or floor, rounded up. Partial damage is kept per piece, sparsely, and saved; `Repair` takes it off again. Events: `Damaged`, `Broken` (with cause: damage, collapse or forced, and what debris went where). `Break(piece)` is the script's way to break something outright.

**What may break is the designer's choice.** A material without hit points (the default for a new material) cannot be damaged, nor one with `Destructible = false`. `Protect(cell)` marks single cells: their block and the walls and floors on all their sides take no damage, do not collapse, hold up their neighbours like firm ground, and are refused by the construction calls unless told otherwise. The marks are saved.

**Debris** is exact. `MaterialDef.Debris` names a fill material or a gas and an amount per full block (default 255, one cell full); a half block leaves half, a thin wall or floor a quarter, rounded down. It is put into the cell of the piece and, where that is full, up to three cells above; what finds no room is counted (`DebrisLost`), so `DebrisPlaced + DebrisLost` is always the sum of what the rule yields. In the default table stone and brick leave `rubble`, a new granular fill that the material simulation moves and a shovel digs like snow; wood, roof and glass leave nothing.

**Explosions.** `Explode(centre, radius, power)` deals blast damage `power × (radius − d) / radius` to every piece it reaches, `d` being the distance of the piece's middle in sixteenths of a cell. It spreads through open cells inside the sphere, outwards only, and is stopped by full blocks, thin walls and floors and the underside of half blocks, which take the damage and shield what is behind them. A wall shields a room; an opening lets the blast in, and it fans out again behind it. On request it lists the open cells it reached with the strength there, for a game to hurt who stands in them. An explosion asked for while another one is dealing its damage (from a handler of `Broken` or `Damaged`: a barrel that breaks in a blast) is not set off inside the first: it joins a queue and goes off at the start of the next structure step, in the order asked, at most `MaxExplosionsPerStep` (4) a step, the rest waiting. What those ask for in turn waits for the step after, even with room left, so a chain of barrels runs one link a step with no bookkeeping in the game; `QueueExplosion` asks for the same directly. The queue and the cap are saved (layout 2 of the block; layout 1 still loads), and a chain saved in the middle continues exactly. An explosion leaves the queue only as it goes off, so a file saved from inside an event holds the others of that step, which go off in the first step after loading, and a handler that throws does not lose them. If a handler loads a file, the explosion, collapse or building under way stops there and does not touch the loaded world. A waiting explosion reports through `Exploded`, and `Idle` is false while any waits.

**Construction.** `Place(piece, material, shape, flags)` and `Remove(piece, flags)` are the one path for builder games and level scripts. `CanPlace` answers with the first reason against: not a solid material, a shape a face cannot have, outside `Bounds`, occupied, protected, an agent in the way (a block where somebody's feet or head are, a thin floor through somebody's middle), an entity in the way (in the cell of a block, or in the opening a wall would close), fill in the cell of a block, or — where support is on — nothing to hold the piece up. Flags skip single checks (`Force` for scripts skips all but the entity check); a full block built over fill wipes it out and counts it (`FillDestroyed`). `Remove` takes a piece away whole, without debris, and is refused while somebody stands on it. Events: `Placed`, `Removed`.

**Blueprints** are data only: `Plan(piece, material, …)` records what is to be built and how many units of material it needs (default 255 a block, 127 a half block, 63 a face), `Contribute(id, amount)` brings material and returns how much was taken, `Cancel(id)` returns what was brought. When nothing is missing the piece is placed through `Place`; if that is refused for the moment (somebody in the way, fill, no support) the blueprint says why and is tried again every step. `StructureSim` itself has nobody work on blueprints: any game rule calls `Contribute`, and the plans of section 30 put people to work on them.

**Support** is optional per world (`Enabled`, off by default) and deliberately simple.

- Pieces that share a surface or an edge are connected.
- A piece *rests on* what is straight under it and carries it: a block or a thin floor on the full block below or on the thin walls around the cell below; a block also on the thin floor in its own cell; a thin wall on the wall below it and on the full blocks and thin floors its lower edge stands on. A half block reaches only half way up its cell, so nothing in the cell above touches it.
- Going from a piece to one it rests on costs nothing; going to any other connected piece costs 1.
- *Firm* are pieces of a material with `Span` 0 (the default; stone and grass), pieces of protected cells, and everything at or below `GroundY` if a world sets it.
- The *distance* of a piece is the cheapest way from it to something firm. It is supported if that is no more than its material's `Span` (wood and roof 6, brick 4, glass 2).

So a column or wall carries any height, a beam reaches `Span` cells out from its column, a beam between two columns can be `2 × Span` long, a floor lying on walls spans a cell more on each side, and what is cut off from firm ground falls whatever it is made of. Only the piece's own span counts, not that of the pieces on the way: there are no loads and no stresses. This was chosen over a rule with weights because it can be explained in a sentence, shown to a player (`SupportDistance`), and checked locally.

A piece that has lost its support is *unstable* (`Unstable` event, for creaks and dust) and falls `CollapseDelay` steps later (default 5, half a second) unless support is restored in time (`Steadied`). At most `MaxCollapsesPerStep` pieces fall per step (default 24), the longest overdue first and then from the bottom up, each leaving its debris like any broken piece.

**Cost.** Nothing is stored per piece, and nothing is looked at until a piece is placed, removed or broken through `StructureSim` (or handed to `Recheck` after a direct edit of the world). Then one pass per step finds the pieces that could have depended on the edited places, everything those can reach within the largest span in use, and from the firm pieces among them the distance of each. Its size depends on the spans and the building around the edit, not on the world. Building a level with the world's own setters, snow falling and water flowing are no edits: a step then is two comparisons. Turning support on checks nothing by itself; pieces a designer left floating stay until something nearby changes, so give them a rigid material or protect them.

Measured at 128 × 128 × 32 (`Sim.Bench`, release build): a step with nothing edited 2 ns and no allocation; a hit on a block 0.2 µs; the pass after one broken wall piece in a three-storey house 0.25 ms (1 700 pieces looked at); 50 pieces of a deck falling 2.4 ms in all, worst step 1 ms; a roof of 144 pieces 0.8 ms in all; an explosion of radius 8 in a house 2 ms, and the 178 pieces that come down after it 2.8 ms over 14 steps. The tests hold these to a count of pieces examined, which is the same on every machine.

**In the step.** The structure is a system of the tick (section 18): `structure`, in `AfterWorld`, order 0. Collapses therefore happen on the world's clock, ten times a second, after snow, water and gas have moved, and in turn-based mode never while the player thinks. Debris starts moving on the next world step. Damage, explosions and construction act at once, when called.

**What the rest of the engine sees.** Every change goes through `World.SetSolid`, `SetFace` and `SetFill`, so the chunk is marked dirty for structure, fill starts to flow through the hole, heat and gas wake, lights and the sky cover refresh, and pipes are crushed by a block as before. Navigation keeps no cache and reads the cells, so a route through a broken wall exists at once.

**Entities never float.** Whenever a piece is broken or removed (with support on or off), the entities on and around it are looked at there and then. One mounted on a side of a face (lamp, switch) needs the wall or floor on that face or a full block behind it. One in an opening (door, window, hatch) needs a frame: any piece touching one of its faces; for doors and windows what lies under the lower edge does not count, so a door does not stay standing on its sill. One in cells (chest, item) needs something under one of its lowest cells: a full block, a half block or thin floor in the cell, or another blocking entity; fill does not carry it. What has lost its hold is removed through the entity store if it was mounted and cannot be carried (so its light goes out and orders for it end), dropped as an item if it can, and otherwise comes down at once to the first place that carries it; what lay on it follows; what falls out of the world is removed. `EntityUnseated` tells the game. `SettleEntities(cell)` does the same after a direct edit of the world. What one climbs on (section 9) holds by its like as well: a free ladder stands on the piece below, a piece on a wall may bridge a gap in the wall or hang on the side of a machine, steep stairs lean on the floor at their head or foot, all in a row. Without the last thing that held them all of them go.

**Saving.** The block `structure` (layout version 2), in the validating form: settings (`Enabled`, delay, budget, ground level), the step counter, the counters, protected cells as bit sets per chunk, damage by piece with material *by name*, the checks and collapses still to come, and blueprints. Preparing reads and checks everything (lengths, order, ranges, references to its material list, blueprint states) and a bad block fails the load with nothing changed; committing cannot fail. Damage on a material that has since been made weaker is cut down so that no piece loads broken. A save taken at any point of a collapse continues byte for byte.

**A file brings the system back.** `Simulation.Structure` is created on first use, but a loader does not have to mention it: when a file holding the `structure` block is loaded into a simulation that has no structure yet, the simulation creates it during the load and it takes the block; a simulation made on a world that was loaded before finds the block waiting and does the same in its constructor. Either way the run continues exactly, in mid-collapse too. A file without the block creates nothing. The block is checked before the world is touched even while no structure exists, so a damaged one fails the load with nothing changed; only a world loaded with no simulation at all cannot check it, and making a simulation on it then throws. This is a small general list inside the simulation (`Sim/Simulation.OnDemand.cs`: state key, "does it exist", "create it", "check a block") for engine systems that exist only on demand.

**Its place in the step does not depend on when it was created.** Engine systems do not take a number in the sequence of `AddSystem`: within a phase and an order number they run before every system a game added, among themselves by a fixed rank (structure: `AfterWorld`, order 0, rank 0). So a game's system at `AfterWorld` order 0 runs after the structure whether the game added it before or after first using the structure, and whether the structure came from the game or from a load. A game that wants to run before it uses a lower order number.

**Turn-based mode.** The structure steps after every world step, so while the player thinks nothing is examined and nothing falls; a collapse goes on while somebody acts and while the world settles between two rounds, like snow and water, and continues exactly across a save taken between rounds.

**Cost of a very large collapse.** Collapses are capped per step, the search is not: every pass looks at all pieces that are due or could lean on an edited place. In the reviewer's measurement a building of 5,400 pieces cut all round its base falls in 227 steps at 3.1 ms mean and 36 ms worst per step (Release), which is more than one 60 Hz frame for the worst step. The worst step is the pass that first finds the whole building without support; the mean comes from every later pass walking all pieces still due while only `MaxCollapsesPerStep` of them fall. Spreading a pass over steps would change at which step a piece is found unstable and needs a saved cursor, so it is left as the next thing to do here rather than done in passing; until then a game with buildings of that size raises `MaxCollapsesPerStep` (fewer, heavier passes) or keeps spans short.

Not yet: heat damage dealt by the thermal simulation itself (a game calls `Damage` with `Heat`); damaged variants of a material (cracked brick); blasts moving fill or being stopped by shut doors; agents and entities being carried down by a collapse (agents are left where they stood and re-plan; what a blast or falling debris does to people is told, see section 27); fill resting on a collapsing piece is not counted as load; a cap on the size of one support pass (collapses are capped, the search is not); work orders that carry material to blueprints.

## 20. Rules toolkit

`Sim/Rules/` holds the bookkeeping every game would otherwise write for itself: numbers with modifiers, timed conditions, and chance. It knows no game. A game makes one `RulesKit` and describes its own rules as data on it.

**Wiring.** `new RulesKit(simulation, seed)` adds the kit as a system (section 18) in `AfterAgents` with order 50, so that it has run before scenario logic at 100, and attaches one state block, `"rules"`, to the world. Each time it runs it advances by `StepInfo.Elapsed`, so the rules clock is the simulation's own time (`kit.Ticks` equals `Simulation.Time`): one tick on an ordinary tick, nothing while a player thinks, a whole world step while the world settles between rounds. Ten seconds mean the same to an effect as to scenario logic. `Simulation.cs` is not touched. A game with a clock of its own (the snow game counts game minutes) makes the kit with just the world and calls `Advance(ticks)`. Within a tick, effects go first (pulses, then expiries, in the order the effects were applied), then pool rates (in the order the stats were defined).

**Events come after the change.** No handler runs in the middle of anything. Every operation puts all of its state in place and notes what happened; the notes are delivered, oldest first, when the outermost operation is complete — for the clock, when the tick is complete; `kit.Batch(...)` makes several changes one operation. This holds for the events of decks too. A handler therefore always finds a consistent kit: it may save, load, apply and remove effects, define and remove stats. What it causes is delivered after what was already noted, and an effect it applies is first counted in the next tick or turn. The numbers an event carries are those of the moment it happened; the stat itself may have moved on, or be gone. Events noted but not yet delivered are state and are **saved**: a save made in the handler of the first of two deaths still holds the second, and after loading it is delivered at the start of the next operation or tick (never inside the load), so N + M holds there too. If a handler loads a file, nothing more is delivered from before, a running `Advance` ends, and the kit is exactly the file. If a handler throws, the kit is unharmed and the events not yet delivered come with the next operation. Handlers that set each other off without end are stopped with an `InvalidOperationException` after 64 waves (`RulesKit.MaxCascade`) or 100 000 events caused by handlers (`MaxCascadeEvents`; the events of the operation itself, however many, do not count); the state stays sound. The kit throws here where scenario logic drops and counts, because the kit's handlers are code and scenario rules are data: a programmer's endless loop should be loud, while a level author's mistake should not end the game. Time that a rule or listener lets pass (`Clock.Advance`, `JumpTo` in an action) is time's doing: such a wait fires every timer on its way, however many. But a rule on a timer that lets time pass in which that timer comes due again would never end. So what the events of such a wait set off by waiting again all draws on one allowance of `MaxEventsPerStep`, that of the outside event it began with, and may nest at most `MaxTimeDepth` (2) deep; a wait beyond that does not pass any time, and is counted and named (once per wait, not per timer).

**Numbers.** Everything is a whole number of thousandths (`Fixed.One` = 1000 = one point = the factor 1). No floating point, so results and saves are identical everywhere. Products round down. A game that wants plain whole numbers can simply use them; only factors (`Multiply`, `Increase`) and rates per second assume thousandths.

**Owners.** A `RuleOwner` is a kind and an id: the game itself, an agent, an entity, or a custom number (`RuleOwner.Of(agent)`, `RuleOwner.Of(entity)`).

**Stats** (`kit.Stats`) are named numbers on an owner.

- An *attribute* (`Define`) has a base and a `Value`. Skills, speeds and **costs** are attributes: "scoop cost" is a stat that actions read and `TrySpend(pool, cost)` pays, so a condition that makes work dearer is a modifier on the cost.
- A *pool* (`DefinePool`) has in addition a `Current` content between a floor and its `Value`, which is its capacity, and a rate per second. Energy, health, heat, money and an alert meter are pools.
- **Modifiers** have a source name and are applied in a fixed order, whatever order they were added in: (1) `Set` replaces the base, the highest priority counting and the newest among equals; (2) every `Add` is summed; (3) every `Increase` is summed and applied once (+50 % and +20 % is ×1.7); (4) each `Multiply` in turn, oldest first (×0.5 and ×0.5 is ×0.25); (5) `AtMost`, then `AtLeast`; (6) the stat's own hard minimum and maximum. A pool's rate is worked out the same way from its base rate.
- **Rates that are switched, not stacked.** Two conditions that each restore a pool at their own speed (resting, catching breath) each `Set` the rate with a priority. Only one `Set` counts, so they never add up; the better one wins while both apply. Things meant to stack use `Add`.
- **When a capacity changes**, the pool's own rule says what happens to the content: `Keep` (default; it stays, and is cut only if it no longer fits), `Shift` (it moves by as much as the capacity did) or `Scale` (it keeps its share).
- Rates are paid out once per tick with the remainder carried, so 1 point a second is exactly 60 points a minute. Nothing builds up against a limit.
- Events: `Changed`, `ValueChanged`, `Depleted` (came down to the floor), `Restored` (left it again), `Filled` (rose to capacity), `ThresholdCrossed` (level, rising or falling; rising means reaching the level). `Explain(stat)` lists base and modifiers with the running result, for a UI.

**Effects** (`kit.Effects`) are named, timed conditions on an owner, defined as data (`EffectDef`): a duration, a stacking rule (`Refresh`, `Stack` up to a maximum, `Ignore`), modifiers on the owner's stats for as long as it lasts, and optionally a period at which it pulses and changes a pool (damage or healing over time, per stack). `ApplyModifier` is the short form for one modifier with a duration.

- A duration in **seconds** runs on the rules clock: every tick in real time; in turn-based mode the ticks during which somebody acts and the second the world settles between rounds, but never thinking time.
- A duration in **turns** counts the owner's turns: an agent's effect when that agent's turn ends, anything else's when a round ends. "Two turns" applied during a turn lasts through the end of that turn and the next. In real time there are no turns, so `TurnTicks` ticks (120, two seconds, by default) stand for one.
- On a tick or turn where both fall due, the pulse comes before the expiry.
- Events: `Applied` (new, refreshed, stacked), `Expired` (timed out, removed), `Ticked`.

**Chance** (`kit.Chance`).

- **Streams.** `Stream("loot")` is a random source of its own, started from the kit's seed and its name, so a roll added in one system never shifts another. Unbiased bounded numbers, ranges, a chance of n in m, shuffling.
- **Dice.** `Dice.Parse("2d6+3")`, `d20`, `4d6kh3`, `1d8-1d4+2`; a roll lists every die and which were dropped.
- **Weighted tables** (`WeightedTable<T>`) are game data and not saved.
- **Decks and bags** (`CreateDeck`) hold *pieces* (`DeckPiece`; `Piece` is the structural piece of section 19): an id, a kind, a value and named whole-number properties, with no meaning attached. Three piles: draw, held, discard. Drawing is without replacement, from the top (a deck) or at random (a bag). A bag has no order: pieces added or returned simply go in, and only an explicit `Place.Top` makes a piece the one known to come next; pieces can be added, removed, discarded, returned on top, at the bottom or at random, and the discards shuffled back in, by hand or automatically when the draw pile runs out. `Peek(n)` shows what comes next; in a bag that decides it.
- **Checks.** `kit.Check(owner, "skill").Against(difficulty).With("source", amount).Draw(bag).Resolve()` adds skill, modifiers and a drawn piece's value (or a dice roll) and compares with the difficulty. The result holds the whole working: how the skill's value came about, each modifier and its source, the piece or dice, total and margin. A piece with the property `"check"` decides alone (above 0 passes, below 0 fails). The drawn piece stays held; discarding or returning it is the game's decision.

**Saving.** One block holds everything: clock, seed, stats with thresholds and modifiers, effect definitions and effects in place, every stream's state, every deck pile in order, and the events still waiting to be delivered (with what they are about, even if that is gone by then). Definitions are saved by value, so the block needs no catalog and is checked completely before anything is touched: counts against the block's size, enum values, ranges, ids, names, that every pool's content fits, and that every modifier of an effect matches an effect in place. A damaged block fails the load and changes nothing; committing cannot fail. Every load of the world first empties the kit (on `World.Reloaded`); the file's block, if it has one, then fills it. Stats, streams and decks a game already holds stay valid where the save has the same owner and name (others are marked as gone and hold nothing); effect instances and pieces are new objects. After loading a file **without** a rules block the kit is as newly made — clock at 0, streams starting over from the seed — and the game defines its stats, effects and decks again as for a new game. A game defines its effects at every start; defining the same definition again is accepted, a changed one needs `Redefine`, which updates effects in place.

**Tested** (`Sim.Tests/Rules*Tests.cs`): the order of application under every order of adding; exact rates; N steps, save, load, M steps equal to N + M byte for byte, saved mid-effect and mid-deck; every truncation and every flipped byte of a block; a save from inside every kind of event handler; random play with handlers that interfere, saved at random moments; bags over thousands of seeds; the kit's clock against `Simulation.Time` over turn-based rounds; stream independence. Without touching the games: the snow game's energy per scoop, thermos, wet snow, boots and two ways of resting; a heist alert meter with thresholds, decay and lockdown; an investigation skill test with a token bag and a two-turn penalty.

**Cost:** 10 000 pools that all change every tick, a fifth of them modified, plus 500 pulsing effects: about 1 ms per tick in a debug build, a fraction of that in release, without allocating (the test allows 2 ms). Pools at rest and attributes cost a comparison each.

Not yet: removing an owner's stats and effects by itself when an agent or entity is removed (a game calls `RemoveOwner`, for instance from `EntityStore.Removed`), a duration in turns for an agent id that takes no turns (it waits for ever in turn-based mode), and effects that react during somebody else's turn.

## 21. Levels as text

A level is a text file (`Levels/*.level`), read by `LevelReader` into a `Level` and written by `LevelWriter` (`Sim/Levels/`). It replaces writing levels as C# for anything that is data. `Levels/` holds the demo world, both snow levels and the heist's museum; tests check that each loads into exactly the world the C# code builds, cell for cell.

**Why a format of its own and not JSON.** The bulk of a level is a picture: which cell holds what, floor by floor. In JSON that is arrays of quoted strings with no comments, and a thin wall, which lies *between* two cells, has no natural place at all. The format is line-oriented text: one statement per line, `//` comments, and drawn grids for the floors. It diffs line by line, an added window is a one-character change, and a reviewer sees the floor plan.

**What a level holds.** A `Level` is a `World` plus its bounds, a name, free `Settings`, and a list of `Objects`. Zones, markers and routes are in the world (`World.Zones`, `World.Markers`, `World.Routes`). The text describes structure, fill, thin walls and floors, the ambient temperature and materials. Gas, temperatures, heat sources, agents and entities' later state belong to a save, not to a level.

### An example

```level
level 1
name "Guard hut"
size 7 4 6                  // cells along x, y (up), z
origin 0,0,0                // the lowest cell; default 0,0,0
ambient -5                  // °C
set look=night music="low strings"
material frosted kind=solid color=0.7,0.85,0.9   // a material of the level's own

legend
# = solid stone
w = solid wood
s = solid wood slab
f = floor wood              // a thin floor on the bottom face of the cell
r = floor roof
~ = fill snow 120           // fill: material and amount 1..255
- | = wall brick            // a wall takes two symbols: running along x, and between two cells of a row
^ ; = wall frosted
end

box # 0,0,0..6,0,5          // the ground: one symbol into every cell of a box

// The hut, drawn at chest height. Rows are z, columns are x, north (−z) is up.
// Cells sit at odd positions; the characters between and around them are the
// walls on their edges. The gap in the east wall is the doorway.
plan 1 at 1,1
+-+-+-+
|w . .|
+     +
;. . .
+     +
|. . .|
+-+^+-+
end

// One level up there are no openings, so say it in words instead.
wall brick 1,2,1..3,2,3 around
box r 1,3,1..3,3,3          // the roof
stairs wood 5,1,1 s 2       // two half-metre steps, climbing south
fill snow 1 at 4,4          // exact amounts where a drift needs them; '.' leaves a cell alone
 60 120 200
  .  90 255
end

zone hut 1,1,1..3,2,3 tags=indoors,room keeper=@post
zone yard 4,1,1..6,1,5 0,1,0..0,1,5 tags=outdoors plough=440,460
marker post 2,1,2 facing=e shift=night
marker gate 6,1,2
route rounds @post 4,1,2:e @gate 5,1,5:n loop=true wait=4,0,2,6
object door 3,1,2 face=e locked=true key=hut
object lamp 2,2,2 face=up
object guard 2,1,2 facing=e route=@rounds home=@post
object chest 1,1,3 holds=key holds.1.key=hut
```

### Statements

- **Header:** `level 1` (the format version) must be the first line. `size` is required and comes before anything is placed (at most 1024 × 256 × 1024); `origin` moves the lowest cell (ground below zero: `origin 0,-1,0`), and no cell may lie further out than ±2,000,000,000. `ambient` (−1000 to 10000 °C), `name` (free text) and `set key=value …` are optional.
- **`material`** adds a material (`kind=` and `color=` required) or changes one that exists, by name: `material sand repose=90`; a name with blanks goes in quotes wherever it is used. Settable: `color`, `destructible`, `repose`, `wade`, `conductivity`, `drain` (0–255, how fast solid ground takes up liquid lying on it). Phase changes (melting, boiling, soaking) are rules of a game and stay in code; a game that has them passes its own table to the reader (`LevelReadOptions.Materials`). For a floor of bars `grated=true` (solid), for what falls through one `sifts=true` (granular), see section 4.
- **`legend … end`** gives single characters a meaning. A cell symbol says everything about a cell at once: `solid <material> [slab]`, `fill <material> <amount>`, `floor <material>`, in any combination that can exist (no fill in a full block). `.` is always "nothing here"; a blank is always "leave as it is".
- **`layer <y>` … `end`** is a grid of cell symbols, one character per cell, for floors without walls. `layer 1..3` draws the same grid on several levels. `at <x>,<z>` puts its corner somewhere other than the level's.
- **`plan <y>` … `end`** is a grid with the edges drawn in: a level of W × D cells takes 2W+1 by 2D+1 characters. Odd rows hold cells at odd columns and, at even columns, the wall between two cells of the row. Even rows hold, at odd columns, the wall between a cell and the one north of it; the last row is the south side of the last cells. The corners (even row, even column) are decoration; `+` reads well. A wall symbol where a cell belongs, or the other way round, is an error that says so. A window is a wall missing at chest height, a doorway one missing two cells high.
- **`fill <material> <y>` … `end`** is a grid of amounts 0–255 separated by blanks, for snow or water of varying depth.
- **`box`**, **`wall`**, **`stairs`** say in words what would be tedious to draw: `wall <material|none> <box> <sides>` with sides `n e s w up down` or `around` (the outside of the box); `wall none` cuts openings (a material that is itself called none is written `"none"`: a word in quotes is always a name or a value). `wall <material> <box> up` on the highest layer is a roof lying on top of the level. `stairs <material> <foot> <n|e|s|w> <steps>` builds half-metre steps.
- Statements apply in order, each painting over what is there.
- **Cells and boxes** are written `x,y,z` and `x,y,z..x,y,z`. **Sides** are `n` (−z), `e` (+x), `s` (+z), `w` (−x), `up`, `down`. **Directions** (`facing`) are `n e s w` or whole degrees clockwise from north; `Facing.ToRadians` gives the angle agents use.
- **`zone <name> <box> … [tags=a,b] [key=value …]`**, **`marker <name> <cell> [facing=] [key=value …]`**, **`route <name> <point> … [key=value …]`** where a point is `<cell>`, `<cell>:<facing>` or `@<marker>`. Names are unique per kind.
- **`object <type> <cell> [face=<side>] [facing=] [key=value …]`** places something the engine does not interpret. `face` is for things mounted on a wall, floor or ceiling.
- **`trap <name> [setting=…]`**, lines of what it does, an optional `back` with more, and `end`: section 28.3.
- **Data** is `key=value`, values with blanks in double quotes. Inside quotes `\"` and `\\` stand for a quote and a backslash, `\n`, `\r` and `\t` for a line break, a carriage return and a tab; no other control character may appear in a file. A value `@name` (or `@a,@b`) is a reference to a marker, zone, route or an object with that `name=`. Every reference is checked when the file has been read; one that points at nothing is an error at its line and column.
- A grid row cannot be exactly `end`, and `=` and `"` cannot be symbols.

### Errors

Every mistake throws `LevelFormatException` with file, line and column, what was found and what was expected, for example `hut.level(14,11): unknown material 'brik' (materials: stone, grass, wood, …)` or `…(31,3): unknown cell symbol 'x'; the legend has: # . f w`. Positions outside the level, symbols used as the wrong kind, unclosed blocks and quotes, repeated names and keys, and stamps that do not fit are all caught.

### Prefabs

A prefab is a fragment that is stamped into a level, possibly turned. It is defined in the same file (`prefab <name>` … `end prefab`, with its own `size` and any of the statements above) or is a level file of its own, `<name>.level` next to the level or in `prefabs/` (`LevelReadOptions.Prefabs` for other sources).

**`prefab <name> from <prefab>`** begins as another prefab is, size and all, and its lines say only what is different: cells and walls are written over, a zone, marker or route of the same name replaces the one there was, and `without object <type or name> [<cell>]`, `without zone|marker|route <name>` take something out. Once read it is a prefab like any other. It is meant above all for the variants of a room (section 31): a lamp both have is two lamps, one in each. Its traps come along as well; one of them cannot be taken out or written anew.

`stamp <prefab> <cell> [rot=90|180|270] [mirror=x|z] [as=<prefix>] [names=own|shared] [mode=merge|replace]`

- The cell is the lowest corner of where the fragment ends up, after turning. `rot` is clockwise seen from above; `mirror=x` swaps east and west and is applied before the turn.
- Everything turns together: cells, thin walls (a wall on the north side becomes one on the east side, which may belong to a different cell and axis), stairs, zones, markers with their facings, routes, and objects with their `facing` and `face`.
- `as=west` renames what the fragment brings to `west.<name>` and rewrites the references among them, so one prefab can be stamped many times. That includes the `name=` of its objects and of what they hold (`holds.1.name=`): three storeys have `s1.left_door`, `s2.left_door` and `s3.left_door`, and rules speak of them so. An object without a name gets none, except one that a trap of the fragment speaks of by its type. A key of the game's own that names a thing follows if it is written as a reference (`opens=@left_door`). What people read belongs into `label=` or another key, which stays. `names=shared` leaves the names of objects as they are, where one rule is meant for all copies (the lamps of every storey, the two shapes of one room).
- `merge` (default) writes only what the fragment holds; `replace` makes the whole box the fragment, empty cells and missing walls included (a chamber cut into rock). Either way the walls on the fragment's far sides and a roof on its highest layer come with it. Fill that would land inside a full block, or an object whose cells reach out of the fragment and, turned, out of the level, is an error in a file; from code `Stamp` returns how often it happened.
- An object that covers more than one cell (a sofa three cells long, a gate two faces wide) is listed at the lowest corner of what it covers, and still is after a turn: the stamp knows its size if its type is an entity type of the level's world, and such a thing turns with the prefab even without `facing`. Lifts and hoists know their size as well (section 24). Other types the world does not know are taken as one cell. In a mirrored prefab the left and right in `run=` and `open=` of pipes, movers and hoists change places.
- Materials go by name: a prefab read on its own, with a table of its own, arrives as what it was, and is refused if the level lacks one of its materials.
- In code: `Level.Stamp(prefab, at, new LevelTransform(quarterTurns, mirror), mode, prefix, sharedNames)`.
- `room <name> <cell> <variant>=<prefab> <variant>=<prefab> … [rot=] [mirror=] [names=own|shared]` is a place that can be exchanged while playing (section 31): the first variant is stamped with `mode=replace as=<name>`, all are kept in `Level.Rooms`, and `sim.Rooms.Define(level)` makes them known. All are of one size, and rooms are not part of prefabs. `LevelWriter` refuses a level with rooms, whose other variants would be lost; `Write(level.World)` writes it as it is now.

### Objects become things through factories

The reader hands objects over untouched. `Level.Build(factories)` gives each to the factory registered for its type (`LevelObjectFactories.Register`) and returns the ones nobody took. `LevelEntities.Spawn(level)` is the ready-made factory for the entity layer: every object whose type is an entity type is spawned — face-mounted types on the `face` side of their cell (doors and windows in the opening, lamps and switches on the side of the cell they are listed in), others in their cell turned by `facing`; `cut=true` lets a door make its own doorway; `holds=key,coin` fills a container, `holds.1.key=vault` sets state on what is inside; every other key becomes state (`locked=true key=vault`). An object that cannot be placed fails with its type, cell and line, and leaves nothing behind, not even the doorway it cut. A factory may add and remove objects while a level is built. Lifts, platforms and hoists come from `LevelMovers.Register(factories, sim)`: `object mover 6,1,2 name=lift up=5` (section 24, "In a level").

### Zones, markers and routes

They are engine concepts (`Sim/Zones.cs`), siblings of one another: named, unchanging once made, kept in sets ordered by name, with free data. `ZoneSet.At(cell, list)` and `FirstAt(cell, tag)` look only at the zones touching the cell's chunk, so asking for every agent every tick is cheap; a zone touching more than 512 chunks ("the whole map") is not listed chunk by chunk but looked at on every lookup. Whatever can be built can be saved and comes back equal: directions are kept as 0–359, and names are stored as they are, whatever characters they hold. `NamedData` reads the data (`Int`, `Ints`, `Flag`, `Ref`, `Refs`).

**They are saved with the world**, in a state block `places`, for three reasons: a save is then complete without the level file it came from; games that build at run time (D, E) make and change rooms while playing; and a trigger that has fired can remove its zone and stay gone. The block belongs to the world from the moment it is made and is part of every save (a few bytes while there are no places). A file says completely which places there are: its block is checked in the first phase of loading, so one that is cut, too long, damaged or from a newer program fails the load and leaves world and places as they were, and a file without the block (from before it existed) leaves no places at all. A load puts zones, markers and routes in place together and raises their `Changed` events on `World.Loaded`, when every other block of the file is in place too (zones, then markers, then routes, each name that was there or is there now once), so a listener hearing of one zone finds everything else of the file and may even load another; every listener hears every name even if another one throws. Objects and settings are *not* saved: they are read once, when a level is set up, and what they became (entities, NPCs) is saved by its own layer.

Reading a level always makes a new world. Nothing here loads a level into a world a party is already playing in.

### Writing

`LevelWriter.Write(level)` or `Write(world)` gives the one canonical text for a world: header, materials that differ from the standard table, a legend of what is used, then each level from the bottom as a `plan` (if it has walls) or `layer`, cropped to its content, equal neighbouring levels sharing one block. Reading that text and writing it again gives the same characters. A level that was read keeps its author's symbols, so exporting an edited level gives a small diff. With more than 48 kinds of cell (snow of every depth), fill amounts move into `fill` grids. The writer does not reproduce `box`, `wall`, `stairs`, `stamp` or comments: it writes what is there, not how it was said (only a roof on top of the highest layer is written as `wall … up`). `Write(world)` takes the box around everything the world holds, zones, markers and routes included.

What the writer writes, the reader reads. What the format cannot say is refused with an `ArgumentException` naming it: a level beyond the size limits, a place or object outside the level's bounds, a name or key the format cannot write, a material whose kind differs from the reader's table or whose values are out of range. A failed read leaves the material table it was given as it found it.

Cost: a full 128 × 32 × 128 level (eight storeys of rooms, snow everywhere) is about 1 MB of text and reads in well under a second.

### Authoring guide

1. Start from the header and a legend; give every material you use one symbol, lower-case for blocks.
2. Ground with `box`. Draw each storey that has openings as a `plan`; use `plan 1..3` or `wall … around` where storeys repeat, then cut doors and windows with `wall none`.
3. Thin floors and roofs are cell symbols (`f = floor wood`) in a `layer` or `box` one level above the room's feet level plus its height.
4. Count columns in a plan from the legend line of a neighbour: a cell at x is column 2·(x − x0) + 1.
5. Put anything used twice into a prefab and `stamp` it.
6. Name what the game needs — places as markers, areas as zones, paths as routes — and let objects refer to them with `@name` instead of repeating coordinates; coordinates inside free data are not turned when a prefab is.
7. Run the tests; a mistake names its line and column.

## 22. Scenario logic: state, clock, triggers, objectives

The layer between what the simulation reports and what a game's rules make of it (`Sim/Scenario/`, reached as `Simulation.Scenario`, created on first use). It is written so that the rules of a level are **data**: a JSON description that is easy to write and to review, checked as a whole when it is read. Code can build the same objects, and what code built can be written out as the same JSON (`Scenario.ToJson`).

**Where it runs.** The scenario is a system of the step (section 18): `"scenario"` in `AfterAgents`, order 100, so it sees where agents and NPCs stand at the end of the tick; and `"scenario.world"` in `AfterWorld`, order 100, only so that probes see what the world step changed. A third, `"scenario.begin"`, the very first system of `BeforeAgents`, does something only in the first step after a load. It adds nothing else to the step. A game should use `sim.Scenario` before it subscribes to `TurnStarted` and the like, or autosave from `Scenario.EventRaised`: a listener of the simulation's that runs before the scenario's saves before the scenario has heard of the event. (Changes of entities are the exception: the scenario notes them, with who set them off, at the moment they are made, and runs its rules when they are told, or before that if it is handling events anyway.) For the same reason, what a game does to entities or to the time mode in a `World.Loaded` listener is missed by the rules if the game subscribed before it first used `sim.Scenario`: the scenario then still takes it for the load's doing.

**State** (`Scenario.State`): named flags, counters (whole numbers) and texts, plus tags on agents (`"party"`, `"caught"`; `"team:1"` is a tag every agent of team 1 has). A name belongs to one kind. Every change raises an event. The tag `"present"` is built in as well: every agent has it who is in play and not taken out (`Simulation.TakeOut`), so `count(hall)` counts whoever is in the hall, a caught character lying there included, and `count(hall, 'present') == 0` holds when nobody is left on their feet. Taking out and bringing back raise the tag event for it (`"on": { "tag": "present" }`, `event.value` 0 for taken out and 1 for back, the agent as the event's agent), so a rule or a stage looks at its condition again. Coming and going for good do the same, so that both directions agree: `Despawn` of somebody present raises it with 0 (of somebody taken out it raises nothing: that one had lost the tag already), and `Spawn` raises it with 1 — told with the next thing that happens (the next step at the latest) and not from inside `Spawn`, when the game has not yet set the newcomer's team and tags. Between two steps that is the very start of the next step, before anybody moves; a listener that wants to save there uses `AtSavePoint` (section 13). Agents that exist before the game first uses `Simulation.Scenario`, and those a save brings, raise nothing. A game cannot set or remove it: `State.Tag` and `Untag` throw for it as for `"team:N"`, and a rules file or a trigger that tags with it is refused with the place. A save from a game that had a tag of that name of its own still loads: what it said is dropped, listed once in `LoadMismatches`, and the tag follows the simulation from then on; a rule that only reads the name (`tagged('present')`, `count(zone, 'present')`) goes on reading, now with the built-in meaning.

**The clock** (`Scenario.Clock`) is the one scenario time, with two faces:

- *Simulated time* in ticks of 1/60 s. The clock adds up `StepInfo.Elapsed` and nothing else: one per step in real time; **in turn-based mode one per step in which somebody acts, nothing while a player thinks, and the time the world settles between two rounds** (section 18). Unless a game pauses it or lets time pass with `Clock.Advance`, it equals `Simulation.Time`: a timer and the snow agree on how much time has passed, and a deadline depends on what was done, never on how long the decision took.
- *The calendar*: day number and time of day, running off simulated time at a rate the game chooses (`"rate": 48` is 48 clock seconds per second, 0.8 game minutes a second), with a configurable day length. It is kept in sixtieths of a clock second with an exact remainder; no rate drifts.
- `Clock.Advance(ticks)` lets time pass without stepping the simulation and fires everything on the way in order, each at its own moment. `Clock.JumpTo(day, time)` moves only the calendar (the night after the bus has left): what lies between does not happen; schedules that repeat go on at their next time on the calendar, single ones that were passed stop; a new day raises the day event. A target before the present time is refused (`ArgumentException`); what still waited to be told is told first, and if that has carried the calendar past the target — somebody just spawned whose rule lets time pass — the jump does nothing. Both times stop at 2^59 ticks, far beyond any game; a day is at most 10^9 clock seconds, the day number at most a million, a delay, repeat or cooldown at most 2^45 ticks.
- `Clock.Paused` stops it (menus, a shop between days).

**Timers and scheduled events** (`Scenario.Timers`) are one thing. A timer counts simulated time (`"after": "30s"`, `"every": "5s"`); a scheduled event is on the calendar (`"at": "07:30"`). They can be started (over), stopped, paused and resumed, by name. Those due at the same moment fire in order of name. A scheduled event's times follow from the calendar and its definition alone, never from when it last happened to fire:

- `at` alone: once, the next time the clock shows that time. With `daily`: every day at that time.
- `at` + `every`: a run of beats from that time on, every so often, across midnight, without end; with `until`, the run ends at that time and the timer stops.
- `at` + `every` + `daily`: the run starts over at its time each day and lasts until `until`, or without it until the day ends.
- Paused and resumed, or started by hand with a delay, it fires late that once and is back on its times afterwards. Beats that a long step or a jump went past are not made up for (`Timers.Skipped` counts them). A time of day beyond the length of the day never comes.

What a timer *is* comes from the game's definition; a save holds only how far it has run. A save whose timer of the same name was defined differently is noted in `LoadMismatches`, and the definition here stands.

**Zones** are the world's (`World.Zones`, section 18). `Scenario.Zones` notices agents entering and leaving them: each step it looks only at agents whose cell changed (in order of id), and only at zones near the old and the new cell; for one agent leaving comes before entering, each in order of zone name. An agent that has left the simulation (section 23) leaves its zones first of all, as an event with nobody as its agent, so that a rule counting who is left hears of it. It keeps the zones as they were at its last look, with their cells, and compares: a zone that is added, replaced or removed is noticed without anybody moving — also when that happened just before a save or between a load and the first step, because what it last saw is part of the save.

**Probes** (`Scenario.Probes`) are standing questions about the cells of a zone: how many of them are not as they should be? A probe names a zone and a registered cell test; built in are `fill_below` and `fill_at_least` (fill amount, of one material if named, against a limit), `empty` and `solid`. A probe is kept up to date from the world's change notices, cell by cell: asking is free and a step in which nothing in the zone changed looks at nothing. It reports when its count or the number of its cells changes. A probe whose zone does not exist reports nothing and is not fulfilled; it starts over when the zone is there. "Every cell of the neighbour's path has less than 40 snow" is a probe; an objective that follows a probe is a job.

**Entities** (section 7) take part by name: the text in an entity's `"name"` value, or else the name of its type (so `"lamp"` is every lamp nobody named). A state value changing (`"open"`, `"on"`), an entity being put elsewhere (`"placement"`, `"held"` when taken), being removed, and an agent doing something to one (`"used": "toggle"`) are events; an action sets or flips a state value. A lever, a plate, a door and a lamp are wired together in data.

**Events and triggers.** Everything above raises events; a game adds its own with `Scenario.Raise(name, agent, value, text)` — which is how anything the simulation tells a game (spotted, caught, a machine ran dry) gets into its rules. A **trigger** is: *on* a kind of event (optionally one name, optionally only when its value becomes, rises to or falls to something), *if* a condition holds, *do* a list of actions; with `once` / `max`, a `cooldown` in scenario time, a `priority`, and `enabled`.

- *Conditions* are text: `alert >= 3 and not lockdown`, `time < 07:30 and count(bus_stop, 'dad') > 0`, `agents('party', 'caught') == agents('party')`. Values are whole numbers, times of day (`07:30`) and lengths (`30s`) in seconds, texts, flags, counters, the clock (`time day seconds ticks round turn_based`), the event being handled (`event.name event.value event.old event.text agent.id agent.team agent.name`), and functions over zones, tags, timers, triggers, objectives, probes, entities and the gauges of networks (`reading('boiler')`, section 29) (listed on `Condition`). A game registers its own tests and calls them as `name()` or `name('argument')`.
- *Actions*: set a flag, counter or text; add to a counter; start, stop, pause, resume a timer; raise a named event; enable or disable a trigger; set an objective's state or add to its progress; go to the next or a named stage; tag or untag the event's agent; set or toggle an entity's state; win or lose; and `call` an action the game registered by name.
- *Telling the game.* Everything the scenario tells a game — a flag changed, a timer fired, an agent entered a zone, an objective or stage changed, the outcome — is raised from the same queue, in the order things happened and after all state is in place. A handler may do anything: start the timer that just fired, reopen the objective, add rules, remove the zone, save, load. What that causes waits its turn. **Rules run whatever listeners do**: if a listener, a registered action, condition or cell test throws, the other listeners of that event, the trigger's remaining actions and all later triggers and events are still handled, and the first such exception then reaches the caller (of the step, or of the call between steps). A condition that throws counts as not holding. A step, and a span of time passed with `Clock.Advance`, are done whole before the exception comes; what a listener throws about something the simulation tells (a turn starting, an entity changing) is not thrown into the simulation's own telling but comes with the scenario's part of the step.
- *Order.* For one event, triggers run by priority (highest first), then in the order they were added; each sees what the ones before it changed. **Nothing recurses**: whatever an action causes is queued behind the events already waiting, and the queue is emptied at the end of the scenario's part of the step (or at once, when something happens between steps).
- *The limit.* What happens outside the rules — an agent enters a zone, a timer comes due, a turn ends, the game raises an event — is always handled, however much of it comes at once (400 agents appearing in three zones are 1 200 events, and all are told). What rules and listeners set off in turn is limited: one such outside event may cause at most `MaxEventsPerStep` (1 000) further events, all its consequences together. Beyond that they are dropped and counted in `Overflows`, and `LastOverflow` names the trigger (or the listener) that ran over: the one that posted most of what rules listen for, not a bystander whose event happened to be the one too many. This drops where the rules toolkit (section 20) throws, on purpose: its handlers are code, and code that loops is a bug to be found at once; scenario rules are data, and a level author's mistake — two rules that set each other off — should cost one bounded step and leave a name to look at, not end the game.
- *Waits inside waits.* A rule or listener may itself let time pass (`wait`, `until`, `Clock.Advance`, `JumpTo`): a bed rule sleeps until 06:00, and the alarm rule set off at 06:00 lets another half hour pass. What comes due on the way is time's doing and is handled like any outside event, after the wait. The limits, all per outside event: time passed inside what passed time set off may be at most `MaxTimeDepth` (2) deep; all such waits together may meet at most `MaxEventsPerStep` (1 000) events that are heard; and they may pass at most `MaxMomentsPerStep` (100 000) moments, a moment being a point in time at which something comes due, heard or not; a moment in which several timers come due counts once for each of them. (Both limits take 0 for nothing; less than 0 counts as 0.) So a wait that hears nothing is bounded too: a rule that stops its own timer and then waits an hour, for each of an hour's beats, ends after 100 000 moments. What is heard: when a rule waits in one of its actions, the events some rule listens for — a rule that is disabled still listens, so its beats cost — and a level's ticking clock that no rule hears does not shorten a night's sleep (1 800 beats of it are far below the moments allowed), whoever else listens; when a listener of the game waits, a listener to `Triggers.Fired` included, every event. When a limit is reached the time stops between two moments: whatever has fired by then is also told, nothing counts as fired without being told, and the rest of the time does not pass. `Clock.Advance` returns the ticks that really passed, the overflow is counted once in `Overflows`, and `LastOverflow` says who waited and how many of the ticks asked for passed. A `JumpTo` beyond the limit does nothing at all: the calendar stays, no day event. The first wait made about the outside event itself, and time passed at the top, outside any rule, are never cut short and fire everything. Further waits about the same outside event (a second rule on it that waits, or a rule that waits and then raises its own event again, a thousand times) are whole as well as long as there are moments left, and count theirs against the same allowance: a chain of normal length, such as breakfast after the night, is not cut, and one without end stops. **Whoever only listens never changes what happens**: a game with a log, a UI or a replay recorder plays byte for byte like one without. Two kinds of events exist for listeners alone — a timer that comes due inside a wait and that no rule listens for, and entity events while no rule and no condition follows entities. With no listener to `EventRaised` or `Timers.Fired` they are not made at all (the timer still counts as fired). With one they are told to the listeners in their place in the order of things and do nothing else: no rule runs for them, not even one added later in that step, they cost their cause nothing, and the stages are not looked at on their account; what the stages then set off follows from the last event that was more than that. What a listener itself does in answer — raise an event, let time pass — is its doing and counts like anything a game does.

**Objectives** (`Scenario.Objectives`) are named goals with a state — hidden, offered, active, done, failed, withdrawn — required or optional, with progress counted by hand, following a counter, or following a probe. Offered → accepted (active) → done, failed or withdrawn is a job board; an objective keeps its state across days unless it is `daily`, in which case the start of a new day withdraws an open offer and fails an unkept promise. **Stages** (acts) group objectives: entering a stage activates its hidden objectives; it is left when its `advanceWhen` holds, by default when all its required objectives are done; `failWhen`, or a required objective failing, fails it. With `autoResolve` the scenario is lost when a stage fails and won when the last is complete; without stages, by the required objectives. These tests are looked at when something has happened, and the clock moving is something happening: a stage with `advanceWhen` "ticks >= 50" or "time >= 07:30" is left in the step in which that comes true, and one that waits for what no event tells (`count(hall) > 0` after a teleport) with the next step — with or without anybody listening. While the clock stands (paused, or a player of turn-based mode thinking) and nothing happens, they are not looked at. The `if` of a trigger is asked only when its event comes. *Time that passes in a wait* (`Clock.Advance(n)`, a rule that sleeps) is not stepped through: there the tests are looked at only where something comes due — a timer, midnight — and at the end. `Advance(1000)` over "ticks >= 50" leaves the stage at the end (or at the first beat of any running timer after tick 50), and a night slept from 22:00 to 06:00 does not leave a stage that waits for "time >= 23:00" at all, since at 06:00 that is no longer so. What has to happen at a time whatever passes over it is a timer with a rule: `{ "name": "eleven", "at": "23:00", "daily": true }` and a trigger on it with `{ "stage": "night" }`. No wait misses a timer; it fires at 23:00, and if the wait was made by a rule, what the timer sets off is told when that rule has ended. (`JumpTo` is not time passing: timers on the way do not fire, and the tests see only where the calendar lands.) *Stages in a circle* (a rule that goes back to the first when the last is entered) need tests of which only one holds at a time: "day" left at `time >= 22:00` and "night" left at `time >= 06:00` are both true from 22:00 to midnight, each stage is left the moment it is entered, and every step runs into the limit of events for one cause (`Overflows` counts it, `LastOverflow` names it). Write `time >= 22:00 or time < 06:00` for the day and `time >= 06:00 and time < 22:00` for the night, or change stages by two daily timers. *A condition registered by the game* (`RegisterCondition`) that a stage uses is therefore asked with every step in which the clock moves, not only when an event comes: it has to be cheap and to allocate nothing (the built-in ones are; `entity_is(vault_door, open)` finds its entity through an answer kept per name, also when there is none, until an entity comes, goes or is renamed — with two of one name it is the one with the lower id, before and after a save). If it throws, the step is completed and then throws, and so does every following step until the stage is left or the condition mended. `Scenario.Resolve` / `Outcome` hold the result; all of it raises events for a UI.

**Saving.** Rules are definitions, set up again by the game like archetypes; the save block `"scenario"` (version 4; 1 to 3 are still read) holds what changed while playing — clock, state values and tags whole; per timer how far it has run; per trigger enabled, fired and cooldown end; per objective state and progress; the stage; what each probe last reported; where each agent was last seen and the zones as they were then (and a zone removed while an event about it still waited, so that its listeners are told with it); and the events still waiting, with how far the handling of the current one has got — everything by name. So a save made inside a listener or an action (an autosave when the boss dies) continues exactly there after loading: the event is not told a second time (of several listeners to the same C# event, those behind the one that saved do not hear it in the loaded game), the trigger goes on with its next action (a rule's action about several entities with exactly those it had still to do, by id; a registered action is never run twice), the rules still to run do run.

Loading is in the two phases of `World.AttachState`: the whole block is read and checked first and a damaged one fails the load with nothing changed. Every load first takes all run-time state back to its start (on `World.Reloaded`): a file without the block leaves the scenario as freshly set up, whatever was played before; tags have no declared start and are cleared. Putting the block in place cannot fail, runs no code of the game and raises no change events; what happens while a file is put in place (entities appearing, the time mode being restored) sets off no rules. That quiet time ends with `World.Loaded`, when every part of the file is in place: `Scenario.Loaded` is raised then, for a UI to read anew, and from then on everything counts, the first step after the load included. (A file loaded from inside a `Loaded` handler makes `Loaded` come twice for the same world; nothing minds.)

State that belongs to a definition goes to the definition of that name, whether the game set its rules up before the load or sets them up after it, until the first thing that happens: the first step, time passed with `Clock.Advance` or `JumpTo`, or `FinishLoading`. Until then events only wait — those from the save and whatever the game raises in between — and they are handled at the very start of that step, before anybody moves, or before the time passes; so rules that arrive after the load miss nothing, and the first step after a load is a step like any other. What the game itself raises or sets in a `World.Loaded` listener counts. What then matches nothing — a rule the save knows and the game no longer has, or the other way round, or a rule or condition naming a zone the loaded world does not have — is listed in `Scenario.LoadMismatches` and play goes on. Rules read after a load are not refused for naming a zone that was removed in play. A file loaded from inside a handler ends whatever was going on: nothing of it is finished on the loaded game, which is byte for byte the file. Nothing is ever thrown inside `Simulation.Step` by the scenario's own code. N steps, save, load, M steps equals N + M steps byte for byte, in real time and in turns, replays included.

**Cost** (debug build, in the tests, on a machine busy with other work): with 1 000 triggers, 200 zones and 20 agents, a step in which nothing happens takes about 1 µs and allocates nothing; a step in which all 20 agents change cell, cross zones and fire six triggers takes 15 to 35 µs and allocates nothing; reading 1 000 triggers from 190 KiB of JSON takes about 25 ms. The budget the tests hold it to is 0.01 ms and 0.1 ms.

### The data form

One JSON object; every part is optional, comments and trailing commas are allowed. Reading is all or nothing: every name is checked (zones against the world, cell tests, actions and conditions against what is registered, the rest against the file and what the scenario already has), and a `ScenarioDataException` lists every fault with its place, such as `triggers[2] 'dart_trap'.do[1]: unknown counter 'alrt'` or `stages[0] 'way_in'.advanceWhen: unknown name 'gate' … (column 1 of "gate and alert < 3")`. Several files may be read one after another; a later one may refer to what an earlier one defined. Nothing the reader accepts can make a save that does not load: names have 1 to 200 characters of proper text, an entry written twice is an error, conditions nest at most 64 deep and have at most 4 000 characters, and times stay within the clock's limits.

A complete small example — a tomb with a lever-operated gate that falls shut again, a dart trap that re-arms, an optional flooded pit, guards' bells through the night and a dawn deadline:

```json
{
  "clock": { "rate": 60, "day": 1, "time": "23:00" },
  "flags": { "gate_open": false },
  "counters": { "alert": 0, "bells": 0 },
  "probes": [
    { "name": "pit_flooded", "zone": "pit", "test": "fill_at_least", "material": "water", "limit": 200 }
  ],
  "timers": [
    { "name": "dawn", "at": "06:00" },
    { "name": "patrol_bell", "at": "23:30", "every": "00:30", "until": "23:59" },
    { "name": "gate_falls", "after": "20s" }
  ],
  "stages": [
    { "name": "way_in", "title": "Through the gate" },
    { "name": "way_out", "title": "Out with the idol", "failWhen": "alert >= 3" }
  ],
  "objectives": [
    { "name": "open_gate", "title": "Find a way through the gate", "stage": "way_in" },
    { "name": "take_idol", "title": "Take the idol", "stage": "way_out" },
    { "name": "flood_pit", "title": "Flood the pit to swim across", "stage": "way_out", "probe": "pit_flooded", "required": false }
  ],
  "autoResolve": true,
  "triggers": [
    { "name": "lever_pulled", "on": { "entity": "gate_lever", "state": "on", "becomes": true },
      "do": [ { "entity": "gate", "state": "open", "to": true }, { "set": "gate_open", "to": true },
              { "objective": "open_gate", "state": "done" }, { "start": "gate_falls" } ] },
    { "name": "gate_falls", "on": { "timer": "gate_falls" },
      "do": [ { "entity": "gate", "state": "open", "to": false }, { "entity": "gate_lever", "state": "on", "to": false },
              { "set": "gate_open", "to": false } ] },
    { "name": "dart_trap", "on": { "enter": "corridor" }, "if": "tagged('party')", "cooldown": "5s",
      "do": [ { "raise": "darts" }, { "add": "alert" } ] },
    { "name": "bell", "on": { "timer": "patrol_bell" }, "do": [ { "add": "bells" } ] },
    { "name": "idol_taken", "on": { "entity": "idol", "state": "placement", "becomes": "held" }, "once": true,
      "do": [ { "objective": "take_idol", "state": "done" } ] },
    { "name": "dawn", "on": { "timer": "dawn" }, "do": [ { "lose": "the sun is up" } ] }
  ]
}
```

The parts:

| Part | Entries |
|---|---|
| `forces`, `nerves`, `kinds` | what forces, profiles of nerves and kinds of agents there are (section 31, "As data") |
| `clock` | `rate` (clock seconds per simulated second: a whole number, or `"4/3"`), `dayLength`, `day`, `time` |
| `flags`, `counters`, `texts` | name → starting value |
| `probes` | `name`, `zone`, `test`, `limit`, `material` |
| `timers` | `name`; `after` (delay) or `at` (time of day); `every`; `until`; `daily`; `clock` (count calendar time without an `at`); `start` (default: scheduled events start, timers wait) |
| `stages` | `name`, `title`, `advanceWhen`, `failWhen` |
| `objectives` | `name`, `title`, `required`, `stage`, `target`, `counter`, `probe`, `daily`, `state` (default: hidden in a stage, otherwise active) |
| `autoResolve` | true or false |
| `traps` | `name`, the settings of section 28.3, `data`, `do` and `back` (lists of lines) |
| `triggers` | `name`, `on`, `if`, `do`, `once` or `max`, `cooldown`, `priority`, `enabled` |
| `on` | one of `enter` / `leave` (zone), `timer`, `event`, `flag`, `counter`, `text`, `tag`, `objective`, `stage`, `probe`, `outcome`, `mode` (a name, or `"*"` for any); `progress` (an objective's); `turn` / `round` (`"start"`, `"end"`; a round ends and the next starts at the same moment, after the world has settled); `day` (`"start"`); `entity` with `state` or `used`; `trap` (what happened to it with `becomes`); `sight` (a watch) and `room` with `becomes` (section 31). Optionally `becomes` (true or false for flags and tags), or for counters, probes and progress `risesTo` / `fallsTo` |
| `do` | `set`+`to`, `add`+`by`, `start`+`after`, `stop`, `pause`, `resume`, `raise`+`value`+`text`, `enable`, `disable`, `objective`+`state`, `progress`+`by`, `stage` (`"next"` or a name), `tag`, `untag`, `level` (a liquid source)+`to` (centimetres)+`over` (a duration; without it at once, section 32), `entity`+`state`+`to` or `entity`+`toggle`, `trap`+`order`, `move`+`to` or `move`+`along`, `lamps`, `room`, `force`, `bring`+`to`, `takeAway` (section 31), `call`+`arg`, `win`, `lose` |

Lengths of time are a number of seconds or a text: `"30s"`, `"0.5s"`, `"5m"`, `"2h"`, `"90t"` (ticks), `"00:20"`.

**Shown without touching the games** (`Sim.Tests/ScenarioGamesTests.cs`): a morning with a bus at 07:30, later buses every 20 minutes until 09:00, a neighbour who stops waiting at 07:20, jobs that are objectives over the cells of a zone, and the next day; a heist with a pressure plate that raises the alarm once, an alert counter crossing thresholds, real time until spotted, lost when the whole party is caught, and a dawn timer that thinking in turn-based mode does not bring closer; an adventure in three acts; a trap that re-arms.

Not yet: `risesTo` / `fallsTo` for entity values (the entity layer does not report the old value); who caused an entity's state to change when it was not a verb (`used` knows, `state` does not); arithmetic in conditions; several independent stage tracks; zone names are checked when rules are added, so a level sets its zones first (after a load they are not, see Saving); a rule whose trigger was removed or reordered between a save made inside its actions and the load starts that event's remaining triggers from the next one in order.

## 23. Agents that come and go, turn participants, jobs and party spacing

**Coming and going** (`Sim/Simulation.Agents.cs`). An agent's id is given out once, never reused, and is not its position in `Agents`; look one up with `AgentById`. The list stays in order of id.

- `Despawn(agent, carried)` removes an agent for good. Its order ends (`WorkFailed`, "agent away"); what it carries is put down where it stood (blocking things on the nearest free cell) or removed with it, as the caller chooses; it leaves the round, and if it was its turn the next one starts; its brain and its tags go, nobody remembers it, an NPC that had it as its leader or subject goes by what its archetype says again, and footsteps and calls for help it made that nobody has heard yet are dropped, while the noise of a thrown thing stays. A held `Agent` object then says `Gone` and accepts nothing.
- `TakeOut(agent)` / `BringBack(agent, cell)` are for the time being: knocked out, arrested, in a vehicle. The agent stays in the list and keeps what it carries (`PutDownEverything` empties its hands), but does nothing, has no turns, holds no cell, does not weigh on ice, and is neither noticed nor remembered. In the zones of a scenario it stays where it is.
- `AgentSpawned`, `AgentLeft` and `AgentTakenOut` tell about it. Loading raises only `AgentsRestored`.
- All of this may be called from any handler and any system. A turn that nobody has any more is passed on when the event or the system phase is over.
- Blocking things are put down by the rule construction uses (section 19): not where somebody's feet or head are, or are about to be. Somebody taken out is in nobody's way, for construction either.

**What a handler may do.** Anything: have agents leave, give orders, end turns, save, fail, or load a file. Orders, leaving and turns change all they have to change first and raise their events afterwards, one by one.

- *Loading* (`World.LoadCount` goes up): whoever raised the event stops there. No further event of the old game comes, and the loaded game stays byte for byte the file until the next call. A load ends the step: no agent, NPC or system that would have come later in it runs any more, since a file says completely what state the world is in. What has to look at the loaded game listens to `World.Loaded` or looks after `Step` has returned. The step of the world (weather, networks, fill, heat, gas) cannot be interrupted at all: `World.Changed`, `TemperatureChanged` and `GasChanged` about it are raised when it is complete, once per cell. The same goes for one piece built or broken, with the things it held, one box filled, one fragment stamped, one thing a level places, one shovelful thrown, and everything done to an entity: placing, giving, storing, a state value, removing with contents (`World.InOneGo`). So a handler that saves, fails or loads never finds snow in two places, a hole without its debris or a chest that is nowhere. What a handler changes itself is done at once and told after the news it is dealing with. The engine's own bookkeeping hears at once (`ChangedNow`) and may only take note and put its own books in order (a pipe under a rock is gone with the change, and that it broke is told afterwards). The one place where a game's code runs in the middle is a callback of `WorldNetworkEnvironment`; saving and loading are refused there.
- *The order of events.* What a handler does to entities is told after what already waits, in the order it was done. Events that are not about cells or entities (an agent has left, something broke or came off a wall, a verb was used) are raised where they happen: outside a handler they come after the changes they belong to, inside one they can come before them. Handlers never run inside one another, however long the chain; ones that answer each other more than `World.MaxAnswers` (100,000) times in a row, directly or through rules of the scenario, are stopped: the change under way is finished, what still waits is not told, and an exception names the last cell or entity. The same happens when handlers make more than some two million changes in answer to one. It is the length of the chain that counts, not whether it goes in circles: a handler that starts the next piece of work from the event of the last (fill one cell, hear of it, fill the next) spreads it over steps instead. How large the change itself is does not matter. Setting a cell or wall to what it is already changes nothing and is not told.
- *Saving*: the agent block says what of the course of turns is still to come (a turn that is ending, ended turns still queued, a round about to start, a world still settling between rounds), and the next `Step` of the loaded game goes on with it. Both are bounded, by the calls and by the loader: at most one ended turn waits for each agent in the order, and a round settles for at most `MaxRoundSettleSteps` steps. Events of what had already happened are not raised again. A save made in an event of the world's step also says which systems of `StepPhase.AfterWorld` (fire, ice, structure, the game's own) have not had their turn; the loaded game begins with them. A save made while noises are made or heard has the rest of its tick made up for as a whole (section 10). In any other event the rest of the tick is not made up for, nor the rest of one system's own share (a collapse goes on in the next step, a blast does not): a game that saves by itself does it with `AtSavePoint` (section 13). A save made inside `JobDef.Complete` takes the unit for done and the job for finished; `Done` is the place for events.
- *Failing*: the exception reaches the caller of `Step`, `EndTurn` and so on, several of them as one `AggregateException`; the turns go on with the next step. Jobs that end together (the thing they were for is gone, a group is sent elsewhere, bystanders have to stand still) are all told, also if the handler throws at the first. All other listeners still hear of everything about the world, and a step of the world is finished first, with the systems after it, so that a faulty handler does not change what becomes of the world.

**Who takes turns.** `EnterTurnMode` takes a list or a predicate; without one, whoever took turns before does, and that is everybody at first. `JoinTurns` puts an agent into the running round behind the present turn, by initiative among those still to come, with full points; nobody gets two turns in one round. When all have left, the round stays empty; as soon as somebody who takes turns is there again, the next step begins the next round. `LeaveTurns` takes it out again. What the others do is `Bystanders`: `StandStill` (default: they finish their step, take no orders, and hold their cell) or `CarryOn` (they live by the rules of real time, but only in the ticks in which time passes). NPC brains think in their own turns only, so an NPC that takes none does not think.

**Jobs** (`Sim/Jobs.cs`, `Sim/WorkOrders.cs`). A `JobDef` is registered by name in `Simulation.Jobs` and ordered with `OrderWork(agent, name, target, with, data)`; the target is a cell, a face or an entity. The way there may lead through lifts (section 24).

- Seconds and action points are functions of the agent, so a skilled one can be quicker and cheaper. Where to stand is a stance (`Beside`, `On`, `Anywhere`) or a list of spots.
- Or in advance: a `JobDef` with `Cost` in place of `Seconds` and `ActionPoints` is asked once, when the order is accepted, and the answer is kept with the order and in the save. Interactions are such a job.
- `Check` is asked when the order is given, when each unit starts and when it ends; `Complete` is the effect and may ask for another unit. Points are paid when a unit is done and given back if it fails.
- An order is saved by the job's name. A game registers the same jobs before the first step after loading; an order whose job nobody knows fails with "unknown job".
- `WorkStarted`, `WorkCompleted` (the whole job) and `WorkFailed` (with the reason, also when cancelled or replaced) tell about every job, `WorkProgress` how far the present unit is. Shovelling and interacting are jobs with these names, `shovel` and `interact`.
- **Reasons.** Orders answer with an `OrderResult`, which reads as a bool and carries a `Reason`: a name, so games add their own. A verb handler gives one with `return sim.Refuse(Reason.Locked)`.
- **A verb that goes on**, such as turning a crank: its handler answers `return sim.GoOn()`, and the agent does it again, each time for the seconds and points of the verb and with `Interacted` told each time, until the handler answers otherwise or the order is cancelled.
- **Work on a cell with nothing in it** needs nothing more. The order holds the cell and the thing used, so a game keeps neither. Throwing something carried, from where one stands:

  ```csharp
  sim.Jobs.Register(new JobDef("throw")
  {
      Stance = JobStance.Anywhere,
      Cost = (sim, agent, job) => new WorkCost(0.4, 2),
      Check = (sim, agent, job, phase) => InRangeAndView(agent, job.Target.Cell) ? Reason.None : new Reason("too far"),
      Effect = (sim, agent, job) => job.Target.Cell,                 // for the view to aim at
      Complete = (sim, agent, job) => sim.Entities.PlaceInCells(job.With!, job.Target.Cell) ? JobResult.Finished : JobResult.Failed(Reason.NoRoom),
      Done = (sim, agent, job) => sim.EmitNoise(Vec3d.CentreOf(job.Target.Cell), 11),
  });
  sim.OrderWork(agent, "throw", cell, with: coin);                   // that the coin is carried is seen to
  ```
- **Functions that throw.** If one of a job's functions throws while the agent is at work, the job is dropped without `WorkFailed` and the caller of `Step` gets the exception; asked again it would throw in every step, and nobody after this agent would act.
- **Preview.** `Agent.EffectCell` says where the unit at work will take effect. For shovelling the landing column is chosen when the swing starts and kept as long as it can take the scoop, its height following the pile. `ScoopLanded` reports the cell the scoop came to lie in.

**Action points.** `SpendActionPoints` and `GrantActionPoints` are for a game's own actions. Real time costs nothing. Points spent while the agent is walking shorten its way; they are refused if it could then stop nowhere. A job too far away for this turn is walked towards and ends with "not enough points"; the player orders it again next turn. If turn-based mode ends meanwhile it goes on to the job.

**Party spacing** (`Sim/Simulation.Spacing.cs`, `AllySpacing`, on by default). In real time an agent about to enter a cell that an ally is in, or stepping into, holds back (`Agent.Waiting`). Every wait has an end, after which it walks through, so nothing can deadlock: 24 ticks if the ally stands there for good or comes the other way, 180 if it is only held up itself. Once one of two that meet has set out, the other goes at once. Allies are agents whose teams are allied, and that is anybody of the same team: NPCs keep off each other just as a party does. Whoever has waited checks the step again before setting out, since the way may have been closed meanwhile. The rule costs one pass over the agents per step or tick of waiting and never searches a path: with 50 agents walking 7 to 22 µs a tick instead of about 2. Crowds are slower for it: among 7,500 random runs the worst was 50 agents through one bottleneck, who took 3.1 times as long to arrive. A game with crowds that need not look like a file turns it off. Members that have arrived are walked past, so a party gathering on a small landing still overlaps for a moment.

**After loading.** `World.Loaded` is raised when cells and all state blocks are in place, whatever their order; a game whose own block holds ids of agents or entities looks them up there.

A save made in the middle of an NPC's turn continues exactly: the block `npcs` says whether the turn has begun, how often the NPC has thought in it and whether it has been ended (section 10, *Turn-based saves*); `AgentFuzzTests` saves there too.

Not yet: shovel settings (`ShovelSize`, `ShovelSeconds`, `ThrowReach`) belong to the job or to a tool, not to every agent; NPCs that think while not taking turns; jobs that several agents share.

## 24. Movers and falling

`MoverSim` (`Sim/Movers/`), reached as `Simulation.Movers`, moves bodies of several cells by themselves along a path and carries what is on them: lifts, platforms, stages, sliding blocks, trapdoors, vehicles. `FallSim`, reached as `Simulation.Falls`, lets fall what has lost its hold. Both are created on first use and know nothing about any game.

**A mover** is a `MoverSpec`: a name, a body (`MoverBody`: full and half blocks, thin walls and floors, relative to an origin; helpers `Platform`, `Block`, `Cabin`), a path of points joined by straight segments along one axis, and rules. A point with a name is a stop; one without is a corner that is passed without stopping. The schedule is on demand (calls are served in the order they came, stops on the way along with them), back and forth, or round and round. Speed is in mm/s (1 to 20,000), acceleration in mm/s² (0 for none). Bodies are moved, never turned: a vehicle goes round a corner sideways.

**Two states.** This is the one big choice.

- *At a stop* the body is written into the grid as ordinary cells and faces. Navigation, light, water, sound, heat, gas, structural support and the meshes see it without knowing about movers, and agents walk onto it like onto any floor.
- *On the way* it is in no cell. It has an exact position on its path, and **claims** every cell it touches (`MoverClaims`): both, between two cells. A claimed cell cannot be entered by agents, entities or fill; full cells of the body stop sight and sound and its walls what thin walls stop, at the nearest cell. Its walls, floors and half blocks also hold back gas and heat, heat by their material and its `Insulation`, exactly as they do at a stop; where two bodies have a wall in common, the one that conducts less counts. Full cells hold back neither (see "Not yet").

The alternatives were worse: a body that is always an entity would need every other system to learn about floors that are entities; a body stamped into the grid at every cell of the way would redraw chunks and wake light, heat and water at every cell, jump instead of glide, and could not be between cells at all. So nobody walks, gets on or gets off while it moves; it waits at the stop for whoever is in the middle of a step on or off (`MaxHoldTicks`, 600 ticks unless said otherwise; then they are stopped where they step and carried off, and go on from the next stop). With `MaxHoldTicks` 0 it stays a tick at least at every stop, whatever `WaitTicks` says, if people may ride on it: enough for one step, and without it nobody would get on, or off from the middle of a deck of 3 × 3.

**Exactness.** Positions are whole numbers, 3,600,000 to a cell, so that 1 mm/s is 60 units a tick and 1 mm/s² one unit a tick per tick. Nothing is rounded and replays are exact. For drawing there are `Mover.X/Y/Z` (or `Position`), `InGrid` (then the chunk meshes already show the body), `Body` with `CellBroken`/`FaceBroken`, `CarriedFill`, `MoverSim.EntityOffset(entity)` and `FallSim.HeightAbove(entity)`. A view need not ask for every entity: `MoverSim.ListDisplaced(list)` gives all that are carried or pushed by a mover on its way, each with its mover, whose `Displacement` is their offset, and `FallSim.ListFalling(list)` the ids of those falling; neither allocates. `Mover.Version` goes up whenever the body looks different, so its mesh is built anew only then. Parts break off only at a stop, but carried fill can also change on the way: a platform going up into snow takes it onto its deck. Agents' positions are kept exact by the simulation.

**The step.** The body goes cell by cell. Only when it is exactly on cells does it look at the cells it is about to enter; when all are clear, or have been cleared, it claims them and goes on. In between nothing gets in its way by itself, which is why nothing can end up inside it: `StructureSim` refuses to build (`BuildResult.MoverInTheWay`) in the cells it claims and in those its riders are in or being carried into. A game that puts a block there with `World.SetSolid`, or shuts a door on it, stops it where it is, if the block is in a cell it is still moving into, until that is gone. A block put into cells the body is already in does not hold it: it drives on, out of the block. Snow, sand and water ahead are cleared before the body leaves the grid, and none is pushed if there is more anywhere than `FillLimit`: a lift that they hold up stays an ordinary part of the world, with whatever damage it has, and a try that moves no fill raises nothing. What it meets:

- *Structure, belts, shut doors, other movers*: it stops in front of them, also if it is a rider, or something fixed to it, that would hit them. The one exception is a platform going sideways with nothing on it where a full block is ahead: it is only a floor, and slides in underneath, as into a slot in a wall; with somebody or something on it, it stops in front.
- *Agents and entities*: by rule (`OnAgent`, `OnEntity`). `Stop` waits. `Push` pushes them along, a whole row of crates and whoever stands behind it if need be; an agent that cannot be pushed on steps aside; if neither is possible it stops. `Crush` stops too, but raises `Crushed` at once and every second for as long as it presses: the game decides what that does. It never moves into anybody. `PushOrCrush` crushes what cannot give way.
- *Fill*: up to `FillLimit` in a cell is shoved aside, to the sides first, lowest pile first, up to `ShoveReach` cells out, otherwise ahead; at more, or where it finds no place, the mover stops. Not a unit is lost. So 0 is a bus that stops at snow and 255 a plough.

A mover turned round in the middle of a cell takes what it is pushing back with it, by less than a cell, and lets go of it on whole cells.

*In a crowd* somebody is always in the middle of a step, and a mover that waited for each would never leave. So one that would go on now, but for people who are walking in its way (`Push`, `PushOrCrush`) or on its deck after `MaxHoldTicks`, insists. From then on it waits only for steps that have begun, and nobody begins one that touches its deck or its way, whoever gives the order and however often: also none past the corner of the deck, before the crates it pushes, or from one place on the deck to another. They stand (`Agent.Waiting`) and then look whether their way is still open, as behind somebody who stands in it. Who is in the middle of a cell counts as standing there, whatever they have been told: they are pushed like anybody who stands, and who stands on the deck goes along (with a trapdoor of half blocks: down). Only off the deck or out of its way people may still set out, for half a second. So however many there are, it insists no longer than that and one step (two if it pushes crates: it looks what is before them when its deck is clear), and nobody is held for longer than 5 seconds. This half second and one step holds in real time. In turns people walk when it is their turn and nobody is kept from it, so it can take rounds (1,102 ticks were seen), but not for ever. Orders are not touched until it really leaves; then those who are carried off go on at the next stop, and if they were on the way to another place on the deck, to that place on the deck. One that has to ask somebody aside, where it cannot push them on, waits for that step as well. It asks them to a place where nobody stands, if there is one. Who steps out of its way, asked or not, does not hold back for allies (`AllySpacing`) and if they stand all around, ends in a cell with one of them; the same holds under something that falls. If there is no place at all it stands above or before them, and with `PushOrCrush` presses: nobody is ever moved into a wall. With `Stop` and `Crush` people have the right of way and it holds nobody back: a door with `Stop` stays open for as long as a stream of people goes through it. Those who take turns are not held.

What holds it up is in `BlockedBy`, `Blocked` is raised once, it looks again ten times a second and goes on by itself.

**Side by side.** At their stops two movers may share the plane of a wall, as two cabins next to each other do, and one may stand on the roof or on the blocks of another. The wall stays for as long as one of them is there. Two floors in one place are refused: `Add` returns null, and a mover on the way waits beside the stop until it is free. Where the decks of two are in one cell, what is there rides with the one whose floor is higher (the platform, not the block it rests on), else with the older one, whichever came first.

**What rides.** Everything on the *deck*: the cells above full cells and thin floors of the body, and those of its half blocks. Agents; entities standing on it with all of their feet, and what stands on those; fill lying on it. Fixed parts such as the door of a cabin or a lamp on its wall are fixed with `Attach`, which takes only what is on the body or right beside it. Agents and things are on one mover at a time, and who has them keeps them: a thin floor that slides over a lift takes along what lies on it, also if the lift sets out at that moment, and `Attach` refuses what is on its way with another. (In files from before this was so for things, the mover it is fixed to keeps it, or else the first.) An agent that has left or is taken out (section 23) is not on a mover, in the way of one or on a trip. `Carries = false` makes a trapdoor: it goes from under what stands on it, and at once: who is just walking onto it or across it falls too. Only one with half blocks waits for walkers, up to `MaxHoldTicks`, since it would leave with their feet in it; with 0 there it is off as soon as those on it have ended their step, some 20 ticks, and at most half a second more if people keep setting out off it. A game whose trapdoor is to spare those who are walking looks itself who is there before it sends it. What is broken out of a body while it stands at a stop stays broken; damage that has not broken a part yet is forgotten when it leaves, and a fire on it goes out. With structural support on, give a body a material of `Span` 0: it is firm then; one of wood must be held at its stops like any wood, or comes down.

**Commands and events.** `GoTo` (a call is the same), `Start`, `Stop` (at once, also between stops), `Reverse`, `SetSpeed`; by names `Command("lift", "goto", "up")`. The verb `call` on an entity type sends the mover named in the entity's values `mover` and `stop`: a button or lever needs no code. It is refused as `Reason.OutOfService` while the mover is stopped or if there is no such mover or stop, which a menu (`ActionsOn`) knows beforehand, and the game's terms for verbs (section 7) hold for it like for any other: label, note, refusal, cost. Events `Departed`, `Arrived`, `Blocked`, `RiderOn`, `RiderOff`, `Crushed`, and all of them in one as `Happened`, with a name such as `lift.arrived` for rules written as data.

**Whose doing.** What a mover and a fall change is nobody's doing (`EntityChange.By` is null, section 7): what a lift carries and pushes, whoever called it or pulled the lever; what falls, whoever took away the floor. Somebody's own are only the verb itself and what its handler changes there and then. A game that wants to hold somebody responsible notes who called when the verb is used.

**Ways through movers.** `OrderMove` finds them by itself: walk to the stop, call, wait, get on, ride, get off, walk on, over several movers if need be, is one order (`TripOf` tells where in it an agent is). The search is one A* over cells in which the cells beside a mover's stops are joined; riding costs what the agent could have walked in the time, waiting as things stand now included, so a lift competes with the stairs next to it. A shaft is never entered: only cells beside it are joined, and the deck is no floor while the mover is away. If a search takes long, it looks from the goal's side whether the place can be walked to at all and otherwise reckons with rides only. `UnderWayTo(agent)` says where an agent is going also while it waits or rides, when it is not `Moving`; NPCs go by it. At a mover that is held up an agent looks for a way without that one after 5 seconds, then after 10, 20 and so on; if there is none it goes on waiting. After two minutes, or when the mover is gone and there is no other way, it gives up, and `TripFailed` tells with a `Reason`. The same goes for one whose mover has stood between two stops for two minutes, stopped or held up: the order is over, and the agent stays on it, shut in as it may be, until the mover goes on or the game gets it out. A ride that only takes long does not count. An order that is refused leaves the trip an agent is on as it was. Whoever is on the way on foot and finds it cut off, as when the deck they were to cross has left, looks for a way with movers too if there is none to walk. In turns that way leads to where they were sent, also if the points reach only for a part of the walk and it would have ended there this turn; the walk keeps that place (`Agent.SentTo`, saved with the movers) until it ends or is stopped. If somebody stands on that place, or it can still be walked to by another way than the one that was shown, they stop, and the player decides. One whom a mover pushes out of its way while they walk to another has their order ended (`cancelled`). A fall ends an order through a mover as well, also when the mover is removed under its riders, and `TripFailed` tells so (`falling`; in real time those riders look for another way first, and hear `unreachable`). Terms for opening and unlocking doors hold on such ways as on others, before the ride and after it, also in `PreviewMove`. An agent under way calls the mover itself and not with a button, so the terms for the verb `call` are not asked there; a mover that nobody is to take on their own is made with `Rideable` off. What the terms do to the agent meanwhile holds here as on every way (section 7): the way found is not used, its trip is over if they stopped, moved or sent it elsewhere, without `TripFailed`; told the same way again at the door of the lift it gets on, or gives up if that door is refused. Where there is room on the deck but no way to it, an agent tries every 10 ticks (and only then are the terms for doors asked again), and looks for another way after 5 seconds. If the game's terms or its lock rule throw while an agent on such a way looks for the next part, its trip is over, without `TripFailed`; everybody and everything else has its tick, and the caller of `Step` gets the exception afterwards.

**Work at the other end.** `OrderWork`, `OrderInteract` and `OrderShovel` find such ways too, for people of the party and for NPCs: of all places the job can be done from, the one that is reached first counts, ride included. The job is the agent's from the order to its end, so whoever gives orders to those without a job, as a crew does, need not know of lifts. `Job.Away` is true from setting out until it has left the last mover on its way; until then the agent is not `Working`, and an NPC's brain hears `Moving`. When it gets off it looks again for the best place to work from. The trip and the job end together: `Stop`, another order, a target or an item that is gone take the job at once, and `WorkFailed` tells why; one who is riding then stands on the deck, free for other orders, and gets off when told to. If the trip comes to nothing, the lift taken away or waited for too long, the job fails with that reason; `WorkFailed` tells it, not `TripFailed`. What is only seen on arrival (somebody else has cleared the snow) is told on arrival, as with walking.

**In turns** (`MoverSim.Turns.cs`) the same orders lead through movers, where one cannot walk to the goal at all; a walk is taken however long it is. Such an order outlives the turn. What an agent does by itself it does in its own turn, and pays for as always: it walks to the stop and, in a later turn, on from the other end. What the coming and going of the mover decides happens when it happens, whoever's turn it is, and is free: getting on when it is there, the ride, and getting off as far as the first free cell. So nobody misses a lift that comes by between two of their turns, and nobody holds one up until the next. Once there is nothing to do but wait or ride, the turn is over by itself; with everybody waiting, a round goes by in each step of the simulation. If the way to the stop takes more than the points there are, the turn stays open, as after any walk, and the walk goes on in the next. If somebody stands where one gets on, the agent goes as near as it can. If somebody stands on the goal itself when the agent comes to walk there, the order fails as `Occupied`. The stage `GoingOn` is new: off the mover, and on in its own turn. `Movers.HasPlansInTurn(agent)` tells a game that ends turns by itself whether the trip will still do something in this one.

`Movers.InTurns` (`MoverTurnRules`) holds what a game may decide otherwise, all of it in one place:

- `OrderGoesOn` (yes): the order goes on in the next turn. Off, it ends with the turn as any other; whoever is on the mover by then rides, and needs a new order to get off.
- `WaitingEndsTurn` (yes). Off, whoever plays the agent ends its turn.
- `RidePoints` (none: calling and riding are free): action points for one ride, by agent and mover, paid in the agent's own turn when it calls. With too few left it calls in its next turn; a price above `MaxActionPoints` refuses the order.
- `RoundsToWait` (5): an agent gives up when it has only waited in so many of its turns in a row, at the stop or on a mover that stands between two, without the mover having moved or its wait at a stop having run on. It also gives up when the mover has stood at its stop in so many rounds and was full: one that goes to and fro with somebody on it who never gets off would else be waited for as long as the two minutes last, more than a hundred rounds. Only rounds count in which all who are on it are there to stay: none in which one of them is stepping on or off or rides to somewhere, be it through this stop. When somebody has got off, at whichever stop, or is taken out, the count begins anew. So a crowd that is taken up bit by bit is not sent away. If all of its deck has become forbidden (`WayCost`), the agent does not wait at all but looks for another way at once, and if there is none the order ends as unreachable. The player has the turn then, and `TripFailed` or `WorkFailed` tells `WaitedTooLong`. Rounds count and not time: none passes while everybody waits and `RoundSettleSteps` is 0. The two minutes of real time hold as well, for the time that does pass.

The rules are not saved, like the terms for verbs; the trips are. `Stop` works also when it is not the agent's turn, which is how a player takes back an order that would end the turn as soon as it begins. Entering turn-based mode ends all orders, as before; on leaving it trips go on in real time. A job at the other end begins once the points reach for it, in the next turn if need be. NPCs think at the start of their turn, before the trip goes on.

**Told beforehand.** `PreviewMove` (and `PreviewWork`, `PreviewInteract`) uses the same search as the order, so the answer, the walk to the lift, the mover and its two stops are what the order would do. `MoveRoute.Ride` (`RideAhead`) holds the mover, the stops, whether it is there now, and:

- *In real time* the wait, the time until one can get off (`Travel`) and the way from there (`Then`, which may hold another ride); `MoveRoute.Expected` is the sum. The times come from running a copy of the mover ahead by itself, with its calls, speed and timetable. They are given only where they can be known, and are null if the mover is stopped or held up, if it is called on demand and somebody else is on a trip with it, if its deck is full, if the agent will walk across its deck before and so hold it up, or if it is already moving with the agent on it (then the next stop, whichever it is, is where it searches again). The place on the deck that is reckoned with is the one that will be taken, judged below and where the mover arrives, also where cells are dear or forbidden: of two ways as long as each other the one across the deck counts, and a place that is reached more cheaply round the outside is passed over. They say what happens if nobody interferes, as `Seconds` does for a walk. `Then` is a forecast: the agent searches anew when it gets off, and may take another way that is as good.
- *In turns* the way to the lift with its action points, which lift, from where to where, whether it is standing there, and that the goal is reached in a later turn (`LaterTurn`). Not when it comes: others may call it first, and time passes only while somebody acts, so any number would be a guess. `Wait`, `Travel`, `Then` and `Expected` are null.

**Seen on the way.** The walls of a moving body stop sight at the nearest cells, while people on it are drawn at their exact place, up to half a cell off. An eye there would look over the edge of its own cabin. So seeing and hearing go by the cell an agent counts as being in while it rides (`Simulation.FeetOf`, `EyesOf`): a shut cabin hides who is in it, and from them what is outside, for the whole ride, and an open platform hides nobody. `NpcBrain.WatchedCells` lists the cells of a moving deck too, where nobody can walk but somebody may ride, so that it still agrees with detection; for a certain agent (`WatchedCells(result, who)`) with its visibility and the light in its hand. A carried light shines from the cell its bearer counts as being in and rides along with it, as a lamp standing on the deck does. Who is carried takes no steps and makes no footsteps, but one who is pushed along does; what they do is heard from the deck. A body on its way casts a shadow and hides what is behind it like one that stands, so a place that ought to be lit (`ExpectLight`) should not lie in the path of a mover or under it. An NPC that goes to look at something keeps it in mind while it waits for a lift and rides, as on any long way.

**Falling** (`Enabled`; switched on by the first mover). Whether an agent is held is looked at every tick: a full block, thin floor or half block, granular fill packed to the top, ice (section 25; when it is too thin it cracks and breaks first, and then lets go), a blocking entity, a mover. What took the floor away does not matter, so a collapse, an explosion, a dug hole and a trapdoor are all covered. A fall takes its time (9.81 m/s², 50 m/s at most), orders are gone, and `Landed` tells how deep it was in mm and into how much of what fill, so the game can soften it; `Lost` tells of one out of the world. Someone landing on a moving deck rides on. Entities are looked at when they are put down or something next to them changes; one coming down on somebody raises `Struck`, and waits above them until they have stepped aside. Nobody is pushed through a shut door: they open it themselves when told to walk. Entities on a piece that breaks through `StructureSim` come down at once, as section 19 says.

**In the step.** Systems `movers` (order 10) and `falling` (order 20) in `AfterAgents`: agents walk first, then all movers move in order of id, then who has lost the floor falls. Both count by `StepInfo.Elapsed`: nothing moves while a player thinks. A fall makes time pass until it is over; a moving mover does not.

**Handlers may do anything**: command, add and remove movers, order agents, save, load, throw. All movers do all their work of the step in one go (`World.BeginChange`), and so do all that fall; only then come the events of cells and entities, in the order in which things happened, then those of the movers. Nobody hears of a rider or a load that is not where the body is. So whoever saves in a handler saves a world in which every mover has done its step and nothing is half written. News of movers and falls, and of the jobs they have ended (`WorkFailed`), is told one item at a time from queues that are part of the save, so such a file still tells the rest of that (events of cells and entities are not repeated after a load, as section 23 says), and a handler that throws loses nothing but its own turn. What comes after the movers in that tick is not made up for; `AtSavePoint` saves without that loss (section 13). What handlers cause is told in the next round, so they cannot keep one step going for ever. If a handler loads a file, the step it was called from is over (`Simulation.Step`).

**Saving.** The blocks `simulation.movers` (definitions in full, state, trips, events still to be told) and `simulation.falling`, in the validating form; claims are worked out anew. A place that two bodies hold, such as the wall two cabins have in common, stays held until both are gone, so what is worked out does not depend on who came first. The loader's rule that an agent is within a cell of the one it counts as being in, and that its route goes on from there cell by cell, holds for riding, falling and pushed agents too, and a file that breaks it is refused. A file brings both back by itself. They are left out while there is nothing in them, so a world without movers saves as before.

**Cost** (debug build, busy machine): 50 movers standing at stops 0.04 ms a tick, 50 moving 0.4 to 0.5 ms (the test allows 1.5, for a busier one); without movers nothing. An order through a lift on a large floor took 42 ms where the walk to the lift took 9, and looked at about 1,300 cells.

Not yet: turning; curved or diagonal paths; walking on a moving deck; gas and heat are not carried along (a cabin leaves its warm air behind and moves through what is there), and gas in a cell a full block of the body comes to stand in is lost as with any block; a body holds gas and heat back on its way with its thin walls, floors and half blocks only, so both pass through a block of full cells while it slides (it is written into the grid only at a stop, and to keep gas out of its cells before that, what is in them would have to go somewhere at each step); a collapse directly under a passing platform may take an entity off it.

### Hoists: weight, ropes and shafts

`Simulation.Hoists` (`HoistSim`, `Sim/Movers/Hoist*.cs`) hangs movers on a rope over a wheel. It is there for a coal hoist in a power station, for two baskets in a tomb in which the party itself is the weight, for a cage that somebody winds up by hand, for scenery on lines. One type does it all: a `HoistSpec` names a mover and says what is on the other end, `Other` (a second mover), a `Counterweight` or both or nothing, and what moves it: the weight, a `Node` or a `Crank`. The movers are ordinary ones that were added before: called on demand, on a path straight up. Of a pair each has its stops where the other's are, counted from the other end, and they start at two that go together; `Add` throws for anything else.

**Weight.** `Movers.LoadOf(mover)` is what rides, in grams: agents as they weigh on a pressure plate (`Traps.BodyWeight`, else `PersonWeight`; `Simulation.WeightOf`) with all they carry, things with what is in them, loose material by the unit (`Movers.GramsPerUnit`: as the goods it is the bulk of, else `MaterialDef.UnitWeight`, 0 if the table says nothing). `Hoists.Difference(hoist)` adds what the spec says of cage and counterweight. What a machine holds inside is not counted.

**By weight** (neither `Node` nor `Crank`). The heavier end goes down when it is heavier by more than the `Friction`, by `SpeedPerKg` faster for each kg beyond it, up to the speed of the slower mover. If the weight changes on the way, it turns round. Such a hoist takes no calls, `GoTo` and `Reverse` refuse, and no way leads over it: nobody can be promised a lift that depends on who gets on. People are sent onto it as onto any floor.

**By a shaft** (`Node`: the name of a consumer, such as `PlantKit.Winch()` on a shaft or `electric_winch` on a wire; `PlantKit.AddHoistsTo(catalog)`, or `PlantMachines.AddTo(sim, hoists: true)` to have them built). It goes where it is called, like a lift; both movers of a pair have the same calls (what only one of them was called to, because it was held up at a stop while the other was in its place, both are when they leave). What has to be lifted is the difference in weight and the friction, and a unit of rotation, 3 kW for a step, lifts 30 kg by a metre (`HoistSim.UnitLifts`). It asks for power only while it is called to where it has to be lifted, keeps about three steps' worth in hand and goes no faster than what it gets allows, nor than the shaft turns. So a heavy load goes slower if the winch is too weak for it, and without power it stands on its brake: it never falls. Going down takes nothing, with one exception that a counterweight brings with it: if that is heavier than the cage and what is in it, it has to be lifted itself, and that takes power. A counterweight of the cage and half the usual load is cheapest. The books are exact: all the winch has taken is in what was lifted or in what it has in hand, and that is saved.

**By hand** (`Crank`: the gram-metres somebody lifts in a second; 15,000, that is 15 kg by a metre, is a person who keeps it up for a while). The verb `crank` on an entity type turns it for the hoist named in the entity's value `hoist`: to the stop named in `stop`, else to the other end, and whoever turns goes on until it is there. The work of each turn is spent as the hoist moves, so a heavy cage goes slowly and a counterweight helps as it helps a winch; when nobody turns, it stands. More than one crank or person may turn. It can be called as one on a shaft can, but only goes by itself where nothing has to be lifted; the rest of the way waits for somebody at the crank, and ways lead over it only so far as it goes without one. With a `Node` as well, the crank is for when that gives nothing, because it stands still or because others take it all: it is refused (`NothingToDo`) only while the hoist goes on what the shaft gave. Whoever begins at one that rests calls it, and is told so as soon as the shaft does it.

**In step.** Both ends move in one go or not at all. If one is held up (`BlockedBy`), stopped (`Stop`) or waits for somebody's step, both stand. The brake (`Brake`, `Release`, `Braked` in the spec) holds both at once, wherever they are; the verb `brake` on an entity type turns it over for the hoist named in the entity's value `hoist`, and is `OutOfService` if there is none. `Hoists.StateOf` says for a view what is going on (`HoistState`). `Hoists.Remove` takes the rope off, and the movers go on as ordinary ones; removing a mover does the same for the other.

**Ways.** A way leads over a hoist only if it can bring the agent there as things stand: not with the brake on, and up only if the shaft turns or nothing has to be lifted, with the weight of the agent reckoned in; it also has to be able to come. The verb `call` is `OutOfService` otherwise. Who waits for one looks again every five seconds, and gives up as `Unreachable` when the power is gone and there is no other way. `PreviewMove` names the lift but no times.

**In the step.** The movers of a hoist move in `movers`, in the place of the first of the two. System `hoists` (order −5 in `AfterWorld`, after the networks) counts what the shafts have given and sets what is wanted next. **Saving**: the block `simulation.hoists`, only if there are any; a file in which the movers do not fit it is refused. Without hoists there is neither system nor block. Everything a hoist goes by is saved or can be read off what is, so a copy goes on as the original does. A wire has power for it as long as something on it that is switched on ran on the last step, has something in it, or is at work on its next cycle (if that is no more than ten minutes off), and for a second after that, however many others use it; what is on the wire and stands does not count. A winch that was off for a moment, or a wire that was cut, goes on as before. A shaft lifts from the first turn above the 100 it needs, if slowly: what is less than a unit a step comes as one every so many steps. Nobody foresees anything: what a dynamo had left when its shaft stopped counts until the first draws it. What is in the way of a cage is remembered for a second without power as well, and somebody under it is pressed no oftener for it, nor for a brake that is put on and let go.

Example: `godot-mono --path Game hoists.tscn`, with `-- --play=all` by itself: 2 tonnes of coal in a cage of 200 kg up five metres take 117 kJ, and 53 with 1.2 tonnes on the other end.

Not yet: gears that make a strong shaft of a fast one; a rope that breaks; power given back on the way down; a crank that rides on the cage itself.

### In a level

`LevelMovers.Register(factories, sim)` reads `mover` and `hoist`. The short form is a cage of one cell from its own cell to so many above it, called "down" and "up"; levers and cranks say which hoist they belong to. The three kinds:

```level
// by hand
object hoist 6,1,2 name=hand up=5 crank=true
object crank 4,1,2 hoist=@hand

// by a machine: a coal cage of 2 x 2 with a counterweight of 1200 kg
object hoist 6,1,8 name=coal up=5 size=2x2 weight=200 counterweight=1200 node=@winch
object machine 12,1,8 type=winch name=winch

// by weight: two on one rope, held by a brake until somebody pulls the lever
object mover 6,1,18 name=right up=5 start=up
object hoist 6,1,14 name=left up=5 other=@right braked=true
object lever 4,1,14 hoist=@left
```

`crank` and `lever` are entity types of the game, with the verbs `crank` and `brake`; the winch comes from `LevelNetworks` and stands on a shaft as any machine does.

| Of both | |
|---|---|
| `name` | What it is called; needed. The cage of a hoist has the name of the hoist. |
| `up=5`, `up=4,8`, `down=5` | The stops, in cells above or below the object's cell. One is called "up" or "down", several "1", "2", "3". |
| `run=f6,u3` | For a mover: a way in steps, forward, back, left, right as it faces, up, down. |
| `stops=cellar,-,loft` | Names for the points, the object's cell first; `-` is only passed. |
| `start=up` | Where it is at the beginning. |
| `size=2x3`, `of=wood` | So wide and so deep as it faces (`facing`, else north), and of what. The object's cell is the lowest corner. |
| `body=platform`, `cabin`, `block` | A cabin has `height=2`, `walls=` of another material, `open=f,b` or `none`, `roof=false`. |
| `speed`, `acceleration`, `schedule`, `wait`, `running`, `carries`, `rideable`, `agents`, `things`, `fill`, `shove`, `hold` | As in `MoverSpec`, in metres and seconds. |

| Of a hoist | |
|---|---|
| `node=@winch`, `crank=true` or `crank=25` | What moves it; without either it goes by weight. The number is kg lifted by a metre in a second, `true` is 15. |
| `weight=200` | The cage itself, in kg; 50 for each cell of its floor if nothing is said. |
| `counterweight=1200`, `other=@right` | What is on the other end: iron, a second mover, or both. |
| `mover=@left` | An object `mover` of its own as the cage. |
| `friction=5`, `speed_per_kg=20`, `braked=true` | In kg, in mm/s for each kg, and whether the brake is on at the beginning. |

A winch belongs with its axle in line with the shaft: `facing=e` or `w` (rotation 1 or 3) on a shaft along z, `n` or `s` (0 or 2) on one along x. The simulation does not mind, the picture does.

The movers of a hoist may be listed after it. In a prefab all of it turns, and names written with `@` get the prefix of the stamp, also the `hoist=@coal` of a lever, so a shaft with its hoist can be stamped as often as one likes. What is written wrong is refused with the type, cell and line of the object; an `@name` that nobody has is found by the reader, with file, line and column. A `stop=` of a button or crank that is none of its mover's is found too, and so is a crank whose `hoist=@coal` is a hoist of the level that has no `crank=`. One that names something else or nothing is left alone: code may add what it is for later. Whether the shaft is free all the way is not checked: the cage stops where something is in its way. `LevelWriter` writes the objects as they were read; a hoist that was added in code is part of saves, not of level text.

`Levels/hoists.level` is the yard of `hoists.tscn`.

## 25. Fire and ice

Two systems of the step, `Simulation.Fire` (`Sim/Fire/`) and `Simulation.Ice` (`Sim/Ice/`), in `AfterWorld` at orders −20 and −10: after the air has moved, before the structure. **Both are opt-in per material**: nothing in the default table burns or freezes, and a world whose tables have nothing that does gets neither a system in its step nor a block in its saves. `MaterialTables.CreateFlammable()` is the default table with wood that burns and with cloth, oil, coal and ash; `MaterialTables.Freezing(table)` makes water freeze into a new material, ice; `MaterialTables.With(table, change)` changes any definition. Neither uses random numbers, and both do whole-number arithmetic only.

### Fire

**What burns** is data, `Flammability` on a material (`MaterialDef.Burn`: blocks, half blocks, thin walls and floors, fill) or on an entity (`EntityDef.Burn`, with `FuelUnits`): ignition temperature, units burnt per step, heat, smoke or other gases per unit, how fast it catches in a flame, what it leaves (`Ash`, or a solid it `Becomes`), whether water puts it out (oil: no), its light. A block is 255 units of fuel, a half block 128, a thin wall or floor 63, fill its amount.

**A burning thing** heats the air at its surface through the temperature layer, uses its fuel, gives off gas in exact proportion (what finds no room is counted in `GasLost`), and goes from the world through the world's own setters when it is used up. It lights what its flame touches: above it four times as fast as level with it, and level with it three times as fast as below. Besides, anything flammable catches fire where the air at its surface is as hot as its ignition temperature, whatever heated it.

**Burning through.** `Flammability.BurnsThrough` is for thin walls, thin floors and shut doors: the percentage that must have burnt before the fire comes through. Until then flames, smoke, light and full heat are only on the side it was lit from, and only the air there keeps it alive or chokes it. The air on the other side gets warmer evenly with how far the fire has got, up to the ignition temperature of the piece just as it comes through. So who feels a door knows how much of it is left, and nothing that catches no sooner than the door is lit behind it before that. It comes through earlier if the other side gets as hot as that from elsewhere, or a flame touches it there long enough. A door that stands open burns on both sides. Shut again at once it burns on the first only; after three steps or so the air on the other side is hot enough to keep it alight there too. Its light goes with it. A fire at both sides of such a piece lights both. The side is that of the cell the fire came from: the flame, the hot air, the cell given to `Ignite(cell)`, `Ignite(target, from)`, or the bearer of the torch in `IgniteWith`. `Ignite(target)` alone lights both sides. A view finds it in `FireInfo.Side`, and `FireInfo.Cell` is then the cell on that side, so that a game that asks which room burns gets the right one; where the piece itself is, its target or entity says. `IgniteWith` lights from that cell, and `HazardEvent.Source` names it. The default 0 is both sides at once, as cloth burns; the ready-made `Flammability.Wood`, and with it the wood of `CreateFlammable()`, has 60. Wood that burns in a file from before that goes on burning on both sides. Full and half blocks have no sides. What goes out before the fire is through is charred on the one side, `Charred.Side`. The sides are saved in a block of their own, `fire sides`, only while something burns or is charred on one side.

**A closed hut.** Wood that burns on one side first keeps the smoke of a fire inside in, and a small closed hut chokes its own fire: one of 4 × 4 or 6 × 6 cells, three high, of thin wood with no opening, lit inside, goes out after 11 to 15 s and stays standing, charred on the inside. When wood burnt on both sides at once, all of it burnt. With a window or a doorway, or lit from outside, it burns down as before, only more slowly (about 70 s against 30), and one of 12 × 12 has air enough inside to last until the fire is through. That is on purpose: it is what the rules for air and sides say. A game that wants every hut to burn sets `BurnsThrough = 0`.

Measured, with a ceiling between a flat held at 750 °C and one of the same size above it that loses no heat: with conductivity 1 the air above reaches 300 °C, where wood catches, after 37 s; with insulation 5 after 186 s, with 10 after 380 s, with 20 it is at 141 °C after 300 s and 243 °C after 600 s. From about 50 on nothing arrives: what comes in is less than what any room loses to its surroundings by itself, one unit (1/32 °C) per cell and step.

**Air** is not simulated as a gas of its own. Gas in a cell displaces air (`MaterialDef.Smothers`, in percent), and from `ChokeAt` on a fire has none there and goes out after 20 steps. So a fire in a closed room chokes on its own smoke, an open door keeps it alive, and steam puts fire out, with nothing more to store or save. The price: a fuel that gives off no gas never runs out of air.

**Putting out.** Water, snow, sand and ice on or against it (`MaterialDef.Quenches`), steam and smoke, cold, or `Extinguish`. Water counts on either side of a thin wall or door, also on the one that does not burn yet. The water is not used up by it, except what the heat boils away. A wall or door between them counts, and when it goes the fire goes out. What was put out by water or by command does not catch again for 100 steps. Boiling takes heat in the flammable table (`PhaseChange.LatentC`): without it a small oil fire boiled a pond away.

**Limits.** At most `MaxBurning` (512) things burn at once. When that many do, nothing else catches fire; what waits is lit as others go out, in the fixed order of `FireTarget`. `Lights` stands for all fires with at most `MaxLights` (12) lights: one for each block of 4 × 4 × 4 cells with fires in it, those with the most fires first; they are in the simulation's light map too, as lamps, so its saved lights do not hold them. `SetFireproof(box or zone)` marks areas in which nothing burns. The settings and the areas are saved.

**For games.** `Ignite`, `Extinguish`, `IsBurning`, `FireAt`, `Fires` (fixed order), `Charred` (what is partly burnt and does not burn now), and the events `Ignited`, `BurntOut`, `Extinguished` (with the reason). `ExposureAt(cell)` and `ExposureOf(agent)` say how hot it is and how many flames touch; the engine hurts nobody.

**With the structure.** What burns away is removed in one place, `FireSim.TakeAway`, and reported to `StructureSim` (`Recheck`, `SettleEntities`) if the game uses one: with support on, what a burnt post carried comes down, and what hung on a burnt wall falls. It is not `StructureSim.Break`, because it leaves ash and not debris, and raises `BurntOut` and not `Broken`. Protection from damage and protection from fire are separate marks. A burning thing that is picked up goes out and stays as charred as it was, unless its type burns in the hand (see below).

### Fire in the hand

`EntityDef.BurnsInHand` says that a type burns on when it is picked up: a torch, a lantern. The default is false, and then it goes out as before. In the hand it

- uses its fuel, gives off its gas and needs air at its bearer's head; at the end of its fuel it is removed, and `BurntOut` tells;
- shines from its bearer through the one path of all lamps (section 10, `LightOf`), so a guard with a torch costs what a guard with a lamp costs. For as long as it burns such a thing is a lamp wherever it is, also when put down; `Fire.Lights` leaves it out and `Simulation.Shines` answers for it;
- heats nothing, is not put out by cold, and lights nothing by itself, so nobody sets a house on fire by walking past a curtain. `Fire.IgniteWith(torch, target or cell)` holds it to something when the game says so; whether that is in reach is the game's rule. `Fire.Ignite(torch)` lights the torch. The one exception is gas that burns;
- does not count as a flame its bearer or anybody else stands in;
- goes out in water, snow or sand up to the bearer's head, in a fireproof area, in a container, and by `Extinguish`, after which it may be lit again at once;
- waits while its bearer is taken out: no light, no fuel used, no gas lit, and neither `IsBurning` nor `Fires` knows of it. It goes on when the bearer is back, or when it is given to somebody else or put down. (In a bag it is out in any case, whoever carries the bag.)

Put down, it burns like anything else and lights what it touches, unless its flame is `Guarded` (behind glass). `Flammability.Torch` and `Flammability.Lantern` are ready-made. `LightsGas = false` makes a lamp that is safe in a mine.

### Gas that burns

`Simulation.GasFire` (`GasFireSim`) runs right after the fire, in a world whose table has a gas with `MaterialDef.GasFire`; `MaterialTables.AddFuelGases` adds two, `fuelgas`, which rises, and `vapour`, which lies on the ground. It is one rule and not chemistry:

- **It is lit** in a cell that holds at least `From` (10) of it, by a flame there, by air of `IgniteC`, by an explosion that reaches it, or by `GasFire.Ignite(cell)`, a spark that takes effect in the next world step. It does not burn where smoke or steam displaces the air (`ChokeAt`) or in a fireproof area.
- **It burns**: each step a cell uses up to `BurnRate` units, taken from the gas layer exactly, heats its air by `HeatC` for each unit up to `FlameC`, and turns into the gases of `Gives` in exact proportion (`UnitsBurnt`, `GasMade`, and `GasLost` for what found no room). After `SpreadSteps` it lights its neighbours, not through walls or shut doors.
- **It explodes** instead where it is lit at `ExplodesFrom` (120) or denser: everything as dense that is connected, up to 512 cells, is used up at once and goes off through `StructureSim.QueueExplosion` in the same world step. The radius follows from the amount of gas (2 to 16), the power is `BlastPower` times the radius. Null never explodes, a power of 0 flares up without force.

A leak that is lit while it is thin burns as a steady flame; one left alone in a closed room gets dense and then explodes. The defaults follow from how thin a leak gets in this gas layer: an emitter of 120 units per step in the open holds about 13 in its cell.

**Bounded.** At most `MaxBurning` (256) cells burn and 2 explosions go off in a step, whatever the size of the cloud; the rest waits. Hot air is looked for in a quarter of the chunks with such a gas each step. An explosion lights the nearest cell of gas it reached, for the next step, and nothing more. Since every explosion uses up the gas it is made of, one setting off the next ends with the gas.

**For games and views.** Events `Ignited` (a new fire of gas, not every cell it spreads to) and `Exploded` (centre, cells, units, radius, power; the blast itself is told by `Structure.Exploded`). For drawing: `GasFire.Burning` with `Version`, readable after a load; the light of burning gas is among `Fire.Lights`.

**Saving.** Optional block `gas fire`, version 1. Events still to be told are in it, so a save made in one of them goes on exactly.

### Ice

**One material per cell** leaves no room for ice on water. So ice has three forms, and units pass between them one for one:

- A **lid** is the frozen part of a cell of water, counted from the top. The cell's fill stays water with its full amount; how much of it is frozen is kept by `IceSim` beside the world. The frozen units do not flow; the rest does, so water runs on under the ice.
- When all of a cell is frozen its fill becomes **ice**, a rigid fill: it does not spread, no water runs through it, and it falls if nothing holds it. Then the water in the cell below starts to freeze.
- A **sheet** is a frozen film of up to 32 units on the ground. It leaves the fill layer and lies on the ground of its cell, so that snow and sand come to lie in the same cell, on top of it, and not a metre above.

The alternatives were an ice material alone (a pond would have to freeze a whole metre at a time, or the ice would lie a metre above the water) and a second fill per cell (everything that reads fill would have had to change).

**Speed** is the latent heat: `Freezing.Rate / 32` units per step for every °C beyond the freezing point, both ways. At −5 °C ice that carries a person takes 38 s and a full cell 163 s of simulated time; a game with longer nights sets the temperature or the rate to match. Under the open sky the part that is the weather's is scaled by `AmbientRate`, so at rate 0 the sky freezes and thaws nothing, while a fire or a heater still does. Heat in a cell first makes up for the cold of the air: ice in a cell below its freezing point never thaws, whatever the rate. A pond that gets its roof at rate 0 is under cover from then on, and freezes or thaws like any room. Freezing gives off no heat into the temperature layer, and thawing takes none out of it.

**What it carries.** From 8 units a lid carries snow and sand. From half of `MaterialDef.Bears` (30 of 60) navigation lets people walk on it; below `Bears` for each person on the cell it holds for 10 steps (`Cracking`) and then breaks (`Broke`): the lid is water again. So one can cross thin ice but not stay on it. The engine moves nobody; what falling in means is the game's rule. `Ice.Break(cell)` breaks it by hand. `Ice.Cracks` lists what is cracking now, for how long and under whom; the time is in the save, so it is right after a load too. Ice on the ground carries anybody; ground is a floor, a full block, or sand and snow that fill their cells down to one.

**Meltwater** of a sheet that lies under something goes up or to a neighbour cell, as water would: not through walls or shut doors. A sheet that is shut in waits until something around it changes.

**Ground that takes up water** (`MaterialDef.Drain`) takes only what is liquid: nothing of a lid, and nothing through a sheet, which seals the ground until it thaws.

**By command.** `Ice.Freeze(cell, units)` freezes liquid that is there, at any temperature and also while it is somebody's turn, just as frost does: from the top down (0 if more of the liquid lies on top), no more than the cell holds, and with no liquid nothing happens. `Ice.Thaw(cell, units)` is the opposite. Both return the units and make or lose none. What the temperature makes of it afterwards is up to the weather.

**Slippery** is a property to ask for, `World.SlipperyAt(cell)`, 0 to 100, from `MaterialDef.Slippery`. Eight units of snow or sand on the ice bring it to 0. Navigation takes it as up to half a cell of extra cost; whether somebody slips is the game's rule.

**Not covered.** Water in the pipes of networks freezes by rules of its own, and only in kinds with a substance (section 29). What a burst pipe spills freezes like any water, and a heater on a wire thaws. An intake in a frozen pond takes ice as if it were water; no unit is lost by it. Lids and sheets are drawn by `IceView` (section 11). For views, `Ice.Version` says that something is different, `Ice.ChangedSince(version, cells)` where, and `Ice.Cells` is all of it, for the start, after a load and after more than 4096 changes. A block built onto a sheet destroys it as it destroys fill, counted in `UnitsDestroyed`.

### Both

**Conservation.** Fuel used, gas and ash made are counted, with what found no room, and gas and ash are the stated multiple of the fuel. Water, ice and sheets add up to the same number throughout a freeze and a thaw; the tests check that.

**Two liquids.** Oil on water did not come to rest, because each took the other for an edge to run over. A liquid now rests on another as it does on the ground. There is no density: oil poured on water stays on top, and so does water poured on oil.

**Handlers.** The step of the fire and that of the ice are each one change of the world (section 23, `World.BeginChange`), and so are putting a fire out and breaking ice. Handlers run when all of it is done: those of cell events first, once per cell, then those of fire and ice, in the order in which things happened. They may save, load a file, throw, and change the world or the fires. What cannot be part of the change because it raises events of its own is kept in a list and done afterwards: removing a burnt entity, telling the structure about a burnt post, and the events themselves (`FireSim.Due`, `IceSim._due`). The list is in the save, so a file written in a handler still brings down what the post held up, and what a throw left over is done at the start of the next step. What a handler lights, puts out or breaks is told after what was due before it, so the events stay in order; answers to answers are cut off after 16: `Ignite` then returns false and `Break` 0. If something is lit, put out or broken inside somebody else's change (a network's `TakeOther`), it is told at the next step of the fire or ice. The books of both follow `ChangedNow` and `TemperatureChangedNow`, where they only take note.

**Saving.** Blocks `fire` and `ice`, version 1, in the validating form, by material name. Changes to the material table, also `Override` in a running world, are noticed at the next step, or by a save before it. They are optional (`World.AttachOptionalState`): an owner that writes nothing gets no block.

**Cost.** Nothing where nothing burns, freezes or thaws. Measured at 128 × 128 × 32 (`Sim.Bench`, release build, three runs on a busy machine): a two-storey wooden house of 612 pieces burns down in 840 world steps (556 when wood burnt on both sides at once), median 0.7 ms per step with all the heat and smoke it causes, of which the fire itself 0.07 ms (means 0.6 to 0.7 ms and 0.12 to 0.13 ms), with up to 400 pieces burning at once; a pond of 20 × 20 × 2 freezes through at a median of 0.02 ms per step and thaws at 0.06 ms, 0.15 ms with the water moving. While something burns, every cell that changes could mean water or sand at a fire. Fires are therefore counted by chunk, and a change in a chunk without one is passed over: a flood that changes 9,750 cells per material step takes 4.1 ms, and 4.6 ms with a fire far off (6.7 ms without the count). What is left of the difference comes from there being warm air anywhere in the world, with or without fire.

Not yet: fire harming things that do not burn; a climate hot enough to light things by itself.

## 26. The heist: a second game on the foundation

A crew of three takes a crown out of a museum at night. It is here to prove that the foundation carries a game without snow, and to find what is missing for that. Start: `godot-mono --path Game heist.tscn`.

**What is where.** The museum is `Levels/heist-night.level`. What follows from what is `Levels/heist-night.json`: goals, timers, what raises the alarm by how much, the stages, when turns begin and end, winning and losing. `Heist/` holds what is neither: what the game's verbs do, how guards behave, and the words the scenario calls (`HeistGame.Story.cs`). Both files are embedded in the library. `Game/Heist*.cs` shows the state and passes on input.

**Light is the main rule.** The night is `Lights.Ambient = 16`. Below 40 a guard sees somebody only from two steps away (`SenseConfig.MinLight`, `ProximityRange`). Lamps hang on circuits; switches turn off a room, the fuse box all of them. Guards put lights, fuses and doors right again (`PutRight`), and an empty case or an open door breaks an expectation and raises the alarm.

**The crew.** Skills are stats of the rules toolkit. What a verb is called, who may do it, why not, and what it costs whom are the engine's terms for verbs (`HeistGame.Terms.cs`): getting past a lock is one verb, `break_in`, which Odile does in four seconds without a sound and Bram in one with a bang. A refusal without words (nothing to shut, not learnt) is not listed; one with words is shown. `ActionsFor` lists the rest for one person and one thing; the hint at the mouse, the menu and the marks over things all read it. Whoever is caught may slip free once (the shadow twice), which leaves the guard out of breath for one turn. Nobody can be laid hands on before they have had a turn of their own since a guard recognised them (`CrewMember.Warned`).

**Alarm.** A pool from 0 to 100 that fades, down to the start of its stage and not below. At 30 guards walk faster, at 60 their chief comes in, at 100 they run and the police are there in two minutes. Cutting the power costs 30 points at once: a dark museum helps, but the guards are wary from then on.

**Being careful pays.** A guard has 10 action points for a turn on the rounds and 17 after somebody, one more than the fastest of the crew, so a straight run does not shake them off and getting out of sight does. An evening nobody was seen in brings 600 points; every sighting costs 100, every stage of the alarm 100; being quick brings a quarter of a point for each second saved. Bots measured over 300 evenings: whoever watches the guards wins about two of three, whoever just runs in and out about half, and whoever hurries about one of three. All doors are expected to be as they were, also by the guards who see them from the other side.

**Every evening is another.** The seed decides at which stop each guard begins the round; it is saved, shown in the help and asked for with `--seed=n`.

**Loot counts when it is in the van.** Whoever stands at the van stows what they carry. At dawn or when the police arrive the van leaves with who is there; with nobody there the evening is lost.

**Time** runs until a guard has recognised somebody in view, then goes by turns until nobody is watched or hunted any more, or for four quiet rounds.

**Whoever is caught** is taken out (`Simulation.TakeOut`) and stays in the list, so that the end can say who it was; what they carried stays on the floor. Saves up to 17cb0d1 kept them in a gap of the hedge instead; loading one takes them out.

**Tested** (`Sim.Tests/HeistTests.cs`): four bots play whole evenings: a quiet one wins unseen, a careless one is seen and wins, a greedy one carries off everything, a reckless one is caught; over several evenings the quiet one makes far more than the careless one. Saves of earlier versions (`Sim.Tests/Saves`) load and go on. Saves in real time, while picking a lock, in turn mode and with somebody caught go on byte for byte like the game they were taken from. Every way in, every prize and every stage of the alarm has a test of its own.

**Scripted runs.** `-- --play=win` and `-- --play=caught` play an evening by mouse and key events sent through the same path as a player's, check what the hints offer, print the result and quit with 0 or 1; `--shots=folder` takes pictures. They quick save to a file of their own.

## 27. Dangers to people

`Simulation.Hazards` (`Sim/Hazards/`) tells a game what agents are exposed to. What that does to them (hit points, fear, coughing, fainting) is the game's rule. It exists only once a game asks for it.

**One shape.** A `HazardEvent` has an agent, a kind, a phase, a strength, a source cell, a gas and how many steps it has lasted. The kinds:

| Kind | Strength | Where |
|---|---|---|
| `Fire` | burning things at the body, burning gas included | feet and head |
| `Heat`, `Cold` | °C | the hotter, the colder of feet and head |
| `Gas` | concentration, one exposure for each gas | feet and head, or the head only if it is `Breathed` |
| `Blast` | strength of the explosion there, as `Explode` works it out: weaker with distance, stopped by walls | the stronger of feet and head |
| `Debris` | size of what came down (63 thin wall, 128 half block, 255 block) | the first person below, unless a floor, block or blocking entity is in between |
| `Impact` | how hard something thrown, shot or rolling, or a blade hit (`FlightSim.StrengthOf`); `Thing`, `ThingType` (null for a blade), `By`, `Cause` | who was hit |

The first four last: `Began`, `GoesOn` every `Every` world steps (10, a second), `Ended` after `Linger` steps without. The other three are blows, `Struck`, told once. `HazardEvent.Acts` is true for all but `Ended`: a game that takes hit points by the second needs one handler with one `if`.

**Limits are data.** `Hazards.Define("person", new HazardLimits { HotC = 50, Gases = … })` says from which strength on a kind of agent is told of what; null leaves a kind out. `Hazards.Everyone` is the kind of all who have none of their own, `SetKind(agent, kind)` gives one. Definitions are set at every start, like jobs; who is of which kind is saved.

**Asking.** `Hazards.Of(agent)` is what the agent is exposed to now, also after a load, for a view or a rule; `StrengthAt(cell, kind)` is the same for a place, for a game's own AI.

**Who.** Agents that are present. One that is taken out is told `Ended` and nothing more until it is back.

**When.** What lasts is looked at in the world step, after the structure, so never while a player thinks. Blows are noted as they fall and told in the world step or, in a tick without one, as the very last of it, never in the middle of the explosion: a handler finds the world whole, and a handler that throws loses nothing. Whoever saves because somebody was hurt does it with `AtSavePoint` (section 13). What handlers cause is told in the next tick, so a chain goes one link at a time.

**On movers** (section 24). A rider is exposed where they count as being, on every tick of the ride. The body on its way shelters as it does at a stop: its roof from debris, its walls from explosions, for whoever is in it, behind it or under it; it takes no damage itself. An open deck shelters nobody. A torch goes on burning in a rider's hand and on the deck.

**What tells what.** Hazards tell of what comes to somebody from the surroundings. What a mover or a fall does has its own events, because a game needs what only they know: `Movers.Crushed` (which mover, again every second), `Falls.Landed` (how deep, into how much of what) and `Falls.Struck` (what came down on whom). None of it is told twice.

**Things.** `EntityDef.FeelsBlast` is the strength from which things of a type are told of in `Hazards.EntityBlasted`. The game removes, moves or damages them there; the engine throws nothing by itself; a game that wants them to fly calls `Flights.Launch` (section 28) there.

**Saving.** Optional block `hazards`, version 2 (1 is still read): kinds, what lasts, and what is still to be told.

**Cost** (`Sim.Bench`, release build, 128 × 128 × 32). Twenty people with nothing near them: 0.6 to 0.7 µs per tick, no memory. 32,000 cells of gas that could burn and do not: 0.7 µs per tick on top of what the gas costs to spread. A cloud of 4,000 cells burning off, 256 cells at a time: fire and burning gas 0.09 ms per world step in the mean, 0.7 ms at worst; the air that spreads its heat and smoke takes far more, 28 ms. The same cloud exploding in four pockets: 9.4 ms at worst.

Not yet: being crushed, a fall and a thing that falls on somebody as hazards of their own, so that one handler hears all that hurts; explosions stopped by shut doors; fluid as a danger (drowning); a carried torch warming its bearer.

## 28. Things that fly and roll, and traps

### 28.1 Flying (`Sim/Flights`, `Simulation.Flights`)

Anything that is not part of the building can fly: thrown stones, darts out of a wall, an arrow, a vase that somebody or nobody hurls. `Flights.Launch(thing or type, from, velocity in mm/s, by, cause)` is all there is to it; `by` is the person whose doing it is (it does not hit them), `cause` any text, such as the name of a trap. While it flies the entity is nowhere (`EntityPlacement.None`) and `Flights.All` says where it is, how fast, for how many ticks, by whom and why, also right after a load. When it has come to rest it is an ordinary entity again.

Data on the type (`EntityDef`):

| | |
|---|---|
| `Flies: FlightRules` | `Gravity` (mm/s²; 0 flies straight on for 20 s), `Bounce` %, `Pierces` (goes through people), `SticksFrom` (strength from which it stays in a wall; only for types that are mounted on faces and can be carried), `Damage` (blunt damage to the wall it hits, % of the strength), `Noise` (metres). Null flies like a stone. |
| `BreaksFrom` | strength from which it breaks, when it hits something and when something hits it. What was in it is left lying. |
| `StopsThrown` | whether it stops what flies; by default if it blocks movement. |

**Strength** is one measure for all that flies and rolls: ten times the weight in kg times the speed in m/s (`FlightSim.StrengthOf`).

`Flights.Happened` tells of the launch, of people, things and walls that were hit (who, how hard, by whom, where), and how it ended: landed (and into which fill), stuck, broken, lost. People hear of it through the hazards as well: `HazardKind.Impact`, with `Thing`, `ThingType`, `By` and `Cause`. What it does to them is the game's rule.

**Throwing.** `Flights.PlanThrow(agent, item, cell | agent | thing)` finds the arc (flat, else high over a wall) and gives its path for the preview: points per tick, whom it hits, where it lies in the end, whether it `Reaches` the target. `Simulation.OrderThrow` does it as work (the built-in job "throw at", cost `Flights.ThrowCost`). `Flights.ThrowSpeed` is the game's rule for how strong somebody is. `Flights.Preview` is the same for a launch without a thrower.

Decisions:
- *Whole numbers.* Positions are kept in 1/3,600,000 of a cell, so that mm/s and mm/s² come out whole per tick, and borders between cells are compared as fractions. The preview takes the same steps as the flight; a test flies hundreds of them and compares every point.
- *A point against cells, a column against people.* The thing itself has no size in the air; a person is 0.6 m wide and 1.75 m high at the exact place they are at. A chair flies through a gap a chair would not fit through, but lands only where there is room and nobody stands.
- *After its first hit it hurts nobody any more* (unless it pierces, or breaks what it hit and goes on at half speed).
- *A wall feels the blow after the step.* Damage raises events, so it is dealt when the step is whole; the thing waits a tick at the wall and then goes through or bounces.
- *In turn mode a flight is an action*: time runs until all has come down. Nothing hangs in the air while a player thinks.
- *It comes down on its middle.* The point that flies is the middle of the underside, so something of several cells lies round the cell it comes down in, and one that is lifted and dropped lies where it stood. The preview knows that what the throw breaks leaves room.
- *What nothing can hold is left nowhere*, as with things put down where there is no room. What falls out of the world is removed.
- Things that burn in the hand burn on in the air, and lamps shine on their way.

**On movers** (section 24). A body on its way stops what flies as it does at a stop; it takes no damage itself.

Not covered: two things do not meet in the air; a thrown thing does not lead a moving target; what a wall leaves as rubble is not in the preview.

### 28.2 Rolling (`Sim/Rolling`, `Simulation.Rolling`)

A type with `Rolls: RollRules` rolls: a ball of 1×1×1 to 3×3×3 cells, or with `Log` a log or barrel, which rolls only across its length. It starts by a push (`Rolling.Push(thing, direction, mm/s, by, cause)`, or the verb `push`), when a trap or a rule lets it go (`Rolling.Release`), and by itself when it stands on a slope or its support is gone. A thing whose state `held` is true is wedged and stays until it is released or the state is taken away.

It rolls along x or z from cell to cell and up and down in half cells, so stairs, half blocks and slopes are all the same to it: downhill it gains speed, on the level it loses `Friction`, uphill it slows down and comes back. At a wall a ball turns into the open side of a corridor or bounces; what is weak (glass, thin brick, a vase, a chair) breaks or is pushed along. Over an edge it falls. Sand, snow and water slow it; a barrel with `Floats` stays on top. With `Fills` it becomes part of the ground in a hole of its size.

People in its way are run over once per passage: `RollNews` and `HazardKind.Impact`, with who set it going. `Rolling.All` and `Rolling.Of(thing)` tell a view the exact position, the direction, the speed and how far it has turned (`Rolled`), also right after a load.

Decisions:
- *Cells, not physics.* Every step can be computed in whole numbers, a corridor steers it exactly, and a level author can foresee where it goes. It never rolls diagonally.
- *Top speed 6 m/s* by default, between running (5.1) and hopeless: a chase that can be designed. `TopSpeed` changes it.
- *In turn mode* it moves only while somebody acts: the boulder is a countdown, not an action that has to end before the next turn.
- *Its noise is nobody's*, that of a throw is the thrower's: guards look for whoever threw the stone, not for the owner of a boulder.

**On movers** (section 24). What rolls lies still on a lift until that has arrived, and a body on its way is a wall to it. A gate that slides along itself holds no cells, only its faces, and stops it as well. If a mover pushes it on, its own way is over. Where things fall (`Falls`), those that roll are left out: they fall by themselves, are told of in `Rolling.Happened` only, and one that is `held` stays where it is even over a hole, as if it hung on a rope.

Not covered: balls do not push each other in a row like billiard balls beyond the first; a log does not turn.

### 28.3 Traps (`Sim/Traps`, `Simulation.Traps`)

A trap is data: **signs** that set it off, **what it does**, and who knows of it. It has no body. Plates, wires, levers and doors are entities, known by name as in the scenario (section 22: the `name` value, else the type), so several plates can work one door and one plate several things.

**Signs are states of entities.** `EntityDef.Senses` makes a type feel, and what it feels sets its state `on`:

| `SenseRules` | on while |
|---|---|
| `Weight` | that many kg are on it: people (75 kg and what they carry; `Traps.BodyWeight`), things and what is in them, what rolls over it; for a container (a pedestal) what is in it |
| `Crossed` | somebody or something is in its cells or flies through them |
| `Light` | it is at least that bright there |
| `People`, `Things` | false: these do not count |
| `Stays` | once on it stays on: a wire that has snapped |

The state `senses` on one entity replaces its type's weight or light. A lever, a chest (`chest:open`), a lamp that goes out (`!lamp`) or a taken idol (`idol:taken`) need no sense at all; their state is the sign. Because it is ordinary state, the scenario hears of plates like of any lever, and a rule of its own is never needed twice.

**In a level file:**

```
object plate 8,1,2 name=p1
object boulder 1,1,2 name=ball held=true

trap darts when=p1 delay=0.2s reset=2s hidden=true notice=2 data.find=12
  shoot dart 8,1,6;8,2,6 dir=n speed=18
  wait 0.5s
  noise 8,1,6 loudness=10
end

trap gate when=p2,p3 need=all avoid=0
  set gate open=true
back
  set gate open=false
end
```

| Setting | |
|---|---|
| `when=` | signs divided by commas: `plate` (its `on`), `chest:open`, `idol:taken`, `!lamp`. Without it the trap goes off only by hand, by a rule or in a rhythm |
| `need=` | `any` (default), `all`, or how many |
| `delay=`, `reset=` | before the first thing it does; after the last until it can go off again |
| `once=true`, `uses=` | how often in all |
| `every=`, `phase=` | a rhythm, while the signs hold, or always without signs; and when it begins |
| `armed=false` | has to be armed first |
| `hidden=true`, `notice=`, `known=` | nobody knows it; found by whoever sees it from so many metres; teams that know it |
| `area=`, `avoid=` | dangerous cells besides those of the signs; what a way round is worth in cells per dangerous cell (50), or `never`, or 0 for what is no danger: without it people also walk round a plate that opens a door |
| `at=` | further entities it can be disarmed at |
| `data.<key>=` | for the game: how hard to find, how hard to disarm |

| Line | |
|---|---|
| `shoot <type> <cells> dir=\|to= [speed=]` | something flies from each cell (28.1) |
| `drop <type> <cells>` | something falls, and rolls on if it can |
| `roll <entity> [dir=] [speed=]` | lets a boulder go (28.2) |
| `set <entity> <key>=<value>`, `toggle <entity> <key>` | doors, lamps, a trapdoor's state, anything a view shows |
| `strike <cells> strength= [for=]` | blades, spikes: a blow to each who is there or comes in, once each |
| `pour <material> <cells> amount= [for=]`, `gas <gas> <cells> amount= [for=]` | sand, water, gas, once or in every world step |
| `ignite`, `break [side=] [damage=]`, `explode radius= power=`, `noise loudness=` | |
| `slide <name> <cells> by=<x>,<y>,<z> [side=] [speed=] [drops=true]` | parts of the building move: a slab that falls, a wall that closes, a trapdoor (below) |
| `move <mover> home\|out\|<stop>\|start\|stop\|reverse` | sends a mover, one that a trap has made or any other |
| `trap <name> setoff\|arm\|disarm\|jam` | one trap works another |
| `wait <time>` | |

Cells are `x,y,z`, boxes, several divided by `;`, or `@name` of a marker or zone above. `back` begins what it does when the signs have ceased. A prefab takes its traps along, turned; with `as=west` the trap is `west.<name>`, and so are the names of the fragment's own plates and doors that its traps speak of. Every mistake is an error with line and column, also a name no object has. The reader puts traps into `Level.Traps`; `LevelTraps.Set(level, sim)`, after the objects are spawned, hands them to the simulation.

**Parts of the building.** `slide` takes the blocks out of the cells, or with `side=` the thin walls or floors on that side of them, and makes a mover of them (section 24) with this name and two stops, `home` where they were built and `out`, straight along one axis from there. The first time it is made and sent; after that it is only sent. `move <name> home` brings it back. Until the trap goes off it is ordinary building that can be broken, and what is gone by then does not move. A part of a mover is not part of the building: a trap whose `slide` names a wall of a cabin or a block of a lift that stands there when the trap is added is refused, with both names (so movers come first), and one that stops there only later keeps what is its own. In the same way only the first of two that slide the same cells under different names has them. If there is no room for a mover (water in the cells of a wall), all stays as it is. What has been damaged is whole again when it moves: a mover knows only whole and broken parts.

What is mounted on it and has no other hold goes along: a picture on a wall that slides up, a lamp under a trapdoor, a door in it. So does what is on the side that goes first: it is as flat as the wall, which closes flush with the picture in between, and brings it back. (Let go it would lie before the wall and keep it from closing.) Only what juts out over the edge on that side is let go and comes down. What a game hangs on it later it fixes with `Movers.Attach`.

What one name slides is made once, by the trap that goes off first. So all traps that slide the same name have to say the same of it, cells, way, side, speed and `drops`; if not, the level, the scenario or `Traps.Add` is refused with both names.

```
trap hatch when=plate reset=5s
  slide hatch 4,1,4..5,1,5 by=-2,0,0 side=down drops=true
  wait 2s
  move hatch home
end

trap press when=idol:taken once=true
  slide press 2,1,3..2,3,5 by=5,0,0 speed=0.5
end
```

It pushes people and things before it, and presses on those that cannot give way. Whom is told in `Movers.Crushed` with the mover, whose name is the one in the line; what that does to them is the game's rule, and `Hazards` does not tell it a second time. It is told once for each person and thing until the mover has arrived, sets out again or is turned round, and not every second as for the movers of section 24: a wall that has closed on somebody stands there, perhaps for good.

A trapdoor best slides sideways, as above. One that goes down (`by=0,-3,0`) has whoever fell lying on it in the end, and cannot come home through them.

`drops=true` is for trapdoors: it leaves behind what stands on it, which then falls. All that a trap makes has `MaxHoldTicks = 0`, so it waits for nobody and opens within about 18 ticks also under somebody who is just stepping onto it. How long a mover of the game's own waits for them is section 24's matter.

**In a scenario** the section `traps` takes the same settings, and the same lines in `do` and `back`. `{"trap": "darts", "becomes": "setoff"}` is a source (`setoff stuck back ready armed disarmed jammed notdisarmed found`), `{"trap": "darts", "order": "setoff"}` an action (`setoff arm disarm jam`, `reveal` to the event's agent, `mark` for everybody), `trap_is(darts, disarmed)` a condition. So a timer, a zone, a counter or a word spoken sets off a trap through a rule, and conditions no trap has are the scenario's.

**In code** `Traps.Add(TrapDef)`, with `TrapEffect.Read(world, "shoot dart 8,1,6 dir=n")` for the lines; `SetOff`, `Arm`, `Disarm`, `Jam`; `Traps.Happened` tells all that happens.

**Knowing.** What is not hidden everybody knows. A hidden trap is known to the teams in `known`, to who has seen it from `notice` metres, to who was shown it (`Reveal`, `RevealTo`, `Mark`), and to who set it off. `Unnoticed(agent, metres)` lists what a check of the rules toolkit could find; the check and its difficulty are the game's. Whoever knows a trap that can go off plans round it (section 9, costs of the game's own), in real time and in turn mode, on foot, on the way to a lift, and at it: which door to get on and off by, and where on the deck to wait, there and where that place comes to be at the other stop; if only bad places are left they wait for the next ride. Who learns of a trap only when already on the deck, or while standing in it to wait for the lift, stays put there until the ride is over or has come. It plans anew on finding one on the way; who does not walks in. With `avoid=never` a way through it is no way, but somebody sent right onto it goes. Prices in action points do not change.

**Disarming.** The verb `disarm`, on the type of the plate, costs what the type says and works only for who knows the trap; `Traps.Disarming` is the game's answer: done, failed, or it goes off. A stone thrown through a wire or a barrel rolled over a plate sets it off like anybody. Jammed, it is heard to stick (`Stuck`) and does nothing.

**For a view**, all there after a load: `Trap.State`, `TicksLeft`, `Fired`, `Marked`; `Traps.Active` for what lasts (blades that are out, sand that runs); the plates' `on`; `Traps.IsConcealed(entity, agent)` for what must not be shown to whom; `Traps.CellsOf(trap)` to mark the ground.

Decisions:
- *Extending, not a second rule system.* Traps have no conditions, counters or stages; the scenario has. What is new is only what rules cannot do: feel weight, run steps with waits exactly to the tick, be hidden and be walked round.
- *It goes off on the edge*, when its signs come to hold, not again while they do. What holds when it is first looked at does not count, so a level may begin with the idol on its pedestal.
- *Everything is done at the end of the step*, when the world is whole, and told in the same order; a handler may save, load, disarm or throw. What an effect does to several cells it does cell by cell, each with its own news, and a game saved by a handler in between does the rest. Not covered: a save by a handler in the middle of one explosion, whose further damage is lost with it (section 19), as with any other explosion.
- *A dart belongs to no person*: `By` is empty and `Cause` is the name of the trap, so it can hit the one who set it off. The news of the trap says who that was.
- *In turn mode* delays and rhythms run while somebody acts, and nobody has to wait for them.
- *What a save holds counts*: traps are saved with their definition (optional block `traps`, version 1). A scenario adds only those a save does not know. Hooks are the game's and set at every start.
- *There is no removing* a trap: a disarmed one is out of the way.

Not covered: a sense of its own for sound (a rule hears noise), traps that move with a machine, and NPCs who set or repair traps by themselves (the orders are there for a game's jobs).

## 29. Steam and pressure

Networks (section 6) carry amounts. A segment kind can ask for more, one of two things:

- a **substance** (`NetworkKindDef.Substance`): what is in it is a liquid and its gas, with a temperature and a pressure. Pipes, tanks, boilers and radiators are all kinds of this sort and differ in their numbers only;
- a **rated speed** (`RatedSpeed`): a shaft with momentum. Its content is energy, and the speed follows from it.

Kinds that ask for neither, and games that have none that do, are as before: the same results, the same saves, no system, no time.

### What a network of a substance is

One body with **two numbers: how much is in it, and how much heat**. Temperature, pressure, how much of it is steam and how much is ice follow from them (`SubstanceDef`, `Substance.Phase`), worked out when they are asked for after a change. So there are no rules for boiling, condensing or freezing, nothing that has to be kept in balance with something else, and nothing that can swing: it boils because there is heat for it, and pressure rises with content and with heat because the boiling curve says so.

- Water: a unit of heat warms one unit by 1 °C, boiling takes 200, thawing 80; a unit makes 8 of steam, as in the cell world. The curve is that of real water (1 bar at 100 °C, 10 at 180). Another substance is another `SubstanceDef`.
- Pressures are hundredths of a bar above that of the air. A kind for the gas has the pressure of its steam. A kind for the liquid has a cushion of air that is pressed together as it fills, so a pump has something to push against; one with `OpenTop` has only the weight of the water.
- **Height:** for liquid a tenth of a bar per metre. A pump of 1 bar lifts water ten metres.
- **The walls** (`Shell`) hold heat too. A cold steam pipe first condenses what comes into it, and an empty boiler over a fire gets hot rather than infinitely hot.
- **The rooms:** each segment shares heat with its cell, both ways, by `HeatLoss`: a bare pipe 4, a wrapped one 1, a radiator 16 (up to 64; beyond 16 each more counts for a quarter). This goes from segment to segment, an eighth of them a step.
- **Filling:** `Put` and `put=` in a level fill a pipe only as far as it stands without creaking, which for a water pipe of 8 bar is 34 of its 40 units a cell; a level that asks for more is told so. `beyond: true` fills on, to burst it. An output that names no `UpTo` stops there too; one whose author wants it to overfill the pipe names one above what the pipe stands. Heat has no such limit: fire, a stuck damper and a shut valve burst a boiler as ever. A pipe from a save made before its kind had a substance was full to the brim: it keeps what it stands, and the rest is spilled.
- **Ice:** below 0 °C the water freezes bit by bit. From half on nothing liquid gets through (`NetworkState.Blocked`), unless there is hardly any water in the pipe: a film of ice thaws in what comes. Frozen through and at least half full, the pipe wears and bursts, unless it `StandsFrost`.
- **Ports** of water, steam and heat plug into any kind that holds the substance: a boiler takes water, gives steam and is heated. `Kind` on a port says which, if several share the cell. `From`, `Full` and `UpTo` are the readings at which an input begins to get something and gets all it wants, and against which an output can push.

**Decided:** one temperature and one pressure per network, not per segment. A step then costs by networks and ports, not by pipes, and a player can understand a gauge. The price: a long pipe is as warm at its far end as at the boiler, and a stretch out in the cold does not freeze by itself. Where that matters, put a valve in between: every valve makes two networks of one. For the same reason the capacity of a kind limits a network as a whole, which makes a thin pipe between two valves or fittings a bottleneck.

### Links

A node with a `NetworkLinkDef` and two `Through` ports lets something pass between two networks, or out into the world (`NetworkPortDef.Vent`), driven by the difference in pressure and never more than evens it out. For liquid each step is tried out and halved until the pressure where it comes from stays at least as high as where it goes, so water comes to rest in any ring of valves; and a link whose ports are at different heights has to lift the water (a tenth of a bar per metre), so only a pump gets it up. `OneWay`, `OpensAt`/`ShutsAt` (safety valve), `Holds` (reducing valve). Between two heat ports it passes heat but no water: a condenser. Between shafts it is a clutch or, with `GearTo`/`GearFrom`, a gearbox; it conserves energy, not momentum. `NetworkNode.Opening`, 0 to 1000, says how far it is open; for a machine it is the throttle.

### Machines

Recipes as ever, with a few additions: `Period` (one cycle in so many steps), `Rises` and `Falls` (steps to full speed and to a standstill), `UsesHeat` (what an engine takes out of its steam), `Cools` (a cooling tower), `Flywheel` on the port of a shaft. The heat of what goes in comes out with what goes out. `Turned(quarterTurns)` gives the same machine facing elsewhere, by the name `engine@1`.

`PlantKit` holds definitions to take, change with `with` or replace: the kinds `water_pipe thin_water_pipe tank steam_pipe wrapped_steam_pipe radiator boiler shaft wire`, and the machines `firebox electric_heater engine open_engine turbine generator pump electric_pump hand_pump well tap condenser cooling_tower steam_valve water_valve one_way_valve reducing_valve radiator_valve thin_fitting steam_trap safety_valve whistle clutch gearbox_up gearbox_down`. `PlantKit.AddTo(catalog)` adds them all, sparing names that are taken. A governor is not a machine but a control (below).

**Variants** (`NetworkKindDef.VariantOf`): a kind that differs from another only in `HeatLoss` and `StandsBlast` can be declared a variant of it, as `wrapped_steam_pipe` is of `steam_pipe`. Pieces of both join, are one network and count as one kind for ports, gauges and readings; each loses heat for itself. A cell holds one of a family. Everything else (what it holds, what it stands) belongs to the network as a whole, so it cannot differ. The price is that wrapping no longer keeps two pipes apart that run side by side: leave a cell between them, or write the run with `sides=run`. In a file from before, bare and wrapped neighbours join when it is loaded.

### Limits and what comes of them

`Stands` is the pressure (or speed) a kind stands, `StandsHeat` the temperature: a boiler run dry. The plain `boiler` stands 250 °C. With water in it, it is as hot as steam of its pressure, 190 °C at 12 bar, and healthy ones stay below 185; dry on a full fire it gets there while the works still run on its last trickle, so it does not feed them all day. The boilers of later years (below) stand 400, since superheated steam is to come out of them one day; a game's own kind made `with` the plain one that stands more than 20 bar needs a higher one too. From 75 % on the network **creaks**: `NetworkAlarmKind.Creaking` once, and `NetworkState.Creaking`, `Strain` and `WeakSpot` for as long as it lasts. Beyond 100 % its weakest segment wears, the faster the further beyond, and bursts at 1000. Wear stays, and lowers what the segment stands to half at the end, until somebody mends it (`Repair`); `Damage` adds to it from outside. Which of several equally good segments is the weakest is settled by a mix of their numbers, so it is not always the first.

**Fire without water** is told before anything creaks: `NetworkAlarmKind.Dry` once, when a kind with `StandsHeat` is at 100 °C and less than a tenth full of liquid, and `NetworkState.Dry` until it is 15 % full again. Creaking follows from heat as from pressure, at 75 % of `StandsHeat`; it ends when the pressure is down, whatever the heat, as long as there is water in it. A boiler lit empty tells so well before 35 s and bursts more than 35 s after that.

A burst segment is gone, as if destroyed: its neighbours leak, the more the higher the pressure. **A boiler bursts as a whole:** if the kind has a `Blast` and the segment belongs to the vessel of a machine (`MachineDef.Vessel`), all cells of that vessel go in the same moment, whatever broke the first, with one `Burst`, one explosion as strong as that of a single cell, and one `SegmentDestroyed` for each cell. A second boiler that touches it is one vessel with it in the network but a body of its own: it is emptied with the first and left open where they met, and bursts only if the blast is too much for it, which is told as a second burst. Pipes, shafts, tanks and boilers laid by hand without a machine go segment by segment. `Machines.CellsOf(alarm)` says which cells went, for views and for a game's own damage. With `Blast` it explodes: everything in it comes out, into up to 64 open cells around it, and `StructureSim.QueueExplosion` does the rest in the same step, with more power for more pressure. Steam and temperature go into the ordinary layers, so what hurts people there does so here.

**Explosions and pipes:** a kind with `StandsBlast` feels every explosion of `StructureSim`, whatever set it off. Each of its segments the blast reaches wears by 1000 · strength / `StandsBlast`, on top of the wear it has; at 1000 it bursts, and a boiler goes up in its turn. What a wall shields from the blast is spared, by the same rays that decide about blocks. 0, the default, means that explosions do nothing to it. Any kind can have it, also one without a substance; those of `PlantKit` do. The news comes with the next step of the world.

### Gauges, controls, hands

- `AddGauge(name, quantity, cell, kind, marks…)`: pressure, temperature, speed, level, strain, satisfied, flow. A **mark** tells when the reading comes up to it and when it has fallen a twentieth below it again (so a trembling needle rings once), by `Alarm` and, if it names one, as a scenario event with the reading as value and the gauge's name as text. In conditions: `reading('boiler') >= 400`. An unknown gauge reads 0; it is not checked when the rules are read, since gauges come and go.
- `AddControl(gauge, node, target, band, opensAbove)`: sets the opening of a node by a gauge on every step, in proportion within the band. A governor, a float valve, a damper. `Enabled = false` hands it back to whoever is at the wheel.
- `PlantHands.AddTo(sim)`: the entity types `handwheel` (verbs `open_more`, `open_less`; state `sets=<name of the machine>`, `turn=<step>`) and `lever` (`toggle`), and the job `mend_pipe` on a cell, which also puts back a segment that is gone if the order names its kind.
- `Alarm` tells everything in the order it happened, as the engine system `networks` when the step of the world is whole. What is waiting is saved, `SegmentDestroyed` of a burst too, which comes after its `Alarm`. A handler that throws keeps nobody from hearing.

### Customers, meters and books

What a game pays for and what it draws at the end of a day. Prices, days and names of customers are the game's; here is only counted.

- **A customer** is `NetworkNodeDef.Load(name, medium, most, from, full)`, on any medium: power, rotation, steam, heat, water. Its `Throttle` is what it wants in a step, set as often as one likes and saved; `Enabled = false` cuts it off (it then wants nothing), `Priority` says who comes first. It is `OnDemand`: it asks for what it uses in the step and hoards nothing, so a shortage shows at once. Pumps the plant lives by need a higher priority than its customers, or a shortage starves the plant itself.
- **A meter** (`Networks.Meter(node, port)`) counts units `Wanted`, `Delivered` and `Good`, the last being what came while the reading at the port was between `GoodFrom` and `GoodTo`: a loom at 80 % of its speed spoils cloth. Totals only grow; a bill is the difference of two. `Asks`, `Gets`, `Served` and `Reading` are of the last step. It works at any port that takes or gives, so also for what a generator makes. It goes along when the machine is moved, and goes when the machine goes.
- **Reserve:** `Networks.CouldRun(node)`, 0 to 1000: how fast it could run at once with things as they are. The fires say whether that would last.
- **Books of the machines** (`Networks.KeepsBooks = true`): `BookOf(node)` and `BookOf("engine")` say what heat a machine or all of its kind, also those no longer there, `Fired`, `Brought`, `Worked`, let `Away` and `Passed` on; `RoomHeat(kind)` what pipes gave to the rooms. Together they are `HeatBooks`, but for what leaked, burst or was taken away with a pipe.

They are in a block of their own, `networks.books`, only if there is a meter or the books are kept.

### The steam pump

`NetworkNodeDef.Ram` makes a node a pump with a steam cylinder of its own; `PlantKit.SteamPump()` is one. Nothing sets its speed but what it has to do: about 1.1 strokes a second at 4 bar, half of that at 2, two thirds of it against 5.5 bar, none if the boiler is stronger than its piston (`Ratio`), and up to 2 when no water comes (`node.RunsEmpty`, 0 to 1000, audible from about 300), which costs steam and moves nothing. `node.TotalCycles / PlantKit.SteamPumpStroke` counts strokes; pictures and sounds go by that, so the beat is the true one. The water keeps its own heat, the steam's leaves with the exhaust.

### Vacuum

Steam that turns back into water leaves next to nothing behind, and an engine that lets its steam out into next to nothing gets more work out of it. The parts are a set of their own, `PlantKit.AddCondensingTo` or `PlantMachines.AddTo(sim, condensing: true)`; a game that does not ask for them has the same numbers and the same saves as before.

- **The pipe.** `NetworkKindDef.HoldsVacuum` (the kit's `exhaust_pipe`): beside its mass and heat it has some air in it, that only adds its pressure. A new pipe is full of it. Its reading goes below 0, down to -100, and `NetworkState.Air` says how much of the pressure is air. So how good a vacuum is follows from two things: how cold the condenser is (50 °C leaves 13, 35 °C leaves 6) and how much air there is. Steam above the pressure of the air blows the air out. The condenser vessel is simply more of this pipe: with more of it, more steam condenses at a time.
- **Where air comes in:** a little through every joint (`AirLeak`), much through a tear, an open cock (a link into the open that is not `OneWay`) or the fault `air_leak` of a condenser. Between two such pipes a valve evens it out.
- **The air pump** (`NetworkNodeDef.AirPump`; `air_pump` on a shaft, `electric_air_pump`) draws condensate and air alike, and runs on when there is none. Without it the condenser drowns within a minute or so under a working engine; with the water taken off by something else the air takes several minutes. `NetworkPortDef.Lifts` lets any pump draw water from below the pressure of the air; one without gets none.
- **The jet condenser** needs no machine: a one-way water valve into the exhaust pipe. The clean water is lost among the cold, and left open it drowns the engine.
- **The engine** (`NetworkNodeDef.Expansion`; `condensing_engine`, `condensing_turbine`): its work is the heat of its steam, times the fall in temperature from boiling at the pressure before it to boiling at the pressure behind it, times its `Quality`. A piston has no use for less than half a bar behind it (`LeastBehind`), a turbine has for nearly all of it. Measured in the tests, a vacuum gives 32 % more work from the same steam at 4 bar with pistons, and 59 % more at 8 bar with a turbine. Pressure before the engine counts in the same way, so a better boiler pays without another rule. It works in whole units, so there is nothing to keep for later.

A gauge on such a pipe can have marks below 0. The air is in the save block `networks.air`, only there if there is such a pipe; a file without it has them full of air.

### Draught

A fire needs air, and what draws it is a warm chimney. A set of its own again, `PlantKit.AddDraughtTo` or `PlantMachines.AddTo(sim, draught: true)`; the plain `firebox` burns as ever without any of it.

- **The flue** (`NetworkKindDef.IsFlue`; the kit's `flue`) is a network with a temperature and no content: what goes through it is gone in a second. How hard it draws, the **draught** in tenths of a millimetre of water, is worked out anew in every step as that at which as much goes up the chimneys as comes in through the fires and the holes. Every fire on one flue has the same draught. So a second fire takes away from the first, and one that is out but open lets in cold air and cools the flue for all.
- **The chimney** (`NetworkNodeDef.Chimney`): `Height` and warmth make the pull, `Draws` is how wide it is, its opening is the damper all its fires share. `short_chimney` (4 m) is right for one furnace, `chimney` (9 m) for four to six, `tall_chimney` (16 m) for twenty. A cold one does not draw: a new fire smokes for a quarter of a minute until the flue is warm. A regulator can set the damper by a `draught_gauge`; it turns that slowly, ten seconds from shut to open, because a flue answers at once.
- **The fire** (`NetworkNodeDef.Fire`; `furnace`, the size of a firebox, with the flue at its back): `NetworkNode.Air` is the air it gets as a share of what it needs. At 1000 to 1250 nearly three quarters of the heat of the coal get to the boiler, as much as from a plain firebox. With less it burns low, smokes (`NetworkNode.Smoke`, at the chimney as well) and leaves coal unburnt; at 500 not half of the heat arrives. With more it heats the sky: a tenth less at 1600, a fifth at 2000. Below 300 the smoke comes out at the door. How far it is open is how strongly it burns *and* how much air it lets through, so the share stays what it is and the damper of the chimney puts it right.
- **Fans** (`Pulls`; `flue_fan`, `electric_flue_fan`, `steam_jet`) add to the pull of the chimneys on their flue, also of cold ones, and do nothing without one.
- **Heat out of the smoke.** `economiser` (feed water) and `superheater` (steam) are ordinary links for heat with one end on the flue. What they take out makes the chimney colder, so it draws less: an economiser on four furnaces gives a tenth of their heat back and costs an eighth of the draught.

Nothing of it is saved by itself: it follows from the heat of the flue and how far things are open. `NetworkQuantity.Draught` is for gauges and marks, `NetworkSim.GoodDraught` (100) the reading at which a fire has just what it needs. The heat books hold: what goes up the chimney is `Vented`, coal that does not burn was never `Fired`.

### Boilers and engines of the later years

A third set, `PlantKit.AddWorksTo` or `PlantMachines.AddTo(sim, works: true)`, which brings the two before along. Almost all of it is data; the engine got two rules for it (`NetworkExpansionDef`):

- **`Span`: one cylinder can use only so much of a fall.** 60 °C, from 4 bar to the open air or from 14 bar to 3; of what is beyond only half is of use. So high pressure pays with two or three cylinders in a row, each with a steam pipe to the next and all on one shaft: that is a compound engine, and needs no rule of its own. How much the next one draws sets the pressure between them.
- **`Throttled`: a simple governor weakens the steam** when less work is wanted. Trip gear (Corliss, drop valves) cuts it off early instead and loses nothing.

Measured, as work for a unit of steam with a good vacuum:

| Engine | At | Work | What else |
|---|---|---|---|
| `slide_engine` | 4 bar | 1.7 | 1.3 without a vacuum; loses a quarter at a third of its load |
| `mill_engine` | 4 bar | 2.2 | large, its wheel takes 17 s to get going; loses an eighth, by friction |
| `high_cylinder` + `low_cylinder` | 9 bar | 3.5 | |
| with a `middle_cylinder` | 14 bar | 4.6 | hardly better than two at 9 bar |
| `great_turbine` | 14 bar | 5.8 | 3.0 without a vacuum; a minute to get going |

A cylinder that lies has its crankshaft across it: as machines, `slide_engine` and `mill_engine` turn a shaft at their side, along Z, and not in line with the piston. The three cylinders stand in a row over one crankshaft along X, which runs through below each of them; steam comes in at the left above the shaft and leaves at the top over the last cell. Put one piece of shaft between two of them, and the pipe goes from the top of the one over the gap and down into the next. End to end there is no room for it.

**The open end.** In a step no more goes into a pipe than there is room for, so behind a mere valve a very short exhaust chokes an engine: one cell of `steam_pipe` stops it, twelve let it run. `exhaust_head` (`PlantKit.ExhaustHead`, a link that is an `OpenEnd`) is what an engine without a condenser wants at the end of its exhaust, up on the roof: the pipe fills to 0.05 bar, enough for what is warmed by it, and the rest goes straight out into the cell above, however short the pipe is, with some of the water that lies in it. Full of water or ice it is as shut as any pipe.

**Engines in sizes.** `PlantKit.InSize(engine, 3, 8)` is the same engine for a smaller boiler: 18 units of steam a step in place of 48, and at 5 bar 29 of work in place of 77. A game adds it to the catalogue before the kit, and the machine of that name, with its model and its place on the floor, is built with it.

The `fast_engine` is no thriftier than a slide engine, but there in three seconds: for lamps that all want light at once.

**Boilers** come with their fires in them (`FiredBoiler`: a furnace whose heat goes into the vessel it is built into; `MachineDef` has `Node` and `Vessel` together). They need a flue and a chimney.

| Boiler | Stands | 4 bar, half full and cold, after | |
|---|---|---|---|
| `cornish_boiler` | 5 bar | 3 minutes | one fire |
| `lancashire_boiler` | 10 bar | 3 minutes | two fires; its hot water carries it over a rush; a burst is the worst there is |
| `water_tube_boiler` | 18 bar | 1 minute | two fires; next to no water, so the level runs away; a burst is a tube |

`steel_steam_pipe` stands 20 bar and joins the ordinary pipe only through a machine or a valve. A burst boiler is known by the `Blast` of its kind, not by its name.

### Belts, and where the power goes

**A belt** (`NetworkLinkDef.Slips`; `belt_drive`, `line_belt` from a shaft 3 m overhead, `storey_belt` from one 4 m up on the next floor, through a hole the level leaves for it, `great_belt`, all in the third set; it runs across its two parallel shafts) is a clutch that holds by friction. It pulls with a force and not with a power: at half the speed it carries half. Asked for more it slips: the shaft behind it falls back, what drives it hardly notices, and the difference is lost. `NetworkNode.Slips` (0 to 1000) says how much. Once it slips it has hardly any pull, so less load is not enough: it has to be taken off for a moment (shut the belt, open it again). A gear in its place drags the engine down.

**Where the power goes:** a plant ends at its edge. `PlantKit.Demand(name, medium, most)` is a shaft through the wall, a line on a pole or a pipe under the street; its opening is how much is wanted just now. A shaft that turns too slowly delivers less, so demand that comes all at once is felt by the engine: 150 wanted of one that makes 100 pull it from 299 down to 221 turns.

### What goes wrong: faults

A fault is data (`FaultDef`), added with `sim.Machines.Faults.Add`; `PlantFaults` has nine ready-made, and a game that adds none has none of it. It grows from 0 to 1000 on one machine and is told in stages: **heard** (200), **seen** (500), **broken** (1000).

Beside slowing a machine (`Slows`), braking its shaft (`Drags`) and leaking (`Leaks`), a fault can waste what an engine makes of its steam, a fire of its coal or an economiser of the smoke (`Wastes`), and hold back the air at a grate (`Chokes`). Both work through the physics, so the signs are real ones. The four that go with the later machines, each with another way to be found and put right:

| Fault | On | Comes in, at full work | What tells it | Put right |
|---|---|---|---|---|
| `choked_grate` | furnaces and fired boilers | 18 minutes | the fire gets less air though the draught is good; smoke | at any time, quickly |
| `soot` | economiser, superheater | 40 minutes in a hot flue | feed water stays cooler, the flue hotter | at any time |
| `knock` | engines with pistons | 150 minutes, or 6 when racing | heard twice in every turn; at last the engine is wrecked | engine standing |
| `scale` | fired boilers | 300 minutes | no sound: more coal, a hotter flue; at worst half the heat is lost | fire out and the boiler below 60 °C |

A fifth, `slipping_belt`, is that of the belts: 90 minutes of running stretch one, 5 minutes of slipping burn it, and then it flies off.

`hot_windings` is that of a dynamo: beyond four fifths of the most it can give (`FaultCause.Loaded`) it gets hot, and burns out after some four minutes at the most. A fault that `Heals` goes away by itself while no cause acts. So one may sell a peak beyond what the machine is made for, if one listens and takes the load off in time.

`MendBelow` on a port for heat is a temperature. So scale is what a second boiler is for.

- **Causes** are data too, add up, and there is no chance in them: `Running` (by the speed of its shaft), `Standing`, `Always`, `RunningEmpty`, `Reading` (something at a port is too high or too low) and `ColdStart` (driven hard while the iron is still cold; `Faults.Warmth` says how warm it is). Each says in how many minutes it alone would take the machine from nothing to broken; `From` and `UpTo` keep it to a part of the way, so a shock can begin a leak that then grows by itself, and never tears the pipe off.
- **Fair warning:** a definition that could get from heard to broken in less than 40 seconds, with all causes at once, is refused unless it says `Sudden`.
- **What it does** grows with it: `Slows` the machine, `Drags` on its shaft (the engine burns steam for it), `Leaks` at a port (real steam into the room, booked like any other), and with `Breaks` the machine stands broken at the end. The size matters more than one thinks: a leak of a tenth of the sandbox plant's steam empties its boiler in five minutes, as nothing there makes up for lost water.
- **Mending** is the job `mend` with the fault's name as data. `MendStanding` and `MendBelow` say when it is possible; a joint can be tightened only with the steam off it. One unit of the job takes `MendCost` and takes `MendPerUnit` of 1000 off, and the job goes on until nothing is left. `MachineFaults.Mended` tells of that; `StageChanged` to `None` comes earlier, as soon as nothing can be noticed any more, and who stops there hears it again soon. Repairing a broken machine does away with what broke it. Moving a machine or undoing its removal mends nothing.
- **Where it is mended:** `Place` names a work place (section 7). On a machine that has one of that name the fault is mended there; `PlantFaults.DryBearing` says `bearing`. On all others it is as before.
- **For views, sounds and rules:** `Faults.Value(entity, name)` (0 to 1000, no memory taken), `Of`, `Worst`, `Pace`, the event `StageChanged`, in rules the event `<handle>.fault` and `fault('pump', 'dry_bearing')`. Pictures, sounds and texts all go by the same name.

Saved in the block `machines.faults`, only if something is wrong or warm. The networks know only what ails a node (`Slowed`, `Leaking`), not why.

### In a level

`LevelNetworks.Register(factories, sim)` reads `pipe`, `machine`, `gauge` and `control`. The plant of the tests (`Sim.Tests/PlantTests.cs`), a closed circuit from coal to light:

```level
level 1
size 20 7 12
origin -2,0,-5
ambient 15
legend
# = solid stone
c = fill coal 160
end
box # -2,0,-5..17,0,6
box c 0,1,0..0,1,0
object pipe 0,2,0 kind=boiler to=1;2;0,1;2;1,0;2;1 put=water units=1000 celsius=90
object pipe 3,2,0 kind=steam_pipe to=5;2;0
object pipe 6,3,0 kind=wrapped_steam_pipe to=8;3;0
object pipe 6,3,0 kind=wrapped_steam_pipe to=6;3;1,3;3;1,3;2;1 sides=run
object pipe 10,3,0 kind=water_pipe to=11;3;0 put=water units=30
object pipe 13,3,0 kind=water_pipe put=water units=20
object pipe 15,3,0 kind=water_pipe to=15;3;2,10;3;2,10;3;0 put=water units=200
object pipe 7,2,0 kind=shaft to=7;2;-2
object pipe 7,2,-2 kind=wire to=2;2;-2,2;2;1
object pipe 7,2,-2 kind=wire to=12;2;-2,12;2;0,12;3;0
object machine 0,1,0 type=firebox name=fire facing=s
object machine 0,2,0 type=safety_valve name=safety
object machine 2,2,0 type=steam_valve name=main open=0
object machine 6,2,0 type=engine name=engine
object machine 7,2,-2 type=generator name=generator
object machine 9,3,0 type=condenser name=condenser
object machine 12,3,0 type=electric_pump name=cooling priority=2
object machine 14,3,0 type=cooling_tower name=tower
object machine 2,2,1 type=electric_pump name=feed priority=2 facing=s
object machine 9,2,-2 type=lamps name=lamps
object gauge 0,2,0 name=boiler kind=boiler shows=pressure marks=400:steam_up,800:danger:safe_again
object gauge 0,2,0 name=glass kind=boiler shows=level marks=300::low_water,750:high_water
object gauge 6,3,0 name=condensate kind=wrapped_steam_pipe shows=level marks=250:condensate_high
object gauge 7,2,0 name=turns kind=shaft shows=speed
object control 0,1,0 gauge=boiler sets=fire target=700 band=150
object control 0,1,0 gauge=glass sets=feed target=700 band=50
```

(`lamps` is a definition of the test.) The boiler is up to pressure after 45 seconds; then somebody opens the valve `main`, and ten seconds later there is light. `sides=run` lets the pieces of a run join only one another, so that it can be led past other pipes; machines take from it as from any. In a prefab write runs of pipe relative to `facing=`, `run=f4,r2,u1`, since coordinates in data are not turned.

### How it runs, and how much warning there is

The numbers of `PlantKit` were set by a bot that runs this plant well and badly (`Sim.Tests/PlantBotTests.cs` keeps all but the last). Seconds after the mistake, made in full work:

| What is done | What is noticed first | What comes of it |
|---|---|---|
| run well | – | steady at 5.5 to 5.8 bar; coal every 140 s is all it wants |
| fire not fed | pressure below the mark at 18 | dark at 36 |
| feed pump off | condensate high at 6 | dark at 30, no danger |
| far too much water | pressure falls at 14, glass high at 18 | dark at 40, no danger |
| main valve shut | dark at 8 | the damper holds it at 7.7 bar |
| the same, damper stuck open | danger at 6, safety valve blows at 8, low water at 29, dry at 44 | creaks at 54, bursts at 82 |
| the same without a safety valve | danger at 6, creaks at 9 | bursts at 20; whole if the damper is shut 3 s after the first creak |
| lamps or generator off | dark at 1 | the engine stays below 330 turns, the safety valve shut |
| steam pipe bursts, nobody acts | dark at 7, low water at 18, dry at 32 | creaks at 47, boiler bursts at 72 |
| the same, shut at 5, mended at 40, opened at 45 | dark at 7 | light again at 50 |
| cold start at −15 °C, fire lit at once | – | light after 60 s, nothing freezes |
| the same, never lit | a water pipe frozen at 330 | it creaks at 713 and bursts at 723 |

### What a view reads

`Segments` with kind, links and open ends as before; `StateAt(cell, kind)` or `TryGetState(network)` for pressure, temperature, level, speed, ice, whether it blocks, strain, wear, weak spot, creaking and dry; `WearOf(cell, kind)`; of a node `Speed`, `Opening`, `Blowing`, `Flow(port)` (a whistle sounds while it is not 0) and `LastCycles`; `Gauges` with `Value`. All of it is there right after a load: the first question puts the saved networks in place, if the catalog holds everything they name (`reading(…)` answers even before). Only `Flow` and the `NetworkStats` count what the last step did and are there again with the next. Whoever lays or changes pipes that early calls `LoadPendingState` first.

### Books and saves

Mass: what is put in and made is what is held, used, leaked, spilled and given out, a unit of water counting as 8. Heat (`HeatBooks`): held = fired + brought − worked − given to rooms − vented, to the last unit, checked in every step of random play in the tests.

The block `networks` is unchanged; for a kind with a substance its content is the mass. Heat, wear, openings, names, gauges, controls and news still to be told are in a second, optional block `networks.state`, version 2 (dry boilers and variants came with it; version 1 loads), checked by itself and against the first before anything changes. A save from before a kind had a substance loads: its water takes the temperature outside, its steam that of boiling. Taking the substance away again keeps the amounts.

**Cost.** 4 000 segments of steam pipe in 20 networks take about 0.01 to 0.06 ms a step (`Sim.Bench` and the timing test, on a busy machine) and allocate nothing; plain networks take what they took before. The exchange with the rooms does look at an eighth of all segments each step, also when nothing changes.

**Not covered:** one temperature per network, as said; which way it flows inside a network; water hammer; storage ports on kinds with a substance or a speed (a tank is a kind); a cooling tower loses no water; machines in a prefab that is mirrored keep their hand; a fire that wants air; an unwatched steam pipe fills with condensate until a `steam_trap` or pump takes it out, which is meant.

## 30. Machines, goods and building

Things that make something of something, what they make, and how all of it gets into the world: for a power plant and its workshops, but as well for the stage machinery of an opera house or the furniture of a haunted one. `Sim/Machines`, `Sim/Belts`, `Sim/Building`, `Sim/Crew`; reached as `Simulation.Machines`, `Belts`, `Building` and `Crew`, each made at first use and in a save only if there is something to save. The engine knows no machine, no goods and no price; a game adds its definitions again at every start, before the first step, and saves hold their names.

### Goods

**A kind of goods is a carriable entity type.** Lying about or in somebody's hands it is an entity that stands for `count` of them (a state value, at most `EntityDef.Stack`, 1 unless said otherwise; weight counts for each). In a machine or box it is a number beside the type. Only `EntityStore.SpawnGoods`, `Split`, `Merge`, `Machines.Put` and `Take` and the jobs turn one into the other. An entity with anything of its own (a name, a changed state, contents, a crate that holds goods, a machine that is damaged or at work) is not plain goods (`IsPlainGoods`) and is never counted in, because that would be lost.

**Bulk.** Coal and sand stay loose material. A goods type with `Bulk = "coal"` and `BulkUnits` says how much of the material one of it is; a hopper (`MachineDef.Intake`) counts material from a cell into goods, a chute (`Outlet`) pours it out through `MaterialSim`. What is left of a unit is kept in the machine, and lies there loose if the machine goes, so the sum is exact. Entities hold no material up, so what falls onto a hopper lies in the hopper's own cell: that is the cell to name.

**Books.** `Machines.Ledger(good)` has what was ever made, used up, taken in and poured out; what there is, is what was put into the world plus made minus used.

### Machines

**An entity type with a `MachineDef` of the same name is a machine**, also one that was in the world before the definition came. It has either recipes, or slots (a box of counted goods, `Accepts` limits what), or a network node of its own that works by itself (a boiler, a turbine), whose state is then only read.

- **Connections** name a kind of the networks, a cell of the footprint and the sides it opens to, for the machine as it stands unturned. When it is put down it lays a piece of that kind into each such cell, open only to those sides, and one node; so it joins whatever pipe meets it, by the ordinary rule of the networks. Moved or taken up, it takes them along and its neighbours are capped, and what its buffers held is kept. Destroyed (`Machines.Destroy`), it leaves open ends that leak. `Node.Priority` and `Throttle` stay when it is only moved.
- **Ports that reach out**: a port of the machine's own node that no connection lays keeps its offset, turned with the machine. Outside the footprint it plugs into whatever is in that cell, pipe of any kind, boiler or tank. `Building.Connections` names these too, so a building mode shows for every end whether something is there.
- **Vessels** (`MachineDef.Vessel`): the footprint is filled with a kind of the networks, a boiler or a tank; two side by side are one. If a piece a machine has laid itself bursts or is blown up, the machine is `Broken`, and mending it lays the piece again; a boiler that bursts loses all of them at once (section 29), and mended it is whole and empty. Until then the piece is missing wherever the machine goes: pushed, carried, fallen, or put elsewhere by somebody. (Only a machine without `HitPoints`, which nothing breaks, has all its pieces again once it moves.) With less than a tenth of its water it is `Waits water`, before anybody lights a fire.
- **Recipes** (`Recipe`): goods and media in at the start, goods and media out at the end, `Drive` and `Gives` in every step of the world between, seconds. By-products come with every n-th run (`GoodsYield.Every`), counted, not drawn by lot. Several recipes: the entity's state `recipe` chooses, from the next run on; with one it is that. State `on = false` switches off.
- **Arms** (`MachineDef.Arm`) move goods from one cell to another: out of what a machine has made, a box, off a belt or from a stack lying there, into a machine that needs them, a box or onto a belt. An arm takes only what there is room for on the other side, so a machine is never fed with what it does not use; the state `filter` narrows it to one kind. `Machine.Swing` is where it is on its way.
- **What it does** is `Machine.Status` and `Machine.For`: `Runs`, `Waits` (for which goods or medium, or heat), `Blocked` (by what it cannot get rid of), `Broken`, `Off`, `Idle` (nothing chosen), `Away` (carried or nowhere). What has no recipes and works in fits and starts, such as a pump behind a condenser or an ash pan, counts as running until it has stood still for five seconds; otherwise it would tell of itself several times a second. A run begins only if there will be room for all it makes, so nothing is ever half done; without drive it stands still and goes on later.
- **Damage**: `Machines.Hit` and `Mend`, `HitPoints`, broken at 0 or gone (`FallsApart`). A machine of whose own pieces of pipe or vessel one bursts is broken, and one that falls apart is gone with the next step of the machines. Nothing else damages machines by itself: a game calls `Hit` from explosions, fire or its own rules.
- **A machine that goes leaves what it held** where it stood, the goods of the run under way included.

**People** use the jobs `load` (the stack given with the order), `unload` (data `"plate:5"`, `"plate"` or nothing) and `repair`, or the verbs `load` and `unload` if the type lists them. Slots and weight limit what they take.

**The plant kit with footprints** (`PlantMachines.AddTo(sim, fuel, ash, build)`): every machine of `PlantKit` (section 29) as entity type, machine and `BuildDef`, with all its numbers taken from the kit and only size and ports settled here; also boiler and tank as vessels, the pipes, shafts and wires, a `coal_hopper` and an `ash_pan`. Firebox and boiler have the same footprint of 2 by 2, so that one stands on the other. For all of them, unturned, what goes in comes from the left and what comes out leaves on the right, in the front row; ports for a single cell move out to the edge of the footprint (`Around`, also for a game's own nodes). Safety valve, whistle and electric heater sit on the boiler or pipe they work on, a well on the surface of water, and none of them is built elsewhere (`SitsOn` with `OnlyThere`, below; a game with a boiler kind of its own adds its name with `build`). Things of one cell that belong in a pipe hang in it and need no floor. A generator lets the shaft through and lays its wire, which may run on in the floor. Coal brought to a firebox waits in it and slides onto the grate as it burns. Whatever can be opened has the verbs `open_more` and `open_less` itself, without a handwheel, and the entity's `name` is that of its node for levers and controls. What one opens by hand (steam, water, reducing and radiator valve, tap, whistle) is built shut; engines and pumps are built open, and one-way valves, safety valves and steam traps work by themselves. `build` gives the prices.

**Large machines** (`LargeMachines.AddTo(sim, fuel, ash, build)`, after the kit and before the faults) are not part of the kit, since every save names all types there are; a game asks for them. All reckon with storeys of 4 m.

- `flywheel_engine`, 6 by 6 by 3: the wheel of 6 m stands in a slot one cell wide, at the bottom in a pit one cell deep, at the top one cell through the floor above. So its lowest corner is one below the floor its bed stands on. The bearing is worked at 2 m above that floor, the throttle on it, the top of the cylinder from the storey above. Steam comes in on the left at 3 m, leaves on the right, and the shaft goes out in front at 1 m.
- `tall_boiler`, 3 by 9 by 3: its own fire, four times that of a firebox, with the fire door and the ash at the bottom, and the drum with water and steam on top, two storeys up, where the valves go and where it is mended. Four fires want four safety valves. `MachineDef.VesselCells` says which cells of a machine are the vessel, if not all.
- `upright_engine`, 3 by 6 by 3, asked for by itself (`LargeMachines.AddUprightTo(sim, build)`): it stands on a low floor right in front of one 4 m higher and is oiled from there, at a bearing that reaches one cell forward on a bracket; one walks through under it. On the ground it takes 3 by 2 cells, and the throttle is there. A shaft goes straight up from the bearing. It is for small boilers: 40 of rotation out of 24 of steam, 300 turns, at its best from 1.8 bar on. Its lowest corner is a free cell, so whoever looks for it by a cell takes one of its `Shape`.

`Levels/storeys.level` has both, in a hall of three floors, and a narrow ship's engine room with a bilge to crawl through. It is a fixture for tests (`Game/StoreysSite.cs`), shown by `Game/storeys.tscn`, not a level of a game.

**Gauges and regulators** are machines like the others, one cell each, with a price, undo and copies; they hang in the air like a pipe.

- `pressure_gauge`, `water_glass`, `thermometer`, `tachometer`, `power_meter` (`MachineDef.Reads`, for a game's own too) read the pipe or vessel in their own cell, or else the one they are turned to. `Machine.Gauge.Value` is the reading, and `reading('boiler')` finds it by the entity's name. Without anything to read it is `Waits pressure`; if its pipe bursts it shows nothing until that is mended.
- A `regulator` (`MachineDef.Regulates`) sets an opening by a gauge, a `handwheel` or `lever` by hand. **They are pointed**: `Machines.Point(regulator, gauge)`, then `Point(regulator, valve)`; `WhyNotPoint` tells the cursor whether it would work. A regulator that has no target takes what the gauge shows at that moment, with a tenth of it as band, so "hold it as it is now" needs no number; `Regulate(regulator, target, band, above)` or the state says otherwise. `open_more` and `open_less` shift the target, `toggle` hands the valve back to whoever is at the wheel. What is missing is its status: `Waits gauge`, `machine` or `target`.
- **The link is a name** (states `gauge` and `sets`), as in level text and for levers. So it survives moving, saving, undoing and a machine that is torn down and built anew. Pointing names what has no name (`steam_valve_1`). In a copied print whose names are taken, things get new ones and the links among them follow; a link to something outside of it stays.
- **Two gauges of one name**: who has it keeps it, the other shows under its name with its id behind it (`boiler_12`), and gets the name itself as soon as it is given up, in whatever order names change. A gauge of the level's or the game's own (`AddGauge`) always keeps its name.

### Belts

**A piece of belt lies in a cell** like a piece of pipe and is no entity: a kind (`BeltDef`, with a speed), the way it runs, and where it hands on (`BeltWay`: ahead, up or down a slope, lifted or dropped to the next floor). Whatever hands on to a cell is taken in there, from behind, from the side or from above; so corners and mergers are only where pieces lie. A piece that `Splits` hands on by turns ahead, right and left, wherever a belt takes it, and may have a filter for each side (`SetFilter`): goods with a filter go only there, others only where there is none. A mover stops in front of a belt as in front of a wall, until it is taken away, and none can be added where one lies; a thin gate that slides along itself shuts over it. Pipes are in no mover's way.

**Goods on it are items with a place**, whole thousandths of a cell, never closer than a quarter of one. Several belts that meet take turns, and so do the ways out of a splitter. At an end without a neighbour goods stop and queue; a machine that says `FromBelts`, like a hopper, takes them from a belt that runs against it or drops onto it, others need an arm. Onto a circle goods get only while a place stays free on it afterwards, whether from another belt or by hand, so that it never fills up and stands. `Put` and `Take`, arms, and the jobs `take off` and `put on` move them. A belt taken away, or crushed by a block, leaves what was on it lying there.

**What is reckoned with is runs**: a line of up to 32 pieces without a branch, whose items are kept as the free space in front of each. As long as they move together one number of a run changes in a step, however many there are; 6000 pieces with 18000 goods take well under a millisecond. Runs follow from the pieces alone and are worked out anew after an edit, so a loaded game has the same ones, and the block `belts` holds only pieces and items.

A view draws the pieces (`Pieces`, anew when `Revision` has changed) and the items (`AllItems`, `ItemsOn`): piece, `Offset` along it, the side it comes from or goes to, and how far it `Moved` in the last step, to draw it in between.

### Building

**What can be built** is a `BuildDef`: a name, a form (`Stands`, `InWall`, `OnWall`, `InFloor`, `Pipe`, `Belt`, `Block`, `Slab`, `Wall`, `Floor`), the entity type, kind of pipe or material, cost, refund in percent, work. All go by cell and quarter turns; for what belongs to a wall the turn says on which side of the cell. Ladders and steep stairs (section 9) are ordered as a run of `OnWall` or `Stands` pieces, in any order; of each cell and side there is one.

**An order** (`BuildOrder`) is any number of things for one player, by an agent or from above, at once or as a plan, all or nothing or as much as possible (`Partly`). `Check` says for each thing why not (`BuildReason`: space, support, fill, somebody or something in the way, a mover on its way through, not connected, not on its place, not unlocked, out of bounds, too expensive; also out of reach, not enough points) and what all costs and is missing. What is in one order counts as there for the rest: pillars, a floor on them, a machine on that and its pipe are one order, in any sequence, and structure is asked for its support as a whole. `Connections` says what a machine would take in and give out (below). `Line` and `Area` make the items for something drawn, `BeltLine` a belt from here to there, with corners and slopes (an order that `GoesOn` from the piece at the end of a belt turns that one, if it hands on to no other, so that belts drawn one after another go round corners); `Copy` takes a box as a `BuildPrint` that is put down elsewhere and turned, with the state values the definition `Keeps`.

`Build`, `Move` (contents, run and media stay), `TakeDown` (refund; contents lie there; what stood on it comes down) and `Undo` do it, each as one change. **Undo** goes by player, order by order, up to 64, and is saved. It is all or nothing too: if somebody stands in the way it says so and can be tried again; what is no longer there is passed over. **Neither taking down nor undoing mends**: a machine taken down stands again with the damage it had and without the pieces that had burst (what was in it stays where it fell, water and steam are gone), and what comes back for a damaged machine, taken down or undone, is only for the hit points it has left, rounded down, nothing for a wreck. Mended first it is worth its price again. `CheckTakeDown` says so beforehand. Pipes and pieces of structure that are worn or damaged still come back whole.

**What it belongs on.** `BuildDef.SitsOn` names what has to be in the cells right below a thing that stands: entity types, kinds of the networks (with variants, and machines filled with them, also of the same order), or a material, of which it wants the surface: its own cell may hold a little of it, not half or more. `Building.Sits(def, cell, rotation)` says whether a place is one, with all of the footprint. By itself that is only for a cursor, which cannot know otherwise that somebody who points at a pond means the cell above the water, or at the edge of a firebox the one place where a boiler covers it. With `OnlyThere` the thing would do nothing elsewhere, and building, moving and the end of a plan are refused with `NotOnItsPlace`; undoing is not.

The building cursor (`Game/BuildCursor.cs`) puts a thing where it is pointed at if it can stand there. It looks for another place in two cases only: something with `SitsOn` goes on top of that if that is what is pointed at, or with `OnlyThere` also if it is near (1.75 m, as one sees it), and something larger than a cell that does not fit is shifted as long as it still covers the cell pointed at. With a level set by hand it stays on that level.

**In and out, before it is placed.** `Building.Connections(def, cell, rotation)` lists every end of a machine, also of one that cannot stand there. What the building cursor has to draw for each `BuildConnection`:

- at the cell `Beyond` a mark, there where the pipe, the coal or the box belongs: an arrow to the machine for `Role` `Input`, away from it for `Output`, both ways for `Through` and `Storage`. `Cell` and `Side` are the end on the machine itself;
- its colour or sign by `Medium` (steam, water, rotation, power, a kind of goods; empty for any goods, at an arm); `Kind` is the pipe that fits;
- filled if `Joined`, hollow if nothing is there yet;
- of another sort if `World`: no pipe belongs there but the open world, coal on the grate, ash, smoke, a pond, the ends of an arm. These never count for `NeedsConnection`;
- for a gauge one mark, at what it would read.

Marks with the same `Cell` and `Kind` are sides of one end: one pipe at any of them will do. `Joined` looks at what stands, not at what else is in the order.

**The game decides** by hooks: `Funds` (who pays; `BoxFunds` takes goods from boxes; without any, building at once is free and nothing comes back, of a plan to take down neither; a game that has only plans and wants a refund gives a `BoxFunds` without boxes, and it lies there), `Unlocked`, `Rule`, `TakeDownRule` (what has to stay, and why), `CostOf` (0 of something is none of it; below 0, over a million or the same goods twice is refused at the call), `Reach`, `Bounds`. An agent who builds at once pays the action points of the work on their turn.

**Plans** (`BuildSite`, `Building.Sites`) ask first for what the thing costs, as far as it is goods, and then for units of work: jobs `supply` and `build` (`Simulation.OrderSupply`, `OrderBuild`), or `Building.Bring` and `WorkAt` for a game's own rule. If something is in the way at the end the site says what (`Blocked`) and is finished as soon as it is gone. For structure there is a blueprint of section 19 underneath, whose progress follows what is brought. Things can be planned to be taken down in the same way; the refund then lies there.

### People who work by themselves

`Simulation.Crew` has a list of **hauls** (`Add`: so much of this, from there or from wherever there is some, to a machine, box, belt or cell; once, or with `keep` as a level to be kept up) and of **workers** (`Enlist`, any agent, for one player). Whoever has nothing to do takes the task of the highest priority it can do something about, the plans of that player included: fetches as much as it can carry and as is still wanted, brings it, and looks for the next. What is under way through others is counted, so several share a task and nothing is fetched twice. What did not work is left alone for five seconds, a source by itself, so that one locked room does not stop the rest; of more than forty places of goods that may come from anywhere each further one for longer, so that all get their turn, but never one a haul names itself, nor one of goods of which it leaves alone only a few places, up to fifteen for all such goods together: a single heap of coal does not wait for three hundred of planks. An order that costs more action points than somebody ever has (a ride, say) counts as one that did not work.

An order given to a worker goes first and nothing is lost by it. What a worker holds that nobody wants any more it puts down. In real time all this goes by itself; on their turn people do nothing unasked, `Crew.Work(agent)` gives them the next thing. An NPC works while its brain runs the behaviour `Labour`, so whatever scores higher comes first. The jobs behind it, `pick up` (`"plate:5"` off a larger stack), `put down`, `take off`, `put on`, `load`, `unload`, `supply` and `build`, can be ordered one by one as well. A view reads `Crew.Workers` (`Task`, `TaskId`, `Delivers`, `Source`) and `Crew.Hauls` (`Brought`). Where the only way leads up a ladder they take no more than it allows, and what cannot go up it at all they leave and look for the next pile. Lifts count as they do for every order (`LoadWays`): what one brings to that floor is fetched, and one that does not lead there changes nothing. What is asked are the very searches the order uses, with the same limits, so nobody picks up what the order then finds no way for; and what would have to be found from farther away than they look stays where it is. That is asked only if the load makes a difference to a ladder there is, or on their turn if rides cost points, what it has seen answers for all piles and hauls of that worker, and hardly more than one worker a step goes over the whole map for it. A haul nothing can come for is left alone for five seconds as a whole.

**Cost.** What several idle people look up is looked up once in a step, so thirty of them with a hundred hauls and nothing to do take about 0.02 ms. At work they take 0.4 to 1 ms a step in a hall of 96 by 96 (release build, busy machine), nearly all of it for finding ways, 1 to 4 ms each; so no more than two orders are given in a step, and the others wait a tenth of a second. Dear are twenty or more hauls nobody can do whose searches look at as many cells as a search may (20,000): then nearly every step in which people look for work costs 20 to 45 ms.

So a small works runs by hand first: a haul with `keep` for each thing a machine needs, one for what it makes, and belts and arms later in their place.

### Scenario, levels, saves, views

- Conditions: `runs(machine)`, `status(machine) == 'blocked'`, `stored(box, plate)`, `made(plate)`, `used(ore)`, `built(press)`. Machines are named as entities are. Events: `{"entity": "old_press", "state": "status", "becomes": true}` when it begins to run, with the status as `event.text`; `{"event": "made:plate"}` once in a world step and `{"event": "built:press"}`, with the number ever as `event.value`. The names are not reserved: a game's own condition of that name goes first.
- Level text, through `LevelPlant.Spawn(sim, level)` in place of `LevelEntities.Spawn` (with `others:` for the factories of other readers; an object with `kind=` is always theirs): `object press 3,1,4 facing=e recipe=plates stock=ore:4 damage=10 on=false`; `object plate 5,1,5 count=12`; a run of any kind of the networks, `object shaft 0,1,1 facing=e length=6 sides=line` (or `up=3`, `closed=true`); a plan, `object site 5,1,5 facing=e what=press brought=plate:4 priority=3`; a run of belt, `object belt 3,1,4 facing=e length=6` with `way=up|down|lift|drop`, or `splits=true filter=ore filter.right=coal filter.left=plate`; something to carry, `object haul 5,1,4 good=coal keep=10 from=bunker to=boiler priority=2` (or `count=20`; without `to` it is brought to the cell).
- Saves: optional blocks `machines` (version 4, with the pieces that burst; 1 to 3 load), `belts` (version 1), `crew` (version 2, with longer waits; 1 loads), `building` (version 2, with the damage of what was taken down; 1 loads), validating form, goods and definitions by name. A file may be written between the shares of two parts in one step: each reads what is the networks' only once they have read theirs. Unknown goods fail the load; a machine or plan whose definition is missing is kept and waits.
- A view reads `Machines.All` (`Entity`, `Status`, `For`, `Running`, `Progress` of `Length`, `Damage`, `Node`, of an instrument `Gauge` or `Control`), `GoodsIn`, `GoodsOut` and `GoodsAtWork`, and `Building.Sites` (`Item`, `Done`, `Units`, `Blocked`, `MissingAt`, `BroughtTo`); all of it is there after a load. Events `StatusChanged`, `Made`, `Built`, `TakenDown`, `SiteChanged`, `SiteEnded` come when the change is whole.

**Decided.** Goods are entity types and not a table of their own, so that everything that can be made can also lie about, be carried, stolen and locked away. Machines are entities with a record beside them, not a new sort of thing, so that verbs, blocking, levels and the scenario work as they are. The networks were not given footprints; a machine lays its own ends of pipe instead, which needed no change to how they solve. Gauges and regulators only make, rename and remove what `AddGauge` and `AddControl` make, so a game may go on using these. Belts are cells and not entities, because there are thousands of them and nothing to know about one that is not in the piece. A plan checks only what will not change by itself, everything else when it is finished.

**A bot in the place of a player** (`Sim.Tests/PlantSceneTests.cs`) builds a closed steam plant with a lathe behind it in an empty yard, out of a limited box of iron: 38 orders, 15 machines, a pressure gauge, a water glass and three regulators that it points, and the pipes and wires between them, for some 250 of 400 iron. Two people bring the coal by hand, take the ash away and serve the lathe; steam is up after 70 seconds and there is power ten seconds after the main valve is opened. Then an arm, a belt and a hopper take over the coal. It is saved, loaded and compared four times on the way.

Not yet: marks with events on a gauge that was built (`AddGauge` has them); undoing that something was pointed; a valve that was open and taken down comes back shut with undo; a pipe one can build that joins only along its run, and wrapping one that lies there without taking it up; machines that a fire damages by itself, or an explosion other than through their pipes; the turn of a hatch that is not square in a copied print; doing again what was undone; belts that need drive or carry people (a mover does that); workers who repair machines by themselves; a haul that says which of several workers is to do it.

## 31. Haunting: the unseen, living light, ghosts

What houses need in which something is wrong. All of it is general: the engine knows no ghosts, only bodies that pass through walls, lamps that flicker, and who sees what.

**What was there already** (`HauntingPossibleTests`): doors that shut by themselves (a rule sets `open` to false), cold spots (a thing with a negative `HeatSource`), a lamp that goes out (`on`), sounds from nowhere (`EmitNoise` without a source), an apparition that comes and goes (`TakeOut`, `BringBack`). Fear can be a pool of the rules toolkit; nothing raises it by itself. Missing were: who sees something now, light between on and off, and everything about bodies that are not solid.

### The unseen (`Simulation.Sight`)

**One rule for seeing.** What an NPC notices used to be worked out in its brain. It is now a function of the simulation (`Simulation.NoticeabilityOf(viewer, agent or cell)`), and brains, rules and views all ask that. An agent sees with the senses of its brain or, without one, with `Simulation.PeoplesSenses` (half a circle, 24 m, nothing in light below 8 beyond arm's length), which a game may replace.

**Asking.** `Sight.Sees(agent, target)`, `Sight.WhoSees(group, target)`, `Sight.AnyoneSees(group, target)`. A group is `Viewers`: a team, tags of scenario logic, certain agents, everybody. A target is a cell, a zone (any cell of it), a thing, things by name, an agent, agents by tag. A thing on a wall is seen from the sides it can be seen from, one in somebody's hands with its bearer, one in a chest not at all. Whoever asks right before acting pays only then.

**Watches.** `Sight.Watch(new("doll", Viewers.Team(0), doll) { After = 60 })` looks every six ticks of simulated time, spread over the ticks, and tells when it changes (`Sight.Changed`, one watch at a time, right after its look). `After` is for how long nobody may have seen the thing before that is told, so that a glance over the shoulder does not count. `UnseenFor(name)` says for how long nobody has. **What nobody has seen yet is not out of sight:** until somebody has seen the thing once, the watch says nothing and `UnseenFor` is 0, so a doll waits until it has been met. `NeverSeenCounts` (`"neverSeenCounts": true`) counts from the beginning of the watch instead, for "nobody has found it for ten minutes". Watches a game makes while playing are in the save, definition and all; those of a level's rules are there after any load, unless the game has ended or replaced them (`Unwatch`, or `Watch` with the same name): the save says so, and they stay ended in it, whether the rules are read before the load or after it. An earlier save brings them back. What a handler begins to watch is first looked at in a later step.

**By rules alone** a doll moves while nobody looks:

```json
"watches": [ { "name": "doll", "by": "party", "thing": "doll", "after": "2s" } ],
"triggers": [ { "name": "creep", "on": { "sight": "doll", "becomes": false }, "if": "not can_see(party, doll)",
                "do": [ { "move": "doll", "to": "nursery" } ] } ]
```

A watch has `by` (a tag or a list of them) and one of `thing`, `zone`, `tagged`, `cell`. Conditions: `in_sight(watch)`, `out_of_sight(watch)` in seconds, `can_see(tag, thing)` right now. The action `move` puts a thing into the cell of a marker, turned as the marker says; without room nothing happens. The place it goes to is not looked at: watch it as well if that matters. `{ "move": "doll", "along": "doll_way" }` puts it one point further along a route each time, so one rule is enough for a doll that is nearer whenever one looks again; at the end it stays, unless the route has `loop=true`. A route may come back to a cell (`5 6 5 7`, or a round that ends where it begins): at which of its points the thing is then is remembered, and is in the save (block `scenario-ways`, only while there is such a thing); whatever is put into the cell in another way is at the first point there.

### Living light (`Simulation.LightPlays`)

A lamp whose state value `play` names a `LightPlay` follows it, wherever it stands or whoever carries it: `play=flicker` in a level. There are `flicker`, `failing`, `breathing`, `dimming`, `dying` and `returning`; a game registers its own: phases, each from one share of the strength to another in so many ticks, with or without random jumps, once or over and over.

**A function of time.** How bright a lamp is follows from the play, when it began and the lamp's id; nothing is done from tick to tick. The light map keeps the field of full strength and takes the share off when asked, so `LightMap.Version` stands still, and NPCs, watches, ghosts and `can_see` go by the light there is at the moment. It costs nothing until somebody asks. Time is `Simulation.Time`: while a player thinks, the light stands still for the rules.

**In a row.** `LightPlays.PlayRow("corridor", "dying", from, apart)`, or the action `{ "lamps": "corridor", "play": "dying", "from": "stairs", "apart": "0.4s" }`: the nearest to the marker first. Until its turn comes a lamp is as at the start of the play: one that is to go out still burns.

A play begins again when the lamp is switched on, and for one that shines as it burns (a torch, section 25) when it is lit. That a play has ended with the lamp dark does not switch it off: `on` stays what it is, and `Simulation.Shines` says so; how much it shines says `LightPlays.ShareOf`. In the save is when each lamp began (block `lights.plays`), not the plays, which are rules of the game; an unknown one burns steadily.

### Ghosts (`Simulation.Spirits`)

`Spirits.SetBody(agent, new AgentBody { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true })`. An agent with a body stays an agent, with orders, turns, a team, a brain and hands. What is different goes through the same functions as for everybody (`Nav`, `NoticeabilityOf`), so that orders, turn routes, previews and behaviours need nothing special.

**Ways.** `Walls` (thin and thick), `Floors` (one cell thick; not down into the ground, or nothing could be shut out), `Things` (doors, furniture and people, none of which it opens or is in the way of), `Floats` (no ground needed, up and down). `StoppedBy` names what holds it all the same: things with the value `ward`, zones with the tag, materials. A ward bars three cells up and down as well, so nothing floats over a line of salt or passes below it, and the next storey is not concerned. `MaxLight` keeps it out of light, but never in it: it may always go where it is darker. Whoever floats does not fall, is not carried by lifts (section 24) and takes none, and nobody with `Things` holds one up. Whoever floats is not held by the edge of the map either; `Tie.Zone` does that. One that floats does not leap (`Agent.Leap`, section 9), since nothing there is a gap to it; one that walks leaps where people can, but neither to nor over what stops it, nor over light it keeps out of. Laid down while it is in the air, salt turns it back until it is half way. A search asks these rules for every step instead of noting them per cell, as it does for people, so it costs more; the way found is the cheapest there is.

**Seen when.** `Seen` is a list of circumstances (`SeenIf`), of which one has to hold: `By` a tag of the viewer, `Through` a thing in the viewer's hand with that value `reveals`, `InMirror`, `MinLight`, `MaxLight`, `Within`, with a `Strength`. No list: as anybody. An empty one: never. A mirror is a thing on a wall with `mirror`: the look is reflected exactly, and must meet the glass. `Spirits.Hide` makes it vanish for everybody while it goes on doing what it does. NPCs, views and rules get the same answer.

**Traces.** A `Traceless` one makes no footsteps, does not weigh on ice, and sets off no plates and wires (section 28); `Agent.LeavesTraces` is false, for whatever else notices steps, such as prints. Rules ask `agent.traceless`.

**Bound.** `Tie` holds it to a thing, wherever that is carried, or to a zone. If the thing is taken away, it can only come nearer. `RestsWithoutIt` and `RestsIn` lay it to rest when the thing is destroyed or brought to a zone: it leaves the simulation, `Spirits.Rested` and the scenario event `Raises` are raised. `Spirits.LayToRest` does it for any other reason.

**Behaviours.** `Haunt` drifts about what it is bound to; `Stalk` follows somebody at a distance and moves away from where anybody would see it; `Apparition` shows itself in front of somebody and is gone; `Drawn` goes to, or away from, light, people and noises. They work for solid agents too, apart from `Apparition`.

### Nerves (`Sim.Rules.Nerves`)

A kit on top of the rules toolkit: `new Nerves(sim, rulesKit)`, a `NerveProfile` as data, `nerves.Add(agent, "crew")`. Fear is the pool `fear` of the toolkit, so modifiers, effects and displays work with it as with any other; the attribute `fearfulness` is a factor on what frightens (not on what calms).

**Sources** (`NerveSource`) do something per second for as long as they last (above 0 frightens, below 0 calms), and may shock when they begin, again only after `Again` seconds without. Causes: `Dark`, `Light`, `Cold`, `Alone`, `Company`, `Near` a thing (a fire, a charm), `Sees` a thing or somebody, `Hears`, `Panic` of others, `Always`. Seeing goes by the rule for everybody, so a ghost seen in the mirror frightens whoever looks into it and nobody else.

**Reactions** begin at one height of fear and end at a lower one: `Reacts(agent, reaction, begins)`, and a tag for as long as they last, by which rules, watches and behaviours can go. That somebody stutters, refuses, runs, freezes or faints is up to the game.

**Time.** Everybody is looked at twice a second. In turns, whoever takes turns is looked at when their own turn ends, for as long as a turn stands for (`RulesKit.TurnTicks`): neither thinking nor somebody else's long walk frightens anybody. Noises shock at once, in both.

**One after the other, and all at once.** Whoever is frightened reacts when the rules toolkit has told all it had to, those frightened first before the others, and all of it before `Frighten` or `EmitNoise` returns. So a scream may go through a crowd of any size; only handlers that frighten and calm by turns for more than 100,000 reactions are stopped with an exception. Who has still to react is in the save (block `nerves`, version 2; 1 is read).

### Forces (`Simulation.Forces`)

What moves things without hands: `Forces.Register(new Force("unrest") { Lifts = 20, Reach = 6 })`. A force comes from somebody, a thing or a cell, and works within its reach of that, through walls: `Lift`, `Carry` to a cell, `Shake`, `Drop`, `Throw` at a point or somebody, and `Use` for doors and switches (`hard` slams them) and whatever else the game teaches it (`Forces.Teach("play", …)`). Each answers with a `Reason`: too heavy, out of reach, held by somebody.

**In the air a thing is where it is.** While it is held it stays an ordinary thing in cells, only higher up: it is seen, shines, blocks and can be taken from there, and falling (section 24) leaves it alone. It goes from cell to cell where it fits, round walls and shut doors, and stops where somebody stands in its way. Thrown and dropped it flies (section 28), with the force as the cause. What rolls (a ball, a boulder) stops rolling when a force takes it, and while it hangs it neither rolls nor can be pushed.

**It lets go** when where it comes from is gone or too far away, when the thing gets too heavy, or when somebody takes it. While a player thinks everything hangs still. Forces are rules of the game; what they hold is in the save (block `forces`).

**In rules**, once the game has registered the force:

```json
{ "force": "unrest", "throw": "vase", "by": "ghost", "at": "visitors" }
{ "force": "unrest", "use": "music_door", "verb": "close", "hard": true }
{ "force": "unrest", "shake": "cupboard", "by": "ghost", "for": "2s" }
```

One of `lift` (`height`), `carry` (`to` a marker), `shake` (`for`), `drop`, `throw` (`at` the nearest with a tag, or `to` a marker) and `use` (`verb`, `hard`), each with the name of a thing. It comes `by` somebody with a tag, `from` a marker, or, if neither is said, from where the thing is. Throwing and carrying take the first thing of the name that can be; the others are done to all of the name within reach. What cannot be done does not happen. In code: `Forces.Do(new ForceOrder(…))`.

### Rooms that change (`Simulation.Rooms`)

A room is a box of the level with several variants, each a level fragment of the size of that box: `Rooms.Define("corridor", at, first: "short", [new("short", a), new("long", b)])`, where the first is stamped into the level under the same name (`stamp corridor_short 4,1,2 as=corridor`). `Rooms.Exchange("corridor", "long")` puts the other one there. A corridor that has got longer is a box in which the wall stands further back. The things of a variant are named as in a stamp, `corridor.lamp`; with `sharedNames: true` (in the file `names=shared`) they keep their names, and one rule speaks of the lamps of all shapes of the room.

**Nothing in it is lost.** Things in the box, also what people left there, are put away with the variant that goes, and stand where they stood when it comes back. So do its cells, with every hole dug into them and the snow on the floor. What somebody carries stays with them.

**Safe for people.** Normally nobody may be in the box. With `withPeople` they may, if everybody can stand in the new variant where they stand now and finish the step they are taking; this is tried in a copy of the place first, so a refusal has changed nothing. Lifts, and things that fly or roll through, are in the way as well, and so is a thing that stands or hangs half in the box: a wide gate of which one half is in the wall beside it, a door that begins a storey below. Somebody taken out of the game is not in the way. `unseenBy: Viewers.Team(0)` refuses while one of them sees into it.

**What is refused, and why.** `WhyNot` and `Exchange` give the same answer. `Reason.NoRoom`: also if a door that was put away finds a picture hung in its place from outside; things on a floor whose place is taken go to the nearest free cells of the room, a door has only the one. `Reason.PipeInTheWay`: the new variant is solid where a pipe, shaft or wire of `Networks` runs that is not made to lie in walls; pipes belong to the level and not to the room, so they are neither torn nor put away. `Reason.NameTaken`: the game has a zone, marker or route with the name of one of the new variant. Should an exchange fail in the middle all the same, the old room is put back as it was.

**One change.** Cells, things, zones, markers and routes are exchanged together, and nobody is told before all of it is there, of the zones and markers neither: whoever hears of one finds the whole new room, may save, and may throw (that comes out of `Exchange` when all have been told, and the exchange stands). Structure, networks, light and ways follow from it as from any other change. Zones and markers of a variant are there only while it is. In the save: which variant is there and what is put away (block `rooms`, materials by name).

**In a level and its rules:**

```level
room corridor 6,1,4 short=corridor_short long=corridor_long
```
```json
{ "room": "corridor", "becomes": "long", "unseenBy": "visitors", "waits": true }
{ "room": "corridor", "callOff": true }
```

What is called off is what the room waits for, so a variant (`corridor.long`) is refused there. A `room` line belongs to a level: in a file that is stamped as a prefab it is refused, as only its first variant would arrive.

The action takes `unseenBy` (a tag) and `withPeople`, and without `waits` does nothing while somebody is in the way. The source `room` tells that it has happened, the condition `room_is(corridor, long)` which variant is there. Things put away with a variant are still found by their name, so what two variants share a name for (`music_door`) is reached by the actions that go to all of a name.

**As soon as nobody looks.** `Rooms.ExchangeWhenPossible(…)`, or `waits`, does it now or as soon as nothing keeps it from it: it is tried every six ticks of simulated time, and once a second if it was the copy of the place that said no. `Rooms.WaitsFor(room)` says what for, `CallOff` ends it, and it is in the save. The last word counts: a room waits for one variant at a time, and any other exchange of it ends the waiting. The block `rooms` is version 2 since then; one of version 1 is read as one in which nothing waits.

### As data (`Simulation.Kinds`)

Forces, nerves and kinds of agents are sections of a scenario file, checked like the rest of it, with the place of every fault, and written back by `ToJson` (those that came from a file; what a game defines in code, perhaps with a lift without limit that no file can say, it defines again itself, as its watches):

```json
"forces": [ { "name": "unrest", "lifts": 5, "reach": 9 } ],
"nerves": [ { "name": "visitor",
    "sources": [ { "cause": "dark", "level": 50, "perSecond": 2 }, { "cause": "hears", "level": 3, "shock": 10, "again": "5s" } ],
    "reactions": [ { "name": "shaken", "from": 30, "until": 15, "tag": "shaken" } ] } ],
"kinds": [
  { "name": "visitor", "tags": [ "visitors" ], "nerves": "visitor", "stats": { "fearfulness": 1 }, "carrySlots": 4 },
  { "name": "ghost", "team": "the dead", "tags": [ "ghost" ],
    "body": { "things": true, "floats": true, "stoppedBy": [ "salt" ], "seen": [ { "maxLight": 60 } ], "tie": { "zone": "haunted" } },
    "behaviours": [ "idle", { "name": "stalk", "people": "visitors", "near": 3, "far": 6 } ] } ]
```

**The words are those of the code**: every public init property of a behaviour, a body, a tie, a circumstance of being seen and of the senses is a setting, in lower case at the beginning, and what is left out is as in code. Units are people's: metres a second, points with up to three decimals, degrees (`fovDegrees`), a direction as in a level, a cell as `[4, 1, 7]` or the name of a marker. If the rules are read after a load, a marker of a room is where it is in the first variant (or in one that has it), whichever stands in the file: the same rules read the same before and after. A tie names a `zone` or a `thing`.

**Kinds.** An `AgentKind` is what somebody is given on coming into being: team, tags, body, behaviours, senses, nerves, stats, hands, action points. `Kinds.Spawn("ghost", cell)` brings one, `Kinds.Spawn(level)` all whom the level lists (after `LevelEntities.Spawn`, for what they are tied to). Who is told of somebody coming (`AgentSpawned`) hears it before the body, nerves and tags are given; a save asked for there with `AtSavePoint` has them. If a listener throws (there, or when nerves and tags are told), the newcomer is made whole all the same, the rest of the level's people come, and what failed is thrown then. For instance:

```level
object visitor 3,1,8 facing=e name=wren fearfulness=0.7
object ghost 15,1,10
object guard 2,1,2 route=@rounds
```

`name`, `tie` (another zone or thing), `route`, `post` and the stats of the kind can be its own.

**While playing** a rule brings somebody to a marker and takes everybody with a tag away for good: `{ "bring": "ghost", "to": "attic", "name": "lodger", "tie": "rent_book" }` (`name` and `tie` may be left out), `{ "takeAway": "visitors" }`. If somebody stands there, whoever needs a floor comes beside them; without room, or if what they are tied to is gone, nobody comes. If a listener throws when somebody leaves, the others leave all the same, and what failed is thrown then. In code `Kinds.Bring`, `Scenario.TakeAway`.

**What only code can do** is reached by a name: `Kinds.RegisterBehaviour("night_watch", () => new StayWhile { Needed = … })`; a file may use it and change its simple settings.

**What there has to be before the file is read**: `EnableNpcs` for behaviours, a `RulesKit` for stats, `Nerves` for nerves. The file does not make them, because their seeds and settings are the game's; it says so if one is missing. The first toolkit and the first nerves of a simulation are the ones meant.

**Saves** have the agents as they are, with their bodies, minds and nerves, not the kinds: read again before or after a load, a changed file counts for those who come later, and for how nerves react.

### A house written as an author would

`Sim.Tests/Houses`: one evening for two visitors, as a level and its rules; in code are only the types of things and the one action of the game's own. A doll is nearer each time, the lamps of the corridor die one after the other, a door slams, the corridor is longer on the way back, and its new door is not the one with the salt on the threshold, so the ghost follows them out. A bot walks through it (`EveningHouseTests`) with ten seeds, in real time and in turns, and saved and loaded every few ticks, to the same evening byte for byte.

Cost (`HauntingTimingTests`, debug build): forty things carried 0.07 ms a step, nerves for twenty people 0.03 ms, an exchange of a corridor of 108 cells 1 ms, of a hall of 10,000 cells 18 ms when a variant comes back and somewhat more the first time: small places can change at any time, a big one is a hitch.

### What a view reads

After a load as well: `Forces.All` with `Offset` (between two cells) and `Shakes`; `Nerves.FearOf`, `ReactionsOf` and `WorkingOn(agent)` (the sources that work on somebody where they are now: why they are afraid); `LightPlays.ShareOf(lamp)` every frame, or `ShareAt(lamp, time)` to go on while the game's time stands still; `Agent.Body`, `Spirits.IsHidden(agent)` and `Sight.AnyoneSees(party, agent)` for whether to draw somebody, `Spirits.HiddenChanged` for the moment.

### Decided, and left out

A dark cell is not seen by people although NPCs, by default, still make out a tenth: a doll that moves when the light fails is what this is for. Zones are looked at cell by cell from the nearest box on, up to the range of sight, which is dear for big ones that nobody sees; watch the doorway instead. (Some 1 ms for each viewer and look at a zone out of everybody's sight, all of it in the one step in six in which the watch looks.) Reflections are not counted by `NpcBrain.WatchedCells` and `NoticeabilityAt(cell, who)`. Ambient light and lights a game adds itself do not play. Views do not draw any of it yet.

**Inside the news.** `Sight.Changed` and `Spirits.Rested` are told in the middle of a step, one after the other. A file saved in a handler holds what has been told until then; the watches and ghosts that would have had their turn later in the same step have it at their next look (six ticks later), and the world's part of that step is not made up for. The same goes for those left over when a handler throws. Whoever wants to save because of such news does it with `Simulation.AtSavePoint` (section 13): that comes when the step is over, and the game goes on from it exactly.

Types of things and plays of light are written in code, not in files. Tags are known to scenario logic: a game that asks for them after a load without ever having used `sim.Scenario` is told that nobody has any. Forces do not turn things over or push people. A door does not know that somebody stands in it when a force shuts it, as with anybody else who shuts it. Heat, gas and ice in an exchanged room are not put away: they go on from what the new cells make of them. Traps and liquid sources written in the fragment of a variant do not come with it: the level or the game adds them.

## 32. Water levels

`Sim/Liquids/`. Liquid in the grid runs down and evens out, but it has no pressure: it does not rise in a cellar because the sea outside stands higher. A **liquid source** gives a body of liquid a level that everything connected with it follows.

### A source

`sim.Liquids.Add("sea", "water", box, 2.5)`: a name, a liquid, one or more boxes (the *mouth*, always filled to the level) and a level in metres above y = 0. The mouth is full as soon as the source is made, so the first picture shows the sea (`open: false` makes one that is shut and gives nothing yet); what of it lies outside `Bounds` does not count. If a handler of that first water throws, the caller of `Add` gets the exception when everybody has heard, and the source stays, complete, with the speed and the course that a level gives it. What cannot be put into water, a mover of full blocks or a piece somebody builds, is put there first. From the mouth the liquid goes on through every open face, sideways, down, and up out of full cells, so rooms fill one after another. It respects what fill respects: full blocks, walls, floors, shut doors and hatches (section 7), movers, the edge.

- **Speed**: every reached cell gains or loses at most `Speed` units (of 255) a world step, by default 2, a cell in about 13 s. In a cell on dry ground the liquid must first stand before it goes on, so a long row of rooms takes longer than a short one.
- **The level moves** with `SetLevel(m)` at once (a layer of cells a world step), `MoveTo(m, seconds)` evenly, or `Follow(points, repeats)` along a curve in time: a tide. `AddOnTop(m, seconds)` puts something on top of whichever of these, a surge or below 0 an ebb, evenly from what is added now; `Added` and `AddedTarget` (in units) tell where that stands and where it goes, and the other three do not touch it. There is one such addition: a game with several adds them up itself. `Metres` is where it is now. `Open = false` shuts the source: what is there stays and behaves as ordinary liquid.
- **Exactly level, then calm.** Every connected cell ends at the level to the unit, and then nothing is worked out until something near changes. `Settled` says so; without a source it is true as well.
- **Ebb.** What a source flooded runs back to the last drop when its level sinks. What a sill cuts off stays, as in a real cellar.
- **Books.** `Given` and `Taken` count what came in and went out. Everything in the grid is that difference, less what drained or was destroyed.
- **Several sources.** What is connected with several belongs to the one that stands highest at the moment (among equals the one added first), so the order in which they were made does not matter. The mouth of a source that is shut is a place like any other: the water of others goes through it. A mouth always keeps its own level: where higher water can run into a lower mouth, over a sill or through a gate, it does so for ever, like a weir, and that is never calm.

### What it meets

- **Doors.** A door that opens or breaks lets the liquid in at the source's speed, and that behind it follows the level. A shut one holds any height. Water does not push a door, keep one from opening or shut people in; a door that opens on standing water that no source holds lets it out as ordinary liquid, which spreads and sinks on both sides.
- **Movers.** A bulkhead gate that is let down into the water cuts it, one that is raised lets it through while still on its way. A lift goes down into deep water: what finds no room beside the body gets past it and comes up at the nearest place that is connected and has room (`Displace`; up to 4,096 cells are looked at). If there is no such place it stands still, as before, with `MoverObstacle.Fill`. An open platform that comes up takes along what is in the cells right on its deck and not the whole column above; a cabin with a roof takes what is in it.
- **Ice** (section 25). A lid floats up within its own cell; no liquid comes up through floating ice. If the water sinks away the ice lies on the ground and is ground: a new flood stands on top of it.
- **Ground that takes up water** (`Drain`) takes none from cells a source holds, or a sea on soil would never be calm. What is cut off from the source drains as always.
- **Other fill** in the way (snow, sand, another liquid) is not touched.
- **Fire** goes out and people wade or are stopped, by the rules for any fill. Gas and heat see it as any fill.

- **Rooms that are exchanged** (section 31). What a source has standing in the box belongs to the place and not to the room, also what is cut off by now: in the new variant it stands again wherever that has room, at once, and what there is no room for counts in `Taken`. So the sea is not put away with a room, and one that comes back is not under the water of another day. A mouth may lie in the box: cells of it that become solid give nothing, and are full again when they are open again. Liquid that did not come from a source and does not hang together with such (a spilled pipe, a puddle in the fragment, a last puddle of an ebb that has run out) is put away with its room like snow, and is back with it; until then it is missing from the grid in the books. That goes as well for what is in the mouth of a source that is shut, unless it hangs together with what the source has standing outside its mouth: such a mouth is a place like any other. Where liquid of the room comes back, or comes with a new variant, and the source stands there by now, the two are added; what is more than a full cell counts in `Taken`, and what is above the level runs back as always. An exchange that fails halfway leaves the books as they were, too.
- **Ghosts** (section 31). Who floats goes over the sea and through it at the same pace, and does not mind a tide; who walks is stopped by deep water like people, whatever walls it goes through. `StoppedBy` may name a liquid: then it goes neither into it nor over it by a cell.

### The edge as a wall

`sim.Materials.LiquidWalls` says at which sides of `Bounds` liquid stops (`WorldSides`, default none: it runs off, as before). Snow and sand are not affected. Like `Bounds` it is a setting of the program and is not saved.

### In a level and a scenario

`object source 0,0,0 name=sea liquid=water zone=@sea level=2.5 speed=2`, or `course=0:1.5,60:3,120:1.5 repeat=true` (second:metres) for `level`, `without=@house` to leave the boxes of another zone out of the mouth (`Box3.Without` in code: "all round the house"), and `closed=true`. `object edge 0,0,0 walls=n,e,s,w` (all four if left out); it takes the size of the level for `Bounds` where the program has set none. Both need `LevelLiquids.Register(factories, sim)`. Levels are heights in the world, also in a prefab that is stamped higher up.

The objects of a level are built in the order of the file, and a source fills its mouth at once. A gate or another mover of full blocks that a game adds in code to stand in the mouth goes in before `level.Build`, or the source is written with `closed=true` and opened (`sim.Liquids["sea"].Open = true`) when the gates are there. In the water `Movers.Add` finds no room and returns null.

A trigger moves a level with `{"level": "sea", "to": 310, "over": "90s"}`, and a condition reads it with `level('sea')`, both in centimetres. `level` is a reserved word in conditions since then.

### Saves and cost

Block `liquids`, version 1, only written when there is a source: the sources with the name of their liquid, their courses and what is added on top, the cells they flooded and the wet ground under them. A damaged block fails the load and changes nothing.

A calm sea costs nothing and allocates nothing. While the level moves, each world step in which it changes touches the surface of the mouth, in rows of 16 cells at a time; the material step is only woken where something can flow, at shores and gates and not in the middle of a flat sea. So the cost goes with the area. Release build, own time of the thread (on a machine that is busy, waiting for a processor comes on top, up to 70 ms were seen), level moving 1 m in 10 s, a house with rooms in the sea:

| Sea | middle | dearest step | jump of 3 m |
|---|---|---|---|
| 14,800 columns | 1.4 ms | 3.0 ms | 1.8 ms |
| 64,000 columns | 3.8 ms | 6.0 ms | 4.6 ms |

A jump (`SetLevel`) goes up or down by at most one layer of cells a world step, so 3 m take 0.3 s. A new source fills its mouth when it is made (3.8 ms for the wider sea). Worlds in which something can freeze go cell by cell and cost about three and a half times as much; a handler of `World.Changed` makes it two to three times dearer. What the view needs to draw a surface that changes comes on top and is not in these figures.

### Left out

- Connected vessels without a source. That needs a pressure worked out for each body of liquid; a small source is the way to get it.
- Trapped air: a closed cellar fills to its ceiling if the level is above it. Whether water that fills a cell right under a ceiling is drawn as touching it is a matter for the view.
- An event for reaching a level: a condition on `level('sea')` with a timer does it.
- When the sea falls fast below the lower end of a pipe that dips, the room behind keeps its height, and not only what stands under the lip: 3.8 m stayed over a lip at 1 m. This matters for a pit with drains.
- Snow and the sea: snow that floats holds the level down below freezing, and snow under the sea at the edge of the world can carry water out for ever, since snow has no wall there.
- A trickle under 8 units over a sill onto ground that takes it up never rests.
- What is added on top has no curve of its own and no word in a trigger; an action that calls the game does it.
- Currents, waves, and people or things carried along.

## 33. Low Water: the mystery adventure

One evening in Tern House, a house on a tidal rock. The sea climbs through it floor by floor, what comes with the sea cannot bear light, and three people have to find out who called it, with which thing and where. Start: `godot-mono --path Game tide.tscn`.

**What is where.** The house is `Levels/tern-house.level`; what follows from what (turns, the boat, winning and losing) is `Levels/tern-house.json`. `Tide/` holds the rules, `Game/Tide*.cs` shows them. `Tide/` knows nothing of Godot, uses no clock and no chance but the seed's.

**The riddle** (`Puzzle.cs`, `Lore.cs`). The seed picks one of 64 answers and ten true clues. Any nine of them leave only the answer, most ways to pick seven do, no three do. A clue rules one out, tells a trait two of four share, or ties two questions together. The notebook crosses out only what a clue says outright.

**The water** (`TideGame.Water.cs`). The engine's water does not rise by itself, so one place wells up all water that hangs together with the sea to the sea's level. The sea reaches the ground floor after 5:15, upstairs after 13:20. Under a ceiling a room is filled to 252 of 255: water as high as the floor above would show through it, and from a difference of 4 on the full sea beside the room would flow in for ever, with whole chunks meshed anew all the time.

**Light.** A cell from light level 64 on keeps the Drowned out; they have a path search of their own through the dark. Oil is short. The game runs in real time until one of them is after somebody in the dark, then by turns.

**Playing it.** The house is cut open from the first click on, and a mark shows the first two places to go to. Whoever is chosen comes along when one of them is sent to a thing (`TideGame.GoWith`), so nobody stays behind in the dark by accident. One line in the goals says what matters now. A name is never said by a plain click, only from the list.

**Bots**, 100 evenings each (seeds 1 to 100):

| Bot | Tide turned | Away by boat | Lost |
|---|---|---|---|
| Careful, all three at once, orders without a pause | 98 % | 1 % | 1 % |
| Careful, 6 s of thought after every order | 92 % | 2 % | 6 % |
| Careful, 12 s of thought | 42 % | 24 % | 34 % |
| Careful, never splits the party, 3 s of thought | 31 % | 48 % | 21 % |
| Guesser: three clues, then one name after another | 42 % | 1 % | 57 % |
| Hasty: no thought for light or doors | 0 % | 1 % | 99 % |
| Fleer: up to the roof, and the flare | 0 % | 100 % | 0 % |

So splitting the party well and deciding quickly is what wins. The bots know the plan of the house and hold every clue against all answers, which people do not; they plan their ways worse than people do.

**Frame time.** `-- --measure=frames` prints what each part of a frame takes, together with `--play=` for a whole evening. The sea is the dear part: every rise by 4/255 m has nine chunks meshed anew. Release code (`dotnet build --no-incremental -p:Optimize=true`) takes about a third of the time of the usual Debug build for everything written in C#.

**Tested** (`Sim.Tests/Tide*Tests.cs`): the riddle for all answers, the sea, doors, light, whole evenings by bots, damaged saves, and evenings of random clicking saved every few seconds, which go on byte for byte like the one never loaded.

**Scripted runs.** `-- --play=win|lost|flare` plays an evening by mouse and keys; `--play=find` looks for everything there is to click, `--play=screen` tries the clicks and keys that are meant for the writing on the screen; with `--headless` they need no window.

## 34. Full House: the haunted opera

A game on the engine, like the heist: rules in `Opera/` (no Godot, deterministic), the screen in `Game/Opera*.cs`
(not `OperaProps.cs`, which is the engine's model kit), the house in `Levels/opera-house.level`, tests in `Sim.Tests/OperaTests.cs`.
Start: `cd Game && dotnet build && godot-mono --path . opera.tscn`.

**The rule everything hangs on:** It can only act where nobody is looking. `OperaGame.Sees(agent, cell)` is the one place where that is
decided: the engine's rule of sight, and mirrors on top of it. Deeds, being driven off, the explanation afterwards and the forecast
all go by the same rule, so what the morning promises is what the evening shows; a test compares the two for every cell of the
floor, every act and everybody in the house.

- **The morning** (`OperaGame.Build.cs`, `Forecast.cs`): time stands still. `Forecast` holds light maps of its own, one for each act and one
  for the gas lamps, and for every pair of eyes to come what lies before it (`Looking.Reaches`, `Reflects`). `Forecast.Adds` says
  what one more thing would let people see without building it. Building, prices, refunds and undo are the engine's `Builder`; the game
  brings only its purse and its rules for what may stand where.
- **The evening** (`OperaGame.Show.cs`, `OperaGame.Hands.cs`): three acts, quiet, loud and dark, which differ in how far a noise carries and in
  the light. Guests look at the stage, turn round for a noise (two of three do), and leave after three frights. Three people can be sent about.
- **It** (`OperaGame.It.cs`): each evening it needs three of the five things of its purpose. It picks one nobody sees; if there is none it throws its
  voice so that heads turn, or puts out a lamp nobody sees. The sign of a deed shows for exactly the last five seconds of the work, never
  less. What it has done stays done until morning, but for one spare part an evening, which only an order to put a broken thing right uses
  (`Hand.Mends`): whoever was sent to watch and comes too late just stands there, so the part is there for the last moment. The piece asks
  only for machines that are in play, since only those have a sign and a line in the list. From the third evening on it is in two places, at the gala in three.
  Chance is only `Npcs.NextRandom`, which is saved.
- **The bots** (`OperaBot.cs`) differ only in how they build; in the evening they all do the same. That is what measures whether covering what
  nobody sees pays.
- **The screen**: `OperaMain` (the house, overlays; `.Input` mouse and keys, `.Script` runs by made-up clicks, `.Measure` frame times), `OperaHud`
  (all text), `OperaMarks` (the signs over the house, and the lines of those whose view was missing), `OperaModels`. `LiveSight` counts for the picture
  who sees what at this moment, two new pairs of eyes a frame; the rules do not use it.
- **Runs without a hand**: `-- --play=win` and `--play=lose` play a season by clicks and end with 0; `--evening=n --ahead=seconds --bot=ushers` begin
  in the middle, `--shot=file.png` takes a picture, `--measure=frames` prints where the time goes, `--seed=n`.

## 35. Hold the Stairs: a fire brigade on the foundation

Four people and one engine at a tenement that burns, around 1910. It is here to find out whether the engine's fire, smoke, heat, water, doors and falling floors make a game by themselves. Start: `godot-mono --path Game brigade.tscn`. It is not one of the planned games.

**What is where.** `Brigade/` holds the rules, without Godot; one file for each question (`BrigadeGame.cs` lists them). `Levels/brigade-*.level` are three houses stamped from one storey, `Levels/brigade-calls.json` the three calls: how many are at home, how long it has burnt, how many doors are locked, how often the neighbours are wrong. The seed draws the rest. `Game/Brigade*.cs` shows it. What a left click means is decided in one place, `BrigadeMain.ClickNow`, for the click and for the words beside the mouse. What the player may know of somebody is `Found`, `Reported` and `SaidAt`; the screen must not show `Cell` or `State` of one who is `OnlySaid`.

**Every door is a decision.** That is the engine's doing, with data in `BrigadeDefs`: boards, lath and doors burn through from one side to the other (`BurnsThrough`, section 25), so a shut door keeps the stairs clear of smoke for two to four minutes. An open one fills the top landing within one and a half. The hatch over the stairs lets the smoke out. The hose is a line of real cells and keeps the doors open that it runs through. Heat steps are small on doors and walls: what warms the far side while a door is eaten through would otherwise cook the crew on the landing behind a shut one.

**Not from the engine:** the plaster under a floor holds for three and a half minutes, then the boards over a hot room catch here and there (`Smoulder`), or floors would hardly ever come down; the first pane bursts before the engine is there, or a shut room chokes its own fire and the call is over before it begins. `FindWay` and `Leap` were written before `Simulation.WayCost` and `Agent.Leap` existed and could be replaced by them.

**Measured with bots**, 20 nights each, how many of the people were saved, and in how many nights all of them:

| Call | Careful | Rushing | Nothing done |
|---|---|---|---|
| Easy | 100 %, 20 of 20 | 99 %, 19 of 20 | 61 %, 5 of 20 |
| Middle | 100 %, 20 of 20 | 92 %, 13 of 20, half a firefighter lost a night | 58 %, 4 of 20 |
| Hard | about 95 % | about 65 % | 44 %, 2 of 20 |

The careful one opens the hatch first, shuts doors and leaves the burning flat shut until the others are out; the rushing one does neither. In the easy call it makes no difference: it is there to learn the mouse.

**The end** tells the moments that mattered (`BrigadeGame.Story`), what each of the lost died of, and what made the difference (`Lesson`).

**A bot at the mouse.** While `BrigadeGame.Dictation` is set, orders are checked as always and then only written down. The scripted run `-- --play=good` has the careful bot decide and gives each of its orders by mouse and key events, time stopped, as a player would; it fails if the call is not won or more than one order in six cannot be given that way. `--play=lost` and `--play=tour` play the rest, `--call=easy|middle|hard --seed=n` choose the night, `--log` writes out what happens, `--measure=frames` where the time goes. All but pictures works with `godot --headless` too.

## 36. The Tomb of the Weighing Queen

Two explorers, one light and one strong, and a tomb in which every plate, shelf and pedestal is a scale. It is here to find out whether the engine's traps (section 28) carry a game with a level and a story of its own; the temple in `traps.tscn` shows them one by one. Start: `godot-mono --path Game tomb.tscn`.

**What is where.** The tomb with its traps is `Levels/tomb.level`; what follows from what (lines, timers, objectives) is `Levels/tomb.json`. `Tomb/` holds the rules, without Godot: `TombDefs` the types and weights, `TombGame` loads, wounds and who notices what, `.Actions` the verbs, `.Story` the end and the advice, `TombBot` the automatic players. `Game/Tomb*.cs` shows it; darts, boulder, spikes and sand are drawn by the shared `TrapView`, `FlightView` and `TrapProps`.

**One idea, weight, in kilograms.** `Traps.BodyWeight` is body and load, so nothing in the tomb is a special case:

| | |
|---|---|
| Nessa 50, carries 24 | Bo 90, carries 64 |
| The plate in the hall goes down at 60 | Bo, Nessa with a bag of sand, or the granite block (60) that Bo carries |
| The plates of the West Way at 100 | Nessa always passes, Bo only with less than 10 in his arms |
| The Heart's pedestal comes up under 12 | one bag of sand (12) in the place of the Heart (14) |
| The mask's under 18 | two bags, or the room fills with sand |
| The gold's shelf under 40 | one of three bars (20 each) is not missed |

A load slows down by up to 45 %. There are three bags of sand, just enough for the Heart and the mask; so all the gold can only be had by waking the tomb on purpose, once everything else is home.

**Waking it** sends the boulder west along the Processional Way, north up the West Way and into the gallery, where it comes to rest half before the gate after 40 seconds; the entrance shuts for good after 75. The boulder rolls at about the speed at which Nessa runs with the Heart. Niches and the way of thorns in the east are safe from it.

**Decided.** One trap may wake another (`greed` sets off `wake`), so the end has one cause in the data. A scale that would feel a theft says so in the hint before the click, and a swap comes first in the list. A known trap is walked round by itself, so noticing (Nessa 5 m at a walk, half of it at a run; Bo 2 m) is what protects, not careful clicking. The camel does not leave while somebody is up in the open tomb. A wound is for the day unless one rests at the camp; whoever has three is out, and what they carried lies there for the other.

**Bots.** Careful (one bag, the Heart, home) 1950 points in 75 s of play; Everything (Heart, mask, one bar, all that stands about) 3925 in 166 s without a sound; Greedy (grabs the Heart and runs past the thorns) 1575; Careless is run over and shut in. People need several times as long; dusk is after 12 minutes.

**The screen** is made of the kit (section 11) in `UiStyle.Tomb`. Top left stands `TombGame.Advice`, top middle the time until dusk or until the entrance shuts. The largest number on a card is what a plate would feel; a click on a thing on the card puts it down.

**Scripted runs.** `-- --play=clicks` tries the sheets, the menu and the buttons, then plays a day by mouse and keys, with a save and a load in it, and ends with 0 if it is won unhurt; `--play=pictures --shots=folder` goes to every room and into every trap; `--bot=careful|everything|greedy|careless` lets a bot play to watch; `--fast=n` speeds all of them up.

**Left out:** plates one would not press are still walked round only by whoever is told so (`avoid=0` here, because a way round by weight does not exist in the engine); blades that swing (`TrapView` draws every `strike` as spikes); sound.

## 37. The steam game (Banked Fires)

What it is meant to be, with its levels and numbers, stands in `docs/steam-game.md`; what the steam plants of the time were like in `docs/steam-1870-1930.md`. Here is only how it is built. So far: level 1, "The yard", which sells the turning of a shaft and nothing else. The machines are the models of `SteamProps`, moved by `SteamView`.

**What is where.** `Steam/` holds the rules, without Godot: `SteamLevel` a level as data, `SteamDefs` the machines the engine's kit does not have, `Customer` and `Purse`, `SteamGame` the day, `.Sets` what is bought as a whole, `.Actions` what a player does beside building, `.Care` faults and who sees to them, `Rush` who asks for more at short notice, `.Advice` what is worth doing next, `SteamBot` the automatic players and what they buy. `Levels/steam-yard.json` has customers, hours, prices and locks, `Levels/steam-yard.level` the map. The sandbox `plant.tscn` is a thing of its own and shares only the engine.

**A customer is a machine** with one input, whose opening is what they want at this hour. Every step of the networks what they got is counted, every second it is reckoned: from half on it is paid by amount, from 95 % on they are content. Money is counted in hundredths of a crown; `Purse` is the `IBuildFunds` of the builder, so buying, refund and undo need no rule of their own.

**Time.** The scenario clock runs 120 times as fast as play. On the first morning it stands still until the shaft first turns. The night is jumped (`JumpTo`): the fires are taken to be kept in, and that is paid for.

**Decided.** A pump that runs on the steam of the boiler it feeds has to be weaker than the fire, or its cold water kills the steam that drives it, and boiler and pump go dry in waves; and it has to go on working at a lower pressure than the customers do, or they drink the boiler empty. The heater gets the strokes of the engine under it from the game (`SteamGame.WarmFeed`), since an exhaust that goes into the open is gone before anything can take it.

**Engines have many small strokes** (old 14 a step of one unit each, new 6 of three): with a few big ones an engine stands still for every step in which the pressure does not give a whole stroke, and never comes near its full work below full pressure. The new engine makes five units of power of three of steam.

**Faults** are the engine's (`MachineFaults`); the level's rules only say on what they grow. `SteamMain.IsPlain` writes a sound on the screen no earlier than the game speaks of it, though it can be heard a little before.

**Sets.** What is only of use together is bought together: the level says which pieces and where (`sets`), the screen chalks the places on the ground, and a click on what glows builds the next one. So no purchase is useless and none can be put wrong; single pieces (C) are for whoever wants to build otherwise. If somebody stands in the way the piece follows once they have stepped aside.

**Advice** is a rule and not a text of the screen: `SteamGame.Advise` names the one thing most worth doing and can do it. `AdviceBot` does nothing else and gets through the level, so a test notices when the advice leads nowhere.

**The screen** (`Game/Steam*.cs`, `UiStyle.Steam`). Fast time falls back to normal for every piece of news that is not the player's own doing, good or bad: if it did so only for trouble it would give trouble away. The machine that was clicked is set with buttons for a quarter, a half and so on; taking a wheel switches its regulator off. `SteamJournal` writes what happened when to `user://steam-journal.txt`: advice, acts, refused clicks, news, speed, pages.

**Scripted runs.** `-- --play=clicks [--shots=folder] [--fast=n]` plays by mouse and keys until the new engine runs, with a save and a load in it, and ends with 0 if all went well; `--bot=greedy|thrifty|cautious [--fast=n]` lets a bot play to watch.

## 38. Machines one can hear

What a machine sounds like tells the player how it is, before any gauge does. So the sounds are driven by the state of the machine and nothing else, and what does what is data. (The *Sound* of section 10 is another thing: how far a noise carries to an agent.)

- **The machine** answers to `IMachineSound`: `Phase` (turns or strokes, a number that only grows), `Speed` (turns in a second of the game) and `Get(name)` for any condition or reading, 0 to 1000, with 0 for a name it does not know. `SteadyPhase` makes an even phase of a count that goes up in steps, as `NetNode.TotalCycles` does.
- **The bank** (`Game/sounds/bank.json`) names the sounds: takes, reach in metres, pitch band, and where they came from. It is written by `Game/Audio/tools/make_sounds.py`. **The voices** (`Game/sounds/voices.json`, explained at its top) say which layers a kind of machine has. A layer is a beat at places in the turn, a loop, or a single sound when a value passes a mark; its loudness and pitch are curves over named values. A new condition is a new line there. A mistake in the file is an error that names voice and layer.
- **Rhythm is speed.** `MachineVoice` fires the beats that lie between the last phase and this one, and never speeds a recording up to fit. Above some eight beats a second a loop of the same beats takes over. Takes and small differences go by count, not by chance. In fast time a machine is heard in its own time (at eight times the speed, one turn in eight) and a little softer. A jump of the phase, as after loading, makes no beats.
- **Who is heard** is decided by `SoundHall`: the ear is at the point the camera looks at, loudness falls with distance and with zooming out, the side follows the screen. There are 20 players for loops and 20 for beats; what warns goes before what hums, then the louder before the softer. `Focus` puts an ear to one machine: it comes forward, the others go down to a third. While the game waits it is silent.
- **Danger comes first.** What warns is never turned down, neither by an ear to another machine nor by fast time. A voice can make all that is well step back (`"hushes"`): a boiler near its limit does, because that is the one thing nobody may miss. An ear to a machine lasts ten seconds, then all are as loud as before.
- **Captions.** `SoundHall.Warnings` lists everything that warns and is within hearing now, with its machine, condition, strength, loudness and side, whether there are sound files or not. The words for it are the `conditions` in `voices.json`.
- **A real plant** speaks through `PlantVoices`: it goes over the machines of a simulation in every frame, gives each its voice by the name of its type (`VoiceOf`), and takes it away when the machine goes. The rhythm of an engine is that of the wheel one sees (`Drawn`). A condition it does not know by itself is asked of `MachineFaults` by its name, so a new fault needs a line in `voices.json` and no code. In the sandbox, whoever clicks a machine puts an ear to it. A boiler with its fire inside speaks with two voices. A fire on a flue sounds `starved` or roars with `too_much_air` by the air it really gets.
- **What a game adds of its own** needs a source that answers to `IMachineSound`, a voice in `voices.json` and a line that adds it. In the steam game `MillFloors` does that for the mill: soft looms (80-900 Hz, softer than any machine) at the wall for every floor that runs, each at a pace of its own so that four are a room and not one loud loop, and a dry snap, at most one in two seconds, when threads break.
- **Godot** comes in only with `SoundStage` (players, files) and `SoundBuses` (Machines, Alarms, Ambience, Interface, Music into Master, made in code). `SoundStage.AddTo(scene, camera)`, `Add(voice, machine, place)`, `Hall.Paused`, `Hall.Fast`, and it ends with the scene. Runs by script are silent unless given `--sound`. Players without a place are used, because Godot starts those with one only at the next physics step, which would make a beat limp; so the side is one of seven buses.
- **The files** (`Game/sounds/*.ogg`) are not in the repository, as the terms they were made under do not allow that. Without them everything runs and is silent.
- **The listening room** (`listen.tscn`, from the start screen) teaches the voices and tests them. **Learn** has a page for every healthy machine and every fault, with four strengths to switch between while it runs, the fault by itself, half speed, and a dial of one turn on which every sound lights up when it comes. **Practise** tells the answer at once and lets one compare; **Test** is eight machines to judge by ear, faint faults too. "Try freely" has a slider for every value in `voices.json`. Without the lessons a first listener had 0 of 8 right, and 5 of 8 on the second go: sounds that carry information have to be taught, in the games as well. `-- --play=mix --sound --out=folder` with `--audio-driver Dummy --headless` records all of them to be measured.
