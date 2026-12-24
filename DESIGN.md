# Experiment3DEngine — design draft

Status: draft 1, 2026-12-24. Nothing here is final; open questions are collected in the last section.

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

- Large open worlds. Target is building scale: roughly 128 × 128 × 32 cells.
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
| Fill | material id and amount 0–255 | snow, sand, water; a cell can be partly full |
| Gas | concentration per gas type | smoke, steam, poison; later milestone |
| Temperature | degrees | drives melting, freezing, steam; later milestone |

- **Shapes** of a solid: full block, half-height slab, ramp, stair. Slabs give half-metre steps.
- **Partial fill** covers "half-covered in snow" without needing non-cubic cells. A cell holding a slab can still hold fill above the slab.
- **Face features** — doors, windows, railings, thin walls — attach to a face of a cell rather than occupying it. This keeps interiors from needing metre-thick walls. They are entities (see section 7) that register on a face.

### Materials

A table of material definitions, referenced by id and saved by name:

- kind: solid, granular or liquid
- appearance: colour now, texture and mesh set later
- destructibility and hit points
- physical parameters: density, angle of repose, viscosity, melting point and what it melts into

Games add their own materials to the table.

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
- **Gas**: spreads to neighbours by diffusion; light gases rise, heavy ones sink.
- **Temperature**: diffuses through cells at a rate set by the material; triggers phase changes such as snow to water and water to steam.

Performance approach:

- Only cells that changed recently, and their neighbours, are processed. Settled regions cost nothing.
- Amounts are integers, so the result is exact and deterministic and mass is conserved.

### Networks (game D, later)

Pipes, shafts and wires are **not** simulated as cell fluids; that would be slow and hard to make behave. They are a separate graph:

- nodes are machines and junctions, edges are pipe runs,
- each segment carries pressure, temperature and flow,
- the graph touches the cell world only at defined points: a leak emits steam into the gas layer, a furnace heats its surroundings, a drain takes in water.

## 7. Entities

Everything that is not terrain: characters, creatures, machines, items, doors, traps.

- Entities live in a list, not in cells. Each has a position, a footprint and a set of components (health, inventory, AI, and so on).
- Characters move continuously between cells in real time, but always belong to one cell for rules purposes.
- Static entities (machines, furniture, doors) register the cells or faces they block, so navigation and line of sight see them.
- Reference size: a person is 1 cell wide and 2 cells tall.

## 8. Time: real-time and turn-based

One model serves both modes: **every action costs time units.**

- In real-time mode the clock runs continuously and actions take their duration.
- In turn-based mode the clock advances only as the active character spends time units; everyone else, and the material simulation, advance by the same amount.
- A trigger (being spotted, a ritual starting) switches modes. Movement, AI and simulation code are the same in both.

This also gives pause and fast-forward for free, which the builder games want.

## 9. Navigation

The grid is the source of truth for movement. Godot's navigation mesh is not used, because the world changes constantly.

- A cell is **standable** if there is support below, 2 cells of headroom and fill below a threshold.
- Moves: to a neighbour on the same level, up or down one slab step, along ramps and stairs, and through explicit links such as ladders and doors.
- Search: A* with per-cell costs — deep snow is slow, gas is dangerous, guarded areas are avoided.
- Updates are local: an edit only recomputes walkability near the changed cell.
- The same search answers the turn-based question "which cells can I reach with the time I have left".
- If a game ends up with many agents heading to the same places, add shared flow fields then.

## 10. Perception and AI

Perception is computed from the grid, so it reflects changes immediately:

- **Sight:** ray walk through cells; blocked by solids, reduced by gas and darkness.
- **Sound:** spreads outward through open cells and loses strength through walls.
- **Light:** a level per cell from light sources; matters for stealth and for mood.

Behaviour starts as state machines per creature type (patrol, investigate, chase, flee), with a scoring step for choosing between goals. Behaviour is defined per game; the foundation provides perception, pathing and the action queue.

## 11. Rendering and camera

- Each chunk becomes one mesh, rebuilt when the chunk changes. Hidden faces between solid cells are skipped.
- Orthographic isometric camera: pan, zoom, rotate in 90° steps.
- **Floor cutaway:** everything above a chosen level is hidden, and walls sliced by the cut get a visible cap. By default the cut follows the active character's floor.
- Blocks first, then a proper look per game: modular wall, floor and prop meshes selected by material and neighbours, replacing plain cubes.
- Fill surfaces (snow, water) get smoothed tops and their own shaders later; flat-topped boxes are enough to start.
- Lighting, fog and post-processing do most of the atmospheric work, since the camera angle is fixed.

## 12. Assets

- **Prototyping:** generated block meshes plus free CC0 kits (Kenney, Quaternius, KayKit) and Mixamo animations.
- **Per game:** a modular kit on the 1 m grid, bought or modelled in Blender. Generated 3D models can fill gaps but need cleanup.
- **Consistency:** one shared shader and colour palette per game makes mixed sources look like one world.
- **Audio:** ElevenLabs for voices and effects, Epidemic Sound for music.

## 13. Saving

- One compressed binary file per world: chunks, entities, simulation state, clock.
- Materials and entity types are stored by name, so saves survive tables being reordered or extended.
- A version number in the header, with upgrade code when the format changes.
- The same format serves hand-built levels; the in-game debug editor is the first level editor.

## 14. Technology and layout

- Godot 4.8, .NET edition; C# throughout.
- Target: macOS first, shipped as a standalone app, Steam later.

```
Sim/          shared foundation, plain C# library
Sim.Tests/    unit tests for the foundation
Game/         Godot project: presentation and sandbox scenes
DESIGN.md     this document
```

Individual games would later be their own folders next to `Game/`, each depending on `Sim/`.

## 15. Milestones

Each milestone ends in something that runs.

1. **World sandbox** — chunked grid, mesher, isometric camera with cutaway, click-to-edit, save and load.
2. **Character** — click-to-move with pathfinding across floors, stairs and ramps; cutaway follows the character.
3. **Materials** — granular and liquid simulation; then gas and temperature.
4. **Game B prototype** — snowfall, shovelling, energy and money. First real test of whether the foundation is pleasant to build on.
5. **Stealth and turns** — sight, sound, light, guard behaviour, the mode switch. Enables A and C.
6. **Building and networks** — placing machines and face features, pipe graph. Enables D and E.

## 16. Open questions

1. **First test game.** I propose B (snow). It is the smallest and exercises the core. Alternative: go straight to the idea you care most about.
2. **Wall thickness.** Full-block walls only at first, or thin face walls from the start? Thin walls make better interiors (A, C, E) but complicate meshing, navigation and line of sight. I propose blocks first, thin walls at milestone 6.
3. **Cell size.** 1 m cubes with slabs for half steps, as written. A 0.5 m grid would give finer snow and pipes at 8 times the cell count.
4. **Camera.** Fixed isometric with 90° rotation, as written, or free rotation?
5. **Look.** Stylised low-poly is assumed. Should the block look stay visible (charming for B), or be fully hidden behind modular meshes (better for horror in A, C, E)?
6. **Scale of game D.** How large is a plant: one hall of about 40 × 40 × 10 cells, or several connected halls? This sets the performance target for gas, temperature and networks.
7. **Characters at once.** A single avatar, or a party that can be split up (C suggests a party)? Affects camera, cutaway and turn order.
