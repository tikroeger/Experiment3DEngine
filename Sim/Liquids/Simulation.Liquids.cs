namespace Sim;

public sealed partial class Simulation
{
    private LiquidSources? _liquids;

    /// <summary>
    /// Liquid that stands at a level: the sea and its tide, a river, a spring. Made at first use; a game
    /// without any pays nothing, and its saves hold nothing about them. They are part of every step of the world, also of
    /// those between two rounds, and saved with it: a file that has some brings them back by itself.
    /// </summary>
    public LiquidSources Liquids => _liquids ??= CreateLiquids();

    /// <summary><see cref="Liquids"/> if there are any yet, without making them.</summary>
    internal LiquidSources? LiquidsIfAny => _liquids;

    private LiquidSources CreateLiquids()
    {
        var liquids = new LiquidSources(World, Materials, Ice);
        Materials.Sources = liquids;
        return liquids;
    }
}
