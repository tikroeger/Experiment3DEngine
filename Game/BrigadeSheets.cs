using System;
using System.Linq;
using Brigade;
using Godot;
using static BrigadeHud;

/// <summary>The big sheets over the picture: which call to go to, the arrival, the help, and what came of it.</summary>
public partial class BrigadeSheets : Control
{
    private RichTextLabel _text = null!;
    private PanelContainer _box = null!;
    private ColorRect _veil = null!;

    public bool Shown => _box.Visible;
    /// <summary>The list of calls is shown: 1, 2 and 3 choose one.</summary>
    public bool Choosing { get; private set; }
    /// <summary>A call was clicked in the list.</summary>
    public event Action<string>? Chosen;

    public BrigadeSheets()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _veil = new ColorRect { Color = new Color(0.03f, 0.02f, 0.04f, 0.55f), Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _veil.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_veil);
        (_box, _text) = TextBox(this, 17, 820, 28, Gold);
        _box.GrowHorizontal = _box.GrowVertical = GrowDirection.Both;
        _box.Visible = false;
        _text.MetaClicked += meta => Chosen?.Invoke(meta.AsString());
    }

    public void Close() => Choosing = _veil.Visible = _box.Visible = false;

    private void Show(string text, bool choosing = false)
    {
        Choosing = choosing;
        // Only the list has something to click on; elsewhere a click goes through and closes the sheet.
        _text.MouseFilter = choosing ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        _text.Text = text;
        _veil.Visible = _box.Visible = true;
        _box.ResetSize();
        _box.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
    }

    private static string Title(string text) => $"[center][font_size=34]{Tint(Gold, text)}[/font_size][/center]\n\n";
    private static string Key(string keys) => Tint(Gold, keys);

    /// <param name="saved">There is a quick save to go on from.</param>
    public void ShowCalls(bool saved)
    {
        string text = Title("Hold the Stairs") + "[center]Night duty at the fire station, some time around 1910. Four people, one engine. The bell rings.[/center]\n\n";
        string[] grades = { "an easy call", "a middling one", "a hard one" };
        var calls = CallBook.Load().Calls;
        for (int i = 0; i < calls.Length; i++)
            text += $"{Key($"{i + 1}")}   [url={calls[i].Name}][b]{calls[i].Title}[/b][/url]   {Tint(Dim, grades[Math.Min(i, 2)])}\n      {calls[i].Text}\n\n";
        Show(text + $"[center]{Tint(Good, "Press 1, 2 or 3, or click")}      {(saved ? Tint(Good, "F9: go on from the last quick save") : "")}[/center]", choosing: true);
    }

    public void ShowArrival(BrigadeGame game)
    {
        string words = string.Join("\n", game.Setup.Words.Select(w => $"   \"{w.Text}\""));
        string crew = string.Join("\n", game.Crew.Select(c => $"   {Key($"{c.Id + 1}")} {Tint(BrigadeProps.CrewColors[c.Id], $"{c.Name}, {c.Profile!.Trade}.")} {c.Profile.About}"));
        Show(Title(game.Call.Title) + $"{game.Call.Text} In the street people in nightshirts are all talking at once:\n\n{words}\n   {Tint(Bad, $"From the street you see fire: {Burning(game)}.")}\n\n{crew}\n\n"
            + $"{Tint(Gold, "People first.")} Click somebody to fetch them out. Search rooms ({Key("F")}): children hide, and neighbours do not know everything.\n"
            + $"{Tint(Gold, "Every door is a decision.")} A shut door holds fire and smoke back for minutes. An open one feeds them. The hose keeps its doors open.\n"
            + $"{Tint(Gold, "Smoke fills the stairs from above.")} Open the hatch over the stairs ({Key("O")}) and it goes out there.\n"
            + $"{Tint(Gold, "Get out in time.")} Boards that flicker red are about to fall, and the stairs are the only way.\n\n"
            + $"{Key("Space")} stops time, and you can give orders while it stands.   {Key("H")} all keys.\n\n[center]{Tint(Good, "Click to begin. Time stands still: give the first orders, then press Space")}[/center]");
    }

    /// <summary>"kitchen, second floor, left", for each room in which it began: the windows show it.</summary>
    public static string Burning(BrigadeGame game) => string.Join("; ", game.Setup.Burning.Select(b => game.PlaceLabel(game.World.Zones[b].Bounds.Min)));

    public void ShowHelp(BrigadeGame game) => Show(Title("Help")
        + $"{Key("Left click")}  go there, or do what the words beside the mouse say      {Key("Right click")}  everything that can be done there\n"
        + $"{Key("1 2 3 4")}  choose somebody (with {Key("Shift")} one more)      {Key("5")}  all four\n"
        + $"{Key("Space")}  stop time      {Key(",")} {Key(".")}  slower, faster\n\n"
        + $"{Key("F")}  search the room under the mouse      {Key("L")}  get out, with whoever you lead or carry\n"
        + $"{Key("C")}  crawl: slow, but the air near the floor is better      {Key("T")}  shut doors behind you, or leave them open\n"
        + $"{Key("O")}  open the hatch above the stairs, from the top landing      {Key("G")}  put down the nozzle, or whoever you carry\n"
        + $"{Key("Backspace")}  stop, and shut the nozzle\n\n"
        + $"{Tint(Water, "The hose:")} click the brass nozzle by the engine to take it. Whoever has it: {Key("right click")} sends the water there, until told otherwise. A second one "
        + "helps (choose them, then click the one with the nozzle): stronger, farther, faster. The tank is soon empty; somebody has to connect the hydrant.\n"
        + $"{Tint(Water, "Doors:")} the crew feel a door before they go through. {Tint(Bad, "Hot")}: they stop and tell you; send them again and they go. Locked: Magda breaks it in three seconds, the others need nine.\n"
        + $"{Tint(Water, "People:")} adults walk by themselves if they dare; children and those who have fainted are carried, the old need a hand. No way down any more: open or smash a window and jump into the sheet. It hurts. A {Key("?")} in a room: somebody is said to be there, and nobody has seen them yet.\n\n"
        + $"{Key("Tab")}  back to the floor of the one chosen      {Key("PageUp PageDown")} or {Key("R V")}  look at another floor      {Key("B")}  walls up or down\n"
        + $"{Key("W A S D")}  move the view      {Key("Q E")}  turn it      {Key("Z X")}  tilt it      {Key("Mouse wheel")}  nearer or farther\n"
        + $"{Key("Enter")}  end the call, when the whole crew is outside      {Key("F5")}  quick save      {Key("F9")}  quick load      {Key("F8")}  other call\n\n"
        + $"[center]{Tint(Dim, $"{game.Call.Title}, night {game.Options.Seed}")}\n{Tint(Good, "Click to go on")}[/center]");

    public void AskEnd(BrigadeGame game)
    {
        int known = game.StillInside.Count();
        int rooms = game.World.Zones.All.Count(z => z.HasTag("room")) - game.Searched.Count;
        Show(Title("Is everybody out?")
            + $"[center]{(known > 0 ? Tint(Bad, known == 1 ? $"{game.StillInside.First().FullName} is known to be still inside." : $"{known} people are known to be still inside.") : "Nobody is known to be still inside.")}\n"
            + $"{(rooms > 0 ? rooms == 1 ? "One room was never searched." : $"{rooms} rooms were never searched." : "Every room was searched.")}\n\nWhoever is left in there is given up.\n\n"
            + $"{Tint(Good, "Enter: end the call")}      {Tint(Dim, "anything else: go on")}[/center]");
    }

    /// <summary>What happened, what it was worth and why, and the way to another try.</summary>
    public void ShowEnd(BrigadeGame game, CallResult r)
    {
        string text = Title(r.Title) + $"[center]{r.Why} {r.Saved} of {r.People} saved, {r.Standing}% of the house stands, {r.Seconds / 60}:{r.Seconds % 60:00} minutes.   {Tint(Gold, $"{r.Points} of {r.Best} points")}[/center]\n\n";
        var saved = game.Residents.Where(p => Fine(p)).ToList();
        if (saved.Count > 0) text += $"{Tint(Good, "Saved:")} {string.Join(", ", saved.Select(p => p.FullName))}\n";
        foreach (var p in game.Residents.Where(p => !Fine(p)))
        {
            string how = p.State == PersonState.Dead ? $"died of {BrigadeGame.Cause(p)}" : "left behind";
            text += $"{Tint(Bad, "Lost:")} {p.FullName}, {CallSetup.FlatLabel(p.Flat)}, {how}{(p.Found || p.Reported ? "" : Tint(Dim, " - nobody knew"))}\n";
        }
        text += r.CrewLost == 0 ? Tint(Good, "The whole crew came home.") + "\n" : Tint(Bad, $"{r.CrewLost} of the crew did not come home.") + "\n";
        text += Tint(Dim, r.Soaked > 60 ? "What did not burn is wet through." : r.Soaked > 15 ? "Some of it is wet." : "Hardly anything is wet.") + "\n\n";

        // Not everything fits: what went wrong comes first, and the rest fills up.
        var told = game.Story.Select((n, i) => (Notice: n, Index: i)).OrderByDescending(n => n.Notice.Bad).ThenBy(n => n.Index).Take(StoryLines).OrderBy(n => n.Index).Select(n => n.Notice).ToList();
        if (told.Count > 0) text += Tint(Gold, "HOW IT WENT") + "\n";
        foreach (var n in told)
        {
            int at = Math.Max(0, (int)game.SecondsOf(n));
            text += $"   {Tint(Dim, $"{at / 60}:{at % 60:00}")}   {(n.Bad ? Tint(new Color(1f, 0.66f, 0.55f), n.Text) : n.Text)}\n";
        }
        if (game.Lesson is { Length: > 0 } lesson) text += $"\n{Tint(Gold, "What made the difference:")} {lesson}\n";
        Show(text + $"\n[center]{Tint(Good, "R: the same night again      N: another night at this house")}\n{Tint(Dim, "F8: other call      F9: back to the last quick save")}[/center]");

        bool Fine(Person p) => p.State == PersonState.Safe || p.State != PersonState.Dead && game.Sim.Fire.BurningCount == 0;
    }

    private const int StoryLines = 12;
}
