using System;
using System.IO;
using Godot;
using Steam;

/// <summary>
/// Writes down what happened when, a line each, for whoever wants to know how a game went: <c>real seconds, tick, day, time, what, about, pressure, water</c>, with tabs between. It stays on this
/// computer, in <c>user://steam-journal.txt</c>, and is begun anew each time the game is started.
/// </summary>
public sealed class SteamJournal : IDisposable
{
    private readonly StreamWriter? _file;
    private readonly ulong _began = Time.GetTicksMsec();

    public SteamJournal(string path)
    {
        try { _file = new StreamWriter(ProjectSettings.GlobalizePath(path)) { AutoFlush = true }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"No journal: {e.Message}"); }
        _file?.WriteLine("real\ttick\tday\ttime\twhat\tabout\tpressure\twater");
    }

    public void Write(SteamGame game, string what, string about = "") =>
        _file?.WriteLine(FormattableString.Invariant($"{(Time.GetTicksMsec() - _began) / 1000.0:0.0}\t{game.Sim.Tick}\t{game.Day}\t{game.Clock.TimeText}\t{what}\t{about.Replace('\n', ' ').Replace('\t', ' ')}\t{game.Pressure}\t{game.WaterLevel}"));

    public void Dispose() => _file?.Dispose();
}
