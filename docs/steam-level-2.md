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
2. **Governor.** Holds the speed by itself, sags a little under load. It takes over the job done by hand. It opens the throttle when pressure is low, too, and so empties a weak boiler faster.
3. **Second boiler.** More steam, but both fires hang on one chimney.
4. **Taller chimney.** Feeds both fires; the dearest thing in the level, and earns nothing by itself.
5. **Hoist,** when level files can have one. Without it the level has to work with stairs.

**The money problem:** big things must be bought before they earn. The third floor cannot be carried without 3 *and* 4, so there is an evening on which one is in debt on purpose.

## What goes wrong

| Fault | Heard | Then | Cure |
|---|---|---|---|
| Two fires starve on one chimney | the fire's roar gets dull | both needles sink though both dampers are open | shut one damper a little: less is more. Later the tall chimney |
| A belt slips | a squeal at each start of a floor | that floor runs slow, the others do not | dress or tighten it, up on the gallery, while it stands |
| Dry bearing | the chirp, known from the yard | as in the yard, but two storeys up | oil |

Two are new, one is an old friend in a worse place. Nothing here comes by chance.

## Try the idea before the house is built

*Is keeping a speed even any fun?* The whole level hangs on that, and it can be found out in the yard's own rules without a map, a model or a sound:

1. A test level on flat ground: one boiler, one engine, four loads that come on in steps, pay by the band. Bots first: one that never touches the throttle, one that reacts, one that looks ahead. **It goes on only if looking ahead earns clearly more than reacting.**
2. PLAYTESTER plays ten minutes of it, with throttle by hand and then with the governor. **It goes on only if both are wanted:** if the governor makes the level run by itself, the hand was the game, and the governor has to cost something in use.
3. Only then the house, in grey boxes, and counting of trips: how many are a decision?
4. Then LOOKS, sounds, words.

## What is there and what is missing

| Needed | State |
|---|---|
| Lancashire boiler, flue, chimneys with a shared damper, heavy flywheels, belts that slip, tachometer and regulator | in `Sim/` |
| Ladders, steep stairs, gratings, large engine with a bearing on a gallery | in `Sim/`, shown in `Levels/storeys.level` |
| Hoists in level files | written by FOUNDATION, waiting for review |
| Pay by the band, broken threads, the bell, the strip on the card | to be built in `Steam/` |
| More than one level: choosing one, what the firm carries over | to be built in `Steam/` and `Game/` |

## Open questions

- Does the whole mill count as one mood or as four? One is simpler; four let the player give up a floor.
- Is a fine for a broken thread fair in the first minutes? Perhaps the first floor forgives until the governor can be bought.
- How does one see the cellar and the upper floor at once? The yard fits one picture; this house may need a cut through the storeys.
