# Engine extensions: height, liquids and sand, combat, world size

Status: proposal, 2026-12-25. Nothing of it is built, except where an open branch is named. It was checked against `main` at 152e64b, partly by reading the code and partly by small experiments; what was measured is marked **(measured)**.

**In short**

| | Today | Proposal |
|---|---|---|
| **1. Height** | Good base. Ladders, gratings, crawling and an upright cut are written but not merged | Merge them; then teach the AI about height; then ropes and climbing |
| **2. Liquids** | Water floods, drains and pours through doors and hatches. All liquids behave exactly like water | Keep the method; add thickness, openings with a rate, layers, and a picture of falling liquid |
| **Sand and snow** | Walls, corners, doors and glass hold them without a leak | Add weight and pressure, so that too much of it breaks something |
| **3. Combat** | None. Turns, action points, sight lines, throwing and hunting NPCs exist | A new optional part, `Sim/Combat`, in which cover follows from the building itself |
| **4. World size** | Aimed at 128 × 128 × 32; not a hard limit | Fix the search for long ways, then 64 high; a larger area only for a game that needs it |

Height, liquids and combat belong together: somebody on a gallery sees over low cover, a shove sends them down a shaft, and oil from a burst pipe makes the floor under it slippery, or burns. One test level, the Pump House (section 5), is to show all of it.

Sizes below compare the pieces with each other: **S** small, **M** medium, **L** large.

---

## 1. Height

### What is there

- Ways over stairs, lifts and gaps of one cell; falling, with the depth reported to the game; things that fall on people; trapdoors, boulders and thrown things in full 3D.
- Sight, light and sound are worked out in 3D. A thin floor takes 10 m off a sound.
- NPCs follow over storeys: a guard on the ground saw somebody on a gallery 5 m up and caught them by the stairs 2.6 s later **(measured)**.
- **Open branches:** #218 has ladders, steep stairs, gratings, railings, hatches to stand on, crawling and places to work at a height. #222 cuts the building open upright, so that several storeys are seen at once.

### What is missing

- **NPCs look up and down without limit.** Somebody on a beam is noticed as easily as somebody on the floor, so height is no cover from guards.
- **NPCs have no answer to somebody they cannot reach.** The same guard without stairs saw the person and then stood still for a minute **(measured)**.
- No ropes, no climbing of walls, no letting oneself down from an edge.
- Loads cannot be lowered on a rope, and movers do not feel weight.
- Harm from a fall is worked out by each game anew.
- 32 cells of height are little for deep shafts and tombs; see section 4.

### Proposal

| Step | What | Size |
|---|---|---|
| **H1** | Review and merge #218 and #222 | S |
| **H2** | **NPCs and height.** How far up and down somebody looks, as data, with a glance up now and then. After a noise from above they look up. For somebody out of reach there is a choice of behaviours: wait at the foot, cut off the way down, call for help, throw something, give up. A noise through a floor tells the storey and roughly where, not the cell | M |
| **H3** | **Reading height on the screen.** A plumb line with metres under the pointer, marks for people on hidden storeys, and sight cones that show which storey they reach | M |
| **H4** | **Edges.** Let oneself down 2 to 3 m, leap down, be pushed over. One shared rule for harm by depth and by what one lands in (water, snow, sludge), which a game can replace | M |
| **H5** | **Ropes.** A ladder that people bring along: an anchor, a length, up and down, taken away again. Then loads on a rope, by hand or winch | L |
| **H6** | **Climbing** on faces that are marked for it, with a stock of grip and places to rest | L |

**Traps** need little of their own. Pits, trapdoors, darts from above and falling blocks work already; with #218 water and sand also run through gratings. New would be a net or cage that drops, and a swinging blade, each **S**.

---

## 2. Liquids

### Direct answers

- **Flooding from a grate:** yes. A source fills a room from one cell up to a set level. It knows a level and a speed, but not "so many litres a second".
- **Water through a door or hatch:** yes, and it adds up exactly. Under a tank 3 m deep, an open hatch of 1 m² let 7 m³ through in the first second and 40 m³ in ten **(measured)**. A doorway let 9 m³ through in ten seconds, several times slower than in reality, which is kinder to the player.
- **Oil:** it exists and burns, but flows exactly like water: the same figures in every test **(measured)**.
- **Thick sludge:** no. There is no thickness of any kind.
- **Two liquids together:** no. Oil beside water stays there like a wall, and water poured on oil stays on top **(measured)**.
- **Pressure:** no. In two rooms joined only at the bottom, 4 m of water on one side settled at 3 m and 1 m, where both should come to about 2 m **(measured)**. Sources get round this with a fixed level.
- **Seeing it:** liquid is not drawn while it falls, so nothing is seen pouring out of a hatch.
- **People:** liquid slows by its depth, the same for all kinds. Nobody is carried off by a current.

### Decided for now: stay with cells

No particles and no real fluid solver. The present method is exact, can be saved and repeated, costs nothing at rest, and people, fire, networks and traps can all read it. Thick liquids suit it especially well, because they are slow. What it cannot do is waves and splashes; those are a matter for the picture.

### Proposal

| Step | What | Size |
|---|---|---|
| **L1** | **Thickness as data.** `Flow`: how quickly it evens out. `Stands`: what slope it holds, so sludge lies in a tongue with a steep front. `Film`: how thin it spreads. `Drag`: how much it slows people | M |
| **L2** | **Openings with a rate.** Grate, drain, burst pipe, tap: litres a second in or out, until a level or an amount. Shut doors may leak, as they do for gas. Deep water can hold a door shut or burst it | M |
| **L3** | **The picture.** Streams from hatches, sheets through doorways, dripping gratings; a gloss for oil, slow bubbles for sludge | M |
| **L4** | **Layers.** Lighter liquid rises through heavier by changing places. Besides, a thin *film* on any surface (oil on water, slime on stairs), slippery or burning | L |
| **L5** | **Currents.** Fast liquid pushes people and carries what floats, also over an edge | M |
| **L6** | **Pressure** for chosen bodies of water, so that joined basins even out. Only when a puzzle needs it | L |

### What the kinds would be like

| | Water | Thin oil | Heavy oil | Green sludge |
|---|---|---|---|---|
| Evens out | quickly | quickly | slowly | very slowly |
| Lies | flat | as a wide, very thin film | flat, thicker | as a tongue, up to half a metre high at the front |
| People | slowed by depth | **slip** | slowed | hardly get along; it clings to them |
| Fire | puts it out | burns at once | burns once it is hot | a rule of the game |
| Goes through a grate | at once | at once | slowly | in strings |

A "super liquid" oil would not run much faster than water: water already moves about as fast as the grid allows, one cell a step. What sets it apart is that it spreads much wider, seeps under doors and is slippery. The engine knows slipperiness, but so far only ice uses it, and there it only slows people down; actually sliding would come with L5.

Sludge that hurts, or changes on contact with something else, would be a small table of data and not part of the flow.

### Sand and snow against walls

This works, and needs no repair **(all measured)**:

- A heap 4 m high against a thin wall 5 m high: nothing came through, and it stays 4 m deep at the wall and slopes away from it.
- 300 random closed rooms, L-shaped, of thin walls and blocks mixed: no leak, not even at corners, and nothing lost.
- Over a wall that is too low it spills, through a doorway it runs and forms a slope, and from a glass box it pours once panes are taken out. Shut doors and windows hold it; the test suite already checks that.
- The picture agrees: the drawn surface ends inside the wall.

What is missing is **force**. A pane of glass holds back 8 m of sand for ever, a roof carries any amount of snow, and a door opens against a full room.

| Step | What | Size |
|---|---|---|
| **G1** | **Weight and pressure.** Sand, snow and liquids press on walls, doors and roofs by depth. Past what a material stands it creaks first, then breaks. A door will not open towards a heap. The same rule serves the water at the door in L2 | M |
| **G2** | **Buried people.** Whoever is under a slide is stuck until dug out, by one shared rule instead of one for each game | S |

---

## 3. Combat

### What is there

Turns with action points and initiative, exact sight lines, throwing with an exact preview, blows reported with their strength, explosions, NPCs that notice and chase, sides, skills, dice and decks of cards, and bots to test balance with.

### What is missing

Weapons, attacks, shared rules for wounds, cover, crouching, smoke that hides, reacting in somebody else's turn, and enemies that fight rather than catch.

### The main idea: cover is not marked, it is there

For every attack the engine asks **how much of the body can be seen**: 15 lines from the eye to points between feet and head. Nobody has to mark cover in a level. A crate, a snow bank or a half-collapsed wall is cover, and stops being cover once it is blown up.

An experiment with today's code, with somebody standing behind a block 1 m high **(measured)**:

| Shooter stands | 4 m away | 10 m away |
|---|---|---|
| on the same floor | 40 % seen | 40 % seen |
| 3 m higher | 80 % | 60 % |
| 6 m higher | 100 % | 60 % |

So height is an advantage by itself, without a bonus in the rules. To look at 150 places with 4 enemies took about 30 ms in a release build **(measured)**. That is too much for one frame, but fine spread over several while an enemy "thinks".

### Proposal

| Step | What | Size |
|---|---|---|
| **C1** | **Exposure**, as above; crouching; leaning out from a corner; smoke and gas that hide. Smoke also helps the stealth games | M |
| **C2** | **Weapons as data:** in the hand, thrown, shot. Reach, harm, action points, ammunition, noise, what it goes through, and what it does besides: push, burn, wet, stun | M |
| **C3** | **What a hit means** is chosen by each game: certain, dice, or a card from the deck. Shared outcomes: hurt, down, stunned, fled, taken out | M |
| **C4** | **The screen:** the line of fire, how much is seen, the likely result *before* the click, and from where one would be seen after a move | M |
| **C5** | **Enemies that fight:** find cover, attack, go round the side, hold a stair, fall back, help each other. They weigh places by what they see, what sees them, the way there, height and danger | L |
| **C6** | **Reactions:** keep watch on a passage and act when somebody moves through it | L |

C6 carries the most risk, since a turn today belongs to one person only and would have to be interrupted and saved in the middle of a step. It therefore comes last, and the fights before it have to be fun without it.

**Pushing** deserves its place from the start. Shoving somebody off a gallery, into sludge or through a hatch uses what this engine has and most tactics games lack.

**Not planned:** fast real-time shooting, vehicles, aiming at single limbs, battles of more than about a dozen people.

### Who needs it

| Game | Use |
|---|---|
| Mythos adventure | core: monsters, few shots, retreat |
| Haunted opera | intruders, mostly driven off |
| Steam plant | demons, if they come; hoses and steam as weapons |
| Heist and *Put It Back* | nobody dies: shove, stun, trip, smoke. Exposure and crouching help the stealth |
| Snow shovelling | snowballs, at most |

---

## 4. World size

**Can it be larger?** Yes. **Should it?** Higher, yes. Wider, only for a game that asks for it.

Buildings that fill the whole area, a storey every 4 m, with rooms and stairs **(measured, on a busy machine, so rather too slow than too fast; the simulation alone, without Godot)**:

| Size | Memory of the cells | All meshes once | Load | At rest | 50 NPCs, average a tick | Longest way across, without a limit |
|---|---|---|---|---|---|---|
| 128 × 128 × 32 | 8 MB | 0.4 s | 27 ms | 0 | 1.0 ms | 65 ms |
| 128 × 128 × 64 | 15 MB | 0.3 s | 39 ms | 0 | 2.4 ms | 102 ms |
| 256 × 256 × 32 | 27 MB | 0.5 s | 84 ms | 0 | 2.5 ms | 152 ms |
| 256 × 256 × 64 | 54 MB | 1.0 s | 163 ms | 0 | 3.9 ms | 679 ms |
| 384 × 384 × 64 | 117 MB | 2.2 s | 321 ms | 0 | 3.6 ms | 1,310 ms |

So memory, loading and the world at rest are no obstacle. A tick has 16.7 ms.

**The obstacle is finding long ways.** A search gives up after 20,000 cells. In *every* size of the table, today's 128 × 128 × 32 included, an order from one corner of the ground floor to the far corner of the top was refused, although there is a way. Large buildings with many storeys can run into this now.

Not measured: Godot's side. There is one shadow map for the whole view, so shadows get coarser when zoomed out over a larger area. A tide costs by its area: about 1.4 ms a step for 15,000 columns and 3.8 ms for 64,000 (DESIGN.md, section 32).

**Why not simply wider?** All five games play in buildings. At a run 128 m take 25 seconds, and a larger map is mostly more walking and more to fill with things worth finding. Height is different: it makes a small ground plan rich.

| Step | What | Size |
|---|---|---|
| **W1** | **Long ways.** First search from room to room and storey to storey, then cell by cell. Worth it at today's size | M |
| **W2** | Aim at **128 × 128 × 64**, once W1 is there and a real level of that height has been measured in Godot | S |
| **W3** | **256 × 256**, for a street or a harbour, only when a game needs it: shadows, tide and fog measured first | M |

---

## 5. The test: the Pump House

A small level of its own, not part of any game, to be played in 10 to 15 minutes.

- **Three storeys:** a flooded cellar, a pump hall, a gallery of gratings; joined by stairs, a ladder and an open hatch.
- **Liquids:** a tank of green sludge above the hall with a valve, a barrel of thin oil, a grate through which the cellar floods.
- **Three of yours against four,** by turns once somebody is noticed.
- **It has worked if** there are at least three quite different ways to win: from the gallery, by flooding or sludge, or unseen through the cellar. Bots check that none of them always wins.

## 6. Order

1. **H1**, merge the height branches: finished work, and the steam game waits for it.
2. **L1, L2, L3**, thick liquids, openings and their picture: independent of the rest, quickly visible, and of use to the steam game at once (leaks, oil, flooded pits).
3. **W1**, long ways, then **H2, H3**, NPCs and height.
4. **C1 to C4**, then **H4**: a first fight against enemies that merely approach and attack. *Playtest here, before going on.*
5. **C5**, enemies that fight. The Pump House is complete.
6. As games need them: **L4, L5, H5, C6**, and at the very end **H6, L6**. **W2** comes with the first level that is that high. **G1, G2** go well after step 2, and **W3** waits for a game.

Every step is opt-in: a game that does not use it plays and saves as before, and pays nothing for it. Each comes with tests, a save that goes on exactly, and something to look at.

## 7. To decide

1. **How should a hit feel?** Recommended: *no dice*. An attack always hits, and the harm depends on how much of the target is seen. The preview is then a promise, and position is everything. The Mythos game can draw cards instead.
2. **Do people die?** Recommended: the engine only knows "taken out"; each game says what that means.
3. **Is combat always by turns?** Recommended: yes. Sneaking stays in real time, and contact switches over, as in the heist.
4. **How much before the steam game?** It has priority. Recommended: steps 1 and 2 now, since they help it, and the rest once its first level is fun.
