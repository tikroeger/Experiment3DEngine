using Sim;

namespace Tide;

/// <summary>Doors: they hold the water, until it is too much, and the Drowned, until those have beaten them in.</summary>
public sealed partial class TideGame
{
    /// <summary>How long a door stands more water than it can hold, in world steps.</summary>
    private const int DoorHoldsOn = 80;
    /// <summary>How many blows of the Drowned a door stands, one every <see cref="StrikeEvery"/> seconds.</summary>
    public const int OakStands = 12, GlassStands = 4;
    /// <summary>How many doors are jammed on an evening, and which can be. Never all of a floor.</summary>
    private static readonly (int Jammed, string[] Of)[] MayJam = [(1, ["library_door", "chapel_door", "kitchen_door"]), (2, ["study_door", "nursery_door", "studio_door", "lamp_door"])];

    private void SetUpDoors()
    {
        foreach (string door in new[] { TideDefs.Door, TideDefs.GlassDoor })
        {
            Sim.Verbs.SetTerms(door, VerbNames.Open, new VerbTerms
            {
                Label = (_, u) => $"Open the {Label(u.Target)}",
                Note = (_, u) => HeadAt(u.Target) > 0.05 ? "WATER STANDS BEHIND IT" : "",
                Refusal = (_, u) => u.Agent.Team == DrownedTeam || u.Target.IsOpen ? Never
                    : u.Target.Get(TideKeys.Jammed).AsBool ? No("it is jammed: somebody has to force it")
                    : Pressed(u.Target) ? No($"the water presses it shut, {HeadAt(u.Target):0.0} m of it: somebody has to force it") : Reason.None,
            });
            Sim.Verbs.SetTerms(door, VerbNames.Close, new VerbTerms
            {
                Label = (_, u) => $"Shut the {Label(u.Target)}",
                Note = (_, _) => "holds the water back, and the Drowned for a while",
                Refusal = (_, u) => u.Target.Get(TideKeys.Broken).AsBool ? No("it is broken") : !u.Target.IsOpen ? Never : Reason.None,
            });
        }
        Register(TideVerbs.Force, u => $"Force the {Label(u.Target)}", u => (Pressed(u.Target) ? "WATER STANDS BEHIND IT; " : "") + (Strong(u.Agent) ? "it will still shut afterwards" : $"{ForceOdds(u.Agent)} % with Strength {Has(u.Agent, Hurdle.Strength)}, loud, and it will never shut again"),
            u => u.Target.IsOpen || !u.Target.Get(TideKeys.Jammed).AsBool && !Pressed(u.Target) ? Never : Reason.None, ForceDoor);
    }

    /// <summary>Is there too much water on one side for a door to be opened by hand?</summary>
    public bool Pressed(Entity door) => HeadAt(door) > PressedShut;

    private void JamDoors()
    {
        var chance = Rules.Chance.Stream("layout");
        foreach (var (jammed, doors) in MayJam)
        {
            var names = doors.ToList();
            chance.Shuffle(names);
            foreach (string name in names.Take(jammed)) Find(name).Set(TideKeys.Jammed, true);
        }
    }

    private const int DoorDifficulty = 3;
    private bool Strong(Agent agent) => Has(agent, Hurdle.Strength) >= 4;
    private int ForceOdds(Agent agent) => Percent(Has(agent, Hurdle.Strength) + (HasCompany(MemberOf(agent)!) ? 1 : 0) - DoorDifficulty);

    private bool ForceDoor(Agent agent, Entity door)
    {
        if (MemberOf(agent) is not { } who) return false;
        MakeNoise(door.Cell, 16, agent);
        if (!Strong(agent) && !Test(who, Hurdle.Strength, DoorDifficulty, HasCompany(who) ? 1 : 0))
        {
            Say($"The {Label(door)} does not give, and the noise carries.");
            return true;
        }
        door.Set(TideKeys.Jammed, false);
        if (Strong(agent)) door.Set(StateKeys.Open, true);
        else Break(door, "gives way, off its hinges.");
        if (Strong(agent)) Say($"{who.First} puts a shoulder to the {Label(door)}, and it is open.");
        return true;
    }

    private void Break(Entity door, string how)
    {
        door.Set(TideKeys.Broken, true);
        door.Set(TideKeys.Jammed, false);
        door.Set(TideKeys.Strain, 0);
        door.Set(StateKeys.Open, true);
        MakeNoise(door.Cell, 20);
        Say($"The {Label(door)} {how}");
        Story.Raise("burst", value: door.Id, text: door.Get(TideKeys.Name).AsText);
    }

    /// <summary>The shut door between one of them, as near as it can get, and whoever it is after, with the dark behind it; or null.</summary>
    internal Entity? DoorBefore(Agent one, Int3 place)
    {
        var c = one.Cell;
        foreach (var (dx, dz) in Sides)
        {
            var n = new Int3(c.X + dx, c.Y, c.Z + dz);
            if (Off(n, place) >= Off(c, place) || IsLit(n) || DoorBetween(c, n) is not { IsOpen: false } door) continue;
            return door;
        }
        return null;
    }

    private Entity? DoorBetween(Int3 a, Int3 b)
    {
        var face = FaceRef.Between(a, b);
        foreach (var e in World.Entities.OnFace(face.Cell, face.Axis))
            if (e.Def.Name is TideDefs.Door or TideDefs.GlassDoor) return e;
        return null;
    }

    /// <summary>One of them beats on a door.</summary>
    internal void Beat(Agent one, Entity door)
    {
        int blows = (int)door.Get(TideKeys.Blows).AsNumber + 1, stands = door.Def.Name == TideDefs.GlassDoor ? GlassStands : OakStands;
        door.Set(TideKeys.Blows, blows);
        MakeNoise(door.Cell, 14, one);
        if (blows == 1) Say($"Something is beating on the {Label(door)} from behind!");
        else if (blows == stands * 2 / 3) Say($"The {Label(door)} is splintering!");
        if (blows >= stands) Break(door, "is beaten in!");
    }

    /// <summary>How much higher the water stands on one side of a door than on the other, in metres; 0 for an open one.</summary>
    public double HeadAt(Entity door) =>
        door.IsOpen ? 0 : Math.Abs(Standing(door.Cell) - Standing(new FaceRef(door.Cell, door.Axis).Opposite)) / (double)Metre;

    private void StrainDoors()
    {
        foreach (var door in World.Entities.All)
        {
            if (door.Def.Name is not (TideDefs.Door or TideDefs.GlassDoor) || door.Get(TideKeys.Broken).AsBool) continue;
            double part = HeadAt(door) * 100 / door.Get(TideKeys.Holds).AsNumber;
            // The water laps: a door that has begun to groan does not stop for a ripple.
            int before = (int)door.Get(TideKeys.Strain).AsNumber, strain = part >= 1 ? 2 : part >= 0.55 ? 1 : 0;
            if (strain < before && part >= 0.45 * before) strain = before;
            if (before != strain)
            {
                if (strain == 1) Say($"The {Label(door)} groans: the water stands high against it.");
                if (strain == 2) Say($"The {Label(door)} IS GIVING WAY!");
                door.Set(TideKeys.Strain, strain);
                if (strain > 0) MakeNoise(door.Cell, 8 + 4 * strain);
            }
            if (strain < 2) _strained.Remove(door.Id);
            else _strained[door.Id] = _strained.GetValueOrDefault(door.Id) + 5;
        }
        foreach (int id in _strained.Where(s => s.Value >= DoorHoldsOn).Select(s => s.Key).ToArray())
        {
            _strained.Remove(id);
            Break(World.Entities.Get(id)!, "has burst!");
        }
    }

    /// <summary>Water, wood and voices: something that is heard and worth showing.</summary>
    private void MakeNoise(Int3 at, double loudness, Agent? by = null) => Sim.EmitNoise(Vec3d.CentreOf(at), loudness, by);
}
