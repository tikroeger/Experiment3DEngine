# Level 2, "Monday morning": plan

Status: 2026-12-25. PLAYTESTER has said yes to level 1, and three trials have been measured, all of them programs and not yet played by anybody. The moment at the throttle does not carry a level, nor does the throttle as a post; choosing among the mill's offers comes closest, but missed its bar too. **The question is now "where does it stand?"** (PLAYTESTER's proposal, "The trial of two places"); the house is not built until they have said yes to it. Where the text below still speaks of posts, it is the older plan. Every number is a first guess until it is measured **(t)**. The frame is in [steam-game.md](steam-game.md).

**In a sentence:** a weaving mill pays only while its shafts turn *evenly*, and that needs somebody at the throttle; but the same people are needed at the fire below and at the bearing above. *Who stands where?*

## What the first trial said

An engine, a shaft, four loads that come on 15 s apart and stop together, steam without end; "people" made of a few lines of program. Seconds outside 285 to 315 turns, out of 142, two sizes of load:

| At the throttle | Light wheel (2,000) | Wheel of the slide engine (6,000) | Heavy wheel (20,000) |
|---|---|---|---|
| looks every second, does not hear the bell | 1 to 15 | 0 | 0 |
| looks every second, acts at the bell or 1 s before | 0 to 6 | 0 | 0 |
| looks every second, acts 3 s too early | 2 to 17 | 0 | 0 |
| looks only every 5 s | 111 to 118 | 78 to 121 | 41 to 124 |
| nobody, governor with band 30 | 110 to 125 (never outside 10 %) | 110 to 124 (never outside 10 %) | 121 to 124 (never outside 10 %) |
| nobody, governor with band 10 | 0 to 4 | 0 | 0 |

1. **Looking ahead does not pay.** PLAYTESTER was right: the wheel is so slow that whoever watches needs no bell. The condition set for this trial is not met, so the game of the right moment is dropped.
2. **Being there pays, and much.** A throttle that nobody holds does not keep a speed at all: a load takes the same power at any speed, so a shaft that is a little slow gets slower still, and stands in the end. That is the level: the throttle is a **post**.
3. **The two governors are honest goods.** The plain one is good enough for a mill that forgives 10 %, not for one that forgives 5. That is the way to ask for more later in the level.
4. **At noon** the engine races to 329 turns at most, 10 % too fast, for that is where its steam no longer pushes. Shutting the throttle 1 to 3 s early mostly keeps it under 315. A small moment, not a danger.

Not known yet: how it feels to a person, and what a boiler does that can run short.

## What the second trial said: the post

Two people, ten seconds of walking between fire, throttle and bearing, a boiler that runs short when the fire goes out, three mornings with different loads. All plans with up to two trips to the bearing (every 10 s, either person) were tried. Percent of the full pay, sum of three days, for five sets of numbers:

| | from | to |
|---|---|---|
| nobody ever leaves their place | 141 | 179 |
| runs when the bearing is heard | 172 | 282 |
| one routine for all days (the best, found afterwards) | 175 | 285 |
| the best plan for each day | 179 | 286 |

**Not passed.** Planning beats running after trouble by 1 to 6 %, and a fixed routine is as good as planning. In the best routine the stoker always goes and whoever holds the throttle never moves: so that post is no decision, and a governor frees nobody who is wanted elsewhere.

## What the third trial said: the mill's offers

The same works, the stoker oils when it chirps. Each evening six offers for the next day (hours, weight, pay for a unit of work); a promise not kept for nine tenths of its time earns nothing and costs a fine of 30 %. Twelve days made by a seed, all 64 choices of each played. The bar, set beforehand: the best choice beats the best simple rule by 10 %, the rule being picked afterwards out of 378 ("best paid first, up to so much at once and so much in all").

| Fire, boiler, band, governor | takes everything | best rule | best choice | better than the rule by |
|---|---|---|---|---|
| strong, small, 5 %, none | 13,612 | 40,391 | 44,780 | 10.9 % |
| strong, small, 10 %, plain | 15,309 | 43,490 | 46,868 | 7.8 % |
| weak, larger, 10 %, none | 6,480 | 42,927 | 45,829 | 6.8 % |
| weak, larger, 10 %, plain | 3,318 | 40,075 | 43,994 | 9.8 % |

**Passed in one of four, so not passed.** But two things are worth keeping: greed is punished hard (whoever takes everything gets 7 to 33 % of the best), and the best choice takes four, five or six offers depending on the day. The plain governor earns nothing by itself (last two rows: 4 % less than somebody at the throttle); it can only be worth its price by saving a wage.

Not tried: what a player cannot know when choosing, machines bought in between, and whether any of it is fun.

## The trial of two places

PLAYTESTER, after the two trials: programs find what is broken or always right; what is fun is found by a person in ten minutes. (The yard itself would fail the bar of 10 %.) Offers: two or three and not six, with a weight that is not certain, one more at midday, and to be given back before they start for a small price. And the new question is *where a machine stands*, for nobody decides that in the yard.

`Levels/steam-places.json`, started with `steam.tscn -- --level=places`, on the yard's map. Its saves are its own.

| | On the platform | Down in the yard |
|---|---|---|
| Second boiler | 46 crowns; beside the coal and the first one, same pump; all steam through the old main valve | 87 crowns; pump and valve of its own, so there is steam while the main valve is shut; every bucket goes down the stairs |
| New engine | 82 crowns; steam straight from the boiler, whoever stokes can oil it; a long shaft | 79 crowns; beside the line shaft; steam through the main valve, bearing down in the yard |

The platform has room for only one of the two. Bots, seven days, all four customers signed, without Emil:

| Layout | Goal on day | Crowns after day 7 | Time under 1.5 bar |
|---|---|---|---|
| boiler up, engine down | 3 | 316 | 4 % |
| engine down, then boiler up | 4 | 316 | 10 % |
| boiler down, engine up | 4 | 202 | 8 % |
| engine up, then boiler down | 4 | 211 | 9 % |
| both down | 4 | 210 | 9 % |
| engine up, no boiler | 3 | 341 | 15 % |
| engine down, no boiler | 6 | 328 | 43 % |

Every layout wins. **Known weakness:** the boiler in the yard is dearer and earns less than the one on the platform in every one of them; no bot has a day on which it pays that the main valve can be shut. Not tuned away before somebody has played it.

PLAYTESTER's conditions, set beforehand: both places can win, but with different trouble; on day 3 one wants something to stand elsewhere and can say why; no place is right for everybody.

**What is new against the yard.** There the question was *how much*; here it is *how steady*. A thread breaks when the speed jumps, upwards as well as downwards. So a full boiler is not enough, and too much steam is a mistake too.

## The customer

One mill, four floors, each with its own shaft through the wall and its own card. A floor is signed like a customer in the yard, but all belong to one owner.

- **Pay:** by the hour, not by the amount: full while the speed stays in a band about 200 turns, nothing outside it, and a *broken thread* (a fixed fine) for each time it leaves the band. The card shows a strip of the last minutes with the band in it.
- **The day:** floors start at 06:30, 07:00, 07:30 and 08:00, and each throws its whole load on at once; all stop at noon together. Noon is the hard moment: the load falls away and the engine wants to race.
- **The throttle is a post.** Somebody sent there stays and holds the speed until sent away. The player does not turn the wheel: the player decides whose hands are at it. While the post is empty, the speed drifts.
- **No two mornings are alike:** which floor starts when, and how heavy its work is, stands on the mill's slip for the day (written into the level, not chance). It is read in the evening, when there is time to think about who stands where.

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
2. **Governor, in two qualities.** It frees whoever stood at the post, but its speed sags under load. The *plain* one keeps the engine from racing and sags too far for the mill when the third and fourth floor come on: there somebody has to stand at the post again. The *fine* one stays in the band at any load, and is dear. Neither helps an engine that is too small, or a boiler that is empty.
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

1. *Done:* one engine and four loads, see above.
2. *Done:* the post, and the mill's offers, as programs, see above. Neither passed.
3. PLAYTESTER plays the trial of two places for ten minutes, see above.
4. Only then the house, in grey boxes, and counting of trips: how many are a decision?
5. Then LOOKS, sounds, words.

## What is there and what is missing

| Needed | State |
|---|---|
| Lancashire boiler, flue, chimneys with a shared damper, heavy flywheels, belts that slip, tachometer and regulator | in `Sim/` |
| Ladders, steep stairs, gratings, large engine with a bearing on a gallery | in `Sim/`, shown in `Levels/storeys.level` |
| Belt from storey to storey (4 m) | being added by FOUNDATION as `storey_belt`; it goes through a floor, so the map leaves a hole for the eye |
| Hoists in level files | written by FOUNDATION, waiting for review |
| Pay by the band, broken threads, the post, the mill's slip, the strip on the card | to be built in `Steam/` |
| More than one level: choosing one, what the firm carries over | to be built in `Steam/` and `Game/` |

## Open questions

- Does the whole mill count as one mood or as four? One is simpler; four let the player give up a floor.
- Is a fine for a broken thread fair in the first minutes? Perhaps the first floor forgives until the governor can be bought.
- How does one see the cellar and the upper floor at once? The yard fits one picture; this house may need a cut through the storeys.
