# The steam game: design

Working title **Banked Fires** (a banked fire is one kept low through the night). Tiers 0 to 4 of [the survey](steam-1870-1930.md); tier 5 is left out. Status: 2026-12-25. Level 1 can be played (`godot-mono --path Game steam.tscn`), without faults and sound, and with plain models for the customers; bots play it too. Numbers marked **(t)** are targets to be tested, not results.

**In a sentence:** you are the engineer. Somebody pays for what your plant delivers, every success brings an offer of more, more needs better machines, and a machine can be *heard* to be unwell before any gauge shows it.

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
| 1 | 0 | **The wash-house.** Steam for coppers and baths, a shaft for the mangles | Yard with a brick platform for the boiler, two metres high | Firebox, boiler, steam pump, small engine, regulator, exhaust heater | Hissing joint, dry boiler, dry bearing | Little money: relief, growth or thrift? |
| 2 | 1 | **Monday morning.** A weaving mill pays by loom and hour, for *even* speed | Mill of three floors, engine below | Shell boilers (slow, large), chimney, governor and flywheel, belts and ropes | Two fires starve on one chimney, a rope slips, speed sags and cloth is spoiled | Big things must be bought before they earn |
| 3 | 2 | **The waterworks.** The town pays per cubic metre, day and night, a fixed price | River bank, engine house, tower | Condenser and air pump, compound engine, economiser, softener | Air leak eats the vacuum, scale, river rises | Pay is fixed, coal gets dearer: thrift is the only profit |
| 4 | 2 | **The mail steamer.** The post pays for hours saved | Ship of four decks, bunkers, no outside | Surface condenser, triple expansion, two pumps for each duty | The telegraph rings: *full ahead*, *stop*. Salt in the boiler; a machine must be mended while the ship runs | The coal on board is all there is |
| 5 | 3 | **First light.** A theatre, then shops, then streets | Cellar and floors of a town house, streets around it | Fast engines and dynamos, switchboard, batteries, water-tube boiler | Evening peak, brown light, a blown fuse, fumes in the battery room | Machines for two hours stand idle for fourteen: find customers for the day |
| 6 | 3 | **Winter street.** Light *and* warmth for a quarter | Yard, street mains, houses | Back-pressure engine, street main, transformer | Cold snap; a main bursts under the street | The same steam can be sold as light or as warmth |
| 7 | 4 | **Tram town.** The tramway, two rush hours | Turbine hall, canal, coal wharf | Turbine, cooling tower, superheater, chain grate, coal and ash belts | Water slug, jammed grate, warm canal in summer | Wages: ten times the size without ten times the people |
| 8 | 4 | **The exhibition.** All customers of the game for seven days | A large hall, built from nothing | No new machines: everything, freely combined | One unit *will* have to stop. Does the town notice? | Free: the player's masterpiece |

Room for a story: a customer is a load with a day curve and a mood, and nothing says that it lives above ground. The waste heat already has a line on the page of the day. Neither the rules nor the levels depend on it.

**Height and narrowness** are there for what they do, not for looks; what does nothing stays out, for every metre costs somebody's time. What they do is always one of these: the *way* people have to go, what is within *reach*, what has to be *lifted* and what *falls* by itself, and *draught*, which grows with the height of a chimney.

| # | Height | What it does in play | Narrowness |
|---|---|---|---|
| 1 | The boiler stands on a platform, two metres above the yard | Coal comes at the height of the fire door; ash falls over the edge into a pan and is fetched in loads, a few times a day. Steam goes over people's heads, water has to climb | None: this is the level to learn in |
| 2 | Engine and boilers in the cellar, three floors of looms, a flywheel through two of them | The rope drive passes on power upwards, each floor costs some of it; the bearing of the flywheel is oiled from a gallery, not from the floor; the chimney's height decides how many fires it can feed | The pit of the flywheel: one person, and only while it stands |
| 3 | River below, engine house on the bank, tower above | Every metre up to the tower is pressure the pump must give, every metre down to the river makes it harder to draw; when the river rises it reaches the condenser first | The well shaft: a ladder, nothing large can be carried |
| 4 | Four decks: bunkers and stokehold at the bottom, gratings above | Coal falls down, ash has to be hoisted; heat rises, so the upper gratings are hard to work on; cylinder heads are reached from the middle grating only | Everywhere: gangways for one, who meets somebody waits; a bunker empties from the front to the back, and the way grows longer |
| 5 | Cellar and floors of a town house | Coal comes down a chute from the street, ash goes up again; battery fumes gather in the cellar unless something draws them off | The cellar: what is bought must fit through the hatch |
| 6 | Mains under the street | A burst main is under the pavement: one digs or goes through the crawlway; condensate runs back only downhill | The crawlway: one person, no large load |
| 7 | Turbine floor over the condenser cellar, bunkers above the grates | Coal is lifted once by a belt and then falls: bunker, grate, ash belt. A turbine is served from its floor, its condenser from below | Ash tunnel under the grates |
| 8 | The player's own | All of it | – |

Levels 2 to 8 are a plan **(t)**: ladders, gratings, crawlways and work places at a height are being built in `Sim/`.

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

The units agree with the simulation: 1 unit of coal on the grate is 2.5 kg (what people carry and what is paid for is a *scuttle* of 10 such units, 25 kg, 40 to the tonne), 8 units of steam are 1 kg, 1 unit of rotation or power a step is 3 kW (4 hp). Coal costs 20 crowns a tonne, a stoker 6 crowns a day after the first.

| Customer | Wants | When | Price | A full day |
|---|---|---|---|---|
| First copper | 150 kg/h of steam | 06:30–12, 13–18 | 14 crowns a tonne | 22 |
| Second copper | 110 kg/h | the same | 14 | 16 |
| Mangles | 12 hp (125 kg/h in the first engine with its shaft) | 08–18 | 0.20 crowns per hp-hour | 24 |
| Bath-house | 300 kg/h | 14–21 | 16 crowns a tonne | 34 |

One old boiler gives about 340 kg/h, so two coppers are easy and a third customer is too much for it: pressure sinks to about one bar and the mangles get about 80 %, whenever they were signed. **The level is done when any three have been served well for a whole day** (95 % of what they wanted, and signed before they opened). There are three ways, each with 40 crowns at the beginning, and nothing is bought on credit:

| | Costs | Gives |
|---|---|---|
| **Growth:** engine, then a second boiler | 54, 46 | the most money, and the bath-house as well |
| **Thrift:** engine, then a heater that warms the feed water with the engine's exhaust | 54, 33 | a fifth more steam from the same coal, enough for the mangles |
| **Relief:** regulators for fire and pump first | 20 | hands free from the first day; the engine comes a day later |

As played by the bots, who react at a glance every 4 s (`Sim.Tests/SteamTests.cs`):

| Bot | Done after | Purse then | What the last day brought, less coal and wages | Mood of its customers |
|---|---|---|---|---|
| greedy | day 3 | 29 | 54 | 100, 100, 55, 100 |
| thrifty | day 3 | 23 | 38 | 100, 100, 81 |
| cautious | day 4 | 60 | 54 | 100, 100, 60, 95 |
| forgetful: lets the fire go out on day 1 | by day 5 | – | – | – |
| does nothing after day 1 | never | grows by 17 a day | 17 | 100, 100 |

What fills the days: **1** fire, water and the noon break, when both coppers shut, pressure climbs and the old valve blows; the first purchase. **2** a third customer on one boiler; the choice between boiler and heater. **3** the dry bearing; the bath-house and its evening, for those who want more. Whoever has bought relief has an evening peak to prepare for instead.

## 5. Going under, and being helped up

- **Coal and wages may take the purse below zero,** to a limit written on it (level 1: 60). Below zero nothing can be bought, but coal still comes.
- **The first time the limit is passed** the town steps in, once a level: debts paid, and a third of the pay goes to the town until that is settled.
- **The second time,** or by choice at any time: *begin this day again* or *begin the level again*. Every morning is saved by itself.
- **A boiler that bursts** costs the day's rest and the rebuilding "as it was" from the plan, in one click, for half the price if the safety valve was there and in order. It is always preceded by sound, needle, safety valve and creaking: over 100 s in today's sandbox, but only some 15 s where there is no safety valve, which is why that is the first thing the player buys. People run; whoever is caught comes back with an arm in a sling after two days.
- **No level is lost by one mistake.** At the end there are three marks: *served*, *thrifty* (coal for what was sold), *whole* (nothing broke). They open nothing; they are to be proud of.

## 6. The first ten minutes (level 1)

0:00 the fire was kept in overnight and the water is warm; the clock stands at 06:30 and waits · 0:10 coal on, damper open; an old steam pump gives its first beats · about 1:00 open the valve, first coin, the day begins · 2:30 a stoker comes, shovelling is over (the first day is a trial and costs nothing) · 3:30 first offer, a second copper, at once · about 4:00 noon: both coppers shut, pressure climbs, the old valve blows · 5:00 the first purchase, one of two one can pay but not both: the engine, or regulators · 5:30 first fault, by ear: a joint hisses, because the valve was opened fast into a cold pipe · 7:00 the coppers shut: the page of the day, and offers for tomorrow.

Should the fire go out, the pump stands still as well; a filling cock on the town main brings water into a boiler without pressure. It costs half a day, not the level.

Measured in play: first coin under 90 s; first decision under 4 minutes, with two things one can pay and neither better in everything; longest stretch without anything new (30 s here, 60 s later); refused clicks for each piece placed (0.3 at most); from fault to break at least 40 s of real time; no job by hand more than three times; help sent before or after a gauge or caption showed the fault. What no test can say: whether a dry bearing is recognised by ear, and whether one wants another day.

## 7. What is left out

By the survey's part 7: no valve timing, no drains, no oiling by click, no water chemistry, two sorts of coal, warming up in 5 to 20 s, synchronising once by hand and then never again, no rebuilding piece by piece. No child workers, no asbestos: lagging is cork and wool. Nobody dies.

## 8. How it is built

- `Steam/`: the rules (customers, offers, purse, catalogue, day, faults of a level, saving), plain C#, deterministic, no Godot. A bot plays every level through in the tests, once well and once carelessly.
- `Levels/steam-*.level` and `.json`: maps, customers, prices, locks. Balance is data.
- `Game/steam.tscn`, `Game/Steam*.cs`: shows and passes input, on the shared screen kit. The sandbox `plant.tscn` and its saves stay as they are.
- `Sim/` (FOUNDATION) knows loads, readings, vacuum, air, wear; it knows no money. Models, light and materials come from LOOKS, sounds from FOUNDATION.
