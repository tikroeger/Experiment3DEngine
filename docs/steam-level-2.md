# Level 2, "Monday morning": plan

Status: 2026-12-25, on paper only. Building begins when PLAYTESTER says yes to level 1, for what is found there goes for every level. Every number is a first guess until it is measured **(t)**. The frame is in [steam-game.md](steam-game.md).

**In a sentence:** a weaving mill pays only while its shafts turn *evenly*, and its floors come on one after the other: you are not asked for more power than you have, but never to be surprised.

**What is new against the yard.** There the question was *how much*; here it is *how steady*. A thread breaks when the speed jumps, upwards as well as downwards. So a full boiler is not enough, and too much steam is a mistake too.

## The customer

One mill, four floors, each with its own shaft through the wall and its own card. A floor is signed like a customer in the yard, but all belong to one owner.

- **Pay:** by the hour, not by the amount: full while the speed stays in a band about 200 turns, nothing outside it, and a *broken thread* (a fixed fine) for each time it leaves the band. The card shows a strip of the last minutes with the band in it.
- **The day:** floors start at 06:30, 07:00, 07:30 and 08:00, and each throws its whole load on at once; all stop at noon together. Noon is the hard moment: the load falls away and the engine wants to race.
- **Every start is announced** a quarter of an hour ahead by the mill's bell. The player can meet it by hand, opening the throttle at the right moment. That is the job done by hand first, and the governor is what takes it over.

## The house, and what its height is for

Three storeys of 4 m beside the mill, with a chimney; the player looks from the south.

| Storey | What stands there | What the height does |
|---|---|---|
| Cellar | Two Lancashire boilers, coal, ash, the pit of the flywheel | Coal comes by cart at street level and is fetched down; ash has to go up |
| Ground floor | The engine; its flywheel goes from the pit through the floor above; street and coal cart | The engineer's place: throttle and tachometer |
| Upper floor | Line shafts of the upper two floors, driven by belts; gallery to the bearing | The bearing and the belts are up here, the fire is two storeys below |

**The rule that makes the choices** (it is in the simulation already): 20 kg on steep stairs, 10 on a ladder, 25 in a scuttle. So the steep stairs are for people and tools only, and coal takes the ordinary stairs at the far end of the house, or a hoist.

| Decision | One side | The other side |
|---|---|---|
| Where does the hoist go? | At the coal: ash and coal are quick, the bearing stays far | Through all storeys: it serves everything, but costs a machine's place on each floor |
| Who stands where at 08:00? | At the fire: steam for the last floor | At the throttle: no broken thread |
| Steep stairs by the engine? | Bearing and fire are 10 s closer | They take the place of the second belt |
| Oil the bearing now? | Two storeys up, and the fire is alone | Wait for noon, and hope |

## What there is to buy

1. **Heavier flywheel.** Jumps become small and slow; but it takes minutes to bring up in the morning, and coal to do so.
2. **Governor, in two qualities.** It takes over the throttle, but its speed sags under load. The *plain* one keeps the engine from racing and sags too far for the mill when the third and fourth floor come on: there the hand is still needed. The *fine* one stays in the band at any load, and is dear. Neither helps an engine that is too small, or a boiler that is empty.
   Measured by FOUNDATION (slide engine, set to 300 turns, load 25 / 50 / 75 / 100 %): band 60 gives 274, 262, 251, 242; band 30: 287, 281, 275, 271; band 10: 295, 293, 291, 290. Band 0 hunts, 289 to 317, so nobody may sell that.
3. **Second boiler.** More steam, but all fires hang on one chimney, and the last of them hardly pays for its coal.
4. **Taller chimney.** Lets every fire burn as it should; the dearest thing in the level, and nothing is sold by it directly: it is paid back in coal and in the steam for the last floor.
5. **Hoist,** when level files can have one. Without it the level has to work with stairs.

**The money problem:** big things must be bought before they earn. The third floor cannot be carried without 3 *and* 4, so there is an evening on which one is in debt on purpose.

## What goes wrong

| Fault | Heard | Then | Cure |
|---|---|---|---|
| One fire too many on the chimney | the fires' roar gets dull, and the smoke turns black | coal goes twice as fast as it should, and the needle hardly rises | let the last fire go out, or give it a higher chimney |
| A belt slips | a squeal at each start of a floor | that floor runs slow, the others do not | dress or tighten it, up on the gallery, while it stands |
| Dry bearing | the chirp, known from the yard | as in the yard, but two storeys up | oil |

**What the chimney teaches** (measured by FOUNDATION; the first plan had it wrong, "shut one damper and get more steam", which is not so): a fire beyond what the chimney can draw burns coal for nothing. Four fires at a quarter of the width they need: with the fourth 299 of heat for 1.01 coal a second, without it 294 for 0.85. A sixth of the coal for 2 % of the steam. Shutting dampers saves coal and costs steam; it never brings more, unless the chimney is hopeless. So the question for the player is honest: *burn dear coal today, or pay for the chimney?* To be measured for the level's own two boilers.

Two are new, one is an old friend in a worse place. Nothing here comes by chance.

## Try the idea before the house is built

*Is keeping a speed even any fun?* The whole level hangs on that, and it can be found out in the yard's own rules without a map, a model or a sound:

1. A test level on flat ground: one boiler, one engine, four loads that come on in steps, pay by the band. Bots first: one that never touches the throttle, one that reacts, one that looks ahead. **It goes on only if looking ahead earns clearly more than reacting.**
2. PLAYTESTER plays ten minutes of it, with throttle by hand and then with the governor. **It goes on only if both are wanted:** with the plain governor there must still be something to do at each start, and whoever saves for the fine one must have earned that rest.
3. Only then the house, in grey boxes, and counting of trips: how many are a decision?
4. Then LOOKS, sounds, words.

## What is there and what is missing

| Needed | State |
|---|---|
| Lancashire boiler, flue, chimneys with a shared damper, heavy flywheels, belts that slip, tachometer and regulator | in `Sim/` |
| Ladders, steep stairs, gratings, large engine with a bearing on a gallery | in `Sim/`, shown in `Levels/storeys.level` |
| Belt from storey to storey (4 m) | being added by FOUNDATION as `storey_belt`; it goes through a floor, so the map leaves a hole for the eye |
| Hoists in level files | written by FOUNDATION, waiting for review |
| Pay by the band, broken threads, the bell, the strip on the card | to be built in `Steam/` |
| More than one level: choosing one, what the firm carries over | to be built in `Steam/` and `Game/` |

## Open questions

- With no load at all a shaft stayed near 300 turns with the valve shut, for the 90 s that were looked at. How long does the engine run on when all floors stop at noon? The noon moment hangs on it.
- Does the whole mill count as one mood or as four? One is simpler; four let the player give up a floor.
- Is a fine for a broken thread fair in the first minutes? Perhaps the first floor forgives until the governor can be bought.
- How does one see the cellar and the upper floor at once? The yard fits one picture; this house may need a cut through the storeys.
