# Engine extensions: height, liquids and sand, combat, world size

Status: agreed in outline, 2026-12-25; the decisions are in section 7. **Nothing of it is begun before the steam game is finished.** Nothing of it is built, except where an open branch is named. It was checked against `main` at 152e64b, partly by reading the code and partly by small experiments; what was measured is marked **(measured)**.

**In short**

| | Today | Proposal |
|---|---|---|
| **1. Height** | Good base. Ladders, gratings, crawling and an upright cut are written but not merged | They come with the steam game; then teach the AI about height; then ropes and climbing |
| **2. Liquids** | Water floods, drains and pours through doors and hatches. All liquids behave exactly like water | Keep the method; add thickness, openings with a rate, layers, and a picture of falling liquid |
| **Sand and snow** | Walls, corners, doors and glass hold them without a leak | Leave as it is |
| **3. Combat** | None. Turns, action points, sight lines, throwing and hunting NPCs exist | A new optional part, `Sim/Combat`: by turns, with a chance to hit that follows from how much of the target is seen, and full damage |
| **4. World size** | Aimed at 128 × 128 × 32; not a hard limit | **128 × 128 × 64**, and the search for long ways fixed for it; a larger area only for a game that needs it |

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
- 32 cells of height are little for deep shafts and tombs; section 4 raises it to 64.

### Proposal

| Step | What | Size |
|---|---|---|
| **H1** | #218 and #222 on `main`. They belong to the steam game and go their own way there | S |
| **H2** | **NPCs and height.** How far up and down somebody looks, as data, with a glance up now and then. After a noise from above they look up. For somebody out of reach there is a choice of behaviours: wait at the foot, cut off the way down, call for help, throw something, give up. A noise through a floor tells the storey and roughly where, not the cell | M |
| **H3** | **Reading height on the screen.** A plumb line with metres under the pointer, marks for people on hidden storeys, and sight cones that show which storey they reach | M |
| **H4** | **Edges.** Let oneself down 2 to 3 m, leap down, be pushed over. The engine tells how deep it was and what they landed in (water, snow, sludge), as it does for falls today; what that does to them is the game's rule | M |
| **H5** | **Ropes.** A ladder that people bring along: an anchor, a length, up and down, taken away again. Then loads on a rope, by hand or winch | L |
| **H6** | **Climbing** on faces that are marked for it, with a stock of grip and places to rest | L |

**Traps** need little of their own. Pits, trapdoors, darts from above and falling blocks work already; with #218 water and sand also run through gratings. New would be a net or cage that drops, and a swinging blade, each **S**.

---

## 2. Liquids

### What it is

A simplified model, made for play. Each cell holds an amount of one liquid, which falls, runs sideways and evens out. Every unit is accounted for.

**Barriers count, also when they break.** Walls, floors, shut doors and hatches hold liquid, and when one breaks, is dug out or burns through, the liquid pours through the hole that is really there. Behind a thin brick wall stood 3 m of water, 330 m³ of it, and not a drop came through; when 6 pieces of the wall were broken, 5 m³ came through in the first second, 141 m³ in a minute, and none was lost. Sand 3 m deep only slid out in a heap of 8 m³ **(measured)**.

**It is not a full model of a fluid.** The liquid does not break a barrier by itself: something else has to, such as a blow, an explosion, fire or a trap. It has no pressure, no momentum and no waves.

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
| **L2** | **Openings with a rate.** Grate, drain, burst pipe, tap: litres a second in or out, until a level or an amount. Shut doors may leak, as they do for gas | M |
| **L3** | **The picture.** Streams from hatches, sheets through doorways, dripping gratings; a gloss for oil, slow bubbles for sludge | M |
| **L4** | **Layers.** Lighter liquid rises through heavier by changing places. Besides, a thin *film* on any surface (oil on water, slime on stairs), slippery or burning | L |
| **L5** | **Currents.** Fast liquid pushes people and carries what floats, also over an edge | M |
| **L6** | **Joined basins** that even out, for chosen bodies of water. Only when a puzzle needs it | L |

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

**Left out on purpose:** weight and pressure. A pane of glass holds back any amount of sand, a roof carries any amount of snow, and a door opens against a full room. The same goes for liquids.

---

## 3. Combat

### What is there

Turns with action points and initiative, exact sight lines, throwing with an exact preview, blows reported with their strength, explosions, NPCs that notice and chase, sides, skills, dice and decks of cards, and bots to test balance with.

### What is missing

Weapons, attacks, cover, crouching, smoke that hides, reacting in somebody else's turn, and enemies that fight rather than catch.

### The rules in short

- **A fight is always by turns.** Everything else, sneaking included, is in real time. Contact switches over, and the end of the fight switches back.
- **An attack has a chance to hit.** If it hits, it does its full damage; if not, none. Being half hidden makes one harder to hit, never less hurt.
- **The chance is shown before the click,** with what it is made of.
- **The engine does not say what becomes of people.** It reports who was hit, by whom, with what and how hard. Whether that is a wound, a fright, a fall or a death is up to each game.

### Cover is not marked, it is there

For every attack the engine asks **how much of the body can be seen**: 15 lines from the eye to points between feet and head. Nobody has to mark cover in a level. A crate, a snow bank or a half-collapsed wall is cover, and stops being cover once it is blown up.

An experiment with today's code, with somebody standing behind a block 1 m high **(measured)**:

| Shooter stands | 4 m away | 10 m away |
|---|---|---|
| on the same floor | 40 % seen | 40 % seen |
| 3 m higher | 80 % | 60 % |
| 6 m higher | 100 % | 60 % |

So height is an advantage by itself, without a bonus in the rules. To look at 150 places with 4 enemies took about 30 ms in a release build **(measured)**. That is too much for one frame, but fine spread over several while an enemy "thinks".

### The chance to hit

**Chance = aim × share of the body that is seen.**

*Aim* is a percentage from the skill of the attacker and the weapon, less with distance and in the dark. With an aim of 90 %, 4 m away from the person behind the block above:

| Shooter stands | Seen | Chance to hit |
|---|---|---|
| on the same floor | 40 % | 36 % |
| 3 m higher | 80 % | 72 % |
| 6 m higher | 100 % | 90 % |

- What is not seen at all cannot be shot at.
- *Hand to hand* cover does not count, only aim.
- *Explosions* need no roll: they reach whom they reach, weaker with distance and stopped by walls, as today.
- *A miss* makes its noise and does nothing else, in the first version.
- *The dice* are part of the save, so loading does not give another result for the same act.

### A first, simple fight

C1 to C4 below, and nothing more: a turn is moving, attacking, shoving, crouching or using something, paid for with action points. Three weapons are enough to try it: something for the hand, something to throw, something to shoot. The enemies come nearer and attack, no more than that. If this is not fun, clever enemies will not save it.

### Proposal

| Step | What | Size |
|---|---|---|
| **C1** | **Exposure**, as above; crouching; leaning out from a corner; smoke and gas that hide. Smoke also helps the stealth games | M |
| **C2** | **Weapons as data:** in the hand, thrown, shot. Reach, aim, damage, action points, ammunition, noise, what it goes through, and what it does besides: push, burn, wet, or a name the game gives a meaning to | M |
| **C3** | **The attack:** the chance as above, the roll, full damage or none, and the news of it. A game may put its own rule in the place of the roll, such as a card from a deck. The engine has no outcomes of its own | M |
| **C4** | **The screen:** the line of fire, how much is seen, the chance to hit *before* the click, and from where one would be seen after a move | M |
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
| Heist and *Put It Back* | nobody dies there, which is that game's rule: shove, trip, smoke. Exposure and crouching help the stealth |
| Snow shovelling | snowballs, at most |

---

## 4. World size

**Decided: 128 × 128 × 64.** Wider only for a game that asks for it.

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
| **W1** | **Long ways.** First search from room to room and storey to storey, then cell by cell. Needed for 64, and worth it at today's size | M |
| **W2** | **128 × 128 × 64** as the size to build and test for: benchmarks at that height, and a real level of it measured in Godot. DESIGN.md is changed then | S |
| **W3** | **256 × 256**, for a street or a harbour, only when a game needs it: shadows, tide and fog measured first | M |

---

## 5. The test: the Pump House

A small level of its own, not part of any game, to be played in 10 to 15 minutes.

- **Three storeys:** a flooded cellar, a pump hall, a gallery of gratings; joined by stairs, a ladder and an open hatch.
- **Liquids:** a tank of green sludge above the hall with a valve, a barrel of thin oil, a grate through which the cellar floods.
- **Three of yours against four,** by turns once somebody is noticed.
- **It has worked if** there are at least three quite different ways to win: from the gallery, by flooding or sludge, or unseen through the cellar. Bots check that none of them always wins.

## 6. Order

0. **The steam game is finished first.** None of the steps below begins before. **H1** is part of that work.
1. **W1, W2**, long ways and a height of 64.
2. **H2, H3**, NPCs and height.
3. **L1, L2, L3**, thick liquids, openings and their picture.
4. **C1 to C4**, then **H4**: the first, simple fight. *Playtest here, before going on.*
5. **C5**, enemies that fight. The Pump House is complete.
6. As games need them: **L4, L5, H5, C6**, and at the very end **H6, L6, W3**.

If the steam game itself turns out to need one of these, such as oil that leaks, that step is done there.

Every step is opt-in: a game that does not use it plays and saves as before, and pays nothing for it. Each comes with tests, a save that goes on exactly, and something to look at.

## 7. Decided

By the user, on 2026-12-25:

1. **Hits** go by chance, and a hit does full damage.
2. **What happens to people** is not for the engine to presuppose.
3. **Combat is always by turns;** everything else, sneaking included, is in real time.
4. **The steam game is finished first.**
5. **Height:** 64 cells.
6. **Weight and pressure** of sand, snow and liquids are left out.
7. **Combat** begins with a basic version.

Filled in here, and easy to change: the formula for the chance, that cover does not count hand to hand, that explosions need no roll, that a miss does nothing, and that the steam game may do a step early if it needs it.
