# What the engine would need for the horror and pulp pitches

Status: brainstorm, 2026-12-25. Nothing is decided or built, and **nothing of it begins before the steam game is finished.** This document lists only the engine. What it is for is in `horror-pitches.md`, where the numbers S-01 to S-44 are explained. Everything here is general: the engine learns "turn a building over", never "cathedral".

Read against `main` at 2112ef4, partly tried out; what was measured is marked **(measured)**. Sizes compare the pieces with each other: **S** small, **M** medium, **L** large. They are estimates.

## In short

**26 pieces in six groups.** No pitch needs them all, and six do most of the work:

| First | Why |
|---|---|
| **T1 Running ahead** (S to M) | Proven to work; carries Erebus and serves three other pitches |
| **T2 Tracks** (S) | Cheap; used by five pitches and useful to the Heist at once |
| **P1 Companions with a will** (M) | The mill, the train and the orphanage need it |
| **N1 Noise that does something** (S to M) | The sound map is there; only the consequences are missing |
| **V4 Who could have seen what** (S) | The question can be asked already; what is missing is asking it about another evening |
| **G1 Turning a building** (L) | The only large piece that gives something hardly any other game has |

## What is there already

More than I had expected. For these the pitches need **nothing new:**

- things that act only when nobody looks, with watches as data; lamps that flicker and die in a row
- rooms that are exchanged for others, also as soon as nobody is looking, with everything left in them
- ghosts that pass through walls and floors, are held by salt, and are seen only in a mirror or in the dark
- forces that lift, throw and slam; fear with causes and reactions
- moving bodies, lifts, weights on ropes, scales, plates, rolling boulders, collapse with supports
- water that floods, tides, sluices, ice that breaks, snow, sand, fire, gas, heat
- steam, shafts, belts, current, pumps
- sound through rooms, walls and floors; light and sight in three dimensions
- ladders, hatches, gratings, crawling
- saves that continue to the byte

---

# G Geometry

## G1 Turning a building: L

**For** S-24, S-26.

**What.** A whole level turns by a quarter or a half around any axis. What was the ceiling is the floor.

**How.** Gravity stays as it is, **the world turns.** Falling, flowing, rolling, walking, collapsing: every one of these parts of the engine takes "down" to be down. To teach each of them another direction would touch nearly everything. To turn the cells once touches one place. Then everything falls by the rules there are.

**Tried (measured):** a church of 24 × 48 × 40 cells with 7,608 thin walls and floors, 3,344 m³ of water and 280 m³ of sand.

| | Upside down | On its side |
|---|---|---|
| Turning the cells | 116 ms (first run) | 22 ms |
| Thin walls and floors afterwards | all 7,608 | all 7,608 |
| Water and sand lost | none | none |
| Longest step just after | 70 ms | 34 ms |
| Water in the lowest 5 m after 1 minute | 639 m³ | 747 m³ |
| after 2 minutes | 953 m³ | 870 m³ |

So the heart of it works. The hitch disappears behind a picture of the building turning.

**What is missing:**
- **Shapes that know only one "up":** half blocks, stairs, ramps, ladders, doors. A level brings two or three sets, of which one is usable and the others are ornament. New shapes for hanging stairs are needed for the picture.
- **Things and people.** They keep their place in the turned building and then fall. The falling is there, including how deep and into what.
- **A forecast for the player:** "if it turned now, you would fall 2 m." It can be worked out exactly beforehand.
- **The picture:** the camera rolls for about three seconds while time stands still.
- **Pipes, lifts and rooms that are exchanged** are not turned along. Levels that turn do without them at first.

**Risk.** Not the technology but finding one's way. Therefore a test first: one tower, five rooms, one turn.

## G2 Rooms that turn: M

**For** S-13.

**What.** A piece of the level turns by a quarter around its upright axis, with everything and everybody in it.

**How.** Moving bodies can only slide today; the design says so expressly. But they are ordinary cells at each stop and only a picture on the way, and that works for turning as well. Levels can already be turned by quarters when they are read. Changing the cells of a room of 16 × 3 × 16 took less than half a millisecond **(measured, cells only, without things and people).**

**Limits.** Square ground plans, or round drums in square shafts, since a square needs more room at its corners while it turns. On the way the doors are shut.

## G3 Twin rooms: M

**For** S-08, and the doll's house.

**What.** Two places are one. What happens in one happens in the other: a door, a light, a thing put down, a hole in the wall. As an option turned, mirrored or at another **scale**, where one cell of the small one stands for a block of the large one.

**How.** A list says what is passed on (cells, things, states, heat), and in which direction. What is passed on does not come back, or it would go round for ever.

**Limits.** Water is not doubled, or it would be made out of nothing. Instead a tap here opens a tap there.

## G4 Layers of time: M

**For** S-01.

**What.** A room has several years. What is changed in an early one is changed in the later ones as well, unless something else has happened there since.

**How.** Exchangeable rooms remember each state separately today. New is the order between them: each later layer is kept as the difference from the one before it. Then a hole of 1890 goes through to 1925 by itself.

**Growing older** is a table of the game: a tap that drips becomes a rotten floor, a sapling becomes a tree. The engine only asks at each change of layer whether something in it applies.

**Risk.** What happens when both have changed something. Rule: the later year wins, and that is what the player is shown.

## G5 Seams: L

**For** S-21, and doors that lead elsewhere in any haunted house.

**What.** Two openings that lie far apart in the building are one doorway. One walks through, looks through, is heard through.

**How.** In four steps, each useful by itself: walking, then hearing, then seeing, then light. Lifts already join cells far apart in the search for ways, and reflections are already worked out by bending a line of sight, so there are models for both.

**Limits.** No water, no movers, nothing that flies, for the time being. In the picture a dark or misty doorway at first, since really seeing through it is the dearest part.

**Cheaper, and often enough:** exchange the room behind the door while nobody is looking. That exists.

## G6 Journey: M, mostly picture

**For** S-02, S-09.

**What.** A train, a ferry. The vehicle stands still in the grid, and the country moves past.

**How.** Bands of landscape that go by at a speed, a tunnel as a room that is there for a certain time, stations as exchangeable rooms beside the vehicle. The engine needs a speed of travel that others can ask for: wind on the roof, noise of the wheels, how long until the next stop.

**Why not really move it?** Because nobody can walk on a moving body here, and a train on which one must stand still is none.

## G7 Tilt: M

**For** S-09, S-02.

**What.** The floor leans by a few degrees, now to one side, now to the other.

**How.** The cells stay straight. A slope in two directions is a number that others take into account: liquid finds its level a little higher on one side, what can roll begins to, loose things slide from a certain angle on, walking uphill costs more. The camera leans along.

**Limits.** Up to about 15 degrees. Beyond that it is G1.

---

# M Matter and weather

## M1 Air under water: M

**For** S-05, S-18.

**What.** Under a bell or in a room with its door at the bottom, air stays. One can breathe there for as long as it lasts.

**Today** a bell under 14 m of water filled to the brim: 36 of 36 m³ **(measured)**. The water comes up through every opening until it stands level.

**How.** When water would close the last way up for an enclosed space, that space is marked as an air pocket, and water rises into it no further than its opening. If a hole is made at the top, the air is gone at once. No pressure and no shrinking with depth; pressure has been left out on purpose. The breath of people is a rule of the game.

**Risk.** Finding out whether a space is enclosed, again and again while walls break. The search for this has to be limited.

## M2 Slides: M

**For** S-28.

**What.** Snow, sand or rubble comes down all at once and fast, and takes along what is in the way.

**Today** a slope on which all the snow was made loose crept: of 2,400 m³ there were 63 at the foot after 1 second, 134 after 10, 216 after 60, and it lay 13 m out **(measured)**.

**How.** Loosened snow gets a speed for as long as it moves: it goes several cells a step, runs on over flat ground, and comes to rest when it is slow. In the end it is ordinary snow again, and the sums are right as always. It pushes people and things, and tells the game with what force.

**Limits.** One slide at a time, on marked slopes, so that the cost stays bounded.

## M3 Wind: L

**For** S-02, S-28; dunes and sandstorms.

**What.** A direction and a strength, with shelter behind walls. It drives smoke and fire, carries snow and sand to the lee side, blows out open flames, pushes people on ridges.

**How.** No real current of air. For each place it is worked out once how open it is towards the wind, and that is kept until something changes there. Smoke, fire, weather and footing ask for it.

**In two steps:** first as a value one can ask for (smoke, flames, noise, people: M), then the carrying of sand and snow (L).

## M4 Things that get wet: S

**For** S-18.

**What.** A thing knows whether it lies in water and for how long. Paper is ruined, powder damp, a coat heavy. In the end it dries again.

**How.** As with things that burn: a property of the kind, a value on the thing, news when it changes. What it means is up to the game.

## M5 Weather by height: S to M

**For** S-28.

**What.** It gets colder with every metre up. Rain below, snow above, and the line between them moves.

**Today** the world has a single outside temperature.

**How.** A fall in temperature per metre, added to it. **Careful:** at present a cell that is as warm as its surroundings costs nothing. That has to stay true, so the comparison has to be with the temperature of that height.

## M6 Loads and the waterline: S

**For** S-09.

**What.** What is on board lifts the level of the water around it.

**How.** The weight of what rides on a body can be asked for, and the level of a sea can be set. What is missing is the connection of the two, and for a ship that stands still in the grid a sum over a zone in place of a body. Loads on one side give the tilt (G7).

---

# V Light and seeing

## V1 Beams: M

**For** S-11, S-13.

**What.** Light with a direction and an opening: searchlight, projector, sunbeam through a skylight. It can turn, reaches further than 32 m, and is thrown on by mirrors.

**Today** all lamps shine to every side, 32 m at most.

**How.** One line of sight per cell in the cone, as now, and the exact reflection there already is for ghosts. A turning beam is worked out anew at every step, so it has to be a narrow one, or it moves in steps of a few degrees.

**Added to it:** a condition "is in the beam", so that rooms can depend on it.

## V2 Shadows of people and things: M

**For** S-15.

**What.** Whoever stands in the light takes it from what is behind them.

**Today** walls, floors, fill and shut doors stop light. People and furniture do not.

**How.** Only for chosen lamps, such as the projector, and only when asked: is there a body on the line between lamp and place? A flat picture of the shadow on a wall is then the same question for every cell of that wall.

**Limits.** Not for all lamps in the house; that would be dear and hardly be noticed.

## V3 Different eyes: M

**For** S-06.

**What.** A wall, a thing or a room that is there for one person and not for another.

**How.** For ghosts there is already a list of who sees them under which circumstances. This is extended to things and to pieces of the level. **The world itself exists only once:** what differs is the picture each of them has and the ways they trust themselves to take, never what they really bump into.

**Limits.** At most a few such places in a level, set by hand.

## V4 Who could have seen what: S

**For** S-25, S-40.

**What.** "Could somebody standing there have recognised him, with that light and those doors?" The answer comes with a reason: too dark, too far, the beam in the way.

**Today** the engine answers this exactly for the present moment, and the opera does it for an evening that has not taken place yet. It works, but belongs to the opera.

**How.** Take it out of there and make it general: a situation (which lamps, which doors, who where) that can be put together without playing it. The line that is blocked, and by what, for the picture.

## V5 Mirrors for everything: S

**For** S-22, S-25.

**What.** Through a mirror one sees things and people, and that counts.

**Today** mirrors count for ghosts, and in the opera by a rule of its own.

**How.** The same exact reflection, for all questions about sight, if the game switches it on. Useful in the mill: one mirror on the landing, two floors under observation.

**For the record:** 80 watched looms and four people took 0.2 ms a tick without mirrors **(measured)**. Each mirror adds to that, so their number is limited.

---

# N Noise

## N1 Noise that does something: S to M

**For** S-14, S-19, S-28.

**What.** At a place the engine adds up how loud it is, and something follows: snow comes loose, doors shut, or the other way round, a floor holds only while there is music.

**Today** noises spread correctly, but only creatures react to them.

**How.** Ears without a person: a place, a wall, a slope, with a threshold and a length of time. For continuous noise, such as a band or an engine, a value that stays until something changes, in place of one noise after another. A map of loudness as a picture for the player.

**Added to it:** collapse knows only "held up or not". For S-19 a piece can also be held by such an ear.

## N2 Noises by wire, and kept noises: M

**For** S-28, S-33.

**What.** A telephone, a speaking tube: what is heard at one end is heard at the other. And a noise can be kept and played later in another place.

**How.** Two ears that are joined, with a loss on the way, and a list of noises with kind, strength and time. For the switchboard the kind counts: steps, water, door, breathing. Many noises have one already; it would have to be complete.

---

# T Time and memory

## T1 Running ahead: S to M

**For** S-07, S-31, S-34; the station in S-28.

**What.** The engine copies the game, plays on without the player, and reports what happened. Or it really goes on by hours, as in S-34.

**Tried with the museum of the heist (measured):** saving 2 ms, a new game 8 to 10 ms, loading 5 to 9 ms, one minute ahead 24 to 63 ms. Twice the same forecast to the byte, in all three rounds. When the crew acted, both guards were elsewhere at the end. A quarter of an hour in one go: 0.3 seconds.

**How.** The game says how a copy is made, which every game with saves can do. New are a report of what is worth telling (somebody falls, a door breaks, a fire begins), and running it in small pieces beside the game, so that nothing stutters.

**What the forecast assumes:** the player does nothing, finishes what has been ordered, or is played by a bot. The game chooses.

**Limits.** Large levels with much water and fire take longer; that has not been measured. A forecast that is itself shown in the game must not read itself. It always knows the world without that page.

## T2 Tracks: S

**For** S-15, S-20, S-32, S-38, S-40; footprints and alibis in the Heist.

**What.** Who was where and when, and what they did. From this come a shade that walks the same way again, a map after the end, a witness, a real footprint.

**How.** One entry per cell entered and per action, limited in length, in the save. A shade is somebody who gets their orders from such a list. If the way is barred to it, the game decides: it stops, or it goes through.

## T3 Carrying a room over: S to M

**For** S-04, S-43.

**What.** Take a room with everything in it out of one game and put it into another.

**How.** Exchangeable rooms already know how to put a room away and bring it back. New is doing that into a file of its own, and unknown kinds of things and materials: they come along as ornament or are left out, and it says which.

---

# P People

## P1 Companions with a will of their own: M

**For** S-02, S-17, S-22, S-42.

**What.** Somebody who takes orders and still is somebody: hesitates, asks back, refuses, does something unasked when they are alone.

**Today** people of the player's side are never led by a brain, on purpose.

**How.** The order remains the rule. Beside it stands a small list of wishes and limits as data, each with an occasion: "alone for 20 seconds in the engine room", "should go where somebody lies". It may delay, refuse or insert something.

**Rules for fairness,** and they belong in the engine: a refusal comes before setting out and with a reason; whatever somebody does secretly leaves a track (T2); it can be switched off.

## P2 Disguise and access: M

**For** S-12; the Heist.

**What.** Zones have rules on who may be there. What is judged is clothes, what is carried, company and behaviour, not who somebody really is.

**How.** NPCs today know friend, enemy and stranger. Between them comes "does not belong here", which grows with distance, light and time, as noticing does now.

## P3 Crowds: L

**For** S-19.

**What.** A hundred people and more who stream through doors, jam, and take flight.

**Today** 50 NPCs with minds are no trouble. Many more with the same target would each look for the same way.

**How.** One common map of directions per target in place of a hundred searches, and simple people who follow it and make room. For S-19 thirty are enough, and for those nothing new is needed.

---

# What is not needed

- **A second kind of gravity.** G1 is enough.
- **Round worlds and slanting walls.** Everything stays on the grid; the hollow cube is the better idea anyway.
- **Pressure.** Left out by decision, and M1 works without it.
- **Conversation trees.** Whoever wants something in these pitches shows it by what they do.
- **Free text by a machine at play time.** The logbook fills in sentences that somebody has written.

# From the earlier proposal

Some pitches also need steps from `docs/engine-extensions.md`: **H5** ropes (S-10, 20, 28), **L2** openings with a rate (S-18, 27), **L5** currents (S-05), and the height of 64 that has been decided (S-03, 04, 10, 19, 28). Combat plays hardly any part: none of the nine larger pitches needs it at its heart.

# Order

0. **The steam game is finished.**
1. **T2, V4, N1.** Small, general, and at once of use to the Heist and the Haunt.
2. **P1**, and with it the test for **Mill No. 4**: one floor, 20 looms, two people. **Playtest.**
3. **T1**, and the test for **Station Erebus**: one hut, six pages of the logbook. **Playtest.**
4. **G1 as a trial only:** one tower, five rooms, one turn. **Playtest, and only then decide on the rest of G1.**
5. **M1, M4, L2**, if the Sunken Library is wanted.
6. Everything else only when a game has been chosen that needs it: G2 for the Clockmaker, G4 for the House, M2 and M5 for the Mountain, G6, M3 and G7 for the Train.

The same rules as always apply: every piece can be left out and then costs nothing, saves continue exactly, there are tests and something to look at, and no piece knows a game.

# Who needs what

| Pitch | Pieces |
|---|---|
| 01 The House That Remembers | G4 |
| 02 The Last Train | G6, M3, P1, G7 |
| 04 Grand Hotel, Room 13 | T3 |
| 05 The Drowned Parish | M1, L5 |
| 06 Carnival of the Shared Dream | V3 |
| 07 Station Erebus | T1 |
| 08 The Cartography of Grief | G3 |
| 09 The Ship of Many Ports | M6, G7, G6 |
| 10 Pilgrimage to the Hollow Saint | H5 |
| 11 The Lighthouse Keeper's Ledger | V1 |
| 12 The Asylum of Swapped Names | P2 |
| 13 Sixteen Rooms of the Clockmaker | G2, V1 |
| 14 The Ninefold Funeral | N1 |
| 15 Below the Picture Palace | V2, T2 |
| 17 The Orphanage of Many Mothers | P1 |
| 18 The Sunken Library | M1, M4, L2 |
| 19 Ballroom at the End of the World | N1, P3 |
| 20 The Excavation of Your Own Grave | T2, H5 |
| 21 The Séance Circuit | G5 |
| 22 Mill No. 4 | P1, V5 |
| 24 The Inverted Cathedral | G1 |
| 25 The Twelfth Juror | V4, V5 |
| 26 The Hollow Earth | G1 |
| 27 Marriage of the Two Towns | L2 |
| 28 The Mountain | M2, N1, M5, H5, N2, T1, M3 |
| 31 The Letter You Haven't Sent | T1 |
| 32 The Understudy | T2 |
| 33 The Telephone Exchange | N2 |
| 34 The Second Investigation | T1 |
| 38 The House Rules | T2 |
| 40 The Interview | T2, V4 |
| 42 The Absent Partner | P1 |
| 43 Echoes of the Last Campaign | T3 |

Nothing new, or next to nothing: 03 The Atlas, 29 The Fair of the World's Tomorrow, 36 The Memory Thief. Pitches that were merged or dropped are not listed.
