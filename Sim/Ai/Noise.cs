namespace Sim.Ai;

/// <summary>What sort of noise something is; decides who pays attention to it.</summary>
public enum NoiseKind : byte
{
    /// <summary>Anything a game emits: a thrown stone, breaking glass. Heard by everyone but the maker's allies.</summary>
    Other,
    /// <summary>An agent walking. NPCs only take note of the footsteps of their enemies.</summary>
    Footstep,
    /// <summary>A call for help. Only the caller's allies react, and they learn what it is about.</summary>
    Alarm,
    /// <summary>
    /// An NPC calling out that something is out of order (<see cref="Telling.ShoutLoudness"/>).
    /// Only its own team listens: whoever hears it knows what the caller knows. It draws nobody to the place.
    /// </summary>
    Report,
}

/// <summary>
/// A noise made at a point. Loudness is in metres of reach, as everywhere in <see cref="Sound"/>.
/// An alarm may name the agent it warns about and where that agent was.
/// </summary>
public readonly record struct Noise(
    Vec3d Position, double Loudness, NoiseKind Kind = NoiseKind.Other,
    Agent? Source = null, Agent? Subject = null, Int3? About = null);
