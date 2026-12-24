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
| Gas | concentration per gas type | smoke, steam, poison; later milestone |
| Temperature | degrees | drives melting, freezing, steam; later milestone |

- **Shapes** of a solid: full block, half-height slab, ramp, stair. Slabs give half-metre steps.
- **Partial fill** covers "half-covered in snow" without needing non-cubic cells. A cell holding a slab can still hold fill above the slab.
- **Thin walls and floors** sit on the faces between cells rather than filling a cell. A wall is drawn about a quarter of a metre thick with posts at corners, so it looks solid without costing floor space. Each cell stores the faces on its low X, low Y and low Z side, so every face has exactly one owner.
- A window is a wall with the face missing at chest height; a doorway is a gap two cells high. Doors, glass and railings will be entities attached to a face (see section 7).
- Blocks remain for ground, rock, stairs and anything genuinely massive.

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
- The player controls a party. In real time an order goes to the whole selected group, and each member takes its own spot around the destination. In turn-based mode each member acts individually.
- A trigger (being spotted, a ritual starting) switches modes. Movement, AI and simulation code are the same in both.

This also gives pause and fast-forward for free, which the builder games want.

### As built (first version)

`Simulation.Mode` is `RealTime` (default, unchanged) or `TurnBased`; `EnterTurnMode()` / `LeaveTurnMode()` switch, and `ModeChanged`, `RoundStarted`, `TurnStarted`, `TurnEnded` let a UI follow along. The rules live in `Sim/Simulation.Turns.cs`.

- **Rounds and turns.** A round gives each agent one turn, ordered by `Agent.Initiative` (highest first), then by creation. `EndTurn()` passes on; after the last agent a new round starts. Only `ActiveAgent` accepts orders.
- **Action points** stand in for time units for now. Each agent gets `MaxActionPoints` (default 12) at the start of a round. A step costs `Nav.StepPoints`: 2 orthogonal, 3 diagonal, multiplied by `Nav.MoveCost` of the cell entered and rounded — so 12 points are six clear steps, and snow at 100/255 doubles the price. A scoop costs `ShovelActionPoints` (default 4).
- **Orders are priced when given** and cut down to what can be paid for: a move stops on the last affordable cell, a shovelling job stops when the next scoop is too dear. A shovelling order is refused unless the agent can get beside the cell this turn. Points come off as each step or scoop happens. Unfinished orders are not carried into the next round.
- **One agent per cell.** A move may pass through other agents but never ends on a cell one holds (where it stands, or where it is about to stop). Entering turn-based mode lets agents finish the step they are on and walks overlapping ones apart, free of charge. Real time still lets agents overlap in transit.
- **Motion is still continuous.** `Step()` runs every frame in both modes and the acting agent walks exactly as in real time; nobody is ever left between cells when a turn ends.
- **The world waits while the player thinks.** Snow, sand, water and weather advance only on ticks during which somebody is acting (`ActionInProgress`), plus `RoundSettleSteps` material steps (default 10, one second) between rounds. This departs from "everyone advances by the time spent" above: it is simpler, and idle ticks change nothing, so the outcome depends only on the orders given.
- **For the UI:** `ReachableCells(agent)` gives every cell the agent can end on with its remaining points and the cost of each; `PathCost(agent, goal)` gives the price of a route regardless of what is left.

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

### What is built

Sight, light and sound are pure functions and small services over the world (`Sim/Perception.cs`, `LightMap.cs`, `Sound.cs`), sharing one definition of what is in the way (`Occlusion.cs`). Gas and darkness do not reduce sight yet; darkness enters through the noticeability score instead.

- **Occluders:** full solids, the lower half of a slab, snow and sand up to their surface, thin walls and thin floors. Missing faces (doorways, windows, stairwells) and water let sight and light through.
- **Line of sight** (`HasLineOfSight`) is an exact grid walk between two continuous points. The end points are put in a fixed order first, so the answer is the same in both directions. A line that passes exactly through a cell edge or corner is only clear if every way round that edge is clear, so walls or blocks that merely meet at a corner cannot be peeked through — the same rule as no corner-cutting in navigation.
- **Field of view:** a horizontal wedge around the agent's facing with a range; looking up and down is not limited. `CanSee` is the single-target test (wedge, range, then line of sight). `VisibleCells` lists every cell whose centre passes the same test, either all open cells or only standable ones, so a drawn vision cone and actual detection always agree. Eyes are 1.6 m above the feet. At range 20 this costs about 0.5–1.5 ms for a 120° wedge and 1–4 ms for a full circle.
- **Light** (`LightMap`): an ambient level plus point lights (cell, radius up to 32, intensity). A light reaches the cells it has a clear line to, falling off linearly to zero at its radius; levels add up to at most 255. Each light caches its own field; a world change within its reach marks only that light stale, and it is recomputed when next queried (about 0.2 ms at radius 8, 2–3 ms at radius 16).
- **Noticeability** for stealth: `(1 − (distance / range)²) × (0.1 + 0.9 × light / 255)`, and 0 without a clear view. Games feed it into a suspicion meter.
- **Sound** (`Sound.EmitSound`, `HearingAt`, `Hearers`): loudness is measured in metres of reach. Sound takes the cheapest path from cell to cell: 1 per metre, plus 8 for each thin wall and 10 for each thin floor it goes through; full solids stop it. So a noise is heard round corners and through doorways, faintly through a wall, and not at all through rock. The search is bounded by the loudness and a radius cap.
- All of it is deterministic: no randomness, fixed iteration orders, and whole-number costs for sound.

Not yet: gas reducing sight, doors and glass as face entities (a closed door will need to block sight and muffle sound; glass to block sound only), crouching, and saving lights with the world.

### What is built: AI

Computer-controlled agents live in `Sim/Ai/`, game-agnostic and assembled from data. Nothing runs, and nothing costs anything, until a game calls `Simulation.EnableNpcs(seed)`.

- **Factions:** every agent has a `Team` (0, the player's, by default). `Simulation.Factions` holds the relation table: same team is ally, others neutral until set hostile or allied, one-way if wanted. Agents on the player's team are never driven by a brain.
- **Archetypes:** an `NpcArchetype` is a kind of NPC as data — a `SenseConfig`, a list of behaviours with their settings, a shout loudness. `Npcs.Add(agent, archetype)` gives an agent a brain with its own copy of those behaviours.
- **Brain:** at every think each behaviour reports a score and the highest runs. The built-in ones score a fixed priority when they have something to do — Flee 120, Pursue 100, Investigate 50, GoToAndInteract 10, Follow 3, Patrol and Wander 2, Idle 1 — so a guard is just `[Patrol, Investigate, Pursue]` and a visitor `[Wander, Flee]`. A game can change the priorities or write its own `Behaviour` with any utility function.
- **Behaviours:** *Idle* (stand, or return to a post and face a direction), *Patrol* (waypoints with waits and facings, looping or back and forth, skipping unreachable ones), *Wander* (random spots in a region with pauses), *Investigate* (go to the brain's point of interest, look around, let it go), *Pursue* (chase with the route renewed as the target moves; out of sight, go to the last known position, search around it, give up and forget), *Flee* (head for the nearby spot farthest from the enemy until a safe distance away), *Follow* (stay within a few cells of another agent), *GoToAndInteract* (walk up to a cell the game supplies through a function and call the game's hook there — the placeholder for doors, levers and machines).
- **Sight:** each NPC has a view wedge and range. For every enemy, `Perception.Noticeability` (distance and the light the enemy stands in, head or body visible) fills an awareness meter from 0 to 1; out of view it drains. At 0.4 the NPC turns *suspicious* and goes to look at where it glimpsed something; at 1 the enemy is *detected*. With the default gain that takes half a second at 4 m in full light and about ten times as long in the dark. A detected enemy stays known, with its last known position, until a behaviour gives up or 30 s pass unseen. Very close enemies (1.5 m) are noticed whichever way the NPC faces.
- **Hearing:** `Simulation.EmitNoise(position, loudness, source)` queues a noise; NPCs it reaches through `Sound` get it with its location and investigate. Walking agents emit a footstep noise per cell entered, as loud as `Agent.FootstepLoudness` (default 5 m, 0 is silent); NPCs only take note of their enemies' footsteps, and ignore noises their allies make. An NPC with a shout loudness calls out when it detects an enemy by sight: allies who hear it know of the enemy and where it was, without having seen anything (and do not pass it on).
- **Alert level** per NPC: calm, suspicious (has a point of interest or a half-filled meter), alert (knows of an enemy). Events on `Simulation.Npcs` for games and UI: `AlertChanged`, `TargetSpotted`, `TargetLost`, `GaveUp`, `NoiseHeard`, `BehaviourChanged`, `WaypointReached`, and `Caught` when a pursuer stands next to its target — what happens then is the game's business. `Simulation.NoiseEmitted` reports every noise.
- **Both time modes.** In real time each NPC looks and thinks every 6 ticks, staggered by agent id, and walks by ordinary move orders. In turn-based mode NPCs keep watching while anybody acts (their clock stops with the world's), think only on their own turn, move as far as their action points allow, think again where they stop, and end the turn when nothing more can be done; a turn counts as 2 s for waits and searches. A handler may switch modes, for example on `TargetSpotted`.
- **Budgets:** at most 2 path searches per tick in real time, further requests queue first come first served; a walk that found no route is not retried for 2 s. At most 4 noises are propagated per tick, and a noise costs nothing unless a listener who cares is within its straight-line reach.
- **Determinism:** NPCs are visited in order of agent id; wander targets, search spots and look-around turns come from one xorshift generator seeded in `EnableNpcs`; no wall clock.
- **Cost** (`Sim.Bench`, release build): 50 NPCs patrolling a 128 × 128 building with four intruders about take 0.05 ms per tick on average (99th percentile 0.7 ms, worst 3 ms — a tick with two long path searches); all 50 hunting, 0.06 ms (worst 6 ms, when many set off across the map at once).

Not yet: NPCs reacting during somebody else's turn (overwatch), saving brain state, removing agents, group tactics beyond not crowding one cell, flight that plans a route rather than a direction, and a per-search limit on path length (an order to somewhere unreachable but not walled in still costs a full search, as for the player).

## 11. Rendering and camera

- Each chunk becomes one mesh, rebuilt when the chunk changes. Hidden faces between solid cells are skipped.
- **The grid must not show.** Cells are a helper for physics and logistics, not an art style. Everything visible is derived from the cells but drawn as continuous shapes.
- Orthographic camera that orbits freely: pan, zoom, turn and tilt.
- **Floor cutaway:** everything from the first ceiling above the party leader upwards is hidden, and walls sliced by the cut get a dark cap.
- Fill surfaces (snow, sand, water) are drawn as one sloped surface: each corner is the average of the columns meeting there, so neighbouring cells blend instead of stepping.
- Still to come: walls in front of the party that fade or drop, ramps and proper stairs instead of stepped blocks, smooth shading, and per-game modular meshes and materials in place of flat colours.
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
SnowDay/      rules of game B, plain C# library on top of Sim (level, day cycle, economy, test bot)
Sim.Tests/    unit tests for the foundation and for game rules
Sim.Bench/    benchmark of the foundation at 128 × 128 × 32 (`dotnet run -c Release --project Sim.Bench`)
Game/         Godot project: presentation. snow.tscn is game B (the main scene), sandbox.tscn the foundation sandbox
DESIGN.md     this document
```

Each game keeps its rules in its own plain C# library next to `Sim/`, so they can be tested and played by a bot without the engine. `Game/` only shows state and passes on input.

Run the game with `godot-mono --path Game`, the sandbox with `godot-mono --path Game sandbox.tscn`, the tests with `dotnet test` in `Sim.Tests/`.

## 15. Milestones

Each milestone ends in something that runs.

1. **World sandbox** — done. Chunked grid, mesher, camera with cutaway, click-to-edit, save and load.
2. **Party** — done. Thin walls and floors, smooth fill surfaces, free camera, a party of three with click-to-move pathfinding across floors and stairs, cutaway that follows the leader.
3. **Materials** — partly done. Snow and sand fall, pile up and slide; water falls and levels; snowfall; indoor walls drop to knee height around the party. Gas and temperature are still to come.
4. **Game B prototype** — first loop done. One fixed level (house, garden path, gate, pavement, bus stop). Each morning Dad digs from the front door to the bus stop before 08:00; every scoop costs energy, resting indoors restores it, arriving late costs wages, upkeep is charged daily, and money buys a bigger shovel or thermos. Overnight the old snow sags, new snow falls and the plough banks up the pavement. A test bot plays a full week in the unit tests. Still to come: gadgets, neighbours and other jobs, more levels, the festive look, sound.
5. **Stealth and turns** — sight, sound, light, guard behaviour, the mode switch. Enables A and C.
6. **Building and networks** — placing machines and face entities, pipe graph. Enables D and E.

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

## 17. Open questions

1. **Occluding walls.** Indoors, the thin walls of the building the leader is in drop to knee height (key V switches back to full walls); other buildings and fences keep their walls. Open point: whether only the walls facing the camera should drop.
2. **Characters blocking each other.** At present party members walk through one another and only their destinations are distinct. Real-time games usually allow this for allies; turn-based play will need one character per cell.
3. **Level content.** Decided: fixed levels, written as scripts (`SnowDay/SnowLevel.cs`).
4. **Game B balance.** With the current numbers the bot always reaches the bus about 25 minutes after getting up, so there is no pressure yet. To be tuned by playtesting: snowfall per night, energy per scoop, how fast the clock runs.
