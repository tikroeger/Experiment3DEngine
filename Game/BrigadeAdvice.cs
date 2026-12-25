using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Sim;

/// <summary>
/// What somebody who plays for the first time needs to hear next: first the four orders with which every call begins, ticked off as they are
/// given, then one line at a time about the most pressing thing. It only looks and never acts.
/// </summary>
public static class BrigadeAdvice
{
    private static UiColours C => Ui.Colours;
    private static string Small(string text) => $"[font_size={Ui.Small}]{text}[/font_size]";
    private static string Head(string text) => Small(Ui.Tint(C.Accent, $"[b]{text}[/b]")) + "\n";

    /// <summary>
    /// How to have somebody do a thing: "Press 2 for Pell, then click the red hydrant". An order goes to whoever is chosen, so that has to be said
    /// first; if they alone are chosen already it is only "Pell: click the red hydrant".
    /// </summary>
    public static string Tell(Person who, IReadOnlyCollection<int> chosen, string what) =>
        chosen.Count == 1 && chosen.Contains(who.Id) ? $"{who.Name}: {what}" : $"Press {who.Id + 1} for {who.Name}, then {what}";

    /// <summary>
    /// Who could best be told to do something now: with their hands free, whoever is chosen already before the others, then those who have
    /// nothing to do, then in the order given. Null if there is nobody.
    /// </summary>
    private static Person? Free(BrigadeGame game, IReadOnlyCollection<int> chosen, params int[] order) => order.Select(i => game.People[i])
        .Where(p => p.OnFeet && p != game.Holder && p.Carrying < 0 && game.Residents.All(r => r.Leader != p.Id))
        .OrderByDescending(p => chosen.Count == 1 && chosen.Contains(p.Id)).ThenByDescending(Idle).FirstOrDefault();

    private static bool Idle(Person p) => p.Task.Kind == TaskKind.None && p.Way.Count == 0;

    /// <summary>Have the first orders been given? Then they are not shown any more.</summary>
    public static bool FirstDone(BrigadeGame game) => Nozzle(game) && Hydrant(game) && Hatch(game) && Search(game);

    private static bool Asked(BrigadeGame game, TaskKind kind) => game.Crew.Any(c => c.Task.Kind == kind);
    private static bool Nozzle(BrigadeGame game) => game.Holder != null || Asked(game, TaskKind.Nozzle) || game.PutOut > 0;
    private static bool Hydrant(BrigadeGame game) => game.OnHydrant || Asked(game, TaskKind.Hydrant);
    private static bool Hatch(BrigadeGame game) => game.Find("skylight") is not { IsOpen: false } || Asked(game, TaskKind.Hatch);
    private static bool Search(BrigadeGame game) => game.Searched.Count > 0 || Asked(game, TaskKind.Search) || Asked(game, TaskKind.Force) || Asked(game, TaskKind.Take) || game.Residents.Any(r => r.Leader >= 0 && r.Leader < 4);

    /// <summary>The four orders with which every call begins, by the number of who gets them.</summary>
    private static (bool Done, string Text)[] First(BrigadeGame game) => new[]
    {
        (Nozzle(game), "click the brass nozzle behind the engine"),
        (Hydrant(game), "click the red hydrant (the tank is soon empty)"),
        (Hatch(game), "press O: the hatch over the stairs lets the smoke out"),
        (Search(game), "click the house to look inside, put the mouse on a room and press F to search it"),
    };

    /// <summary>The first orders, for the box at the top left: the next one, or with the mouse on it all four.</summary>
    public static string FirstOrders(BrigadeGame game, IReadOnlyCollection<int> chosen, bool stopped, bool all)
    {
        var orders = First(game);
        string shut = $"Leave the door of the burning flat shut ({Burning(game)}) until the hatch is open and the hose is before it.";
        if (all)
            return Head("FIRST ORDERS") + string.Concat(orders.Select((o, i) => (o.Done ? Ui.Tint(C.Good, $"✓ {game.People[i].Name}: {o.Text}") : Ui.Tint(BrigadeProps.CrewColors[i], Tell(game.People[i], chosen, o.Text))) + "\n"))
                + Small(Ui.Tint(C.Warn, shut)) + (stopped ? "\n" + Small(Ui.Tint(C.Dim, "Space lets time run.")) : "");
        int next = Array.FindIndex(orders, o => !o.Done);
        if (next < 0) return Head("NEXT") + "[b]Press Space: time runs again[/b]\n" + Small(Ui.Tint(C.Dim, "All first orders are given."));
        return Head("NEXT") + $"[b]{Tell(game.People[next], chosen, orders[next].Text)}[/b]\n"
            + Small(Ui.Tint(C.Dim, $"{orders.Count(o => o.Done)} of 4 first orders given. Point here for all.")) + "\n" + Small(Ui.Tint(C.Warn, shut));
    }

    /// <summary>What is most pressing, for the box at the top left, and how far the search is.</summary>
    public static string NextBox(BrigadeGame game, string advice)
    {
        string[] parts = (advice.Length > 0 ? advice : "Get everybody out").Split('\n', 2);
        int rooms = game.World.Zones.All.Count(z => z.HasTag("room"));
        return Head("NEXT") + $"[b]{parts[0]}[/b]\n" + (parts.Length > 1 ? parts[1] + "\n" : "")
            + Small(Ui.Tint(C.Dim, $"{game.Residents.Count(r => r.State == PersonState.Safe)} out, {game.Searched.Count} of {rooms} rooms searched"));
    }

    private static string Burning(BrigadeGame game) => string.Join("; ", game.Setup.Burning.Select(b => CallSetup.FlatLabel(b[..b.IndexOf('_')])));

    /// <summary>The door of a burning flat that stands open to the stairs, though it could be shut and nobody with the hose is before it.</summary>
    private static Entity? OpenToTheFire(BrigadeGame game)
    {
        foreach (string room in game.Setup.Burning)
        {
            string flat = room[..room.IndexOf('_')];
            if (game.Find(flat + "_door") is not { IsOpen: true } door || !game.CanShut(door).IsNone) continue;
            if (game.Holder is { } h && Math.Abs(h.Cell.X - door.Cell.X) + Math.Abs(h.Cell.Z - door.Cell.Z) < 8 && Math.Abs(h.Cell.Y - door.Cell.Y) < 2) continue;
            var zone = game.World.Zones[flat];
            foreach (var fire in game.Sim.Fire.Fires) if (!fire.Choked && zone.Contains(fire.Cell)) return door;
        }
        return null;
    }

    /// <summary>The most pressing thing, or "".</summary>
    public static string Next(BrigadeGame game, IReadOnlyCollection<int> chosen)
    {
        if (game.Over) return "";
        if (game.Crew.FirstOrDefault(c => c.State == PersonState.Down && !game.Outside(c.Cell) && !Fetched(game, c)) is { } down)
            return $"{down.Name} is down, {game.PlaceLabel(down.Cell)}!\n" + (Free(game, chosen, 3, 2, 1, 0) is { } carrier
                ? $"{Tell(carrier, chosen, $"click {down.Name}")}: they can still be carried out." : "They can still be carried out by somebody whose hands are free (G puts down).");
        foreach (var p in game.Crew)
            if (p.OnFeet && game.Breath(p) < 40 && game.Mask(p) == 0 && game.DangerAt(p.Cell).Smoke >= 40 && !(p.Way.Count > 0 && game.Outside(p.Way[^1])))
                return $"{p.Name} is running out of breath.\n{Tell(p, chosen, "press L")}: out to the engine. Air comes back there.";
        if (!game.OnHydrant && game.Tank < 20 && !Asked(game, TaskKind.Hydrant) && Free(game, chosen, 1, 3, 2, 0) is { } hand)
            return $"The tank is nearly empty.\n{Tell(hand, chosen, "click the red hydrant in the street")}.";
        if (game.Crew.Any(c => c.OnFeet && game.DangerAt(c.Cell).Creaks)) return "The floor that flickers red is about to fall. Get off it!";
        if (OpenToTheFire(game) is { } open)
            return $"The burning flat stands open to the stairs, {game.DoorPlace(open)}.\n"
                + (Free(game, chosen, 2, 3, 1, 0) is { } near ? $"{Tell(near, chosen, "click its door")}: shut, it holds the smoke back." : "Shut, its door holds the smoke back.");
        if (HotDoor(game) is { } hot)
            return $"Hot door, {game.DoorPlace(hot)}: fire behind it. Shut, it holds for minutes. Open it only with the hose in front.";
        if (game.Residents.FirstOrDefault(r => !r.Out && r.Found && r.Leader < 0 && r.State != PersonState.Carried && !Fetched(game, r)) is { } waits
            && Free(game, chosen, 3, 2) is { } fetcher && Idle(fetcher))
        {
            // Only who is seen can be clicked on; for the others there is the room.
            string how = game.InSight(waits) ? $"click {waits.Name}" : game.RoomAt(waits.Cell) != null ? "put the mouse on that room and press F" : "click there";
            return $"{waits.Name} waits for help, {game.PlaceLabel(waits.Cell)}.\n{Tell(fetcher, chosen, how)}.";
        }
        if (game.StillInside.FirstOrDefault(r => r.OnlySaid && r.SaidAt != null) is { SaidAt: { } said } missing && game.RoomAt(said) != null && !Asked(game, TaskKind.Search)
            && Free(game, chosen, 3, 2) is { } searcher && Idle(searcher))
            return $"{missing.FullName} is said to be still in there, {game.PlaceLabel(said)}.\n{Tell(searcher, chosen, "put the mouse on that room and press F")}.";
        // With nothing left to be done for anybody this comes before how to use the hose; with rooms that nobody has searched after it.
        string end = End(game, chosen);
        if (end.Length > 0 && (game.CanEnd || game.RoomsToSearch == 0)) return end;
        if (game.Holder is { } holder && !game.Spraying && holder.Way.Count == 0)
            return game.Outside(holder.Cell)
                ? $"The hose is wanted inside.\n{Tell(holder, chosen, "click a floor from which flames can be seen (R and V show the storeys), and there right click the flames")}."
                : $"{holder.Name} has the nozzle.\n{Tell(holder, chosen, "right click something that burns")}: the water goes there.";
        return end;
    }

    /// <summary>When nobody is known to be in there any more: how the call is ended, and what is to be gained by staying. Otherwise "".</summary>
    private static string End(BrigadeGame game, IReadOnlyCollection<int> chosen)
    {
        if (game.Seconds < 60 || game.StillInside.Any()) return "";
        if (!game.NobodyMissing)
            return game.CanEnd ? "The crew is outside, but somebody is missing.\nNot everybody the neighbours spoke of was found. Search on (F), or press Enter to end the call and give them up." : "";
        string who = game.Residents.Any(r => r.Found && r.State == PersonState.Dead) ? "Nobody alive is known to be still inside."
            : game.Residents.Any(r => r.State == PersonState.Safe) ? "Everybody you know of is safe." : "You know of nobody who is still inside.";
        return Ending(who, game.RoomsToSearch, all: game.Crew.All(c => !c.OnFeet || chosen.Contains(c.Id)), game.CanEnd);
    }

    /// <summary>The longest advice there can be, for a script to see whether it fits.</summary>
    public static string Longest => Ending("Nobody alive is known to be still inside.", 24, all: false, canEnd: false);

    private static string Ending(string who, int rooms, bool all, bool canEnd)
    {
        string search = rooms == 0 ? "" : $"{(rooms == 1 ? "One room was" : $"{rooms} rooms were")} never searched (F), and neighbours do not know everything.\n";
        string how = canEnd ? "Enter ends the call." : $"To end the call: {(all ? "" : "press 5 for all four, then ")}press L to get out, then Enter.";
        return $"{who}\n{search}{how}\n{Small(Ui.Tint(C.Dim, "Staying at the fire saves more of the house. When it is out the call ends by itself."))}";
    }

    /// <summary>Has somebody been told to fetch them?</summary>
    private static bool Fetched(BrigadeGame game, Person who) => game.Crew.Any(c => c.OnFeet && c.Task.Kind == TaskKind.Take && c.Task.Target == who.Id);

    private static Entity? HotDoor(BrigadeGame game) => game.World.Entities.All.FirstOrDefault(e => game.IsDoor(e) && !e.IsOpen
        && e.Get(BrigadeKeys.Felt).AsText == "hot" && game.Sim.Tick - e.Get(BrigadeKeys.FeltAt).AsNumber < 60 * 12);
}
