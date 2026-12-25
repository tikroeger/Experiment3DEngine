# The reverse tomb raider: design draft

Working title **Put It Back**. Status: draft to react to, 2026-12-25. Nothing of it is built. All names, places and peoples are invented and provisional.

**In a sentence:** by night you steal a thing out of a rich house, going in light and coming out heavy; weeks later you carry it down into the place it was taken from, going in heavy and coming out light.

**How I read the task.** Three topics: heights, puzzles, money. Each has a section **A** for the heist and a section **B** for the return, and each section ends in a small game loop. Section 5 shows how the loops drive each other. I read "all three sections" as the three topics.

**What this draft stands on.** I read the rules, levels and tests of the two existing games (DESIGN.md sections 26, 28 and 36), ran their scripts, and looked at the pictures. I have *not* played either of them by hand for this draft. Where I say that something drags, the reason is given, so that it can be checked. Two puzzles (B1, B2) were solved by a small program to be sure that they can be solved; and the sums of the example jobs in section 4 were worked out by program too. All other numbers are first guesses, marked **(t)** where they need tuning by play.

## Contents

1. The idea, and what the two halves do to each other
2. Heights
3. Puzzles and traps
4. Money
5. How the loops drive each other
6. What goes wrong, and why that is fun
7. What to leave out
8. The smallest playable slice
9. What the foundation has, nearly has and lacks
10. Decided, and still open

---

## 1. The idea

### 1.1 Two halves that mirror each other

| | A: the heist | B: the return |
|---|---|---|
| Where | A house, museum, auction tower | A tomb, cave, cliff |
| Carrying | Light in, **heavy out** | **Heavy in**, light out |
| The enemy | People who look and listen | A place that weighs, floods and falls |
| Time | Seconds: a patrol comes round | Metres: rope, light, breath |
| Height is | Cover, and a way round the guards | Depth: every metre down has to be climbed again |
| Mistake costs | Attention | Rope, wounds, a harder way home |
| At the end | Nobody knows you were there | The place is whole again, and shut |

The same crew does both, with the same few tools. What is learnt in one half is of use in the other: rope, weights, listening.

### 1.2 The thing is a character

Every object has five properties, and all five matter twice.

| Property | In the heist | In the return |
|---|---|---|
| **Weight** | What the case feels, who can carry it, which rope holds | What scales and baskets want |
| **Size** | Through which hole does it go? | By which shaft does it come down? |
| **Temper**: brittle, must stay wet, hums, casts light | How one has to carry it | What the place answers to |
| **Marks**: chips, writing, wear | Telling the real one from the copies | Clues to how it once stood |
| **Story** | Who took it, and how the owner lies about it | Who waits for it |

In the first half the object is a burden and in the second it is the key. That is what holds the two games together: **you steal the key to a place you have not seen yet.**

### 1.3 The tomb is not an enemy

In the usual story traps are there to be beaten. Here the first robbers beat them, and the place has been broken since. So the return has a second aim besides "carry it down": **leave the place as its makers meant it.** Reset the scale, let the water back, wedge the boulder, shut the slab, and be outside when it shuts. Nobody else asks that of a player, and it turns the trap room round: the last puzzle of each place is to *arm* it.

A rule follows from this that can be told in one line and runs through everything:

> **The traps are for those who carry something out. Who goes empty-handed goes free.**

Example from the existing tomb: the spiked plates of the West Way go down at 100 kg. Bram weighs 90. With the 14 kg Heart in his arms he is a thief and dies there. On his way home, with empty hands, he walks across.

### 1.4 The people the things belong to

- Only invented peoples, each with its own thought and not a costume: people who weigh, people who listen, people who tie knots.
- On each return somebody of that people comes along, the **Keeper**. The Keeper is a full member of the party, with a voice: knows songs, signs and customs, may say no, and is never there to be rescued.
- The dead are not loot and not monsters. Bodies are not searched. Grave goods that lie there stay there.
- **Nothing is ever sold**, neither the object nor anything else out of a house. The story is the return of stolen goods; there is no button for anything else. *(Decided.)*
- No people pays for what is its own. Where the money comes from is section 4.
- Things that belong to the museum's own town, such as the bronze Harbourmaster in the present heist, are not stolen. Leaving the right things is part of knowing one's trade.

### 1.5 The crew

Three go on each job, chosen from those one has. Wren, Bram and Odile exist; the Tomb's Nessa and Bo are merged with Wren and Bram.

| | Weighs | Carries | Climbs without a rest **(t)** | Good at |
|---|---|---|---|---|
| **Wren**, the shadow | 50 kg | 20 kg | 12 m | Quiet, small gaps, first up the wall |
| **Odile**, the fingers | 60 kg | 25 kg | 8 m | Locks, clockwork, telling true from false |
| **Bram**, the porter | 90 kg | 60 kg | 5 m | Holds the rope, lifts, pushes |
| **The Keeper**, changes with the place | 60 to 70 kg | 25 kg | 8 m | Reads signs, knows what is proper |

### 1.6 Where the two existing games fall short of this

| Seen | Why it matters here |
|---|---|
| The museum has two storeys, one inner and one outer stair. The tomb's level file says it is "all on one floor". | No plan in either game is about height. That is the first topic of this draft. |
| The advice panel says the solution before the puzzle has been seen. The first text in the tomb: the plate wants 60 kg, Bo would have to stay, *the granite block in the store weighs 60 kg*. | There is nothing left to find out. See the hint ladder in 3.1. |
| A pedestal says beforehand what a theft would set off, and the right swap stands first in the menu. | The same: kind, but it plays the game for you. |
| The careful bot needs 75 s for the tomb, the script 104 s for the museum. | The straight way is very short. Depth has to come from *how*, not from more rooms. |
| Both end in points. | Points buy nothing, so no decision costs anything. That is the third topic. |

What is good and should stay: weight as one idea for a whole place; light as the main rule of the heist; the switch to turns when a guard has seen somebody; three clearly different people; loot counts only when it is out.

---

## 2. Heights

### 2.0 Rules for both halves

**One rule above all: climbing never fails by chance.** No dice, no "slipped". What a climb costs is known before the click. People fall only when something gives way that could have been seen, or when the player asks too much of a rope.

**Grip.** Everybody can climb so many metres before they need a ledge, a window sill or a knot to rest on (table 1.5). The preview draws the way in the colours of the grip that is left: green, amber, red. A way that is too long is offered up to the last place to rest. So a wall becomes a small puzzle of its own: where are the resting places?

**Rope** is one thing with two uses, and it is counted in metres.

| | |
|---|---|
| Fixing it | To a beam, column, ring, chimney or Bram. 4 s. The preview says how far down it reaches |
| Going down | 2 m/s, quiet with gloves |
| Climbing up | 0.7 m/s; costs half the grip of a bare wall |
| Carrying on a rope | Up to 8 kg on the back. More goes on a rope of its own |
| Lowering a load | One person 40 kg, two people 90 kg, a winch 200 kg; 1 m/s. Whoever holds the rope can do nothing else |
| Getting it back | From above: pull it up. From below: only if it was laid **double**, and then it reaches half as far |
| Left behind | It is gone, and in a house it is a clue |

*Double or single* is the best small decision in the whole draft: 20 m of rope reach 20 m down for good, or 10 m and come along.

**Falls (t).** Up to 3 m: nothing but noise. 4 to 6 m: a wound. More: out for this job, alive. Somebody tied on falls 2 m at most and hangs there: a mess, not an end.

**Letting things fall.** Everything dropped makes a noise where it lands, as loud as it is heavy and has fallen far. That is a danger and a tool.

**Reading height on the screen** decides whether any of this is fun. A free camera from above shows roofs, not shafts. Three helps are needed:

1. **The section** (one key): the building is cut open along an upright plane through the chosen person, like a doll's house. The plane moves with the wheel. All sketches below are drawn like that.
2. **The plumb line:** from the mouse a thin line falls to whatever lies below, with the metres beside it and the place where a dropped thing would land.
3. **Ghost feet:** people on other storeys are shown as outlines through the floor if the party can hear them.

### 2.A Heights in the heist

#### Three ways through every house

| Way | Goes by | Light | Meets | For loot |
|---|---|---|---|---|
| **The guests' way** | Great stair, gallery, front door | Bright | Guards on their rounds | Anything |
| **The servants' way** | Back stairs, goods lift, laundry chute, dumb waiter | Half dark | Cook, maid, stoker: harmless, but they talk | Up to 90 kg |
| **Nobody's way** | Roof, chimney, lift shaft, coal hole, drains | Dark | Cats, weather | Only what hangs on a rope |

A good house needs all three between every two storeys, and none of them all the way through: nobody's way ends where the guests' way must be crossed. Those crossings are where the tension is.

#### Things to climb, and what each asks

| Thing | What it gives | What it asks |
|---|---|---|
| **Drainpipe** | Up the front, past lit windows | Old clips: holds 80 kg, so not Bram. Rattles when it rains |
| **Ledge** (0.5 m wide) | From window to window outside | One behind the other; no turning with a load |
| **Skylight, glass dome** | The whole hall from above | Glass rings when it breaks; an open one lets rain in, and a wet patch on the floor is looked at |
| **Chandelier** | A resting place in the middle of the air | Sways: the shadows on the walls move. Holds 60 kg |
| **Lift shaft** | Every storey, no guards | The cabin moves when anybody calls it, and the counterweight comes the other way |
| **Dumb waiter** | Wren or 25 kg | Somebody must pull; a bell rings on arrival unless it is stuffed |
| **Laundry chute** | Down in 3 s | Only down. Landing in linen is silent, on the empty floor it is not |
| **Chimney** | From roof to hearth | Warm: a fire was lit today. Soot on hands marks everything one touches |
| **Gallery grating** | See and hear the storey below | They see and hear you too |
| **Coal hole, drain** | Cellar without a door | Dirty footprints |
| **Balustrade** | Tie the rope here | Everybody on the stair sees it |

#### What people look at

Guards seldom look up. *Today they look straight up as well as straight ahead, so this needs a new setting.*

| A guard looks up when | For |
|---|---|
| Something drips, falls or creaks above | 6 s |
| The light changes: swinging lamp, opened hatch | 6 s |
| They reach a stair or a gallery | in passing |
| The alarm is "wary" or worse | Always |

So **above is the best hiding place until the first mistake, and the worst after it.**

#### Loot does not take the way you came

The way in is for a person of 50 kg, the way out for a thing. That is the heart of the heist's use of height, and every house should have one honest answer to "how does *this* thing get down?"

| Loot | Size and weight | Consequence |
|---|---|---|
| Tide Opal | In a pocket | Any way. The trouble is getting at it |
| Queen's Heart | 14 kg | On a rope of its own, or down the back stairs |
| Speaking Bell | 60 kg, unwieldy, **rings** | Winch or goods lift; clapper tied; two people |
| Star Carpet | 4 m long, 30 kg | Round no corner: out of a window |

#### Worked example: the Glass Court

The two storeys of the present museum become five levels, 24 × 16 m, 29 m from drain to roof.

```
 +22                   ___glass dome___
     roof   ==[R]====/                 \=====[chimney]===
 +18 attic   |crates |   open: 18 m     | maids' beds  |B|
             |  [w]  |   down to the    |              |B|
 +13 second  |office |==gallery==..==gallery==|archive |B|
             |       |   chandelier (o) |              |B|
  +8 first   |prints |==gallery==..==gallery==|guards  |B|
             |       |                  |   room       |B|
  +3 hall    |foyer  |   [ HEART ]      | sculptures   |B|   garden
             |=front=|  creaking floor  |              |B|
  -3 cellar  | mail room (scales) |[L]| laundry [c] coal hole <- street
  -7 drain   ~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~> river

 [R] ring in the stone   [w] window winch   [L] foot of the goods lift: cellar to attic
 (o) chandelier at +12   [c] chute from the attic   B back stairs   ..  open to the hall
```

**Three plans that all work**

1. *From above.* Wren goes up the drainpipe, opens the dome with the winch in the attic, comes 18 m down on a rope and never touches the creaking floor. Bram holds the second rope for the Heart. Needs 40 m of rope and both on the roof; nobody is below to help.
2. *From below.* In through the coal hole. The scales in the mail room weigh the copy, the goods lift brings two people up behind the hall. Needs no rope, but crosses the hall at ground level, and the lift can be heard.
3. *By the chute.* The Heart goes up instead of out: by the back stairs to the attic, then down the chute into the linen, and leaves by the coal hole while the guards search the ground floor.

**A minute from plan 1**, to show the rhythm:

| Second | What happens |
|---|---|
| 0 | The guard's lantern crosses the hall below; its light climbs the walls to +9 |
| 8 | He goes into the sculptures and will be back at 40. Wren goes down to the chandelier (10 m, 5 s) and rests |
| 14 | The chandelier sways. Its shadows creep over the walls for 5 s |
| 20 | The last 8 m, 4 s. She hangs over the case, both hands free |
| 24 | Open, swap, tie the Heart on |
| 30 | Bram pulls, 1 m/s. Wren climbs beside it, 0.7 m/s |
| 40 | The guard's door opens. The Heart is at +14 and out of sight. Wren is at +11, **one metre short of the chandelier** |

*Climb on? That takes a second and a half, and the lamp will sway. Hang still? Or let Odile drop a coin in the foyer?*

She is safe there as long as nothing drips, creaks or swings. That second of not being able to do anything is the picture this game should be remembered by.

#### The loop of the heist's heights (about 90 s each time round)

> **Look down → choose a line → hang in it → take or leave → get off it before the light comes back**

1. From a high place one sees the round of the guards. Height is information.
2. The preview says: so many metres, so much grip, so many seconds until the next guard.
3. For those seconds one cannot turn back at will. That is the tension.
4. A storey is won: a new place to look from, a new place to tie the rope.

*Reward:* each storey reached opens a way for the others: a rope let down, a door unbolted from inside, the lift called.
*What grows:* later houses have fewer places to tie to, longer lines and heavier loot.

### 2.B Heights in the return

#### Down is easy

A tomb is a house without stairs. Whoever goes down has gravity on their side, and the bill comes later. Each storey down asks the same question in new clothes: **what do we leave here so that we can come up again?** A rope, a lamp, a person.

| Thing | What it gives | What it asks |
|---|---|---|
| **Shaft** | The quick way down | Rope or basket. A stone dropped in tells the depth: 1 s is 5 m, 1.5 s is 11 m, 2 s is 20 m; the sound tells water, sand or stone |
| **Rope ladder of the first robbers** | A way that hangs there already | A hundred years old: holds Wren, once |
| **Natural chimney** (1 m wide) | Climb with back and feet, no rope | Grip; nothing on the back |
| **Ledge over the depth** | Rest, look, camp | Loads stay behind, or go on a line |
| **Hole in the floor** | Light and sound from below; a way for a rope | Its rim breaks at 120 kg |
| **Rope bridge** | Across | One at a time; can be cut or lowered |
| **Water in the shaft** | A raft rises and sinks with it | Section 3, puzzle B2 |
| **Sand** | Soft landing | It runs when its foot is dug away: the floor sinks and *so does the way back* |
| **Bat shaft, root hole** | Daylight, air, the Keeper's bearings | Too small for people, large enough for a rope |

#### Caves have floors too

A tomb is built in storeys. A cave is not, and should be told apart by it: **slopes, half levels, windows from one hall into another.** For the player that means: in a tomb think in storeys, in a cave think in *sight*. One sees the goal early, far below, across a gap, and spends the next ten minutes going round to it.

Each cave gets three levels with a character of their own:

| | Light | Sound | Air | Ground |
|---|---|---|---|---|
| **Upper**, the mouth | Day, turning with the hours | Wind, birds | Dry | Dust: footprints of those before you |
| **Middle**, the halls | Only yours | Echo gives the size of the room | Draught shows ways | Stone, ledges |
| **Lower**, the deep | Glow, reflections on water | Dripping, a far rush | Heavy: the lamp burns low | Water, mud |

#### The rope line is the lifeline

The party can **tie on**. Three on one rope: whoever falls is held, as long as the one behind stands on firm ground. In return they are at most 8 m apart, and go only as fast as the slowest. Untied one is quick and splits up at will. Both are right at times, and the player switches with one key.

**Camp on the ledge.** Each storey has one safe ledge. A camp there (one lamp, one coil of rope) is the point one starts from after going wrong. It costs weight that one had to carry down.

#### Worked example: the Drowned Stair

A sinkhole in limestone, home of the Tide Opal. The people here, the **Ullin**, judge time by water and sound. 30 m deep.

```
  +2   meadow  ----\  root hole /------------------------- bat shaft
   0                \__________/                              |  |
        MOUTH        ring wall, first ledge  (camp 1)         |  |
  -5   ----------+                       +--------------------+  |
                 |  rope bridge, cut     |   hall of echoes      |
  -9   sand  ____| - - - - - - - - - - - |____   (camp 2)       _|
       slope                              \   \________________/
 -13    \___   window onto the shafts  (*)|    painted floor (B3)
            \_____________________________|_____________________
                    |  CHOIR shaft |      |  WELL shaft  |
 -16   ledge 4      |--            |      |            --|  ledge 4
 -19   ledge 3      |~~ water ~~~~ |      |            --|  ledge 3
 -22   ledge 2      |~~~~~~~~~~~~~ |      |            --|  ledge 2
 -25   ledge 1      |~~~~~~~~~~~~~ |======|~~ water ~~~~~|  ledge 1
 -28   ledge 0      |~ niche ~~~~~ | duct |~~~~~~~~~~~~~~|  ledge 0
```

**The way down, in beats**

1. From the ring wall one sees the glint of water 19 m below, and in it a niche with nothing in it. *There it belongs.* The goal is seen in the first minute.
2. The bridge is cut on the far side. Wren climbs along the ring and mends it; or all go down by the sand, which runs and buries the way back.
3. The hall of echoes. A dropped stone tells where the floor is hollow. The Keeper hums, and three places answer.
4. At the window (*) the party stands over both shafts, with the whole puzzle spread out below them like a drawing. Everything can be seen from here, nothing can be reached.
5. The two shafts (puzzle B2). The Opal is set.
6. The water comes back. *Now one has to go up 28 m*, with one coil of rope less than on the way down.

#### Worked example: a wall as a riddle

Eleven metres of cliff to a cave mouth, the prayer flags of the **Karrow** beside it. Wren climbs 12 m without a rest, Odile 8, Bram 5.

```
 11 m  ____ cave mouth, iron ring
  9        .
  8     __ ledge a (one person)
  6              .
  5        ______ ledge b (two people)
  3     .
  0  ___________ ground, 10 m rope, the bronze drum (60 kg)
```

- Wren goes up alone and could fix the rope to the ring. It reaches down to +1 m: enough.
- Odile climbs the rope at half the cost in grip: 11 m count as 5.5. Fine.
- Bram on the rope: 5.5 against 5. **He runs out one metre below the top.** So he rests on ledge b, or the others pull.
- The drum weighs 60 kg. One person can pull 40, so it takes two. *So Bram must be up before the drum, and somebody must stay below to tie it on.* That gives: Wren, Bram, Odile ties the drum on, Bram and Wren pull it up, Odile comes last.

It takes a minute, nobody can die of it, and afterwards the player knows the three people.

#### The loop of the return's heights (6 to 10 minutes per storey)

> **See the goal below → send one ahead → bring the load down → decide what stays → look back up**

1. The light one goes first, finds firm ground, calls out.
2. The load follows, on a line, held by two.
3. Something is left behind for the way home. The stock of rope shrinks where everybody can see it.
4. The storey is won: a ledge, a camp, a view of the next.

*Tension:* every storey makes the way home longer, and the bag lighter.
*Release:* on the way up everything one left behind is found again, in the opposite order. Good planning is felt at the end, as ease.

---

## 3. Puzzles and traps

### 3.1 What makes a good one here

1. **The rule can be tried out cheaply before it counts.** A trap is first met where it hurts little.
2. **One sees the effect before one understands the cause.**
3. **Physical, not symbolic.** Weight, water, air, sound, light, rope. No sliding tiles, no colour codes, no four-digit numbers on a slip of paper.
4. **A wrong answer does something interesting.** It opens a worse way, costs rope, gives a clue. It never just buzzes.
5. **Two solutions at least,** a clever one and a dear one (rope, time, a wound).
6. **The party splits.** One sees, another acts.

**The hint ladder.** The panel never says the solution. A person of the party *remarks* on something, in three steps, and only when asked or after 90 s without progress:

| Step | Says | Example (B1) |
|---|---|---|
| 1 Look | Where to look | "The rope over the wheel goes to *both* baskets." |
| 2 Rule | What holds | "The heavier one sinks. And if it is much heavier, it falls." |
| 3 Way | The next step, not the whole | "Something has to go down first that nobody has to unload." |

Whoever is truly stuck gets a fourth, "Do it for me", for one step. It costs nothing but pride.

**The note book** draws what has been seen: every plate, what it felt, when it moved. Nobody should need paper.

### 3.A Puzzles in the heist

In a house the puzzles are not built as puzzles. They are **somebody's precautions**, and each precaution has a habit in it.

| Precaution | Habit it betrays |
|---|---|
| A scale under the case | It must be adjusted; the weights lie somewhere |
| Five copies | Somebody has to know the real one |
| A creaking floor | The guards themselves know where to step |
| A bell on the lift | Somebody has stuffed it, because it woke him |
| A dog | Is fed at two o'clock by the cook |

#### A1. The sleeping scale

**Place.** The hall of the Glass Court. The Heart, 14 kg, on a cushion in its case. A wire runs from under the case to a bell.

**What one sees and hears.** Under the cushion a fine needle quivers in a brass window. When a cart passes in the street it swings a little, and no bell rings. *So a little is allowed.*

**The rule.** The bell rings when the weight is off by more than 1 kg either way for longer than 2 s.

**What there is.** A plaster copy from the workshop: 9 kg, hollow. In the house: an iron doorstop (3 kg), a visitors' book (2 kg), two paperweights (1 kg each), fire buckets with damp sand, and scales in the mail room in the cellar.

**Solution.** 5 kg have to go into the copy: doorstop and book, or doorstop and both paperweights. The scales in the cellar prove it. Swap within 2 s: one person lifts, another sets down, *or* one person takes twice as long and the bell rings once.

**Second solution.** Jam the bell instead, on the storey above. Takes the fingers of Odile and 20 s on the gallery, in the light.

**False solutions**

| Tried | What happens |
|---|---|
| The copy as it is | 5 kg too light: bell |
| "About right", by feel | The person says "heavier than the copy, lighter than two". Good enough within 2 kg, so an even chance to be wrong. Fair, because it can be weighed |
| Damp sand from the bucket | Weighs right, all is quiet. But sand trickles out of the crack, half a kilogram a minute, and **after two minutes the bell rings in an empty hall.** A mistake the first time; from then on a timed distraction that one makes on purpose |

The last one is the reason for the puzzle.

#### A2. The lift that goes the other way

**Place.** The goods lift, cellar to attic, 21 m. The attic door is bolted on the inside. The guards' room has a dial that shows where the cabin is.

**What one sees.** Opening the shaft in the cellar: the cabin is up in the attic, and beside the ladder rungs *a block of iron the size of a trunk* sits at the bottom, on the same rope as the cabin.

**The rule.** Cabin down means counterweight up. The iron weighs 250 kg; Wren more or less does not matter to it.

**Solution.** Wren sits on the counterweight. Bram in the cellar calls the cabin. It comes down 21 m, she rides up 21 m, past every door, and steps off in the attic. The guards see the dial go down to the cellar, *away* from where she is, and go to look in the cellar: so Bram has to be gone by then, down the drain.

**Why it is fun.** One uses the alarm system to send the guards to the wrong end of the house, at the moment one arrives at the right one.

**Second solution.** Climb the rungs: 21 m, with a rest at each door sill. Wren can, nobody else. If anybody calls the lift meanwhile she has to press herself into a doorway: 3 s warning by the humming of the rope.

**False solutions**

| Tried | What happens |
|---|---|
| Ride in the cabin | Works, but it stops where the guards are looking, and they stand before the door |
| Bram on the counterweight too | Two do not fit. He stays below, and somebody has to call |
| Call the cabin, forget Bram | He meets a guard in the cellar, alone, with one way out |

#### A3. The floor that sings

**Place.** The long gallery of an auction tower. Every board sings, and the room below is where the owner plays cards.

**What one sees and hears.** A guard crosses, and *hardly a sound*. He goes in a zigzag, and at one place takes a long step.

**The rule.** Every board lies loose but those over the beams. The beams run across, 3 m apart; from *below*, in the cellar store, one sees them.

**Solution.** Walk where the guard walks (watch him once round), or look at the beams from below and lead the others from there.
**Second solution.** Not to touch the floor: along the picture rail, 6 m, with no load.
**Third.** Let it sing when it does not matter: the grandfather clock strikes for 12 s at the full hour and drowns everything. One round per hour, exactly long enough.

**False solutions.** Creeping: sings more softly but longer. Laying the carpet over it: it is quiet, and *a carpet that lies differently* is noticed on the next round.

**Heights in it.** What is a riddle from above is an open secret from below.

#### A4. Five Hearts

**Place.** The collector is vain and frightened: he shows five Hearts, and only he knows which is real. One can carry one of them.

**What there is.** Five Hearts, a pair of scales, a lamp, and in the archive a photograph from the dig: the Heart in its crate, with a chip on its **left** side, and the name of the ship painted on the crate.

| | Weight | Chip | Lamp behind it |
|---|---|---|---|
| 1 | 14 kg | left | dark |
| 2 | 14 kg | right | **glows** |
| 3 | 11 kg | right | glows |
| 4 | 14 kg | left | glows |
| 5 | 14 kg | right | dark |

**What it seems.** 14 kg, chip on the left, real alabaster glows: number 4.

**Solution.** The name on the crate in the photograph is *mirror writing*. The plate was printed the wrong way round. So the chip is on the right: **number 2.**

**When one takes number 4.** Nothing happens. It is a very good copy. At home in the workshop the Keeper is silent for a long time. One can now give up the job, or go back into a house that is being watched, knowing which. Whoever does not go to the workshop finds out at the Queen's scale. This is the harshest trick in the draft, so number 4 carries a fair warning: its chip has sharp edges, the photograph shows worn ones.

#### Guards and dogs as puzzles

The same thinking for the living: each has a *habit*, a *worry* and a *friend*. The night watchman stops at the window at two because his wife waves from across the street. Whoever knows that has 30 s. Whoever puts out her lamp has him out of the house, and a bad conscience.

#### The loop of the heist's puzzles

> **Notice a precaution → find the habit in it → try it where it is cheap → use it when it counts → use it against them**

1. *Before* the night, by day, as a visitor: pay the entrance fee, see the bell wire, count the steps of the guard. One gets three observations per visit **(t)**.
2. *During* the night the observation proves true, or half true.
3. The best precautions can be turned round: the sand that rings later, the dial that sends the guards down.

*What grows:* later houses belong to people who have heard of the last one. The collector who was robbed through the roof has his skylight bricked up: the game answers one's habits, by plain rule and visibly.

### 3.B Puzzles in the return

Here the puzzles *are* built, by people with a purpose. The purpose is the clue. The Queen's people believe that everything can be weighed; so whoever thinks about weight thinks as they did.

| People | Think in | Their places ask |
|---|---|---|
| **Veshar**, the Weighing Queen's | Weight, balance, what is owed | "What do you carry, and is it yours?" |
| **Ullin**, of the Drowned Stair | Water, sound, waiting | "Can you be still?" |
| **Karrow**, of the kite cliffs | Wind, rope, knots | "Whom do you trust to hold you?" |

#### B1. The Queen's Balance

**Place.** A shaft of 12 m. Over it a wooden wheel as tall as a man, over the wheel a rope, at each end a basket. One hangs at the top, the other stands at the bottom with **two stones of 40 kg** in it. The old stairs beside it broke off long ago.

**What one sees and hears.** Step into the upper basket with Wren: the rope tightens, nothing moves. With Bram: it creaks, sinks a hand's breadth and settles again.

**The rule**

- The heavier basket sinks and the other rises, once the difference is at least 6 kg.
- Up to 30 kg difference it glides. Above that it falls: whoever is in the lower one is hurt.
- Two people at most in a basket, and nothing over 150 kg.
- Where nobody is, nobody loads or unloads: what stands in the basket stays in it.

**Who.** Wren 50, Odile 60, Bram 90, the Heart 14. All have to go down.

**A solution in five moves** (there is none shorter; found by program)

| | Goes down | kg | Comes up | kg | Difference |
|---|---|---|---|---|---|
| 1 | Bram and the Heart | 104 | both stones | 80 | 24 |
| 2 | one stone | 40 | the Heart | 14 | 26 |
| 3 | Wren and the Heart | 64 | the stone | 40 | 24 |
| 4 | both stones | 80 | Wren | 50 | 30 |
| 5 | Wren and Odile | 110 | both stones | 80 | 30 |

**The thought in it.** Everybody first tries only to go down. But in every solution without a rope somebody has to ride *up again*: here the Heart in move 2 and Wren in move 4. The moment one sees that is the moment the puzzle opens.

**Dear solution.** 12 m of rope: Wren and Odile climb down (12 m on a rope count as 6 of grip), Bram and the Heart take the basket. Two minutes instead of five, and one coil less.

**False solutions**

| Tried | What happens |
|---|---|
| Wren first | 50 against 80: nothing moves. "I am too light for this queen." |
| Wren and Bram together | 140 against 80: 60 difference. The wheel screams, the basket falls. Two wounds, and the noise wakes something further down |
| **Everybody down, the Heart forgotten or left for last** | The only real dead end. Nobody is above to load it. Somebody has to climb 12 m: Wren just manages the bare wall, anybody else needs a rope that was fixed above |

**Other beginnings that work.** Bram alone first (90 against 80), the Heart by itself after him: six moves in all. Wren and Odile first (110 against 80), then Bram down while Odile rides up: five moves. That there are several is good; whoever finds one feels it is their own.

**And on the way home.** To put it right the stones have to be below again. They still stand in the upper basket, so Wren only has to step into the lower one: 80 lifts 50. She fixes the rope above, Odile climbs, and the two pull Bram up; 90 kg is just what two can hold. Then the balance stands as the makers left it.

#### B2. The two wells

**Place.** The two shafts of the Drowned Stair, joined by a duct. Choir on the left, Well on the right, ledges 0 to 4 in each, 3 m apart. The Opal belongs in the niche on ledge 0 of the Choir, and it should be **under water** there.

**What one sees and hears.** In the Choir the water stands up to the edge of ledge 3, which is just dry; in the Well up to ledge 1. From the window all of it can be seen at once. Three bronze wheels: Choir ledge 3, Well ledge 3, Well ledge 4. Turn one: a deep note, and the *other* shaft answers.

**The rule.** The water is never lost. What leaves one shaft stands in the other.

| Wheel | Does |
|---|---|
| Choir, ledge 3 | Choir 1 down, Well 1 up |
| Well, ledge 3 | the same |
| Well, ledge 4 | Choir 3 up, Well 3 down |

A ledge that is under water is not to be reached, nor is its wheel. If there is no room for the water on the other side, the wheel turns emptily and groans. Water rises one ledge in 40 s **(t)**, so whoever stands there can get up in time.

**Solution.** One turns the ledge 3 wheel three times: Choir 3, 2, 1, 0; Well 1, 2, 3, 4. Now the bottom of the Choir is dry. The other goes down and sets the Opal. Then the wheel on ledge 4 of the Well: the Choir fills up to the edge of ledge 3 again, over the Opal, and both climb out. Water as at the beginning, Opal in its place. (Four turns of a wheel; checked by program. One person alone can do it too, only with much more running.)

**The thought in it.** At the third turn the water in the Well stands at the ledge of *whoever turned the wheel there*. Turn it in the Choir instead and nobody gets wet feet. And it is not enough to drain the shaft: it must be flooded *with the Opal in it*, which goes against everything games have taught us.

**What it is really about.** Down there somebody stands on the floor of a shaft with 9 m of water waiting next door, and the other one has a hand on the wheel. The Ullin made it for two who trust each other.

**False solutions**

| Tried | What happens |
|---|---|
| Ledge 4 wheel first | Groans: no room in the Choir. Tells the rule for nothing |
| Set the Opal and leave it dry | The door above stays shut; the Keeper says: "It is thirsty." |
| Throw the Opal in from above | It lies on the bottom beside the niche. Nothing breaks, one has to fetch it |
| Refill too early | The one below hears it before they see it, and climbs. One wound at worst |

It cannot be lost: from every state of the water one gets back (checked by program).

#### B3. The painted floor

**Place.** A hall of 10 × 7 m over a hollow, seen from the hall of echoes 4 m above. The floor is painted: waves, fish, boats.

**What one sees.** *Down on the floor* only patches of colour. *From above* it is a map: a boat goes from door to door along a white line, and round three islands.

**The rule.** Slabs with fish on them break under more than 30 kg; the boat's line holds.

**Solution.** One stays above and leads, the others walk. In the note book the line is drawn as far as somebody has seen it.
**Dear solution.** Drop stones to test each slab: 12 stones, two minutes, loud.

**What happens to somebody who breaks through.** They fall 3 m into sand, in the bone store beneath. That is not punishment but a second way: dark, narrow, and with a door that opens only from there. *Some will jump in on purpose the next time.*

#### B4. The breath of the hill

**Place.** A tall narrow cave with four openings: at 2 m, 9 m, 15 m and 24 m height. In the middle a clay pipe as long as a boat. The door beside it has no handle.

**What one sees and hears.** Lamp flames bend. Near the pipe a whisper, like somebody who wants to begin to speak. At each opening lies a round lid of slate.

**The rule.** Warm air rises from the lowest open hole to the highest. The higher the way, the stronger; every open hole in between lets some of it out. *Strength = highest minus lowest, minus 5 for each open hole between them.* At 20 the pipe sounds, and the door, a balanced slab, trembles open while it does.

| Open | Strength | One hears |
|---|---|---|
| all four | 22 − 10 = 12 | a whisper |
| 2, 9, 24 | 22 − 5 = 17 | a breath |
| 2, 15, 24 | 22 − 5 = 17 | a breath |
| 9, 15, 24 | 15 − 5 = 10 | less than before |
| **2 and 24** | **22** | **the note** |
| 9 and 24 | 15 | a whisper |

**Solution.** Shut the two in the middle. Each right step is louder, each wrong one softer: the ear leads.
**Heights in it.** The lids are 9 m and 15 m up. That is the climb; Wren can, with one rest.
**False solution.** Shutting everything: silence, and the lamps burn low. Whoever stays too long gets a headache; the Keeper opens a lid.
**Second solution.** Light a fire under the lowest hole: warmer air, plus 5. Then one lid is enough, and it costs all the lamp oil.

#### B5. Putting the tomb to sleep

**Place.** The whole tomb of the Queen, after the Heart lies in its place. Everything the robbers broke is to be made whole, **and one has to get out.**

**What there is to do**

| Task | Where | What it does to the way |
|---|---|---|
| **a** Roll the boulder up its ramp and wedge it (two people, Bram one of them) | East end of the Processional Way | From then on that way is shut |
| **b** Set the spiked plates again (Odile) | West Way | Over 100 kg do not pass any more |
| **c** Cock the dart slabs (Odile) | Lever at the west end of the gallery | Only every third cell is safe |
| **d** Send the balance stones down | Foot of the shaft: Wren rides up as they sink | The others need the rope |
| **e** Knock out the bar of the entrance slab | Outside, by the door | It shuts after 75 s |

**Solution.** a, b, c, d, e: from the inside to the outside, always with the way home *behind* oneself still open. And for b: whoever weighs more than 100 kg with their pack has to be past it before, or put the pack down.

**False solutions.** c before b: Odile stands at the West Way and has to go back through her own darts. She can, slowly, on every third cell. d without a rope at hand: two of them sit below. e while somebody is still at the gallery: 75 s and a run, with one's own traps live. *Everything can still be survived, and all of it is one's own fault.* That is the mood it should have: laughing, and running.

**What it gives.** The place is marked **closed whole**. The ground trembles, dust falls, all is still. No robber will get in there again.

#### Traps that are signs of care

| Trap of the makers | As a robber | As a guest |
|---|---|---|
| Plates at 100 kg | Kill whoever carries loot | Let pass whoever carries nothing |
| Sand that fills the room | When the mask is taken | Runs back when it returns: the floor rises and lifts the party to an upper door |
| Slab that falls | Shuts in | Is lifted from outside by whoever knows the song |
| Mirror with a glare | Blinds whoever comes from below | Lights the way of whoever comes from above |

#### The loop of the return's puzzles

> **See what is broken → ask what it was for → try it with something light → do it with the real thing → leave it working**

1. Each place has **one idea**, met four times: alone and harmless, with a load, together with the last one, and backwards on the way out.
2. What the heist brought home (photographs, the dig diary, the collector's letters) stands in the note book as *half* a clue. The other half is in the place itself.
3. The object is tried in small matters before the great one: the Heart opens a small door first.

*What grows:* the first place takes one idea and one person at a time, later ones two ideas and three people at once.

---

## 4. Money

### 4.0 Where does money come from if one gives everything back?

This has to be answered honestly, or the whole second half is charity work and the player feels it.

| Source | Who pays, and why | Share |
|---|---|---|
| **The Return Fund** | Rich people with a bad conscience, a newspaper, two universities. A third at once, the rest when it is home | About nine tenths |
| **The story** | The newspaper pays for photographs and for the tale of the return, if the Keeper agrees to what is told. The next house reads it too | About a twentieth |

The money is enough to live on and never enough for everything. **What makes it scarce is not greed but the opposite: there is always more to bring home than one is paid for** (section 4.3).

**Three quantities, no more**

- **Money**, in crowns: rope, rooms, wages, voyages.
- **Trust** of each people, 0 to 5: opens places, brings the Keeper, songs, shortcuts, winter quarters. It cannot be bought.
- **Heat** of each town, 0 to 100: how much the houses are on their guard. Fades by 10 a week.

**What runs all the time:** 60 crowns a week for the loft, food and crew. A job takes three or four weeks. So **time is money, in the plainest sense**, and every "let us look at the house once more" has a price.

### 4.A Money in the heist

#### What one decides before the night

| Decision | Costs | Gives |
|---|---|---|
| Visit by day | 5 crowns and a day | Three observations |
| Follow a guard home | A week (60) | His habit and his worry |
| Buy the plans | 40 | All shafts and chimneys in the section view |
| Bribe the cook | 30, heat +5 | One door unbolted |
| The copy: plaster, good, perfect | 25, 60, 120 | Found out after a night, a week, never |

#### What one takes along: the bag

Each person has a bag for **12 kg**. It is packed on one page, with weights and not with squares to shuffle.

| Thing | kg | Crowns | |
|---|---|---|---|
| Rope, 10 m | 2 | 10 | Counted in metres everywhere |
| Gloves and hooks | 1 | 8 | Quiet on ropes |
| Pulley | 2 | 25 | One person lowers like two |
| Hand winch | 9 | 120 | 200 kg, slow; a workshop purchase, stays yours |
| Lamp with a shutter | 1 | 6 | Light only where one points it |
| Small sandbag | 5 | 1 | Weight, noise, soft landing |
| Glass cutter, putty | 1 | 15 | Windows without a sound |
| The copy | 9 | 25 up | Section 3, A1 |

What is not in the bag is missing *at a certain place*, and one knows why. That is why rope is sold by the metre.

#### The second thing on the wall

On the way to the Heart one passes a rattle of silver in a glass case. It belongs to the same Queen, and nobody has asked for it. The game never says "optional". It shows an open window of time and a second thing that is far from home.

- **A second stolen piece** hangs where it hurts: one storey further, on the wrong side of the hall. It needs room in the bag, metres on the rope, and later a voyage that nobody pays for.
- **Papers** weigh nothing and cost time: a dig diary is worth nothing in crowns and is half the solution of a tomb. A page of the dealer's books (4.3) tells where the next thing hangs.
- What belongs to the house itself, money, silver, the family pictures, is not touched. The crew remarks on it, and the menu does not offer it.
- Each extra minute in the house brings heat only if one is noticed. A good heart is not punished, but it is *exposed*.

#### Heat

| Event | Heat |
|---|---|
| The theft is found the same night | +25 |
| Found within a week (cheap copy) | +15 |
| Never found | 0 |
| Somebody was seen | +10 |
| Somebody was caught | +20, and bail of 80 crowns |
| Rope left hanging | +5, and that house bricks up the way |
| The story is in the newspaper | +15 |

Above 40 the houses hire a second guard, above 70 a dog and a night with lamps everywhere. That is shown beforehand on the town map, house by house.

#### The loop of the heist's money (a week or two)

> **Pay for knowledge → pack the bag → take what you came for, and perhaps what else is far from home → the town grows wary → lie low or go on**

*The question it asks each time:* do I buy safety beforehand (visits, plans, a better copy), or do I trust my hands and pay afterwards (heat, bail)? Both are ways to play. The careful one earns less for each job and has fewer lost weeks.

### 4.B Money in the return

Down there no coin is worth anything. **There the economy is made of metres, hours and breath.**

| Stock | Begins with | Used by | When it is gone |
|---|---|---|---|
| **Rope** | What one carried: 30 to 60 m | Every shaft; single for good, double comes along | One climbs, or takes the longer way |
| **Lamp oil** | 60 minutes for each lamp | Burning; more when open wide | Dark: slower, and one hears better than one sees |
| **Daylight** | Until dusk | Everything | One camps on the ledge: a day more, 10 crowns, no harm |
| **Strength** | Grip, 3 wounds | Walls, falls | Rest at a camp |
| **Care for the object** | 100 % | Knocks, sun, drying out | The Fund pays less, the people look at you |

**Weight again.** 40 m of rope are 8 kg, and the Heart is 14. Who carries what is the true bookkeeping of this half, and a shaft is where the bill is presented.

#### What the Fund and the people give

| For | Money | Trust |
|---|---|---|
| Brought home | The rest of the fee, times its condition | +1 |
| **Closed whole** | +50 to 60 | +1 |
| **A second piece, unpaid** | – | +1 |
| Home before the feast at which it is missed | – | +1 |
| Something else put right on the way | – | A song, a sign, a name |
| Took something out | – | −2, and the Keeper goes home |
| Rope and tins left lying | – | No trust for "closed whole" |

**What trust buys**

| Trust | |
|---|---|
| 1 | They greet you; the easy place is open |
| 2 | The Keeper goes down with you |
| 3 | The Keeper teaches: resting on a rope (grip +2), listening through stone |
| 4 | Winter quarters: four weeks a year without rent, and heat fades |
| 5 | They tell you what is missing, and where they think it is: **the great job of that people** |

Nobody is paid for thanks. What one gets there is knowledge, and knowledge makes heists easier. That is the bridge back.

#### After the return

The most important minute of the game, and it is silent. The object stands in its place. One sees what it does there: the wheel turns, the water sings, people come up the hill with lamps. Then a page: what was missing for a hundred years, and who has seen it again. *No points on this page.* The bill comes afterwards, in the train.

#### The loop of the return's money (one descent)

> **Carry as little as you dare → spend metres to gain depth → decide at each ledge: single or double, on or back → bring it home whole → what is left over is yours**

*The question:* how much safety do I leave hanging behind me? Whoever comes out with rope over has gone well, and has it for the next house.

### 4.3 What pulls both ways

Four tensions. All of them are between *good and good*; none asks whether one gives the thing back.

#### The shelf

In every house hangs more than one stolen thing, and the Fund pays for one. What else one brings out stands on the shelf in the loft, each piece with a paper label: what it is, who misses it, how far away they are.

- **Each piece on the shelf is a promise.** It earns nothing. It costs a voyage, or a detour, or weeks of asking whose it is.
- **It gives trust,** like any other return, and it stands in its place in the end like any other.
- **The shelf holds four.** With a full shelf one has to leave things hanging that one could have had.
- **Pieces have tempers here too.** What must stay wet wants care every week; what hums keeps the loft awake.
- When the heat is above 70 the loft may be searched, announced a week ahead. So a full shelf wants to be brought home *now*, when one can least afford it.

This is the temptation the game needs: **to promise more than one can keep.** Whoever takes everything along has a shelf full of people who are waiting. Whoever takes only what is paid sees the empty hook in every museum, and remembers.

#### Quick or whole

The Fund pays by condition, the people miss their thing on a certain day.

| Way home | Weeks | Crowns | Condition | |
|---|---|---|---|---|
| Night train and fast steamer | 1 | dear | −10 % for brittle things | In time for the feast: trust +1 |
| Mail boat | 1 to 2 | middling | none | Perhaps in time |
| On foot over the pass with the Keeper | 2 | cheap | −5 % for heavy things | The Keeper tells stories: half a clue for the tomb |

#### Rope to come up, or rope for the next one

Section 4.B: each metre left hanging is safety today, and missing tomorrow. It also spoils "closed whole". Whoever carries a second piece down has less rope from the start.

#### The place just restored, or the next one

After a return one may leave something *there*: 80 crowns for a stair where the rope hung, 60 for a roof over the mouth of the cave, 120 for a room in which the children are shown what the wheel is for. It earns nothing. On later visits it is there: the way down is shorter, somebody waits at the top with tea, and one of the children is a Keeper in the last job. A crown spent there is missing for the winch.

#### The dealer, on the other side

He is the one who sold all of it in the first place: **P.**, a man with beautiful handwriting. One never deals with him; one *reads* him.

- In each house lies a **page of his books**: what he sold, to whom, for how much, and what he told them about where it came from. Pages are clues to the next house, and to whom a piece on the shelf belongs.
- He notices what is missing, too. He warns his buyers, and by and by they do what he advises: bricked skylights, copies, dogs. That gives the houses' learning (3.A) a face.
- **Three pages about one owner are proof.** Laid before the newspaper, that owner gives a thing back by themselves: a return without a heist. It earns no fee, and heat falls by 20.
- The last house is his own, and in it hangs what he never managed to sell, because nobody would tell him what it was. The Keepers of all three peoples come along.

### 4.4 Example: five jobs in a row

Start: 240 crowns. Running costs 60 a week. First, somebody who brings home **only what is paid for**:

| Job | Weeks | Fund: at once + at home | Closed whole | Story | Running costs | Kit | Voyage | **Left over** | Bought afterwards | **Purse** |
|---|---|---|---|---|---|---|---|---|---|---|
| Queen's Heart (Veshar) | 3 | 150 + 300 | 50 | 40 | −180 | −70 | −60 | **+230** | Winch 120 | **350** |
| Tide Opal (Ullin) | 3 | 180 + 320 | – | 60 | −180 | −45 | −110 | **+225** | Bed for a fourth 150 | **425** |
| Speaking Bell, 60 kg (Ullin) | 4 | 250 + 425 | 60 | 30 | −240 | −110 | −160 | **+255** | Sprung cart 140 | **540** |
| Heron Idol (Karrow) | 3 | 220 + 380 | 60 | – | −180 | −60 | −130 | **+290** | Map room 180 | **650** |
| Weather Drum (Karrow) | 4 | 300 + 560 | – | 90 | −240 | −120 | −190 | **+400** | – | **1,050** |

- *Opal and Drum:* a rope was left hanging in the shaft, so no "closed whole".
- *Bell:* chipped in the lift shaft. 85 % of 500 is 425: a knock costs 75 crowns, more than half a sprung cart. So now one buys the cart.
- *Idol:* no story; the Karrow did not want it told.
- The fee grows, and so do voyage and kit. What is left over grows slowly on purpose. **What really changes is what one can do:** winch, fourth person, cart, maps.

**The same five jobs, and the shelf.** From four of the houses a second piece comes along:

| Piece | Found with | How it gets home | Costs |
|---|---|---|---|
| Silver Rattle (Veshar) | Heart | Same tomb, same day: 10 more crowns of rope | 10 |
| Wind Knot (Karrow) | Opal | Waits on the shelf until the Idol goes the same way; a box against moths | 20 |
| Reed Flute (Ullin) | Bell | Nobody goes there again: two weeks and a voyage of its own | 220 |
| Child's Mask (whose?) | Idol | A week of asking and a page of the dealer's books; it lies on the way of the Drum | 80 |

| After job | Only what is paid | | With the shelf | |
|---|---|---|---|---|
| | Purse | Week | Purse | Week |
| 1 | 350 | 3 | 340 | 3 |
| 2 | 425 | 6 | 395 | 6 |
| 3 | 540 | 10 | 290 | 12 |
| 4 | 650 | 13 | 320 | 16 |
| 5 | **1,050** | 17 | **720** | 20 |
| Home again | 5 pieces | | 9 pieces | |
| Trust: Veshar, Ullin, Karrow | 2, 3, 3 | | 3, 4, 4 | |
| New door | – | | A fourth people, for whom the mask was the first word in a hundred years | |

**What this tells**

- Generosity costs 330 crowns and three weeks. It is never ruin: just before the last fee there are still 70 crowns in the purse, and that is felt.
- It pays, but not in money: with trust 4 come winter quarters, four weeks without rent (240 crowns), and one more lesson. So both ways end about equally strong, *one of them rich, the other well known.*
- The Reed Flute is the real decision: 220 crowns for something nobody would ever have asked about. There should be one such piece in every game, and the game must not say what is right.

### 4.5 What one spends it on

Each purchase must be **a new verb**, not a larger number.

| | Crowns | New |
|---|---|---|
| Hand winch | 120 | Loads up to 200 kg; bells, statues |
| Bed for a fourth | 150 | Choose three out of four; one rests |
| Sprung cart | 140 | Brittle things keep their condition |
| Map room | 180 | The section of a house is drawn before the first visit, as far as anybody knows it |
| Casting pit | 160 | Better copies, made at home |
| Kite of the Karrow | trust 3 | A line across a gap of 12 m |
| Diving bell | 300 | Work under water for four minutes |

**Ruin.** At −100 the loft is given up and one moves into the cellar of the newspaper: no fee for one job, which one does for them, and one is back. Bankruptcy is a chapter, not an end.

---

## 5. How the loops drive each other

```
            HEIGHTS                    PUZZLES                      MONEY
 heist   a storey won gives a      a precaution seen from       knowledge and rope
   A     place to look from  --->  above betrays its habit ---> bought beforehand
            ^                          |                            |
            |                          v                            v
            |                   papers, photographs,         the bag: how many
            |                   the object itself            metres go down there?
            |                          |                            |
 return  a ledge won, a rope    the other half of the        metres, oil, wounds:
   B     less for the way  <--- clue; the place is  <------- what one can still
         home                   made whole                   afford to try
            |                          |                            |
            +------------> TRUST: songs, skills, <------------------+
                           and where the next one is
```

**One job as a whole (40 to 60 minutes)**

| Part | Minutes | Mood |
|---|---|---|
| 1. The letter: what is missing, who asks | 2 | Curious |
| 2. The house by day | 5 | Sly |
| 3. Packing the bag | 3 | Planning, a bit too sure |
| 4. **The night** | 15 to 20 | Held breath |
| 5. The workshop: looking at the object under the lamp; what else stands on the shelf | 4 | Tender, a little ashamed |
| 6. The voyage (a map, a line, a talk with the Keeper) | 1 | Wide |
| 7. **The descent** | 15 to 20 | Wonder, then work |
| 8. It stands in its place | 1 | Still |
| 9. Out, with everything armed | 4 | Running, laughing |
| 10. The bill in the train | 1 | Down to earth |

**Four threads that tie A to B**, each to be felt in the first job already:

1. **The photograph** from the archive shows the pedestal *with* the Heart: two stones lie in the lower basket. Whoever took it along knows how B1 has to stand in the end.
2. **The rope** left over from the roof is the rope for the shaft.
3. **The copy** stays in the museum. In the tomb lies *its* counterpart: a sandbag, laid there by the first robbers in the place of the Heart. They had the same idea.
4. **The weight** one tried to cheat in the house is the weight one answers for in the tomb. 14 kg, both times.

---

## 6. What goes wrong, and why that is fun

| What | What follows | Why it is fun |
|---|---|---|
| A guard comes while Wren hangs in the hall | Hang still, or a coin into the foyer | One is helpless and safe at once |
| The bell rings after two minutes | All guards run into the hall. One's own fault | Next time on purpose |
| The Heart is stuck in the dumb waiter between two storeys | It has to be fetched, from above or below | The plan breaks at *one* place and can be mended |
| The chandelier comes down | Everybody awake, but the front door stands open and nobody is there | A catastrophe that opens a door |
| Bram is caught | The others get out with the Heart. Bail 80, or fetch him: the police station is a small house too | An evening that was not planned |
| The rope is 2 m too short | Jump (noise), knot the curtain on, or send somebody back | One curses oneself, not the game |
| Fallen through the painted floor | Bone store, second way | A secret found by clumsiness |
| Water comes too early | Climb! | 40 s are long enough to be afraid, and enough |
| Lamp goes out | One hears: dripping left, wind right | The ear takes over |
| Trapped by one's own traps at the end | Every third cell, slowly | One laughs at oneself |
| Took the wrong Heart | Back into the house, which is on its guard | The best story of the game |

**Principles.** A failure moves the story sideways and not back to a save. Nobody of the crew dies; whoever is out sits at the camp with a blanket and remarks on things. The object can be chipped and never destroyed.

## 7. What to leave out

| Tedious | Instead |
|---|---|
| Climbing by click after click up a wall | One click on the goal; the way with its rests is worked out and shown |
| Waiting for the guard to come round | The preview knows when it is clear: "go when it is free" is an order. Time can be run faster while nobody is in danger |
| Moving three people one by one through an empty corridor | "All follow"; the line on the rope goes by itself |
| Carrying things there and back | A line of people hands things on; what stands at the camp counts as brought |
| Searching each vase | What matters casts a shadow, sounds or glints. Nothing useful in vases |
| Pixel hunting for hidden traps | Signs in the place: scratches, dust, a skeleton that lies in a certain direction |
| Riddles in verse, codes, sliding tiles | Weight, water, air, rope |
| Advice that tells the solution | The hint ladder (3.1) |
| Bags with squares to shuffle | One number: kilograms |
| Falling to one's death | Section 2.0 |
| Ten kinds of currency | Money, trust, heat |
| Walking home through an empty tomb | The way up has a puzzle of its own (B5) or is one click |
| Crawling along ventilation ducts for minutes | Never longer than 6 m, always with a grating to look through |

---

## 8. The smallest playable slice

**"One Heart, two shafts."** 25 to 30 minutes, one job, both halves. It must answer one question: *is it fun to hang on a rope, once over a guard and once over the dark?*

**In it**

| Part | What | Size |
|---|---|---|
| House | The Glass Court, only its middle: cellar, hall, one gallery, attic, roof. Two ways in (drainpipe, coal hole), two guards | 24 × 16 × 26 m |
| Puzzles there | A1, the sleeping scale. And the Silver Rattle one storey higher, which nobody asked for | |
| Between | One table: the Heart under the lamp, the bag (rope by the metre), the Silver Rattle, if somebody brought it along: it weighs 3 kg and takes the place of 10 m of rope and a lamp | One page |
| Tomb | One shaft with B1, one short level with the West Way, the burial chamber, the way out with B5 reduced to b, d and e | 24 × 16 × 20 m |
| End | The page without points, then the bill | One page |

**Not in it:** more than one job, trust, heat, the dealer, caves, water, tying on, wear of the object, a fourth person, buying.

**In four steps, each playable and each with a question**

| | Built | The question | If not |
|---|---|---|---|
| 1 | A bare shaft: rope, grip, section view, plumb line | Can one *read* the depth and plan a climb within 10 s? | Work on the view before anything else |
| 2 | The hall with one guard below | Does one hold one's breath? | Change the sway, the light, the round; not the number of guards |
| 3 | B1 without the tomb around it | Do people find it without the third hint, within 8 minutes? | Fewer weights: Wren, Bram and one stone |
| 4 | Both halves joined, the bag between them | Does anybody say "I should have taken more rope"? Does anybody go back up for the Rattle? | Then the bag is only a form, and the economy needs another start |

**How to measure** (as in the steam game's journal): time to the first rope; longest stretch with nothing new to see or decide (aim: under 60 s, on the rope under 15 s); hints asked for at each step of the ladder; how often the section view is on; metres of rope left over; what people try first at the balance.

---

## 9. What the foundation has, nearly has and lacks

"Has" means on `main` on 2026-12-25; "branch" means `plant/height`, not merged yet.

| Needed | State | Remarks |
|---|---|---|
| Fixed ladders, steep stairs, hatches, gratings, railings | **Branch** | With "too unwieldy for a ladder", a greatest load, and "cannot climb", which is just what loot needs. One waits at the end while somebody comes the other way |
| Leaping over one cell | Has | Not further, not down from a height |
| Falling with depth and landing | Has | Wounds by depth are a rule of the game |
| Lifts, sliding slabs, trapdoors | Has | Movers |
| Noise through floors and round corners | Has | A thin floor counts as 10 m |
| Plates that weigh, pedestals, darts, boulder, sand | Has | Traps |
| Throwing coins and stones, things that fall | Has | |
| Water that keeps a level, rises and falls | Has | Puzzle B2 needs two basins that exchange a fixed amount; two sources whose levels a rule moves in opposite directions will do |
| Rooms seen from above in storeys | Has | Cutaway by storey |
| **Guards who seldom look up** | Nearly | Today sight is not limited upwards at all: `Perception.InViewCone`. A setting with "looks up for so many seconds" |
| **Two baskets on one rope** (B1, A2) | Nearly | Movers exist; new is a pair joined together, moved by the difference of its loads |
| **Weight on a mover** | Nearly | Plates weigh; a basket would have to |
| **Resetting traps** (B5) | Nearly | `arm` exists for a trap; new are the verbs of the crew and showing what is live |
| Things of any shape, with places to work at a height | **Branch** | |
| **Crawlways** | Coming | Being written on the branch |
| **Rope as a way**: fixed at a point, so many metres, up and down | New | The most important piece. Perhaps a ladder that a person hangs up and takes down again, with length and anchor; double or single |
| **Climbing bare walls and rock** with resting places | New | Faces marked as climbable, and grip as a stock along the way (the way depends on how much is left, which is dear to search for) |
| **Lowering and pulling a load on a rope**, by one, two or a winch | New | Holding binds a person; a load hangs in the shaft and can be seen |
| **Swinging lamp, moving shadows** that guards notice | New | Could begin as a stimulus when somebody gets on or off |
| **Section view**, upright cut through the building | New | Without it all of this cannot be read. I would build it first |
| **Plumb line** with metres | New | Small |
| **Two people carry one thing** | New | Not needed in the slice |
| **Tying on**, being held in a fall | New | After the slice |
| **Draught through a cave** (B4) | New | May be a mere rule of the level with three sounds; no air needs to be simulated |
| **Several levels in a row with a purse, a bag and time in weeks** | New | A small thing of its own between the scenes |

**Proposed order:** section view and plumb line; rope as a way; loads on a rope; guards who seldom look up; the joined baskets; then the bag between the halves. The first two alone give step 1 of the slice.

**Two warnings**

- Levels are at most 32 cells high. The Glass Court takes 29, the Drowned Stair about 30. Deeper places need two maps, joined at a ledge.
- Climbing in turns: a climb that takes longer than one turn leaves somebody hanging on the wall at its end. I would allow it, and say so in the preview. It gives the best pictures.

---

## 10. Decided, and still open

**Decided**

- **Nothing is sold.** The story is the return of stolen goods (1.4, 4.3).
- **One crew does both halves,** the heist and the return (1.5). The explorers of the present tomb are merged into it.
- **Nobody dies, and nobody slips by chance.** Wounds, capture and being out for this job are the worst (2.0, section 6).
- **The Queen's tomb comes first,** the Drowned Stair second. Much of the tomb exists already; weight is the one idea that the house and the tomb share, so a single object of 14 kg teaches both halves; and the cave needs water that is exchanged between two shafts as well as rope, so two new things at once. The cave is the better picture and should be what one gets to see at the end of the first job.

**Still open**

1. **Turns.** Should the return have single steps as well when things get tight (rising water, a falling slab), or is that only for the guards? I would allow both.
2. **Is the shelf the right temptation?** It stands in the place of selling: the wish to bring home more than one is paid for (4.3).
3. **The Queen's look.** The present tomb looks very much like ancient Egypt. For an invented people I would move it away from that: same weights, other shapes. Is that worth the work?
