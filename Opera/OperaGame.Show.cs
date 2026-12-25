using Sim;
using Sim.Ai;

namespace Opera;

/// <summary>The parts of an evening, in order.</summary>
public enum Part : byte { Doors, ActOne, PauseOne, ActTwo, PauseTwo, ActThree, Curtain }

/// <summary>Somebody who has paid to look at the stage.</summary>
public sealed class Guest
{
    public required int AgentId { get; init; }
    public required Int3 Seat { get; init; }
    public required int Price { get; init; }
    /// <summary>One of the patron's party.</summary>
    public bool Patron { get; init; }
    /// <summary>0 to 3; at 3 they leave.</summary>
    public int Fright { get; internal set; }
    public bool Seated { get; internal set; }
    public bool Leaving { get; internal set; }
    public bool Gone { get; internal set; }
    internal double Turned = double.NaN;
}

public sealed partial class OperaGame
{
    private static readonly int[] PartSeconds = [22, 45, 12, 45, 12, 45, 4];
    public static int SecondsOf(Part part) => PartSeconds[(int)part];

    private readonly List<Guest> _guests = new();
    /// <summary>Ushers by the post they stand at.</summary>
    private readonly List<(int AgentId, double Facing)> _ushers = new();
    private LightRig _rig = new();
    private int _singerId = -1;
    private bool _singerScared;
    /// <summary>A noise that makes heads turn: where, and until when guests and staff look there.</summary>
    private (Int3 Cell, long GuestsUntil, long StaffUntil, int Reach) _noise;
    private (int Light, Int3 Cell, long Until, long Next) _lime;

    public Part Part { get; private set; }
    public int PartTicks { get; private set; }
    public double PartLeft => SecondsOf(Part) - PartTicks / (double)TicksPerSecond;
    /// <summary>The act that is on, 1 to 3, or 0.</summary>
    public int Act => Part switch { Part.ActOne => 1, Part.ActTwo => 2, Part.ActThree => 3, _ => 0 };
    /// <summary>How the audience likes the evening, 0 to 100.</summary>
    public int Applause { get; private set; }
    public IReadOnlyList<Guest> Guests => _guests;
    public Agent Singer => Sim.AgentById(_singerId)!;
    public IEnumerable<Agent> Ushers => _ushers.Select(u => Sim.AgentById(u.AgentId)!);
    /// <summary>Does the patron's party come tonight?</summary>
    public bool PatronHere => EveningIndex >= 1 && !_patronLost;
    private bool _patronLost;

    /// <summary>Opens the doors.</summary>
    public void StartShow()
    {
        if (Phase != Phase.Building) return;
        _notToUndo = Works.UndoCount(0);
        var expected = Expected();
        _bill = new Bill { Evening = EveningIndex, Seats = Seats().Count(), Came = expected.Count, Before = Money, ReputationBefore = Reputation };
        Phase = Phase.Show;
        Part = Part.Doors;
        PartTicks = 0;
        Applause = 72 - (HouseLight == HouseLight.Lit ? 20 : HouseLight == HouseLight.Half ? 8 : 0) - 4 * OpenGaps;
        _guests.Clear();
        _coming.Clear();
        // The best seats go to those who come first; so the hall fills from the front.
        foreach (var (cell, _, price) in expected) _coming.Add((cell, price, false));
        if (PatronHere) foreach (var cell in BoxSeats) _coming.Add((cell, 0, true));
        foreach (var post in Posts())
        {
            var agent = Sim.Spawn("usher", post.Cell);
            var brain = Npcs.Add(agent, StaffKind);
            brain.Control = BrainControl.External;
            brain.Face(FacingOf(post.Rotation));
            _ushers.Add((agent.Id, FacingOf(post.Rotation)));
        }
        Sim.Teleport(Singer, Marker("singer_room"));
        BeginIt();
        _rig.Set(Sim.Lights, HouseLight, LightRig.Pause);
        Tell(NewsKind.Act, "The doors are open. The guests are looking for their seats.");
    }

    private readonly List<(Int3 Seat, int Price, bool Patron)> _coming = new();
    private const int ComingEvery = 20;

    private void StepShow()
    {
        PartTicks++;
        if (Part == Part.Doors && PartTicks % ComingEvery == 0) LetIn();
        StepLime();
        StepGuests();
        StepHands();
        StepIt();
        if (Phase == Phase.Show && PartTicks >= SecondsOf(Part) * TicksPerSecond) NextPart();
    }

    /// <summary>Two at a time, so that a full house is in its seats when the curtain goes up.</summary>
    private void LetIn()
    {
        for (int i = 0; i < 2 && _coming.Count > 0; i++)
        {
            var (seat, price, patron) = _coming[0];
            _coming.RemoveAt(0);
            var agent = Sim.Spawn(patron ? "patron" : "guest", Marker("door") + new Int3(i, 0, 0));
            agent.Speed = 3.4f;
            agent.CanWork = false;
            Npcs.Add(agent, GuestKind).Control = BrainControl.External;
            var guest = new Guest { AgentId = agent.Id, Seat = seat, Price = price, Patron = patron };
            _guests.Add(guest);
            if (!Sim.OrderMove(agent, seat)) Sim.Teleport(agent, seat);
        }
    }

    private void NextPart()
    {
        if (Part == Part.Curtain)
        {
            CloseEvening();
            return;
        }
        Part++;
        PartTicks = 0;
        _rig.Set(Sim.Lights, HouseLight, Act > 0 ? Act - 1 : LightRig.Pause);
        if (Act > 0)
        {
            while (_coming.Count > 0) LetIn();
            Sim.OrderMove(Singer, Marker("singer_mark"));
            Tell(NewsKind.Act, Act switch
            {
                1 => "Act one. It is quiet: every noise is heard in the whole house.",
                2 => "Act two. The orchestra plays loud: a noise turns only the heads nearby.",
                _ => "Act three. The stage is dark but for the aria: what no lamp lights, nobody sees.",
            });
            foreach (var weak in Weak.All)
                if (weak.Cue == Act && IsBroken(weak.Key))
                {
                    Applause -= 9;
                    _bill!.Mishaps++;
                    Tell(NewsKind.Trouble, $"The act needs {weak.Name}, and it fails. The audience hisses.", PlaceOf(weak.Key));
                }
            if (_singerScared)
            {
                Applause -= 6;
                _bill!.Mishaps++;
                Tell(NewsKind.Trouble, "Ilaria's voice trembles. The audience coughs.", Singer.Cell);
            }
        }
        else
        {
            Applause += 5;
            Sim.OrderMove(Singer, Marker("singer_room"));
            Tell(NewsKind.Act, Part == Part.Curtain ? "The curtain falls." : "A pause. Everybody looks about, and Ilaria goes to her room.");
        }
        Applause = Math.Clamp(Applause, 0, 100);
    }

    // ---- the guests ----

    private void StepGuests()
    {
        long now = Sim.Time;
        foreach (var g in _guests)
        {
            if (g.Gone) continue;
            var agent = Sim.AgentById(g.AgentId)!;
            if (g.Leaving)
            {
                if (agent.Moving) continue;
                g.Gone = true;
                Sim.TakeOut(agent);
                continue;
            }
            if (agent.Moving) continue;
            g.Seated = true;
            Turn(agent, GazeOf(g, now), ref g.Turned);
        }
        for (int i = 0; i < _ushers.Count; i++)
        {
            var (id, facing) = _ushers[i];
            double was = double.NaN;
            var agent = Sim.AgentById(id)!;
            Turn(agent, Hears(agent) && now < _noise.StaffUntil ? Towards(agent, _noise.Cell) : facing, ref was);
        }
    }

    private void Turn(Agent agent, double facing, ref double turned)
    {
        if (turned == facing) return;
        turned = facing;
        if (agent.Facing != facing) Npcs.BrainOf(agent)!.Face(facing);
    }

    private static double Towards(Agent agent, Int3 cell) => Heading(agent.X, agent.Z, cell.X + 0.5, cell.Z + 0.5);
    /// <summary>The way a guest looks when nothing is the matter: at the stage, and in a pause about the hall.</summary>
    private double UsualGaze(Guest g) => Part is Part.PauseOne or Part.PauseTwo
        ? (g.AgentId * 7 + PartTicks / 180 * 5) % 16 * (Math.PI / 8)
        : ToStage(g.Seat);

    private double GazeOf(Guest g, long now)
    {
        var agent = Sim.AgentById(g.AgentId)!;
        if (now < _lime.Until) return Towards(agent, _lime.Cell);
        return now < _noise.GuestsUntil && Hears(agent) ? Towards(agent, _noise.Cell) : UsualGaze(g);
    }

    /// <summary>Is somebody near enough to the last noise to turn round for it?</summary>
    private bool Hears(Agent agent) => Near(agent, _noise.Cell, _noise.Reach);
    private static bool Near(Agent agent, Int3 cell, double within)
    {
        double dx = agent.X - cell.X - 0.5, dz = agent.Z - cell.Z - 0.5;
        return dx * dx + dz * dz <= within * within;
    }

    /// <summary>How far a noise turns heads: everywhere in the quiet act, not far through the orchestra.</summary>
    public int NoiseReach => Part switch { Part.ActOne => 40, Part.ActTwo => 9, Part.ActThree => 16, _ => 12 };
    public const int GuestsTurnSeconds = 6, StaffTurnSeconds = 3;

    /// <summary>A bang somewhere. Everybody who hears it looks there, and nobody looks at the other end.</summary>
    private void Bang(Int3 cell, string text)
    {
        long now = Sim.Time;
        _noise = (cell, now + GuestsTurnSeconds * TicksPerSecond, now + StaffTurnSeconds * TicksPerSecond, NoiseReach);
        Applause = Math.Max(0, Applause - 1);
        Tell(NewsKind.Noise, text, cell);
        Frighten(cell, 6);
    }

    /// <summary>Where heads are turned to, if they are.</summary>
    public Int3? NoiseAt => Phase == Phase.Show && Sim.Time < _noise.GuestsUntil ? _noise.Cell : null;

    private void Frighten(Int3 cell, double within)
    {
        foreach (var g in _guests)
        {
            if (g.Leaving || !g.Seated || !Near(Sim.AgentById(g.AgentId)!, cell, within)) continue;
            if (++g.Fright < 3) continue;
            g.Leaving = true;
            Sim.OrderMove(Sim.AgentById(g.AgentId)!, Marker("door"));
            Applause = Math.Max(0, Applause - 1);
            _bill!.Fled++;
            Tell(NewsKind.Fled, "Somebody has had enough and leaves. Two eyes fewer.", g.Seat);
        }
    }

    // ---- the lime light in the player's hand ----

    public const int LimeSeconds = 5, LimeEverySeconds = 25, LimeCosts = 3;

    /// <summary>Why the lime light cannot be pointed now; none if it can.</summary>
    public Reason WhyNotLime()
    {
        if (Phase != Phase.Show || Act == 0) return new Reason("no act").Saying("The lime light burns only during the acts");
        if (IsBroken("lime")) return new Reason("lime light out").Saying("The lime light is out: somebody has to mend it");
        return Sim.Time < _lime.Next ? new Reason("lime light hot").Saying("The lime light has to cool down") : Reason.None;
    }

    /// <summary>Until the lime light can be pointed again, in seconds.</summary>
    public double LimeWait => Math.Max(0, (_lime.Next - Sim.Time) / (double)TicksPerSecond);
    public Int3? LimeAt => Phase == Phase.Show && Sim.Time < _lime.Until ? _lime.Cell : null;

    /// <summary>Points the lime light somewhere, and every guest looks there. It lights the place as well; the audience does not like to be led.</summary>
    public Reason PointLime(Int3 cell)
    {
        var why = WhyNotLime();
        if (!why.IsNone) return why;
        if (!IsInside(cell)) return OnlyInside;
        cell = cell with { Y = FloorY };
        long now = Sim.Time;
        _lime = (Sim.Lights.AddLight(cell + Int3.Up, 4, 230), cell, now + LimeSeconds * TicksPerSecond, now + LimeEverySeconds * TicksPerSecond);
        Applause = Math.Max(0, Applause - LimeCosts);
        return Reason.None;
    }

    private void StepLime()
    {
        if (_lime.Light == 0 || Sim.Time < _lime.Until) return;
        Sim.Lights.RemoveLight(_lime.Light);
        _lime.Light = 0;
    }

    /// <summary>Sends everybody home who is only here for the evening.</summary>
    private void ClearHouse()
    {
        foreach (var g in _guests) Sim.Despawn(Sim.AgentById(g.AgentId)!);
        foreach (var (id, _) in _ushers) Sim.Despawn(Sim.AgentById(id)!);
        _guests.Clear();
        _ushers.Clear();
        _coming.Clear();
        if (_lime.Light != 0) Sim.Lights.RemoveLight(_lime.Light);
        _lime = default;
        _noise = default;
    }
}
