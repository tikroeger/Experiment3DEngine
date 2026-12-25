# The steam game: design

Working title **Banked Fires** (a banked fire is one kept low through the night). Tiers 0 to 4 of [the survey](steam-1870-1930.md); tier 5 is left out. Status: 2026-12-25. Level 1 can be played (`godot-mono --path Game steam.tscn`), with two faults to be heard, sound and captions; bots play it too. Numbers marked **(t)** are targets to be tested, not results.

**In a sentence:** you are the engineer. Somebody pays for what your plant delivers, every success brings an offer of more, more needs better machines, and a machine can be *heard* to be unwell before any gauge shows it.

**What is sold is energy, and nothing else** (Till, 2026-12-25): first the turning of a shaft that goes out through the wall, later current on a line. Steam and hot water are never sold, they are only the way to it. No machine that *uses* the power stands in any level: a customer is a name on a card with a demand, hours, a price and a mood, and at the wall there is a place where the power goes out.

## 1. What makes it fun

1. **You choose when it gets harder.** Demand grows because you accept an offer, never behind your back. Greed is the difficulty setting.
2. **The plant is a body you learn to listen to.** Every fault is heard first, then seen on a gauge, then breaks: at least 40 s between the first and the last **(t)**. One exception, on purpose: a boiler without a safety valve (section 5). Faults follow from hours, load or neglect, never from chance.
3. **Dirty work, then relief.** Each job is done by hand first, three times at most. Then a person does it, later a machine. What you were busy with yesterday runs by itself today.
4. **Every tier has another money problem,** so a new tier is a new question and not a larger number (section 3).

## 2. The loop

**A day** begins at 06:00 and ends when the last customer shuts, 6 to 8 minutes (an hour is 30 s); the night is jumped. Pause at any time; one can build while paused. An offer may also come in the middle of the day, and one can accept and buy at any hour; before dawn is only the quiet moment for it.

| When | What happens | What the player decides |
|---|---|---|
| 06:00, first half minute | Fires are brought up, the first customer waits | How many boilers to light, and how early: coal against being late |
| The day | Demand follows each customer's curve; coins drop as it is met; one or two moments of trouble | Fire, valves, who goes short; build for the next peak; go and listen |
| The peak | All want at once | Did I prepare? Whom do I cut off? |
| When all have shut, the page of the day | Earned, coal, wages, and a drawing of where the heat went | – |
| Before dawn, time stands still | The **offers** that are open, and the maker's **catalogue** | What to accept, what to buy |

**Minute by minute** something new to see, hear or decide comes at least every 60 s **(t)**. If a stretch of the day has nothing, it can be run at double or fourfold speed. The clock drops back to normal by itself for anything new: a customer opens or shuts, an offer comes, coal runs low, a fault begins. (Only for faults, it would give them away.)

**Listening.** Sounds sit at their machine and grow with the camera's nearness. A fault heard for the first time has no name; whoever finds the spot and sends the right help gets a page in the **logbook** (sound, cause, cure). From then on a caption names that sound when it is near. Wrong help costs time, not the machine. The same captions, with a direction, can be switched on from the start for anyone who does not hear well or plays without sound.

## 3. Levels

Each level is a place of its own with its own purse, about 30 to 50 minutes **(t)**. The firm carries over: the catalogue pages it owns, two or three named people with what they have learned, the logbook. Inside a level the last customer is the goal; one may play on.

| # | Tier | Level, who pays | Map | New equipment | What goes wrong | The money problem |
|---|---|---|---|---|---|---|
| 1 | 0 | **The yard.** Four neighbours buy turning from a line shaft through the wall | Yard with a brick platform for the boiler, two metres high | Firebox, boiler, steam pump, old and new engine, regulator, exhaust heater | Hissing joint, dry boiler, dry bearing | Little money: relief, growth or thrift? |
| 2 | 1 | **Monday morning.** A weaving mill pays for turning by the hour, and only for *even* speed; each floor has its own shaft through the wall | Engine house of three storeys beside the mill | Shell boilers (slow, large), chimney, governor and flywheel, belts and ropes | Two fires starve on one chimney, a rope slips, speed sags and is not paid | Big things must be bought before they earn |
| 3 | 2 | **The waterworks.** The town pays a fixed price for the turning of its pumps, day and night | River bank, engine house on it | Condenser and air pump, compound engine, economiser, softener | Air leak eats the vacuum, scale, river rises | Pay is fixed, coal gets dearer: thrift is the only profit |
| 4 | 2 | **The mail steamer.** The post pays for the turning of the propeller shaft, which goes out through the stern | Ship of four decks, bunkers, no outside | Surface condenser, triple expansion, two pumps for each duty | The telegraph rings: *full ahead*, *stop*. Salt in the boiler; a machine must be mended while the ship runs | The coal on board is all there is |
| 5 | 3 | **First light.** The first line goes out of the house: a theatre, then shops, then streets | Cellar and floors of a town house | Fast engines and dynamos, switchboard, batteries, water-tube boiler | Evening peak, low voltage, a blown fuse, fumes in the battery room | Machines for two hours stand idle for fourteen: find customers for the day |
| 6 | 3 | **Two lines.** A works that buys turning by day and a quarter that buys current by night | Yard with two engine houses, a tunnel between them | Superheater, transformer, a clutch between shaft and dynamo | Cold snap; a steam pipe bursts in the tunnel | The same steam can be sold as turning or as current |
| 7 | 4 | **Tram town.** Current for the tramway, two rush hours | Turbine hall, canal, coal wharf | Turbine, cooling tower, superheater, chain grate, coal and ash belts | Water slug, jammed grate, warm canal in summer | Wages: ten times the size without ten times the people |
| 8 | 4 | **The exhibition.** All customers of the game for seven days | A large hall, built from nothing | No new machines: everything, freely combined | One unit *will* have to stop. Does the town notice? | Free: the player's masterpiece |

Room for a story: a customer is a load with a day curve and a mood, and nothing says that it lives above ground. The waste heat already has a line on the page of the day. Neither the rules nor the levels depend on it.

**Height and narrowness** are there for what they do, not for looks; what does nothing stays out, for every metre costs somebody's time. What they do is always one of these: the *way* people have to go, what is within *reach*, what has to be *lifted* and what *falls* by itself, and *draught*, which grows with the height of a chimney.

| # | Height | What it does in play | Narrowness |
|---|---|---|---|
| 1 | The boiler stands on a platform, two metres above the yard with the engines and the line shaft | Coal comes at the height of the fire door; ash falls over the edge into a pan and is fetched in loads, a few times a day. Fire, main valve and joint are up, engine, bearing and ash are down: whoever is alone runs the stairs, and the needle falls until they are back. So each trip is a decision: now, or after the rush? Steam goes over people's heads, water has to climb | None: this is the level to learn in |
| 2 | Boilers in the cellar, the engine above, a flywheel through two storeys, a shaft out of every floor | The rope drive passes on power upwards, each floor costs some of it; the bearing of the flywheel is oiled from a gallery, not from the floor; the chimney's height decides how many fires it can feed | The pit of the flywheel: one person, and only while it stands |
| 3 | River below, engine house on the bank | Every metre down to the river makes the cooling water harder to draw; when the river rises it reaches the condenser first | The well shaft: a ladder, nothing large can be carried |
| 4 | Four decks: bunkers and stokehold at the bottom, gratings above | Coal falls down, ash has to be hoisted; heat rises, so the upper gratings are hard to work on; cylinder heads are reached from the middle grating only | Everywhere: gangways for one, who meets somebody waits; a bunker empties from the front to the back, and the way grows longer |
| 5 | Cellar and floors of a town house | Coal comes down a chute from the street, ash goes up again; battery fumes gather in the cellar unless something draws them off | The cellar: what is bought must fit through the hatch |
| 6 | A tunnel for the steam pipe under the yard | A burst pipe is under the ground: one shuts it off at both ends and goes in; condensate runs back only downhill | The tunnel: one person, no large load |
| 7 | Turbine floor over the condenser cellar, bunkers above the grates | Coal is lifted once by a belt and then falls: bunker, grate, ash belt. A turbine is served from its floor, its condenser from below | Ash tunnel under the grates |
| 8 | The player's own | All of it | – |

**Only levels 1 and 2 are built.** Till, 2026-12-25: "Lets stop with level 1 and 2, and playtest those already." Levels 3 to 8 are not being built or planned any further for now; what stands here about them is an idea **(t)**. Ladders, steep stairs, gratings, hatches, crawlways and work places at a height can be used (`Levels/storeys.level` shows how); hoists are still to come. One may carry 10 kg on a ladder, 20 on steep stairs, 5 crawling, and a scuttle is 25 kg. So from level 2 on **the short way is for people and tools, the long one for coal, and a hoist joins the two**: where to put it is a choice with a price.

**Order of building:** 1, then 2 ([steam-level-2.md](steam-level-2.md)); then nothing until Till says so. (The idea was 3, 5, 7, then 4, 6 and 8.)

## 4. Money, and what unlocks what

**Demand met → paid at once → better machines → an offer of more → more demand.** Pay is by *amount* times *quality*:

| How well served | Pay | Mood |
|---|---|---|
| 95 % and more of amount, and pressure, speed or voltage as agreed | full | rises; at the top comes the next offer |
| 50 to 95 % | in proportion | falls slowly |
| below 50 % for 20 s | none | a complaint; the third in a day and they stay away until the next morning |

**A catalogue page has exactly one lock,** and it is written on it:

- *Shown by success* ("when the joinery has been served for five minutes"): the pieces that a new demand cannot do without. Nobody can miss them.
- *Bought as a drawing,* once for the whole firm: the pieces that make life easier or cheaper. This is the player's own way through the game.

A page of the second sort is recommended by the foreman after the trouble it cures has been felt, but can be bought before.

### Level 1 in numbers

The units agree with the simulation: 1 unit of coal on the grate is 2.5 kg (what people carry and what is paid for is a *scuttle* of 10 such units, 25 kg, 40 to the tonne), 8 units of steam are 1 kg, 1 unit of rotation or power a step is 3 kW (4 hp). Coal costs 20 crowns a tonne, a stoker 6 crowns a day after the first.

| Customer | Wants | When | Price for a hp-hour | A full day |
|---|---|---|---|---|
| Joinery, there from the start | 16 hp | 06:30–12, 13–18 | 0.13 crowns | 22 |
| Weaving shed | 16 hp | 06:30–12, 13–17 | 0.13 | 20 |
| Printing-house | 16 hp | 08–18 | 0.17 | 27 |
| Fairground | 24 hp | 14–21 | 0.16 | 27 |

All of them take their power from one line shaft along the wall and need 150 turns a minute, 200 for all they want. One fire boils about 10 units of steam a step, and the old engine makes as much power of it: 40 hp, enough for two and not quite for three, who get some 88 %. **The level is done when all four have been served well for a whole day** (95 % of what they wanted, and signed before they opened). There are three ways, each with 40 crowns at the beginning, and nothing is bought on credit. The rent is 4 crowns a day.

| | Costs | Gives |
|---|---|---|
| **Thrift:** a heater that warms the feed water with the old engine's exhaust | 33 | a fifth more steam from the same coal, enough for three |
| **Growth:** a second boiler, a new engine | 46, 79 | twice the steam; two thirds more power from the same steam. Both together carry all four |
| **Relief:** regulators for fire and pump | 20 | hands free from the first day; the rest comes later |

**Two faults,** both from the sandbox's rules and never by chance. *The joint behind the main valve* is strained if the valve is opened all at once into a cold pipe; it hisses, costs a little more steam every hour, and can only be tightened with the valve shut and the pipe empty, so at noon. Tightening takes some twenty seconds when it is first heard, and a minute if it is left until it is bad (5 s for each 60 of 1000); who is called away in the middle keeps what is done. Whoever opens it a quarter first never has it. *The bearing* of the old engine runs dry after some hours of work, chirps, then smokes and seizes; it is oiled while it turns, and after the second time Ada does it by herself when it is quiet; at a busy hour she has to be told. A fault is taught when it is first heard, with sound and card together. From then on the sound comes first, time slows down, and only 18 s later is it spoken of: whoever has learned to listen is ahead. The caption waits as well. *Wish:* a switch for captions at once, for whoever cannot hear.

**Ada is one person.** As long as the player is alone, a click sets a valve at once. From the moment there is a stoker, every valve and every repair is an *errand*: somebody walks there, one after the other, up or down the stair, and nobody stokes meanwhile. The fire is kept small on purpose (two buckets when one is left), so that her absence shows on the needle: oiling the bearing takes 8 s and costs about one bar of two (`WhileAdaIsDownInTheYardNobodyStokesAndTheNeedleShowsIt`). Regulators set their valves without her, which is what they are bought for; a second hand, Emil, costs 6 crowns a day from day 2 on. He has the yard (engines, bearings, ash) and Ada keeps the platform (fire, main valve, joint, pump), so what is up and what is down still matters with two. In the bots' games she goes down the stair three to seven times a day.

**Next edition of the map** (it ends the saves of edition 5, so all of it goes in at once, after PLAYTESTER's next round):

- The steam columns of the old engine (12,1..4,7) and of the chalked new engine go to the far side, so that both engines can be seen; red and dark pipes stay a cell apart at the platform's corner.
- The cells of the lamp posts stay free, also for what the player builds: 2,3,3 on the platform; 3,1,13, 18,1,13 and 18,1,9 in the yard.
- Greed pays only by rushes: about 12 crowns a day more than thrift with three of them, nothing with one. Is that enough for the risk? PLAYTESTER is asked.
- Open: the line shaft at three metres on the wall, with people walking beneath it. It needs a way up for the turning (a belt is one more machine in a first level) and a reason in play, not only a look: PLAYTESTER is asked.

**Rushes.** Once or twice a day somebody asks for half as much again for an hour or so, for double pay, an hour before. A promise kept lifts the mood, a promise broken costs twice that; a no costs nothing. The page of the day counts only what was agreed at first.

As played by the bots, who react at a glance every 4 s (`Sim.Tests/SteamTests.cs`):

| Bot | Done after | Purse then | By how much the purse grew on that day | Mood of its customers after six days |
|---|---|---|---|---|
| greedy | day 3 | 22 | −20 (it bought) | 100, 100, 100, 100 |
| thrifty | day 3 | 60 | 70 | 100, 98, 100, 100 |
| cautious | day 3 | 29 | −2 (it bought) | 100, 100, 100, 100 |
| thrifty, but engine and boiler first, no heater | day 4 | 87 | 64 | 100, 100, 100, 100 |
| forgetful: lets the fire go out on day 1 | day 5 | 172 | 69 | 100, 98, 100, 100 |
| thrifty, but only heater and regulators | never | 261 after six days | 47 | 85, 83, 85, 0 |
| thrifty, but buys nothing | never | 190 after six days | 26 | 4, 0, 4 |
| does nothing after day 1 | never | 16 after six days | −15 | 0, 0 |

What fills the days: **1** fire, water, the first turn of the shaft; a hiss; the noon break, when both shut and pressure climbs; the first purchase; a rush; the first chirp. **2** the printers and two rushes; boiler or engine? **3** the fairground and its evening: all four at once.

## 5. Going under, and being helped up

- **Coal and wages may take the purse below zero,** to a limit written on it (level 1: 60). Below zero nothing can be bought, but coal still comes.
- **The first time the limit is passed** the town steps in, once a level: debts paid, and a third of the pay goes to the town until that is settled.
- **The second time,** or by choice at any time: *begin this day again* or *begin the level again*. Every morning is saved by itself.
- **A boiler that bursts** costs the day's rest and the rebuilding "as it was" from the plan, in one click, for half the price if the safety valve was there and in order. It is always preceded by sound, needle, safety valve and creaking: over 100 s in today's sandbox, but only some 15 s where there is no safety valve, which is why that is the first thing the player buys. People run; whoever is caught comes back with an arm in a sling after two days.
- **No level is lost by one mistake.** At the end there are three marks: *served*, *thrifty* (coal for what was sold), *whole* (nothing broke). They open nothing; they are to be proud of.

## 6. The first ten minutes (level 1)

0:00 the fire was kept in overnight and the water is warm; the clock stands at 06:30 and waits · 0:05 coal on, damper open; an old steam pump gives its first beats · 0:40 open the valve, a quarter first · about 0:50 the shaft turns, first coin, the day begins · 2:00 a stoker comes, shovelling is over (the first day is a trial and costs nothing), and the first purchase, one of two one can pay but not both: heater, or regulators · 2:30 first offer, the weavers · 3:20 a joint hisses, if the valve was opened all at once · 3:30 the printers would like to sign, but there is not power enough · 3:40 noon: both shut, pressure climbs, time for the joint · 4:40 first rush: yes or no? · 5:00 the bearing chirps · 6:40 they shut: the page of the day.

Should the fire go out, the pump stands still as well; a filling cock on the town main brings water into a boiler without pressure. It costs half a day, not the level.

Measured in play: first coin under 90 s; first decision under 4 minutes, with two things one can pay and neither better in everything; longest stretch without anything new (30 s here, 60 s later); refused clicks for each piece placed (0.3 at most); from fault to break at least 40 s of real time; no job by hand more than three times; help sent before or after a gauge or caption showed the fault. What no test can say: whether a dry bearing is recognised by ear, and whether one wants another day.

## 7. What is left out

By the survey's part 7: no valve timing, no drains, no oiling by click, no water chemistry, two sorts of coal, warming up in 5 to 20 s, synchronising once by hand and then never again, no rebuilding piece by piece. No child workers, no asbestos: lagging is cork and wool. Nobody dies.

## 8. How it is built

- `Steam/`: the rules (customers, offers, purse, catalogue, day, faults of a level, saving), plain C#, deterministic, no Godot. A bot plays every level through in the tests, once well and once carelessly.
- `Levels/steam-*.level` and `.json`: maps, customers, prices, locks. Balance is data.
- `Game/steam.tscn`, `Game/Steam*.cs`: shows and passes input, on the shared screen kit. The sandbox `plant.tscn` and its saves stay as they are.
- `Sim/` (FOUNDATION) knows loads, readings, vacuum, air, wear; it knows no money. Models, light and materials come from LOOKS, sounds from FOUNDATION.
