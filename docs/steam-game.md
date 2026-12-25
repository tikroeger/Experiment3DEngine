# The steam game: design

Working title **Banked Fires** (a banked fire is one kept low through the night). Tiers 0 to 4 of [the survey](steam-1870-1930.md); tier 5 is left out. Status: first draft, 2026-12-25, before the first playable level. Numbers marked **(t)** are targets to be tested, not results.

**In a sentence:** you are the engineer. Somebody pays for what your plant delivers, every success brings an offer of more, more needs better machines, and a machine can be *heard* to be unwell before any gauge shows it.

## 1. What makes it fun

1. **You choose when it gets harder.** Demand grows because you accept an offer, never behind your back. Greed is the difficulty setting.
2. **The plant is a body you learn to listen to.** Every fault is heard first, then seen on a gauge, then breaks: at least 40 s between the first and the last **(t)**. Faults follow from hours, load or neglect, never from chance.
3. **Dirty work, then relief.** Each job is done by hand first, three times at most. Then a person does it, later a machine. What you were busy with yesterday runs by itself today.
4. **Every tier has another money problem,** so a new tier is a new question and not a larger number (section 3).

## 2. The loop

**A day** runs from 06:00 to 22:00 in 8 minutes (an hour is 30 s); the night is jumped. Pause at any time; one can build while paused.

| When | What happens | What the player decides |
|---|---|---|
| 06:00, first half minute | Fires are brought up, the first customer waits | How many boilers to light, and how early: coal against being late |
| The day | Demand follows each customer's curve; coins drop as it is met; one or two moments of trouble | Fire, valves, who goes short; build for the next peak; go and listen |
| The peak | All want at once | Did I prepare? Whom do I cut off? |
| 22:00, the page of the day | Earned, coal, wages, and a drawing of where the heat went | – |
| Before dawn, time stands still | One or two **offers**, and the maker's **catalogue** | What to accept, what to buy |

**Minute by minute** something new to see, hear or decide comes at least every 60 s **(t)**. If a stretch of the day has nothing, it can be run at double or fourfold speed; the clock drops back by itself when something is heard.

**Listening.** Sounds sit at their machine and grow with the camera's nearness. A fault heard for the first time has no name; whoever finds the spot and sends the right help gets a page in the **logbook** (sound, cause, cure). From then on a caption names that sound when it is near. Wrong help costs time, not the machine. The same captions, with a direction, can be switched on from the start for anyone who does not hear well or plays without sound.

## 3. Levels

Each level is a place of its own with its own purse, about 30 to 50 minutes **(t)**. The firm carries over: the catalogue pages it owns, two or three named people with what they have learned, the logbook. Inside a level the last customer is the goal; one may play on.

| # | Tier | Level, who pays | Map | New equipment | What goes wrong | The money problem |
|---|---|---|---|---|---|---|
| 1 | 0 | **The wash-house.** Steam for coppers and baths, a shaft for the mangles | Yard with a shed and a well, one storey | Firebox, boiler, hand pump, small engine, regulator | Hissing joint, dry boiler, dry bearing | Little money: relief or growth? |
| 2 | 1 | **Monday morning.** A weaving mill pays by loom and hour, for *even* speed | Mill of three floors, engine below | Shell boilers (slow, large), chimney, governor and flywheel, belts and ropes | Two fires starve on one chimney, a rope slips, speed sags and cloth is spoiled | Big things must be bought before they earn |
| 3 | 2 | **The waterworks.** The town pays per cubic metre, day and night, a fixed price | River bank, engine house, tower | Condenser and air pump, compound engine, economiser, softener | Air leak eats the vacuum, scale, river rises | Pay is fixed, coal gets dearer: thrift is the only profit |
| 4 | 2 | **The mail steamer.** The post pays for hours saved | Ship of four decks, bunkers, no outside | Surface condenser, triple expansion, two pumps for each duty | The telegraph rings: *full ahead*, *stop*. Salt in the boiler; a machine must be mended while the ship runs | The coal on board is all there is |
| 5 | 3 | **First light.** A theatre, then shops, then streets | Cellar and floors of a town house, streets around it | Fast engines and dynamos, switchboard, batteries, water-tube boiler | Evening peak, brown light, a blown fuse, fumes in the battery room | Machines for two hours stand idle for fourteen: find customers for the day |
| 6 | 3 | **Winter street.** Light *and* warmth for a quarter | Yard, street mains, houses | Back-pressure engine, street main, transformer | Cold snap; a main bursts under the street | The same steam can be sold as light or as warmth |
| 7 | 4 | **Tram town.** The tramway, two rush hours | Turbine hall, canal, coal wharf | Turbine, cooling tower, superheater, chain grate, coal and ash belts | Water slug, jammed grate, warm canal in summer | Wages: ten times the size without ten times the people |
| 8 | 4 | **The exhibition.** All customers of the game for seven days | A large hall, built from nothing | No new machines: everything, freely combined | One unit *will* have to stop. Does the town notice? | Free: the player's masterpiece |

Room for a story: a customer is a load with a day curve and a mood, and nothing says that it lives above ground. The waste heat already has a line on the page of the day. Neither the rules nor the levels depend on it.

**Order of building:** 1, then 3 or 2 (whichever part of the simulation is ready first), 5, 7, then 4, 6 and 8. Each is played by PLAYTESTER and by a bot before the next begins.

## 4. Money, and what unlocks what

**Demand met → paid at once → better machines → an offer of more → more demand.** Pay is by *amount* times *quality*:

| How well served | Pay | Mood |
|---|---|---|
| 95 % and more of amount, and pressure, speed or voltage as agreed | full | rises; at the top comes the next offer |
| 50 to 95 % | in proportion | falls slowly |
| below 50 % for 20 s | none | a complaint; the third in a day and they stay away until the next morning |

**A catalogue page has exactly one lock,** and it is written on it:

- *Shown by success* ("when the wash-house has been served for a whole day"): the pieces that a new demand cannot do without. Nobody can miss them.
- *Bought as a drawing,* once for the whole firm: the pieces that make life easier or cheaper. This is the player's own way through the game.

A page of the second sort is recommended by the foreman after the trouble it cures has been felt, but can be bought before.

### Level 1 in numbers

The units agree with the simulation: 1 coal is 2.5 kg, 8 steam are 1 kg, 1 unit of rotation or power a step is 3 kW (4 hp). Today's sandbox plant, measured: 28 coal a minute with nothing to drive, 51 at its best load of 49 kW, which is some 1.3 kg per kWh; beyond that its own electric pumps go short and output *falls*, a lesson worth a level. The first engine here is made twice as wasteful, so that every later one is felt.

| Sold | Price | Coal in it |
|---|---|---|
| Steam | 14 crowns a tonne | about 4 |
| Shaft power | 0.20 crowns per hp-hour | about 0.03 |
| Coal costs | 20 crowns a tonne | |

One firebox at full fire makes about 360 kg of steam an hour.

| Customer | Wants | When | A day's pay |
|---|---|---|---|
| Copper 1 | 150 kg/h steam | 06:30–12, 13–18 | 22 |
| Copper 2 | 150 kg/h | the same | 22 |
| Mangles | 12 hp (90 kg/h in the first engine) | 08–18 | 24 |
| Baths | 200 kg/h | 15–21 | 17 |

Worked through with these figures, from 40 crowns, everybody served as far as the boilers reach:

| Day | Customers | Most wanted, kg/h | Pay | Coal | Wages | Bought afterwards | Left |
|---|---|---|---|---|---|---|---|
| 1 | copper 1 | 150 | 22 | 8 | – | safety valve and whistle 10 | 44 |
| 2 | and copper 2 | 300 | 44 | 15 | 6 | engine and shaft 55 | 12 |
| 3 | and mangles | 390: a little short | 63 | 17 | 6 | **either** second boiler 50 **or** pump 20 and regulator 15 | 2 or 17 |
| 4 | and baths, with two boilers | 590 | 85 | 25 | 6 | pump and regulator | 21 |
| 5 | all four, a whole day | 590 | 85 | 25 | 6 | level done | 75 |

So five days, about 40 minutes with the pages between. Day 3 holds the first real decision: *less work or more money.* Whoever takes the baths with one boiler earns 71 instead of 85, and has everybody complaining from three o'clock on. Income grows from level to level by about two to three times **(t)**, prices with it.

## 5. Going under, and being helped up

- **The purse may go below zero** to a limit written on it (level 1: 60). Below it nothing can be bought, but coal still comes.
- **The first time the limit is passed** the town steps in, once a level: debts paid, and a third of the pay goes to the town until that is settled.
- **The second time,** or by choice at any time: *begin this day again* or *begin the level again*. Every morning is saved by itself.
- **A boiler that bursts** costs the day's rest and the rebuilding "as it was" from the plan, in one click, for half the price if the safety valve was there and in order. It is always preceded by sound, needle, safety valve and creaking: over 100 s in today's sandbox, but only some 15 s where there is no safety valve, which is why that is the first thing the player buys. People run; whoever is caught comes back with an arm in a sling after two days.
- **No level is lost by one mistake.** At the end there are three marks: *served*, *thrifty* (coal for what was sold), *whole* (nothing broke). They open nothing; they are to be proud of.

## 6. The first ten minutes (level 1)

0:00 cold boiler house, everything for the first steam already stands · 0:40 coal and a match by hand, the fire takes · 1:15 open the valve, first coin · 2:00 the water glass sinks, the hand pump · 3:00 a stoker comes, shovelling is over (the first day is a trial and costs nothing) · 3:30 first offer · 5:00 first thing built: safety valve and whistle, 10 crowns · 7:00 first fault, by ear: a pipe joint hisses, louder as one comes nearer · 8:00 the page of the day · 9:00 two offers for tomorrow.

Measured in play: first coin under 90 s, first decision of one's own under 4 minutes, longest stretch without anything new, and whether the tester wants another day.

## 7. What is left out

By the survey's part 7: no valve timing, no drains, no oiling by click, no water chemistry, two sorts of coal, warming up in 5 to 20 s, synchronising once by hand and then never again, no rebuilding piece by piece. No child workers, no asbestos: lagging is cork and wool. Nobody dies.

## 8. How it is built

- `Steam/`: the rules (customers, offers, purse, catalogue, day, faults of a level, saving), plain C#, deterministic, no Godot. A bot plays every level through in the tests, once well and once carelessly.
- `Levels/steam-*.level` and `.json`: maps, customers, prices, locks. Balance is data.
- `Game/steam.tscn`, `Game/Steam*.cs`: shows and passes input, on the shared screen kit. The sandbox `plant.tscn` and its saves stay as they are.
- `Sim/` (FOUNDATION) knows loads, readings, vacuum, air, wear; it knows no money. Models, light and materials come from LOOKS, sounds from FOUNDATION.
