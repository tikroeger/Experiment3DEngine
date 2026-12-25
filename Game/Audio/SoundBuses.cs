using System;
using Godot;

/// <summary>
/// The buses of all games, made in code: Machines, Alarms, Ambience, Interface and Music into Master. Machines and Alarms each have a few
/// buses in front of them that lie to the left and right, because a player without a place in the 3D world has no side of its own.
/// Made once and kept over scenes; a game without sounds never makes them.
/// </summary>
public static class SoundBuses
{
    /// <summary>From far left to far right.</summary>
    public const int Sides = 7;
    private static readonly StringName[] Names = Array.ConvertAll(Enum.GetValues<SoundBus>(), b => new StringName(b.ToString()));
    private static readonly StringName[,] SideNames = new StringName[2, Sides];
    private static bool _made;

    /// <summary>Loudness 0 to 5 as the player sets it, in dB. 0 is off.</summary>
    private static readonly float[] Steps = { -80, -24, -16, -9, -4, 0 };
    /// <summary>The voices leave room for ten machines at once; alone, one would be too soft. The limiter behind them takes what is too much.</summary>
    private const float Lift = 5;

    public static void Make()
    {
        if (!_made)
        {
            _made = true;
            foreach (var name in Names) Add(name, "Master");
            for (int bus = 0; bus < SideNames.GetLength(0); bus++)
                for (int side = 0; side < Sides; side++)
                {
                    SideNames[bus, side] = $"{Names[bus]} {side + 1}";
                    AudioServer.AddBusEffect(Add(SideNames[bus, side], Names[bus]), new AudioEffectPanner { Pan = (side - Sides / 2) / (float)(Sides / 2) });
                }
            // Ten machines and a safety valve at once would be too much for it.
            AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -1 });
        }
        Apply();
    }

    private static int Add(StringName name, StringName into)
    {
        int at = AudioServer.BusCount;
        AudioServer.AddBus();
        AudioServer.SetBusName(at, name);
        AudioServer.SetBusSend(at, into);
        return at;
    }

    /// <summary>What the player has set. Alarms go with the machines: whoever turns those off wants no valve either.</summary>
    public static void Apply()
    {
        if (!_made) return;
        void Set(StringName name, int step, float lift = 0)
        {
            int bus = AudioServer.GetBusIndex(name);
            AudioServer.SetBusVolumeDb(bus, Steps[step] + lift);
            AudioServer.SetBusMute(bus, step == 0);
        }
        Set("Master", UiSettings.LoudAll);
        Set(Names[(int)SoundBus.Machines], UiSettings.LoudMachines, Lift);
        Set(Names[(int)SoundBus.Alarms], UiSettings.LoudMachines, Lift);
        Set(Names[(int)SoundBus.Ambience], UiSettings.LoudMachines, Lift);
        Set(Names[(int)SoundBus.Music], UiSettings.LoudMusic);
    }

    public static StringName For(SoundBus bus, float pan) => (int)bus < SideNames.GetLength(0)
        ? SideNames[(int)bus, Math.Clamp((int)MathF.Round((pan + 1) / 2 * (Sides - 1)), 0, Sides - 1)] : Names[(int)bus];
}
