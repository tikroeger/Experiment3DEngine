using System;
using System.Collections.Generic;
using System.Linq;
using Steam;

/// <summary>
/// What is heard of a mill through its wall: looms for every floor that runs, how they run down and get going again, and a snap when threads break. It reads the customers in every
/// frame, so nothing has to be told to it. Customers whose work has no threads stay silent. Knows nothing of Godot.
/// </summary>
public sealed class MillFloors
{
    public const string Looms = "mill_floor", Threads = "mill_threads", Snapped = "snapped";
    /// <summary>Seconds in which looms come up to their full sound, or die away.</summary>
    private const double Fade = 1.5;
    /// <summary>Seconds after a snap in which there is no other, and for which its caption stands.</summary>
    private const double Between = 2;
    /// <summary>Seconds for which a floor says that it halts or goes on: long enough for a frame to see it.</summary>
    private const double Said = 0.5;

    private readonly List<Floor> _floors = new();
    private readonly MachineValues _threads = new();
    private double _quiet;

    /// <param name="add">Voice, source, place: <see cref="SoundStage.Add"/>.</param>
    public MillFloors(SteamGame game, Func<string, IMachineSound, (float X, float Y, float Z), HeardMachine> add)
    {
        var mill = game.Customers.Where(c => c.Def.Thread > 0).ToList();
        if (mill.Count == 0) return;
        foreach (var c in mill)
        {
            // No two at the same pace, or four floors would be one loud loom.
            var floor = new Floor(game, c, _floors.Count * 1000 / Math.Max(1, mill.Count - 1));
            _floors.Add(floor);
            add(Looms, floor, Wall(c));
        }
        var ends = (First: Wall(mill[0]), Last: Wall(mill[^1]));
        add(Threads, _threads, ((ends.First.X + ends.Last.X) / 2, (ends.First.Y + ends.Last.Y) / 2, (ends.First.Z + ends.Last.Z) / 2));
    }

    /// <summary>Where the shaft goes through the wall, behind the outlet.</summary>
    private static (float X, float Y, float Z) Wall(Customer c) => (c.Def.Cell.X + 0.5f, c.Def.Cell.Y + 0.5f, c.Def.Cell.Z);

    /// <param name="seconds">Real ones, since the last time: 0 while the game waits.</param>
    public void Step(double seconds)
    {
        bool broke = false;
        foreach (var floor in _floors) broke |= floor.Step(seconds);
        if (seconds <= 0) return;
        _quiet -= seconds;
        if (broke && _quiet <= 0) _quiet = Between;
        _threads.Set(Snapped, _quiet > 0 ? 1000 : 0);
    }

    private sealed class Floor(SteamGame game, Customer customer, int pace) : IMachineSound
    {
        private double _runs;
        /// <summary>Seconds for which it is still said that the floor halts, or goes on.</summary>
        private double _halts, _resumes;
        /// <summary>It ran a moment ago, and it stood in the middle of its work since it last ran. Null: not looked yet, and what a save says is no news.</summary>
        private bool? _ran;
        private bool _stood;
        /// <summary>As it was when the game began or was loaded: that is no news.</summary>
        private int _broken = customer.Broken;

        public double Phase => 0;
        /// <summary>That of the shaft, slowed down like that of the engines.</summary>
        public float Speed { get; private set; }
        public int Get(string name) => name switch { "runs" => (int)(_runs * 1000), "pace" => pace, "halts" => _halts > 0 ? 1000 : 0, "resumes" => _resumes > 0 ? 1000 : 0, _ => 0 };

        /// <summary>Whether threads have broken since the last time. In the morning the count begins anew.</summary>
        public bool Step(double seconds)
        {
            // Threads stay as they were when a floor shuts or its people leave, but nothing runs there.
            bool runs = customer is { Spins: true, Open: true, Away: false, CutOff: false }, broke = customer.Broken > _broken;
            _broken = customer.Broken;
            (_halts, _resumes) = (_halts - seconds, _resumes - seconds);
            // In the morning and in the evening they come and go one by one, and that is no news either.
            if (_ran == true && !runs && customer is { Open: true, Away: false, Idles: true }) (_halts, _resumes, _stood) = (Said, 0, true);
            else if (_ran == false && runs)
            {
                if (_stood) (_resumes, _halts) = (Said, 0);
                _stood = false;
            }
            if (_ran == null) _stood = customer.Idles;
            if (!customer.Open) _stood = false;
            _ran = runs;
            _runs = Math.Clamp(_runs + (runs ? seconds : -seconds) / Fade, 0, 1);
            float turns = _runs > 0 && game.Find(customer.Name) is { } outlet && game.Sim.Machines.Of(outlet)?.Node is { } node ? Math.Max(0, game.Sim.Networks.Reading(node, 0)) : 0;
            Speed += (float)((turns / 60 * PlantVoices.SlowMotion - Speed) * Math.Min(1, seconds / 0.5));
            return broke;
        }
    }
}
