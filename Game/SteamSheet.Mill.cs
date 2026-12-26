using System;
using System.Linq;
using Godot;
using Sim;

// Page seven: the engine house of the second level, on steps. Machines stand in it only to show how large it is.
public sealed partial class SteamSheet
{
    private void BuildMill()
    {
        (_camera.Yaw, _camera.Pitch, _camera.SizeGoal, _camera.Target) = (20, 30, 22, new(12f, 8.2f, 6f));
        // Noon, or for pictures `--hour=18.5`.
        float hour = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--hour="))?[7..].ToFloat() ?? 12;
        _stage!.AddChild(Daylight.Create(_look, () => (long)(hour * 3600)));
        // How the floors of the mill are served, for pictures `--served=1/0.7/0.3/0`.
        float[] served = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--served="))?[9..].Split('/').Select(a => a.ToFloat()).ToArray() ?? Array.Empty<float>();
        // `--rush`: after three seconds the shaft slows down from 299 turns to 195, and later it comes back; `--rush=4` as at four times the speed. To be filmed.
        float hurry = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--rush")) is { } rush ? Mathf.Max(1, rush.TrimPrefix("--rush").TrimPrefix("=").ToFloat()) : 0;
        float turns = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--turns="))?[8..].ToFloat() ?? 230; // what the great dial shows
        if (hurry > 0)
        {
            turns = 299;
            var slower = CreateTween();
            slower.TweenInterval(3);
            slower.TweenMethod(Callable.From<float>(v => turns = v), 299f, 195f, 8 / hurry);
            slower.TweenInterval(4);
            slower.TweenMethod(Callable.From<float>(v => turns = v), 195f, 299f, 6 / hurry);
        }
        bool breaks = OS.GetCmdlineUserArgs().Contains("--broke");
        var table = MaterialTable.CreateDefault();
        // In the colours of the level itself.
        foreach (string line in System.IO.File.ReadLines(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "Levels", "steam-mill.level")).Where(l => l.StartsWith("material ")))
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries), tone = parts[^1]["color=".Length..].Split(',');
            if (!table.TryId(parts[1], out _)) table.Add(new MaterialDef(parts[1], MaterialKind.Solid, tone[0].ToFloat(), tone[1].ToFloat(), tone[2].ToFloat()));
        }
        SteamHall.AddMaterials(table);
        var world = new World(table, EntityDefTable.CreateDefault());
        void Box(int z0, int z1, int y0, int y1, string of) => world.SetSolidBox(new(2, y0, z0), new(20, y1, z1), table.Id(of));
        Box(1, 15, 0, 0, "stokehold");
        Box(1, 9, 1, 3, "yard_brick");
        Box(5, 9, 4, 4, "hall_tile");
        Box(1, 4, 4, 7, "yard_brick");
        Box(1, 4, 8, 8, "hall_boards");
        for (int i = 0; i < 8; i++)
        {
            // Half a metre a step, as the map's stairs.
            foreach (var (x, y, z) in new[] { (3, 1, 10), (13, 5, 5) })
            {
                int whole = i / 2;
                if (whole > 0) world.SetSolidBox(new(x + i, y, z), new(x + i, y + whole - 1, z), table.Id("yard_brick"));
                if (i % 2 == 0) world.SetSolid(new(x + i, y + whole, z), table.Id("yard_brick"), CellShape.Slab);
                else world.SetSolid(new(x + i, y + whole, z), table.Id("yard_brick"));
            }
        }
        var view = new WorldView();
        _stage!.AddChild(view);
        view.Init(world);
        _stage.AddChild(SteamScenery.MillHouse(2, 21, 1, 16, new SteamScenery.Storey[] { new(1, 16), new(5, 10, (10, 11)), new(9, 5, (20, 21)) }, new[] { 5.5f, 8.5f, 11.5f, 14.5f },
            outletHigh: 11, stairs: new SteamScenery.Stair[] { new(3, 11, 1, 5, 11), new(13, 21, 5, 9, 6) }, line: (5, 18, 11.5f, 2.5f), served: i => i < served.Length ? served[i] : 1,
            dial: new(200, () => turns, () => turns < 200), broken: i => i == 1 && breaks && _frames > 40 ? 1 : 0, // `--broke`: after a moment threads break on the second floor
             riser: (17.5f, 7.5f), taps: new Vector3[] { new(10.5f, 5, 5.5f) }));
        Put(SteamProps.TownMain(), 10.5f, 5, 5.5f);
        var steel = new ModelBuilder(); // the shafts, which the game draws
        var bright = Stuff.Metal(new(0.55f, 0.56f, 0.58f), 0.3f);
        steel.Rod(bright, new(5, 11.5f, 2.5f), new(18, 11.5f, 2.5f), 0.07f);
        steel.Rod(bright, new(17.5f, 11.5f, 2.5f), new(17.5f, 11.5f, 7.5f), 0.07f);
        steel.Rod(bright, new(17.5f, 5.5f, 7.5f), new(17.5f, 11.5f, 7.5f), 0.07f);
        steel.Rod(bright, new(9.5f, 5.5f, 7.5f), new(17.5f, 5.5f, 7.5f), 0.07f);
        _stage.AddChild(steel.Build("Shafts"));
        foreach (float x in new[] { 5.5f, 8.5f, 11.5f, 14.5f }) Put(SteamProps.ShaftOut(), x, 11, 1.5f, 90);

        Put(SteamProps.MillBoiler(1), 8.6f, 1, 13.6f);
        Put(SteamProps.UprightEngine(), 5.5f, 1, 11.5f);
        Put(SteamProps.SlideEngine(), 9, 5, 7.5f);
        var life = SteamScenery.MillLife(() => hour, () => 1);
        _stage.AddChild(life);
        if (OS.GetCmdlineUserArgs().Contains("--feast")) Feasts(life, SteamScenery.MillFeast(() => true, _puffs, () => new Vector3[] { new(9.0f, 4.0f, 13.0f) }), 5, 21);
        Put(CharacterModel.Create(SteamCrew.Ada), 9.2f, 1, 16.7f, 180);
        Put(CharacterModel.Create(SteamCrew.Emil), 16.5f, 5, 9.2f, 200);
    }
}
