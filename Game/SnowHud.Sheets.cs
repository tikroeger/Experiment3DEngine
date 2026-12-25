using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SnowDay;

// The pages: the beginning, the help, and the evening with its shop.
public partial class SnowHud
{
    public enum Page { None, Intro, Help, Evening }

    /// <summary>Which page is on show.</summary>
    public Page Shown { get; private set; }
    public bool SheetShown => Shown != Page.None;

    /// <summary>The page was put away by its button; "Sleep" was; something of <see cref="Offers"/> was clicked.</summary>
    public event Action? Closed, Slept;
    public event Action<int>? Bought;

    /// <summary>What is sold in the evening; its place in the list, from 1, is its key.</summary>
    public static readonly IReadOnlyList<(Upgrade Upgrade, string Name)> Offers = new[]
    {
        (Upgrade.Shovel, "Bigger shovel"),
        (Upgrade.Thermos, "Bigger thermos"),
        (Upgrade.Salt, "Bag of salt"),
        (Upgrade.Blower, "Snow blower"),
        (Upgrade.Boots, "Higher boots"),
        (Upgrade.Fuel, "Fuel"),
    };

    public void CloseSheet()
    {
        _sheet.Close();
        Shown = Page.None;
    }

    public void ShowIntro()
    {
        Shown = Page.Intro;
        _sheet.Show("Snow Day",
            $"It has snowed all night, and the bus to work leaves at [b]{SnowDayGame.FormatClock(SnowDayGame.WorkStart)}[/b]. You are Dad. Dig a way from the house to the bus stop.\n\n"
            + $"{Tint(C.Accent, "[b]Start here:[/b]")} click the deep snow outside the front door to shovel it. Click clear ground to walk.\n"
            + $"{Tint(C.Accent, "[b]Shovelling costs energy.[/b]")} It comes back while you rest indoors.\n"
            + $"{Tint(C.Accent, "[b]Too late?[/b]")} Another bus comes every {BusService.Interval} minutes, but it pays less.",
            720, ("Begin", "play", () => Closed?.Invoke()));
    }

    public void ShowHelp()
    {
        Shown = Page.Help;
        string Row(string key, string what) => $"[cell]{Key(key)}    [/cell][cell]{what}      [/cell]";
        string About(string what, string text) => $"{Tint(C.Accent, $"[b]{what}[/b]")} {text}\n";
        _sheet.Show("Help",
            "[b]Click[/b] deep snow to shovel it, other ground to walk there. [b]Right click[/b] shovels shallow snow too.\n\n"
            + "[table=4]"
            + Row("J K", "promise to help who asks") + Row("Space", "back to Dad")
            + Row("T", "throw salt; Esc puts it away") + Row("V", "walls up or down")
            + Row("B", "snow blower on or off") + Row("W A S D", "move the view")
            + Row("Enter", "end a free morning, or sleep") + Row("Q E", "turn the view")
            + Row("1 to 6", "buy in the evening") + Row("Z X", "tilt the view")
            + Row("Esc", "pause") + Row("Wheel", "nearer or farther")
            + "[/table]\n\n"
            + About("Energy", $"comes back indoors. Outdoors you catch your breath while standing still, but only up to {SnowDayGame.BreathLimit:0}.")
            + About("Buses", $"come at {SnowDayGame.FormatClock(BusService.First)} and then every {BusService.Interval} minutes. The later the bus, the lower the pay.")
            + About("Promises", $"pay when the marked snow is gone. Break one, and they do not ask again for {JobBoard.GrudgeDays} days.")
            + About("Salt", $"melts a patch of snow within {SnowDayGame.SaltReach} steps of Dad over half an hour.")
            + About("The snow blower", $"is fast but needs fuel. Before {SnowDayGame.FormatClock(SnowDayGame.QuietUntil)} its noise costs a fine of {SnowDayGame.NoiseFine}.")
            + (Game.Level.Hint == "" ? "" : About(Game.Level.Name + ":", Game.Level.Hint + ".")),
            860, ("Go on", "play", () => Closed?.Invoke()));
    }

    /// <summary>How the day went, what can be bought, and what tomorrow brings.</summary>
    /// <param name="note">What came of the last thing clicked here.</param>
    public void ShowEvening(string note = "")
    {
        if (Game.Summary is not { } day) return;
        Shown = Page.Evening;
        string bus = day.Bus is { } taken ? SnowDayGame.FormatClock(taken) : "";
        bool late = day.Bus > SnowDayGame.WorkStart;
        var (title, how) = Game.Weekend ? ("A day off", "")
            : day.Bus == null ? ("Snowed in", "No bus, and no work today.")
            : late ? ("Late for work", $"You took the {bus} bus and lost {SnowDayGame.Wage(SnowDayGame.WorkStart) - day.Wage} in wages.")
            : ("On time", $"At the stop by {SnowDayGame.FormatClock(day.ArrivalClock)}, on the {bus} bus.");

        // Left: the day.
        static string Line(string what, int amount) => $"[cell]{what}      [/cell][cell][right]{Tint(amount < 0 ? C.Bad : C.Good, amount < 0 ? $"−{-amount}" : $"+{amount}")}[/right][/cell]";
        string account = $"{Tint(C.Accent, $"[b]{Calendar.Weekday(day.Day)}, day {day.Day}[/b]")}\n{(how == "" ? "" : how + "\n")}\n[table=2]";
        if (!Game.Weekend) account += Line($"Worked {day.HoursWorked:0.0} hours", day.Wage);
        foreach (var job in Game.Board.Jobs.Where(j => j.State == JobState.Done)) account += Line(job.Client, job.Pay);
        account += Line("House upkeep", -day.Upkeep);
        if (Game.Fine > 0) account += Line($"Fine for noise before {SnowDayGame.FormatClock(SnowDayGame.QuietUntil)}", -Game.Fine);
        account += "[/table]\n";
        foreach (var job in Game.Board.Jobs.Where(j => j.State == JobState.Broken)) account += Tint(C.Bad, $"{job.Client} was let down and will not ask again for a while.") + "\n";
        account += $"\n{Tint(C.Accent, "[b]Tomorrow[/b]")}\n{Calendar.Weekday(day.Day + 1)}{(Calendar.IsWeekend(day.Day + 1) ? ", no work" : "")}. {Describe(Calendar.WeatherOn(day.Day + 1))}.";
        if (Game.MovesTonight) account += $"\n{Tint(C.Accent, $"The family is moving to {Game.Level.Next!.Name.ToLowerInvariant()}!")}";

        // Right: the shop.
        var shop = new VBoxContainer();
        shop.AddThemeConstantOverride("separation", Ui.Gap);
        var purse = Ui.RichText(470);
        purse.Text = $"{Tint(C.Accent, "[b]Buy something?[/b]")}  You have [b]{Tint(Game.Money < 0 ? C.Bad : C.Text, Amount(Game.Money))}[/b].{(note == "" ? "" : $"  {Tint(C.Good, note)}")}";
        shop.AddChild(purse);
        for (int i = 0; i < Offers.Count; i++)
            if (Offers[i].Upgrade != Upgrade.Fuel || Game.HasBlower) shop.AddChild(OfferButton(i));

        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 32);
        var left = Ui.RichText(380);
        left.Text = account;
        columns.AddChild(left);
        columns.AddChild(shop);
        _sheet.Show(title, columns, 882, ("Sleep", "lamp", () => Slept?.Invoke()));
    }

    private static string Amount(int money) => money < 0 ? $"−{-money}" : $"{money}";

    private Button OfferButton(int index)
    {
        var (upgrade, name) = Offers[index];
        int? cost = Game.NextCost(upgrade);
        bool can = cost <= Game.Money;
        var button = Ui.Button("", () => Bought?.Invoke(index));
        button.Name = $"Buy{upgrade}";
        button.CustomMinimumSize = new Vector2(470, 56);
        button.Disabled = !can;
        var ink = can ? C.Text : C.Dim;

        var words = Ui.RichText(0);
        words.Text = $"{Tint(can ? C.Accent : C.Dim, $"[b]{index + 1}[/b]")}  {Tint(ink, $"[b]{name}[/b]")}\n{Minor(Tint(C.Dim, About(upgrade)))}";
        words.Position = new Vector2(14, 6);
        button.AddChild(words);

        var price = new Label
        {
            Text = cost is { } money ? $"{money}" : upgrade is Upgrade.Salt or Upgrade.Fuel or Upgrade.Blower ? "Enough" : "Best there is",
            MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        price.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, margin: 14);
        price.AddThemeFontOverride("font", Ui.Bold);
        price.AddThemeFontSizeOverride("font_size", cost == null ? Ui.Small : Ui.Large);
        price.AddThemeColorOverride("font_color", cost == null ? C.Dim : can ? C.Accent : C.Bad);
        button.AddChild(price);
        button.TooltipText = cost == null ? "" : can ? $"Buy it for {cost}" : $"You need {cost - Game.Money} more";
        return button;
    }

    private string About(Upgrade upgrade) => upgrade switch
    {
        Upgrade.Shovel => "More snow with every scoop",
        Upgrade.Thermos => Game.ThermosLevel + 1 < SnowDayGame.ThermosEnergy.Length ? $"Energy up to {SnowDayGame.ThermosEnergy[Game.ThermosLevel + 1]}" : "More energy",
        Upgrade.Salt => $"Melts a patch of snow. You have {Game.Salt} of {SnowDayGame.MaxSalt}",
        Upgrade.Blower => "Fast and easy, but loud and thirsty",
        Upgrade.Boots => "Wade through deeper snow, which is tiring",
        _ => $"Fills up the snow blower: {Game.Fuel} of {SnowDayGame.FuelTank} left",
    };
}
