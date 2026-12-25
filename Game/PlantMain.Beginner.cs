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
        int checks = 0;
        long Iron() => _sim.Building.Funds!.Has(0, PlantSite.Money);
        void Check(string what, bool good, string found)
        {
            checks++;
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
            if (work == 0) await Move(Seen(x, 1, z));
            if (work == 0) await Shot("61-well-in-hand");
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
        await Shot("62-boiler-in-hand");
        await Key_(Key.Escape);

        // What can do nothing there is not sold, and it is said where it goes.
        foreach (var (piece, words) in new[] { ("safety_valve", "Put it on top of a boiler or a steam pipe"), ("whistle", "Put it on top of a boiler or a steam pipe"), ("electric_heater", "Put it on top of a boiler, a tank, "), ("well", "Put it on the water") })
        {
            long had = Iron();
            await Pick(piece);
            await Click(Seen(18.5f, 1, 14.5f));
            if (piece == "safety_valve") await Shot("63-refused");
            Check($"no {PlantSite.Title(piece)} on the bare ground", _cursor.Check is not { Ok: true } && Iron() == had && _cursor.Text.Contains(words), $"{had - Iron()} iron paid; {_cursor.Text.Split('\n')[^1]}");
            await Key_(Key.Escape);
        }

        // "Do it for me" helps whoever has put the firebox beside the place its author thought of.
        for (int i = 0; i < 2; i++)
        {
            await Key_(Key.N);
            await Seconds(12);
        }
        Check($"'Do it for me' with the firebox at {fire.Cell.X},{fire.Cell.Z}", _tasks.IsDone(0) && _tasks.IsDone(1), $"steps done: {Enumerable.Range(0, _tasks.All.Count).Count(_tasks.IsDone)} of the first 2");
        await Shot("60-beginner");

        // The valve goes to the boiler from wherever one points at that, beside one that is there already.
        var boiler = Of("boiler").Single();
        await Pick("safety_valve");
        (taken, asked) = (0, 0);
        for (float x = -0.1f; x < 2.2f; x += 0.45f)
            for (float y = 2.2f; y < 3.1f; y += 0.4f)
            {
                await Move(Seen(boiler.Cell.X + x, y, boiler.Cell.Z + 0.5f));
                if (_things.Pick(_pointer.From, _pointer.Along) != boiler) continue;
                asked++;
                if (_cursor.Check is { Ok: true } && _cursor.Cell is { Y: 3 }) taken++;
            }
        Check("a safety valve wherever one points at the boiler", asked > 0 && taken == asked, $"{taken} of {asked} taken");
        await Key_(Key.Escape);

        // Where there is no room it says what is in the way, and nothing of beginning anew.
        await Key_(Key.F8);
        await Key_(Key.Enter);
        await Pick("firebox");
        await Click(Seen(20.5f, 1, 20.5f));
        await Key_(Key.Escape);
        await Pick("box");
        await Click(Seen(20.9f, 2, 20.9f));
        await Key_(Key.Escape);
        string heard = "";
        _hud.Told += text => heard = text;
        long before = Iron();
        await Key_(Key.N);
        await Shot("64-no-room");
        Check("'Do it for me' without room says what is in the way", heard.Contains("the box is in the way") && Iron() == before, heard);
        if (wrong.Count > 0) throw new InvalidOperationException($"{wrong.Count} of {checks} do not go: {string.Join("; ", wrong)}");
    }
}
