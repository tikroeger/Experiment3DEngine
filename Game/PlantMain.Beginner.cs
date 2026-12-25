using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;

// `-- --play=beginner`: what somebody does who knows only the words on the screen: points at a thing and clicks, and never sets the height by key. The other scripts do that (Over),
// and so they do not see what a plain click gives. Goes through all of it, tells of each thing that does not go, and ends with 1 if there was one.
public partial class PlantMain
{
    private async Task PlayBeginner()
    {
        var wrong = new List<string>();
        void Check(string what, bool good, string found)
        {
            GD.Print($"{(good ? "good " : "WRONG")} {what}: {found}");
            if (!good) wrong.Add(what);
        }
        Vector2 Seen(float x, float y, float z) => _camera.UnprojectPosition(new Vector3(x, y, z));
        IEnumerable<Entity> Of(string type) => _sim.Entities.All.Where(e => e.Def.Name == type);
        BeginAnew(PlantSite.Empty());
        _hud.CloseSheet();
        await Frames(5);

        // "Put a well on the pond": a click on the water, wherever, gives a well that works.
        (float X, float Z)[] pond = { (12.5f, 27.5f), (13.5f, 26.5f), (13.5f, 28.5f), (14.5f, 27.5f), (12.5f, 25.5f), (14.5f, 28.5f), (13.5f, 29.5f) };
        int work = 0;
        var where = new List<Int3>();
        foreach (var (x, z) in pond)
        {
            await Pick("well");
            await Click(Seen(x, 1, z));
            await Key_(Key.Escape);
            await Seconds(3);
            if (Of("well").FirstOrDefault() is not { } well) continue;
            where.Add(well.Cell);
            if (_sim.Machines.Of(well)!.Status is MachineStatus.Runs or MachineStatus.Blocked) work++; // blocked: its end of pipe is full already
            await Key_(Key.U);
        }
        Check("a well where one clicks on the pond", work == pond.Length, $"{work} of {pond.Length} work; they stand at {string.Join(" ", where.Select(c => $"{c.X},{c.Y},{c.Z}"))}");

        // "The boiler on top of it": wherever one points at the firebox, there is only one place for it.
        await Pick("firebox");
        await Click(Seen(12.5f, 1, 21.5f));
        await Key_(Key.Escape);
        var fire = Of("firebox").Single();
        await Pick("boiler");
        int taken = 0, asked = 0;
        var said = new HashSet<string>();
        for (float x = 0.25f; x < 2; x += 0.5f)
            for (float z = 0.25f; z < 2; z += 0.5f)
            {
                await Move(Seen(fire.Cell.X + x, 2, fire.Cell.Z + z));
                if (_things.Pick(_pointer.From, _pointer.Along) != fire) continue;
                asked++;
                if (_cursor.Check is { Ok: true } && _cursor.Cell is { Y: 2 }) taken++;
                else said.Add(_cursor.Text.Split('\n')[^1]);
            }
        Check("a boiler wherever one points at the top of the firebox", asked > 0 && taken == asked, $"{taken} of {asked} taken; else {string.Join(" | ", said)}");
        await Key_(Key.Escape);

        // What can do nothing there is not sold.
        await Pick("safety_valve");
        await Move(Seen(18.5f, 1, 14.5f));
        Check("no safety valve on the bare ground", _cursor.Check is not { Ok: true }, _cursor.Check is { Ok: true } ? "it can be bought" : "refused");
        await Key_(Key.Escape);

        // "Do it for me" helps whoever has put the firebox beside the place its author thought of.
        for (int i = 0; i < 2; i++)
        {
            await Key_(Key.N);
            await Seconds(12);
        }
        Check($"'Do it for me' with the firebox at {fire.Cell.X},{fire.Cell.Z}", _tasks.IsDone(0) && _tasks.IsDone(1), $"steps done: {Enumerable.Range(0, _tasks.All.Count).Count(_tasks.IsDone)} of the first 2");
        await Shot("60-beginner");
        if (wrong.Count > 0) throw new InvalidOperationException($"{wrong.Count} of 4 do not go: {string.Join("; ", wrong)}");
    }
}
