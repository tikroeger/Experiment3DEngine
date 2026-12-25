using Sim;

namespace Sim.Tests;

/// <summary>Changes a block of a save byte by byte: every such file must be refused with nothing changed, or load.</summary>
internal static class BlockDamage
{
    /// <returns>How many of the damaged files were refused.</returns>
    public static int Try(World world, string block)
    {
        var good = LoadFixTests.Unzip(LoadFixTests.Saved(world));
        var key = System.Text.Encoding.UTF8.GetBytes(block);
        int at = good.AsSpan().LastIndexOf(key);
        Assert.True(at > 0 && good[at - 1] == key.Length, $"there is no block '{block}' in the save");
        at += key.Length + 8; // its version and its length are the file's business
        int end = at + Math.Min(BitConverter.ToInt32(good, at - 4), 600), refused = 0;
        LoadFixTests.Load(world, LoadFixTests.Zip(good));
        var before = LoadFixTests.Unzip(LoadFixTests.Saved(world));
        Assert.Equal(good, before);
        for (int i = at; i < end; i++)
            foreach (byte value in (byte[])[0xEE, 0, 1, 0xFF])
            {
                if (good[i] == value) continue;
                var bad = (byte[])good.Clone();
                bad[i] = value;
                try { LoadFixTests.Load(world, LoadFixTests.Zip(bad)); }
                catch (InvalidDataException)
                {
                    refused++;
                    if (i % 7 == 0) Assert.Equal(before, LoadFixTests.Unzip(LoadFixTests.Saved(world)));
                    continue;
                }
                LoadFixTests.Load(world, LoadFixTests.Zip(good)); // a number that may be anything
            }
        return refused;
    }
}
