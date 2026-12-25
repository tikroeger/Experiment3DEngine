using System;
using System.Linq;
using Brigade;
using Sim;
using static BrigadeHud;

/// <summary>
/// What somebody who plays for the first time needs to hear next: first the four orders with which every call begins, ticked off as they are
/// given, then one line at a time about the most pressing thing. It only looks and never acts.
/// </summary>
public static class BrigadeAdvice
{
    private static string Do(bool done, int who, string text) =>
        $"{(done ? Tint(Good, "done ") : Tint(Gold, "  >   "))} {Tint(done ? Dim : BrigadeProps.CrewColors[who], text)}";

    /// <summary>Have the first orders been given? Then they are not shown any more.</summary>
    public static bool FirstDone(BrigadeGame game) => Nozzle(game) && Hydrant(game) && Hatch(game) && Search(game);

    private static bool Asked(BrigadeGame game, TaskKind kind) => game.Crew.Any(c => c.Task.Kind == kind);
    private static bool Nozzle(BrigadeGame game) => game.Holder != null || Asked(game, TaskKind.Nozzle) || game.PutOut > 0;
    private static bool Hydrant(BrigadeGame game) => game.OnHydrant || Asked(game, TaskKind.Hydrant);
    private static bool Hatch(BrigadeGame game) => game.Find("skylight") is not { IsOpen: false } || Asked(game, TaskKind.Hatch);
    private static bool Search(BrigadeGame game) => game.Searched.Count > 0 || Asked(game, TaskKind.Search) || Asked(game, TaskKind.Force) || Asked(game, TaskKind.Take) || game.Residents.Any(r => r.Leader >= 0 && r.Leader < 4);

    public static string FirstOrders(BrigadeGame game, bool stopped) =>
        Tint(Gold, "FIRST ORDERS") + Tint(Dim, stopped ? "   time stands still" : "") + "\n"
        + Do(Nozzle(game), 0, "1  Jory: click the brass nozzle behind the engine") + "\n"
        + Do(Hydrant(game), 1, "2  Pell: click the red hydrant (the tank is soon empty)") + "\n"
        + Do(Hatch(game), 2, "3  Magda: press O, the hatch over the stairs lets the smoke out") + "\n"
        + Do(Search(game), 3, "4  Finn: click the house to look inside, then a room and F to search it")
        + Tint(Bad, $"\nLeave the door of the burning flat shut ({Burning(game)}) until the hatch is open and the hose is before it.")
        + (stopped ? $"\n{Tint(FirstDone(game) ? Good : Dim, "Space  lets time run")}" : "");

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
    public static string Next(BrigadeGame game)
    {
        if (game.Over) return "";
        if (game.Crew.FirstOrDefault(c => c.State == PersonState.Down) is { } down)
            return $"{down.Name} is down. Choose somebody else and click {down.Name}: they can still be carried out.";
        foreach (var p in game.Crew)
            if (p.OnFeet && game.Breath(p) < 40 && game.Mask(p) == 0 && game.DangerAt(p.Cell).Smoke >= 40)
                return $"{p.Name} is running out of breath. {p.Id + 1}, then L: out to the engine. Air comes back there.";
        if (!game.OnHydrant && game.Tank < 20 && !Asked(game, TaskKind.Hydrant)) return "The tank is nearly empty. Choose somebody and click the red hydrant.";
        if (game.Crew.Any(c => c.OnFeet && game.DangerAt(c.Cell).Creaks)) return "The floor that flickers red is about to fall. Get off it!";
        if (OpenToTheFire(game) is { } open) return $"The burning flat stands open to the stairs, {game.DoorPlace(open)}. Choose somebody and click its door: shut, it holds the smoke back.";
        if (HotDoor(game) is { } hot)
            return $"Hot door, {game.DoorPlace(hot)}: fire behind it. Shut, it holds for minutes. Open it only with the hose in front.";
        if (game.Residents.FirstOrDefault(r => !r.Out && r.Found && r.Leader < 0 && r.State != PersonState.Carried && game.Crew.All(c => c.Task.Kind != TaskKind.Take || c.Task.Target != r.Id)) is { } waits
            && game.Crew.Any(c => c.Id > 1 && c.OnFeet && c.Task.Kind == TaskKind.None && c.Way.Count == 0))
            return $"{waits.Name} waits for help, {game.PlaceLabel(waits.Cell)}. Choose Magda or Finn and click {waits.Name}.";
        if (game.Holder is { } holder && !game.Spraying && holder.Way.Count == 0 && !game.Outside(holder.Cell)) return $"{holder.Name} has the nozzle: a right click on something that burns sends the water there.";
        if (game.Holder is { } waiting && game.Outside(waiting.Cell) && waiting.Way.Count == 0 && !game.Spraying) return $"Send {waiting.Name} up the stairs with the hose, to where flames can be seen, then right click them.";
        if (game.CanEnd && game.Seconds > 60 && game.Residents.All(r => r.Out || !r.Found && !r.Reported)) return "The crew is outside. If you think that everybody is out: Enter ends the call.";
        return "";
    }

    private static Entity? HotDoor(BrigadeGame game) => game.World.Entities.All.FirstOrDefault(e => game.IsDoor(e) && !e.IsOpen
        && e.Get(BrigadeKeys.Felt).AsText == "hot" && game.Sim.Tick - e.Get(BrigadeKeys.FeltAt).AsNumber < 60 * 12);
}
