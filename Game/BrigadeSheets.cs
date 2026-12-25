using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;

/// <summary>The pages over the picture: which call to go to, the arrival, the help, a question, and what came of it. Keys are up to the scene.</summary>
public partial class BrigadeSheets : Control
{
    public enum Page { None, Calls, Arrival, Help, Question, End, Trouble }

    private static UiColours C => Ui.Colours;
    private Sheet _sheet = null!;

    /// <summary>The page on show.</summary>
    public Page On { get; private set; }
    public bool Shown => On != Page.None;

    /// <summary>A call was chosen from the list.</summary>
    public event Action<string>? Chosen;
    /// <summary>The buttons: put the page away, end the call, the same night again, another night, the list of calls, the last save.</summary>
    public event Action? Closed, EndAsked, Again, Another, CallsAsked, LoadAsked;

    public static BrigadeSheets Create()
    {
        var sheets = new BrigadeSheets { Name = "Sheets", MouseFilter = MouseFilterEnum.Ignore };
        sheets.SetAnchorsPreset(LayoutPreset.FullRect);
        sheets.AddChild(sheets._sheet = Sheet.Create());
        return sheets;
    }

    public void Close()
    {
        On = Page.None;
        _sheet.Close();
    }

    /// <summary>For scripts: where the page is.</summary>
    public Rect2 PageAt => _sheet.GetChildren().OfType<PanelContainer>().Last().GetGlobalRect();

    private void Show(Page page, string title, string text, float width, params (string, string, Action)[] answers)
    {
        On = page;
        _sheet.Show(title, text, width, answers);
    }

    private static string Lead(string text) => Ui.Tint(C.Accent, $"[b]{text}[/b]");
    private static string Small(string text) => $"[font_size={Ui.Small}]{text}[/font_size]";

    /// <param name="saved">There is a quick save to go on from.</param>
    /// <param name="back">There is something to go back to.</param>
    public void ShowCalls(bool saved, bool back)
    {
        On = Page.Calls;
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 16);
        var about = Ui.RichText(820);
        about.Text = "[center]Night duty at the fire station, some time around 1910. Four people, one engine. The bell rings.[/center]";
        rows.AddChild(about);
        string[] grades = { "Easy.", "Middling.", "Hard." };
        var calls = CallBook.Load().Calls;
        for (int i = 0; i < calls.Length; i++)
        {
            var call = calls[i];
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 18);
            var button = Ui.Button($"{i + 1}   {call.Title}", () => Chosen?.Invoke(call.Name));
            button.CustomMinimumSize = new Vector2(290, 60);
            button.Alignment = HorizontalAlignment.Left;
            var words = Ui.RichText(512);
            words.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            words.Text = $"{Lead(grades[Math.Min(i, 2)])} {call.Text}";
            row.AddChild(button);
            row.AddChild(words);
            rows.AddChild(row);
        }
        var answers = new List<(string, string, Action)>();
        if (back) answers.Add(("Back", "undo-2", () => Closed?.Invoke()));
        if (saved) answers.Add(("Load the last save", "folder-open", () => LoadAsked?.Invoke()));
        _sheet.Show("Hold the Stairs", rows, 820, answers.ToArray());
    }

    public void ShowArrival(BrigadeGame game)
    {
        int said = game.Setup.Words.Sum(w => w.Count);
        string crew = string.Join("\n", game.Crew.Select(c => $"{Ui.Key($"{c.Id + 1}")}  {Ui.Tint(BrigadeProps.CrewColors[c.Id], $"[b]{c.Name}[/b], {c.Profile!.Trade}.")} {c.Profile.About}"));
        Show(Page.Arrival, game.Call.Title,
            $"{game.Call.Text} {Ui.Tint(C.Bad, $"From the street you see fire: {Burning(game)}.")}\n\n"
            + $"The neighbours speak of [b]{said} people[/b] inside. The plan at the top right shows where; put the mouse on a flat to read what they said.\n\n"
            + crew + "\n\n"
            + $"{Lead("Start here:")} time stands still. The box at the top left names the first orders, one after the other. Then press {Ui.Key("Space")} and time runs.",
            800, ("Begin", "play", () => Closed?.Invoke()));
    }

    /// <summary>"kitchen, second floor, left", for each room in which it began: the windows show it.</summary>
    public static string Burning(BrigadeGame game) => string.Join("; ", game.Setup.Burning.Select(b => game.PlaceLabel(game.World.Zones[b].Bounds.Min)));

    public void ShowHelp(BrigadeGame game)
    {
        const string gap = "[font_size=6] [/font_size]\n";
        string Row(string key, string what) => $"[cell]{Ui.Key(key)}    [/cell][cell]{what}      [/cell]";
        Show(Page.Help, "Help",
            "[b]Click[/b] to walk, or to do what the words beside the mouse say. [b]Right click[/b] for everything that can be done there.\n" + gap
            + "[table=4]"
            + Row("1 2 3 4", "choose somebody; Shift: one more") + Row("5", "all four")
            + Row("F", "search the room under the mouse") + Row("L", "get out, with whoever they lead or carry")
            + Row("O", "open the hatch over the stairs") + Row("G", "put down the nozzle or a person")
            + Row("C", "crawl: slow, but better air") + Row("T", "shut doors behind them, or not")
            + Row("Space", "stop time") + Row("Comma", "slower; full stop: faster")
            + Row("Backspace", "stop, and shut the nozzle") + Row("Enter", "end the call, when all four are outside")
            + Row("R V", "one floor up, one down") + Row("Tab", "back to the floor of the one chosen")
            + Row("B", "walls up or down") + Row("W A S D", "move the view")
            + Row("Q E", "turn the view") + Row("Z X, wheel", "tilt; nearer or farther")
            + Row("F5  F9", "save, load") + Row("F8", "another call")
            + "[/table]\n" + gap
            + $"{Lead("Hose:")} whoever has the nozzle points it with a [b]right click[/b]. A second one helps: choose them and click the one with the nozzle. The tank is soon empty; connect the hydrant.\n"
            + $"{Lead("Doors")} hold fire and smoke back for minutes while they are shut. The crew feel each door first. If it is {Ui.Tint(C.Bad, "hot")} they stop; send them again and they go. Magda breaks a locked one in three seconds, the others need nine.\n"
            + $"{Lead("Smoke")} fills the stairs from above, until the hatch is open. Boards that flicker red are about to fall.\n"
            + $"{Lead("People:")} adults walk if they dare, children and the unconscious are carried. A {Ui.Key("?")} in a room: somebody is said to be there. Neighbours do not know everything, and children hide: search.\n"
            + $"{Lead("No way down?")} Open or smash a window and jump into the sheet. It hurts.\n"
            + Small(Ui.Tint(C.Dim, $"{game.Call.Title}, night {game.Options.Seed}")),
            1040, ("Go on", "play", () => Closed?.Invoke()));
    }

    public void AskEnd(BrigadeGame game)
    {
        int known = game.StillInside.Count();
        int rooms = game.World.Zones.All.Count(z => z.HasTag("room")) - game.Searched.Count;
        Show(Page.Question, "Is everybody out?",
            $"[center]{(known > 0 ? Ui.Tint(C.Bad, known == 1 ? $"{game.StillInside.First().FullName} is known to be still inside." : $"{known} people are known to be still inside.") : "Nobody is known to be still inside.")}\n"
            + $"{(rooms > 0 ? rooms == 1 ? "One room was never searched." : $"{rooms} rooms were never searched." : "Every room was searched.")}\n\nWhoever is left in there is given up.[/center]",
            560, ("End the call", "list-checks", () => EndAsked?.Invoke()), ("Go on", "play", () => Closed?.Invoke()));
    }

    /// <summary>Something that has to be said while another page is up: no message is seen then.</summary>
    public void ShowTrouble(string text) => Show(Page.Trouble, "", $"[center]{text}[/center]", 460, ("Back", "undo-2", () => Closed?.Invoke()));

    /// <summary>What happened, what it was worth and why, and the way to another try.</summary>
    /// <param name="saved">There is a quick save to go back to.</param>
    public void ShowEnd(BrigadeGame game, CallResult r, bool saved)
    {
        string text = $"[center]{r.Why} {r.Saved} of {r.People} saved, {r.Standing}% of the house stands, after {r.Seconds / 60}:{r.Seconds % 60:00} minutes.\n"
            + $"[font_size={Ui.Large}]{Lead($"{r.Points} of {r.Best} points")}[/font_size][/center]\n\n";
        var fine = game.Residents.Where(Fine).ToList();
        var lost = game.Residents.Where(p => !Fine(p)).ToList();
        if (fine.Count > 0) text += $"{Ui.Tint(C.Good, "[b]Saved:[/b]")} {string.Join(", ", fine.Select(p => p.FullName))}\n";
        if (lost.Count > 0) text += $"{Ui.Tint(C.Bad, "[b]Lost:[/b]")} {string.Join(", ", lost.Select(p => $"{p.FullName} {Ui.Tint(C.Dim, $"({(p.State == PersonState.Dead ? BrigadeGame.Cause(p) : "left behind")}{(p.Found || p.Reported ? "" : ", nobody knew")})")}"))}\n";
        text += r.CrewLost == 0 ? "The whole crew came home. " : Ui.Tint(C.Bad, $"{r.CrewLost} of the crew did not come home.") + " ";
        text += (r.Soaked > 60 ? "What did not burn is wet through." : r.Soaked > 15 ? "Some of it is wet." : "Hardly anything is wet.") + "\n\n";

        // Not everything fits: what went wrong comes first, and the rest fills up.
        var told = game.Story.Select((n, i) => (Notice: n, Index: i)).OrderByDescending(n => n.Notice.Bad).ThenBy(n => n.Index).Take(StoryLines).OrderBy(n => n.Index).Select(n => n.Notice).ToList();
        if (told.Count > 0) text += Lead("How it went") + "\n";
        foreach (var n in told)
        {
            int at = Math.Max(0, (int)game.SecondsOf(n));
            text += $"{Ui.Tint(C.Dim, $"{at / 60}:{at % 60:00}")}   {(n.Bad ? Ui.Tint(C.Warn, n.Text) : n.Text)}\n";
        }
        if (game.Lesson is { Length: > 0 } lesson) text += $"\n{Lead("What made the difference:")} {lesson}\n";

        var answers = new List<(string, string, Action)>
        {
            ("Same night again", "rotate-ccw", () => Again?.Invoke()), ("Another night", "sparkles", () => Another?.Invoke()), ("Another call", "house", () => CallsAsked?.Invoke()),
        };
        if (saved) answers.Add(("Load the last save", "folder-open", () => LoadAsked?.Invoke()));
        Show(Page.End, r.Title, text.TrimEnd('\n'), 860, answers.ToArray());

        bool Fine(Person p) => p.State == PersonState.Safe || p.State != PersonState.Dead && game.Sim.Fire.BurningCount == 0;
    }

    private const int StoryLines = 8;
}
