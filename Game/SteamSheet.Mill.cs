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
        var table = MaterialTable.CreateDefault();
        SteamHall.AddMaterials(table);
        var world = new World(table, EntityDefTable.CreateDefault());
        void Box(int z0, int z1, int y0, int y1, string of) => world.SetSolidBox(new(2, y0, z0), new(21, y1, z1), table.Id(of));
        Box(1, 15, 0, 0, "stokehold");
        Box(1, 9, 1, 3, "yard_brick");
        Box(5, 9, 4, 4, "hall_tile");
        Box(1, 4, 4, 7, "yard_brick");
        Box(1, 4, 8, 8, "hall_boards");
        var view = new WorldView();
        _stage!.AddChild(view);
        view.Init(world);
        _stage.AddChild(SteamScenery.MillHouse(2, 22, 1, 16, new SteamScenery.Storey[] { new(1, 16), new(5, 10, (3, 4.2f)), new(9, 5, (19.8f, 21)) }, new[] { 5f, 9.5f, 14f, 18.5f }));

        Put(SteamProps.MillBoiler(1), 9, 1, 13);
        Put(SteamProps.MillEngine(), 11.5f, 5, 7.6f, 90);
        Put(CharacterModel.Create(SteamCrew.Ada), 9, 1, 15.4f, 180);
        Put(CharacterModel.Create(SteamCrew.Emil), 16.5f, 5, 9.2f, 200);
    }
}
