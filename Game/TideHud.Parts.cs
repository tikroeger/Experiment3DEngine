using System;
using System.Linq;
using Godot;
using Sim;
using Tide;

// The drawn parts of the screen: the house with the sea in it, the cards of the party, and the token drawn for a test.
public partial class TideHud
{
    /// <summary>
    /// The house cut open from the side, with the sea outside and what of it is inside: how much time is left is read from
    /// this and from the rooms, and from no clock.
    /// </summary>
    private partial class HouseGauge : Control
    {
        public required TideGame Game;
        public required TideHud Hud;
        private const int West = 10, East = 31, Columns = East - West + 1;
        private readonly float[,] _inside = new float[3, Columns];
        private double _look;
        private static readonly string[] Floors = { "cellar", "ground floor", "upstairs", "roof" };

        public override void _Process(double delta)
        {
            if ((_look -= delta) > 0) return;
            _look = 0.4;
            for (int f = 0; f < 3; f++)
            for (int x = 0; x < Columns; x++)
            {
                // Walls have no water in them: the deepest of a few places in a row stands for it.
                double deep = 0;
                foreach (int z in new[] { 12, 15, 20, 23 }) deep = Math.Max(deep, Game.DepthAt(new Int3(West + x, 1 + 3 * f, z)));
                _inside[f, x] = (float)Math.Min(deep, 3);
            }
        }

        public override void _Draw()
        {
            var font = GetThemeDefaultFont();
            DrawStyleBox(Panel(Ink), new Rect2(Vector2.Zero, Size));
            const float left = 92, right = 286, bottom = 200, metre = 14.5f;
            float X(double x) => left + 16 + (float)((x - West) / Columns) * (right - left - 32);
            float Y(double y) => bottom - (float)y * metre;
            // The sea on both sides of the house.
            float sea = Y(Math.Min(Game.SeaLevel, 12.8));
            var water = new Color(Sea, 0.55f);
            DrawRect(new Rect2(left, sea, 14, bottom - sea), water);
            DrawRect(new Rect2(right - 14, sea, 14, bottom - sea), water);
            for (int f = 0; f < 3; f++)
            {
                float floor = Y(1 + 3 * f);
                for (int x = 0; x < Columns; x++)
                    if (_inside[f, x] > 0.02f) DrawRect(new Rect2(X(West + x), floor - _inside[f, x] * metre, (right - left - 32) / Columns + 0.5f, _inside[f, x] * metre), water);
                DrawRect(new Rect2(X(West), Y(4 + 3 * f), X(East + 1) - X(West), 3 * metre), new Color(Paper, 0.45f), false, 1.5f);
            }
            DrawLine(new Vector2(left - 4, sea), new Vector2(right + 4, sea), Sea, 2);
            // The next floor to go under is written brighter.
            int next = Game.SeaLevel < 4 ? 0 : Game.SeaLevel < 7 ? 1 : Game.SeaLevel < 10 ? 2 : 3;
            for (int f = 0; f < 4; f++)
                DrawString(font, new Vector2(10, Y(1 + 3 * f) - (f == 3 ? 4 : 15)), Floors[f], fontSize: 13, modulate: f == next ? Sea : f < next ? new Color(Dim, 0.6f) : Paper);
            foreach (var agent in Game.Sim.Agents.OrderBy(a => a.Team == Game.DrownedTeam ? 0 : 1))
            {
                if (agent.TakenOut || !Hud.Knows(agent)) continue;
                var at = new Vector2(Math.Clamp(X(agent.X), left + 4, right - 4), Y(agent.Y) - 7);
                DrawCircle(at, 5.5f, new Color(0, 0, 0, 0.6f), antialiased: true);
                DrawCircle(at, 4.2f, TideProps.ColorOf(Game, agent), antialiased: true);
            }
            string word = Game.Ebbing ? "the sea goes out" : next == 3 ? "the sea is over the roof" : $"the sea stands {Game.SeaLevel - (1 + 3 * next):0.0} m in the {(next == 1 ? "ground floor" : next == 2 ? "upper floor" : "cellar")}";
            if (Game.SeaLevel < 1) word = "the sea has not come in yet";
            DrawString(font, new Vector2(12, 18), word.Replace("in the", Game.SeaLevel >= 4 ? "over the" : "in the"), fontSize: 13, modulate: Sea);
        }
    }

    /// <summary>One of the party: wounds, nerve, the lantern and its oil, and what they are doing.</summary>
    private partial class MemberCard : Control
    {
        public required TideGame Game;
        public required TideHud Hud;
        public required int Index;
        public event Action<bool>? Clicked;

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } button) return;
            Clicked?.Invoke(button.ButtonIndex == MouseButton.Right);
            AcceptEvent();
        }

        public override void _Draw()
        {
            var who = Game.Party[Index];
            var font = GetThemeDefaultFont();
            var color = TideProps.PartyColors[Index];
            bool selected = Hud.Selected(Index), gone = who.State is MemberState.Drowned or MemberState.Away;
            DrawStyleBox(Panel(selected ? new Color(0.09f, 0.17f, 0.21f, 0.95f) : Ink, border: who.State == MemberState.Down ? Bad : selected ? color : new Color(1, 1, 1, 0.08f)), new Rect2(Vector2.Zero, Size));
            DrawCircle(new Vector2(22, 23), 11, gone ? Dim : color, antialiased: true);
            DrawString(font, new Vector2(18, 29), $"{Index + 1}", fontSize: 15, modulate: new Color(0.05f, 0.06f, 0.1f));
            DrawString(font, new Vector2(40, 22), who.Name, fontSize: 17, modulate: gone ? Dim : Paper);
            DrawString(font, new Vector2(40, 37), $"{who.Profile.Role}{(who.Profile.Dressings > 0 ? $", {who.Dressings} dressings" : "")}", fontSize: 12, modulate: Dim);
            if (gone)
            {
                DrawString(font, new Vector2(14, 72), who.State == MemberState.Away ? "in the boat" : "THE SEA HAS TAKEN", fontSize: 16, modulate: who.State == MemberState.Away ? Good : Bad);
                return;
            }
            Pips(font, 56, "wounds", who.Wounds, who.Profile.Wounds, Bad);
            Pips(font, 74, "nerve", who.Nerve, who.Profile.Nerve, new Color(0.62f, 0.78f, 1f));

            var lamp = Game.LampOf(who);
            DrawString(font, new Vector2(14, 96), "lantern", fontSize: 12, modulate: Dim);
            if (lamp == null) DrawString(font, new Vector2(70, 96), "none", fontSize: 13, modulate: Dim);
            else
            {
                float part = (float)TideGame.OilIn(lamp) / TideGame.Holds(lamp);
                DrawRect(new Rect2(70, 88, 110, 8), new Color(1, 1, 1, 0.12f));
                DrawRect(new Rect2(70, 88, 110 * part, 8), !lamp.IsOn ? new Color(Dim, 0.7f) : part < 0.15f ? Bad : Gold);
                DrawString(font, new Vector2(188, 97), lamp.IsOn ? $"{TideGame.OilIn(lamp)} s" : "OUT", fontSize: 13, modulate: lamp.IsOn ? Paper : Bad);
            }
            var (word, tone) = Doing(who);
            DrawString(font, new Vector2(14, 119), word, HorizontalAlignment.Left, Size.X - 24, 14, tone);
        }

        private void Pips(Font font, float y, string name, double have, int most, Color color)
        {
            DrawString(font, new Vector2(14, y), name, fontSize: 12, modulate: Dim);
            for (int i = 0; i < most; i++)
            {
                var at = new Vector2(76 + i * 17, y - 4);
                DrawCircle(at, 6, new Color(1, 1, 1, 0.12f), antialiased: true);
                double part = Math.Clamp(have - i, 0, 1);
                if (part > 0.05) DrawCircle(at, 6 * (float)Math.Sqrt(part), color, antialiased: true);
            }
        }

        private (string, Color) Doing(Member who)
        {
            if (who.CarriedBy >= 0) return ($"carried by {Game.Party[who.CarriedBy].First}", Bad);
            if (who.State == MemberState.Down) return (Game.DepthAt(who.Agent.Cell) > 0.4 ? "DOWN AND DROWNING" : "DOWN", Bad);
            if (who.State == MemberState.Frightened) return ("terrified, does not listen", Bad);
            var agent = who.Agent;
            string held = string.Join(" and the ", Game.RelicsOf(agent).Select(Game.Label));
            if (held.Length > 0) held = $"  -  has the {held}";
            if (who.Carrying is { } other) return ($"carries {other.First}", Gold);
            string? work = agent.Moving ? null : agent.InteractVerb switch
            {
                TideVerbs.Search => "searching ...", TideVerbs.Study => "reading ...", TideVerbs.Force => "forcing the door ...", TideVerbs.Fill => "pouring oil ...",
                { } verb when verb.StartsWith(TideVerbs.NameOne, StringComparison.Ordinal) => "naming ...", _ => agent.Job != null ? "helping ..." : null,
            };
            if (work != null) return (work + held, Gold);
            if (!Game.IsLit(agent.Cell)) return ((Game.HasCompany(who) ? "in the dark" : "ALONE IN THE DARK") + held, new Color(0.55f, 0.72f, 1f));
            return ((agent.Moving ? "walking" : "waiting") + held, Paper);
        }
    }

    /// <summary>What came out of the bag for a test of skill, against the chance there was.</summary>
    private partial class DrawCard : Control
    {
        private TideCheck? _check;
        private double _age = 100;

        public void Show(TideCheck check) => (_check, _age) = (check, 0);
        public void Forget() => _age = 100;

        public override void _Process(double delta)
        {
            _age += delta;
            Visible = _age < 5;
            if (Visible) QueueRedraw();
        }

        public override void _Draw()
        {
            if (_check is not { } c) return;
            var font = GetThemeDefaultFont();
            float turn = (float)Math.Min(_age / 0.35, 1);
            var tone = c.Success ? Good : Bad;
            DrawStyleBox(Panel(Ink, border: new Color(tone, turn)), new Rect2(Vector2.Zero, Size));
            // The token turns over.
            DrawSetTransform(new Vector2(52, 48), 0, new Vector2(Math.Abs(1 - 2 * turn) * 0.95f + 0.05f, 1));
            DrawCircle(Vector2.Zero, 34, new Color(0.80f, 0.76f, 0.66f), antialiased: true);
            DrawCircle(Vector2.Zero, 29, turn < 0.5f ? new Color(0.30f, 0.34f, 0.36f) : new Color(0.16f, 0.22f, 0.26f), antialiased: true);
            if (turn > 0.5f)
            {
                string sign = c.Token switch { "gull" => "gull", "undertow" => "under", _ => c.Token };
                int size = sign.Length > 2 ? 18 : 28;
                float wide = font.GetStringSize(sign, fontSize: size).X;
                DrawString(font, new Vector2(-wide / 2, size * 0.36f), sign, fontSize: size, modulate: tone);
            }
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            string what = c.Token switch
            {
                "gull" => "The gull: always succeeds.", "undertow" => "The undertow: always fails.",
                _ => $"{c.Skill} {c.Value} {(c.Modifier < 0 ? "-" : "+")} {Math.Abs(c.Modifier)} = {c.Value + c.Modifier}, needed {c.Difficulty}.",
            };
            DrawString(font, new Vector2(104, 34), $"{c.Who.First}: {(c.Success ? "it works" : "it fails")}", fontSize: 20, modulate: tone);
            DrawString(font, new Vector2(104, 58), what, fontSize: 15, modulate: Paper);
            DrawString(font, new Vector2(104, 80), $"The chance was {c.Percent} %.", fontSize: 13, modulate: Dim);
        }
    }
}
