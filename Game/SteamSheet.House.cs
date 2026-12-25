using Godot;
using Sim;

// Pages four and five: how high and how narrow it can get. An engine house on three floors, and the engine room of a small steamer.
public sealed partial class SteamSheet
{
    /// <summary>The floor of the house; under it there is room for the pit of the wheel.</summary>
    private const int Ground = 2;
    private const float First = Ground + SteamIron.Storey, Second = Ground + 7;

    private static Vector3 V(float x, float y, float z) => new(x, y, z);

    private void Walk(float x0, float z0, float x1, float z1, float y) => Put(SteamIron.Walk(x1 - x0, z1 - z0), (x0 + x1) / 2, y, (z0 + z1) / 2);

    private void Posts(float y, float high, params (float X, float Z)[] at)
    {
        foreach (var (x, z) in at) Put(SteamIron.Post(high), x, y, z);
    }

    private void BuildHouse()
    {
        const int wide = 20, deep = 12, high = 14;
        (_camera.Yaw, _camera.Pitch, _camera.SizeGoal, _camera.Target) = (32, 28, 17, new(10.2f, 6.5f, 5.5f));
        var table = MaterialTable.CreateDefault();
        SteamHall.AddMaterials(table);
        var world = new World(table, EntityDefTable.CreateDefault());
        ushort Mat(string name) => table.Id(name);
        world.SetSolidBox(new(0, 0, 0), new(wide, 1, deep), Mat("stokehold"));
        world.SetSolidBox(new(9, 1, 1), new(wide, 1, deep), Mat("hall_tile"));
        world.SetSolidBox(new(10, 1, 4), new(10, 1, 8), MaterialTable.Air); // the pit of the wheel
        foreach (var (min, max) in new[] { (new Int3(0, 2, 0), new Int3(wide, high, 0)), (new Int3(0, 2, 0), new Int3(0, high, deep)) })
        {
            world.SetSolidBox(min, max, Mat("hall_wall"));
            world.SetSolidBox(min, max with { Y = 4 }, Mat("yard_brick"));
        }
        foreach (int x in new[] { 8, 12, 16 }) world.SetSolidBox(new(x, 9, 0), new(x + 1, 12, 0), MaterialTable.Air);
        foreach (int x in new[] { 12, 16 }) world.SetSolidBox(new(x, 3, 0), new(x + 1, 4, 0), MaterialTable.Air);
        foreach (int z in new[] { 3, 8 }) world.SetSolidBox(new(0, 9, z), new(0, 12, z + 1), MaterialTable.Air);
        var view = new WorldView();
        _stage!.AddChild(view);
        view.Init(world);
        foreach (int x in new[] { 8, 12, 16 }) Put(SteamHall.Window(2, 4), x + 1, 9, 1);
        foreach (int x in new[] { 12, 16 }) Put(SteamHall.Window(2, 2), x + 1, 3, 1);
        foreach (int z in new[] { 3, 8 }) Put(SteamHall.Window(2, 4), 1, 9, z + 1, 90);
        foreach (float y in new[] { 5.02f, 8.6f, 14.8f })
        {
            Put(SteamHall.Moulding(wide, 0.22f), 1 + wide / 2f, y, 1);
            Put(SteamHall.Moulding(deep, 0.22f), 1, y, 1 + deep / 2f, 90);
        }
        foreach (float x in new[] { 7.4f, 11.5f, 15.2f, 19.4f }) Put(SteamHall.Pilaster(high + 1 - Ground), x, Ground, 1);
        foreach (float z in new[] { 7.0f, 11.6f }) Put(SteamHall.Pilaster(high + 1 - Ground), 1, Ground, z, 90);

        Put(SteamProps.TallBoiler(), 4, Ground, 3.1f);
        Put(SteamProps.GreatEngine(), 10.5f - SteamProps.GreatWheelX, Ground, 6.5f);

        // First floor: before the fires, along the back wall and round the engine; the wheel turns between them.
        Walk(1, 5, 7, 8, First);
        Walk(6, 1, 7, 5, First);
        Walk(7, 1, 19, 2, First);
        Walk(12, 2, 13, 4, First);
        Walk(12, 4, 17, 5, First);
        Walk(12, 8, 17, 9, First);
        Walk(16, 5, 17, 8, First);
        Walk(17, 2, 18, 5, First);
        Put(SteamIron.Railing(V(1.05f, First, 7.95f), V(6.95f, First, 7.95f), V(6.95f, First, 2.05f), V(11.95f, First, 2.05f), V(12.05f, First, 4.9f)), 0, 0, 0);
        Put(SteamIron.Railing(V(12.95f, First, 3.95f), V(12.95f, First, 2.05f), V(16.95f, First, 2.05f), V(16.95f, First, 3.95f)), 0, 0, 0);
        Put(SteamIron.Railing(V(12.05f, First, 8.05f), V(12.05f, First, 8.95f), V(16.95f, First, 8.95f), V(16.95f, First, 5.1f)), 0, 0, 0);
        Put(SteamIron.Railing(V(18.95f, First, 1.95f), V(17.95f, First, 2.05f), V(17.95f, First, 4.95f)), 0, 0, 0);
        Posts(Ground, SteamIron.Storey, (1.3f, 7.7f), (4.0f, 7.7f), (6.7f, 7.7f), (12.3f, 8.7f), (16.7f, 8.7f), (9.5f, 1.8f), (16.7f, 2.4f), (12.3f, 3.7f));

        // Second floor: before the drums, over to the heads of the cylinders.
        Walk(1, 5, 12, 6, Second);
        Walk(12, 4, 17, 5, Second);
        Put(SteamIron.Railing(V(1.05f, Second, 5.95f), V(11.95f, Second, 5.95f), V(12.0f, Second, 5.0f)), 0, 0, 0);
        Put(SteamIron.Railing(V(6.2f, Second, 5.05f), V(11.95f, Second, 5.05f), V(12.05f, Second, 4.05f), V(16.0f, Second, 4.05f)), 0, 0, 0);
        Put(SteamIron.Railing(V(16.95f, Second, 4.05f), V(16.95f, Second, 4.95f), V(15.9f, Second, 4.95f)), 0, 0, 0);
        Posts(First, Second - First, (1.3f, 5.8f), (6.7f, 5.5f), (12.3f, 4.3f), (16.7f, 4.3f));

        Put(SteamIron.Stairs(SteamIron.Storey, SteamIron.Storey), 17.5f, Ground, 9.0f);
        Put(SteamIron.Stairs(Second - First, 1.9f, 0.7f), 16.5f, First, 2.1f, 180);
        Put(SteamIron.Ladder(Second - First), 6.5f, First, 4.85f);

        // Steam along under the roof and down to the small cylinder; the spent steam goes away through the floor.
        Put(SteamProps.SteamPipe(0.13f, V(6.3f, 10.73f, 2.9f), V(7.4f, 10.73f, 2.9f), V(7.4f, 12.3f, 2.9f), V(15.5f, 12.3f, 2.9f), V(15.5f, 12.3f, 7.16f), V(15.5f, 8.2f, 7.16f), V(14.7f, 8.2f, 7.16f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.24f, V(12.5f, 8.0f, 5.65f), V(12.5f, 8.0f, 3.4f), V(11.5f, 8.0f, 3.4f), V(11.5f, 2.05f, 3.4f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.10f, V(1.3f, 1.95f, 10.4f), V(1.3f, 7.9f, 10.4f), V(1.3f, 7.9f, 1.35f), V(20.3f, 7.9f, 1.35f), V(20.3f, 1.95f, 1.35f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.07f, V(1.3f, 1.95f, 10.1f), V(1.3f, 7.6f, 10.1f), V(1.3f, 7.6f, 1.30f), V(20.0f, 7.6f, 1.30f), V(20.0f, 1.95f, 1.30f)), 0, 0, 0);
        // The rails of the crane: along the wall, and in front, where the wall is left out, on posts.
        foreach (float z in new[] { 1.2f, 9.55f }) Put(SteamHall.Girder(wide - 0.2f), 1 + wide / 2f, 13.2f, z);
        Posts(Ground, 13.2f - Ground, (1.4f, 9.55f), (20.6f, 9.55f));
        Put(SteamIron.Crane(8.6f, 2.0f), 9.6f, 13.6f, 5.4f);

        // Light where somebody works.
        foreach (float x in new[] { 9.4f, 14f, 18f }) Put(SteamHall.Sconce(1.4f), x, First + 1.9f, 1.12f);
        Put(SteamHall.Sconce(1.3f), 9.4f, Ground + 1.8f, 1.12f);
        Put(SteamHall.Pendant(1.5f, 2.2f), 9.0f, Second - 0.2f, 5.5f);
        Put(SteamHall.Pendant(1.6f, 2.8f, shadows: true), 17.8f, 13.2f, 9.55f);
        Put(SteamHall.Pendant(0.8f, 2.0f), 6.5f, Second - 0.2f, 5.7f);
        Put(SteamHall.LampPost(3.4f, 3.0f, shadows: true), 9.0f, Ground, 10.6f);
        Put(SteamHall.LampPost(3.4f, 2.4f), 19.3f, Ground, 10.8f);

        var stoker = new Color(0.30f, 0.20f, 0.13f);
        var driver = new Color(0.10f, 0.14f, 0.20f);
        void Man(Color coat, float x, float y, float z, float turn) => Put(CharacterModel.Create(Worker(coat)), x, y, z, turn);
        Man(stoker, 3.0f, First, 6.4f, 180);
        Man(stoker, 5.6f, First, 6.9f, 240);
        Man(stoker, 2.9f, Ground, 6.4f, 200);
        Man(driver, 13.4f, First, 8.5f, 180);
        Man(driver, 15.2f, Second, 4.5f, 0);
        Man(driver, 7.4f, Ground, 9.4f, 100);
        Put(PlantProps.CoalHeap(), 1.9f, First, 7.1f);
        Put(PlantProps.CoalHeap(), 2.6f, Ground, 5.5f, 40);
        Put(PlantProps.CoalCart(), 5.6f, Ground, 6.4f, 80);
        // The floor in front is where things are mended: the bench, a spare rod on trestles, drums of oil.
        Put(PlantProps.Workbench(), 13.4f, Ground, 11.6f, 180);
        Put(SteamIron.SpareRod(), 10.4f, Ground, 11.7f, 8);
        foreach (var (x, z) in new[] { (15.6f, 11.8f), (16.3f, 11.6f), (15.9f, 11.1f) }) Put(SteamIron.OilDrum(), x, Ground, z, x * 90);
    }

    private void BuildShip()
    {
        const int length = 9;
        (_camera.Yaw, _camera.Pitch, _camera.SizeGoal, _camera.Target) = (24, 30, 6.7f, new(4.7f, 2.5f, 2.5f));
        var b = new ModelBuilder();
        var plate = Stuff.Of(Laid.Plates, new(0.17f, 0.13f, 0.11f), new(0.03f, 0.03f, 0.03f), 0.8f);
        b.Add(ModelKit.Box(plate, new(length, 0.12f, 3.5f), 0.01f), new(length / 2f, 0.94f, 2.55f));
        // The wall to the boilers, with its iron door.
        var wall = Stuff.Enamel(new(0.33f, 0.19f, 0.12f), 0.5f, 0.7f);
        b.Add(ModelKit.Box(wall, new(0.06f, 4.6f, 5.4f), 0.01f), new(0, 3.3f, 2.4f));
        for (float z = 0.2f; z < 5; z += 0.8f) b.Add(ModelKit.Box(wall, new(0.16f, 4.6f, 0.05f), 0.005f), new(0.08f, 3.3f, z));
        b.Add(ModelKit.Box(Stuff.Enamel(SteamProps.Oxblood, 0.4f), new(0.10f, 1.7f, 0.78f), 0.12f), new(0.08f, 2.0f, 3.2f));
        b.Add(ModelKit.Ring(Stuff.Metal(new(0.90f, 0.64f, 0.27f)), 0.16f, 0.03f), new(0.17f, 2.0f, 3.2f), new(0, 0, 90));
        // Of the side towards the viewer only the feet of the ribs are left.
        b.Add(ModelKit.Box(wall, new(length, 0.30f, 0.05f), 0.01f), new(length / 2f, 1.02f, 4.36f));
        for (int x = 0; x <= length; x++) b.Place(ModelKit.Box(wall, new(0.10f, 0.62f, 0.14f), 0.01f, taper: 0.6f), new(new Basis(Vector3.Right, 0.5f), new(x, 1.12f, 4.34f)));
        // The condenser lies under the walk, where the hull bends: brass ends, and the thick pipe of the spent steam into it.
        var drum = Stuff.Enamel(SteamProps.Bottle, 0.3f);
        var brass = Stuff.Metal(new(0.90f, 0.64f, 0.27f), 0.24f);
        b.Rod(drum, new(2.4f, 1.62f, 1.02f), new(6.6f, 1.62f, 1.02f), 0.40f, 40);
        foreach (float x in new[] { 2.4f, 3.8f, 5.2f, 6.6f }) b.Rod(brass, new(x - 0.04f, 1.62f, 1.02f), new(x + 0.04f, 1.62f, 1.02f), 0.45f, 40);
        foreach (float x in new[] { 3.1f, 5.9f }) b.Add(ModelKit.Box(drum, new(0.24f, 0.4f, 0.6f), 0.02f), new(x, 1.16f, 1.02f));
        // The shaft goes on to the screw, over a block that takes its push.
        b.Rod(Stuff.Metal(new(0.66f, 0.66f, 0.68f), 0.26f), new(6.4f, 1.85f, 2.6f), new(length, 1.85f, 2.6f), 0.10f, 24);
        b.Add(ModelKit.Box(drum, new(0.62f, 0.95f, 0.50f), 0.04f, taper: 0.85f), new(8.5f, 1.45f, 2.6f));
        for (int i = 0; i < 4; i++) b.Rod(brass, new(8.27f + i * 0.15f, 1.85f, 2.6f), new(8.33f + i * 0.15f, 1.85f, 2.6f), 0.21f, 24);
        // The deck lies on beams right overhead, which end at the edge of the opening above the engine, and the walk on brackets from the ribs.
        foreach (float x in new[] { 0.9f, 3.7f, 6.6f, 8.9f })
        {
            b.Add(ModelKit.Box(wall, new(0.07f, 0.26f, 1.65f), 0.01f), new(x, 5.47f, 0.725f));
            foreach (float y in new[] { 5.33f, 5.61f }) b.Add(ModelKit.Box(wall, new(0.20f, 0.03f, 1.65f), 0.005f), new(x, y, 0.725f));
        }
        b.Add(ModelKit.Box(wall, new(length, 0.32f, 0.07f), 0.01f), new(length / 2f, 5.47f, 1.58f));
        foreach (float y in new[] { 5.31f, 5.63f }) b.Add(ModelKit.Box(wall, new(length, 0.03f, 0.18f), 0.005f), new(length / 2f, y, 1.58f));
        for (int x = 1; x < length; x += 2) b.Rod(drum, new(x, 2.84f, 1.42f), new(x, 2.24f, 0.36f), 0.035f, 8);
        _stage!.AddChild(b.Build("Ship"));
        Put(SteamIron.Hull(length, 4.6f), length / 2f, 1, 1.1f);
        Put(SteamProps.ShipEngine(), 4.9f, 1, 2.6f);

        // A walk on each side at the height of the cylinders, only as wide as a man, and steep stairs down.
        const float up = 3;
        Walk(0, 0.5f, 9, 1.5f, up);
        Put(SteamIron.Railing(V(1.1f, up, 1.45f), V(8.95f, up, 1.45f)), 0, 0, 0);
        Put(SteamIron.Stairs(2, 1.2f, 0.62f), 0.55f, 1, 2.7f);

        // Pipes wherever there is room.
        Put(SteamProps.SteamPipe(0.11f, V(0.1f, 4.75f, 1.6f), V(6.2f, 4.75f, 1.6f), V(6.2f, 4.75f, 2.6f), V(6.2f, 3.75f, 2.6f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.16f, V(3.45f, 3.35f, 2.0f), V(3.45f, 3.35f, 1.60f), V(3.45f, 2.05f, 1.60f), V(3.45f, 2.05f, 1.15f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.09f, V(0.1f, 5.16f, 1.55f), V(9.0f, 5.16f, 1.55f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.08f, V(8.0f, 1.5f, 1.95f), V(8.75f, 1.5f, 1.95f), V(8.75f, 1.5f, 1.0f), V(8.75f, 5.6f, 1.0f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.06f, V(7.2f, 1.5f, 1.95f), V(7.0f, 1.5f, 1.95f), V(7.0f, 1.5f, 1.02f), V(6.6f, 1.5f, 1.02f)), 0, 0, 0);
        foreach (int i in new[] { 0, 1, 2 }) Put(SteamProps.SteamPipe(0.05f, V(0.1f, 4.95f - 0.16f * i, 0.62f), V(9.0f, 4.95f - 0.16f * i, 0.62f)), 0, 0, 0);
        Put(SteamProps.SteamPump(), 7.5f, 1, 1.95f);
        Put(SteamProps.SteamPump(), 7.5f, 1, 3.45f);
        // The front one draws from the bilge and gives to the deck; both pipes go on beyond the cut or the floor, so that none ends in the air.
        Put(SteamProps.SteamPipe(0.06f, V(7.0f, 1.5f, 3.45f), V(6.75f, 1.5f, 3.45f), V(6.75f, 0.95f, 3.45f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.06f, V(8.0f, 1.5f, 3.45f), V(8.3f, 1.5f, 3.45f), V(8.3f, 0.95f, 3.45f)), 0, 0, 0);
        // On the left what is left of the floor: the heater for the feed water, and a small boiler for the harbour.
        Put(SteamProps.UprightBoiler(), 1.95f, 1, 3.55f);
        Put(SteamProps.ExhaustHeater(), 1.75f, 1, 1.1f);
        Put(SteamProps.SteamPipe(0.06f, V(1.25f, 1.5f, 1.1f), V(0.75f, 1.5f, 1.1f), V(0.75f, 1.5f, 0.7f), V(0.75f, 2.9f, 0.7f)), 0, 0, 0);
        Put(SteamProps.SteamPipe(0.06f, V(2.25f, 1.5f, 1.1f), V(2.45f, 1.5f, 1.1f)), 0, 0, 0);
        Put(SteamProps.StopValve(), 1.6f, 3.6f, 0.9f);
        foreach (float x in new[] { 2.2f, 5.2f, 8.0f }) Put(SteamHall.Sconce(1.0f), x, 4.15f, 0.42f);
        Put(SteamHall.Pendant(0.35f, 2.4f, shadows: true), 4.0f, 5.3f, 1.62f);
        Put(CharacterModel.Create(Worker(new(0.10f, 0.14f, 0.20f))), 5.2f, 1, 3.95f, 200);
        Put(CharacterModel.Create(Worker(new(0.30f, 0.20f, 0.13f))), 7.6f, up, 1.12f, 20);
    }
}
