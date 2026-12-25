using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Tide;

// The drawn parts of the screen: the sea in a line, the house with the sea in it, the cards of the party, and the token drawn for a test.
public partial class TideHud
{
    /// <summary>How high the sea stands and where it comes next, in one line.</summary>
    private partial class SeaBar : Control
    {
        public const float Wide = 620, Tall = 48;
        public required TideGame Game;
        private static readonly string[] Above = { "the cellar floor", "the ground floor", "the upper floor", "the roof" };
        private static readonly string[] Next = { "Cellar", "Ground floor", "Upstairs", "Roof" };

        public override void _Draw()
        {
            int next = NextFloor(Game);
            double left = next < 4 ? SecondsTo(Game, next) : 0;
            bool hurry = !Game.Ebbing && next < 4 && left < 60;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, hurry ? C.Warn : C.Edge, hurry ? 2 : 1);
            float x = 16 + Ui.Write(this, new Vector2(16, 31), "The sea", Ui.Body, C.Dim) + 10;
            var (word, tone) = Game.Ebbing ? ("goes out", C.Good) : next == 0 ? ("is still below the house", Sea) : ($"{Math.Max(0, Game.SeaLevel - (3 * next - 2)):0.0} m above {Above[next - 1]}", Sea);
            Ui.Write(this, new Vector2(x, 31), word, Ui.Body, tone, bold: true);
            if (Game.Ebbing || next == 4) return;
            string when = Roughly(left);
            Ui.WriteRight(this, new Vector2(Size.X - 16, 31), when, Ui.Body, hurry ? C.Warn : C.Text, bold: true);
            Ui.WriteRight(this, new Vector2(Size.X - 16 - Ui.Bold.GetStringSize(when, fontSize: Ui.Body).X - 8, 31), Next[next], Ui.Body, C.Dim);
        }
    }

    /// <summary>
    /// The house cut open from the side: its floors, the sea outside, what of it is inside, and who is where. The floor on show
    /// is lit up; a click on another shows that one.
    /// </summary>
    private partial class HouseGauge : Control
    {
        public const float Wide = 392, Tall = 276;
        private const int West = 10, East = 31, Columns = East - West + 1;
        private const float Left = 142, Right = Wide - 32, Shore = 16, Metre = 20, Column = (Right - Left) / Columns;

        public required TideGame Game;
        public required TideHud Hud;
        public event Action<int>? Clicked;

        private readonly float[,] _inside = new float[3, Columns];
        private double _look;
        private int _hover = -1;
        private static readonly string[] Floors = { "Cellar", "Ground floor", "Upstairs", "Roof" };
        /// <summary>The four places where the tide may be bound, each at its end of the house.</summary>
        private static readonly (string West, string East)[] Places =
            { ("", ""), (Lore.Places[0].Short, Lore.Places[1].Short), (Lore.Places[2].Short, Lore.Places[3].Short), ("", "") };

        private static float X(double x) => Left + (float)(x - West) * Column;
        private static float Y(double y) => Tall - 14 - (float)(y - 0.3) * Metre;
        private static Rect2 Storey(int floor) => new(8, Y(floor == 3 ? 12.5 : 4 + 3 * floor), Wide - 16, floor == 3 ? 2.5f * Metre : 3 * Metre);
        public Vector2 MiddleOf(int floor) => Storey(floor).GetCenter();
        private static int FloorAt(Vector2 at) => Enumerable.Range(0, 4).Where(f => Storey(f).HasPoint(at)).DefaultIfEmpty(-1).First();

        public override void _Ready()
        {
            TooltipText = "Click a floor to look at it  (Tab: the next)";
            MouseExited += () => _hover = -1;
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouse mouse) _hover = FloorAt(mouse.Position);
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            AcceptEvent();
            if (_hover >= 0) Clicked?.Invoke(_hover);
        }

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
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, C.Edge);
            int shown = Hud.ShownFloor(), next = NextFloor(Game);
            for (int f = 0; f < 4; f++)
                if (f == shown || f == _hover) Ui.DrawBox(this, Storey(f).Grow(-1), f == shown ? C.Raised : C.Raised with { A = 0.45f }, f == shown ? C.Accent with { A = 0.7f } : null);

            var water = Sea with { A = 0.42f };
            float sea = Y(Math.Min(Game.SeaLevel, 12.3)), bed = Tall - 8;
            foreach (float side in new[] { Left - Shore, Right }) DrawRect(new Rect2(side, sea, Shore, bed - sea), water);
            for (int f = 0; f < 3; f++)
            for (int x = 0; x < Columns; x++)
                if (_inside[f, x] > 0.02f) DrawRect(new Rect2(Left + x * Column, Y(1 + 3 * f) - _inside[f, x] * Metre, Column, _inside[f, x] * Metre), water);
            // The level goes on behind the walls, so that one sees what they hold back.
            DrawDashedLine(new Vector2(Left, sea), new Vector2(Right, sea), Sea with { A = 0.6f }, 1.5f, 6);
            foreach (float side in new[] { Left - Shore, Right }) DrawLine(new Vector2(side, sea), new Vector2(side + Shore, sea), Sea, 3);

            // The house: outer walls, and a thick line for every floor one stands on.
            var stone = C.Text with { A = 0.75f };
            foreach (float wall in new[] { Left, Right }) DrawLine(new Vector2(wall, Y(1)), new Vector2(wall, Y(10)), stone, 2);
            for (int f = 0; f < 4; f++) DrawLine(new Vector2(Left - 1, Y(1 + 3 * f)), new Vector2(Right + 1, Y(1 + 3 * f)), stone, 3);

            for (int f = 0; f < 4; f++)
            {
                float top = Storey(f).Position.Y;
                float deep = f < 3 ? Enumerable.Range(0, Columns).Max(x => _inside[f, x]) : 0;
                var (note, tone) = deep > 2.6f ? ("under water", Sea) : deep > 0.05f ? ($"water {deep:0.0} m", Sea)
                    : Game.Ebbing || f > next ? ("", C.Dim) : f == next ? (Roughly(SecondsTo(Game, f)), C.Warn) : ("still dry", C.Good);
                Ui.Write(this, new Vector2(16, top + (note.Length > 0 ? 25 : 35)), Floors[f], Ui.Body, deep > 2.6f ? C.Dim : C.Text, bold: f == shown);
                if (note.Length > 0) Ui.Write(this, new Vector2(16, top + 44), note.Replace("in about", "sea in").Replace("in under a minute", "sea in < 1 min"), Ui.Small, tone);
                Ui.Write(this, new Vector2(Left + 7, top + 19), Places[f].West, Ui.Small, C.Dim);
                Ui.WriteRight(this, new Vector2(Right - 7, top + 19), Places[f].East, Ui.Small, C.Dim);
                DrawPeople(f);
            }
        }

        private void DrawPeople(int floor)
        {
            var there = Game.Sim.Agents.Where(a => !a.TakenOut && Hud.Knows(a) && TideGame.FloorOf(a.Cell.Y) == floor).ToList();
            float y = Y(1 + 3 * floor) - 12;
            foreach (var one in there.Where(a => a.Team == Game.DrownedTeam))
            {
                var at = new Vector2(Math.Clamp(X(one.X), Left - 8, Right + 8), y);
                DrawCircle(at, 7.5f, C.Panel, antialiased: true);
                DrawCircle(at, 6, TideProps.DrownedColor, antialiased: true);
            }
            // Side by side where they stand close, so that all numbers can be read.
            const float step = 20;
            var ours = there.Where(a => Game.MemberOf(a) != null).OrderBy(a => a.X).ToList();
            float before = Left - step;
            for (int i = 0; i < ours.Count; i++)
            {
                float x = Math.Clamp(X(ours[i].X), before + step, Right - step * (ours.Count - 1 - i));
                before = x;
                DrawCircle(new Vector2(x, y), 10.5f, C.Panel, antialiased: true);
                Ui.DrawNumber(this, new Vector2(x, y), 9, $"{ours[i].Id + 1}", TideProps.ColorOf(Game, ours[i]));
            }
        }
    }

    /// <summary>One of the party: health, nerve, the lantern and its oil, and what they are doing.</summary>
    private partial class MemberCard : Control
    {
        public const float Wide = 300, Tall = 124;
        public required TideGame Game;
        public required TideHud Hud;
        public required int Index;
        public event Action<bool>? Clicked;
        private bool _hover;

        public override void _Ready()
        {
            TooltipText = "Click to choose, again to look there.\nRight click: what this one has with them.";
            MouseEntered += () => _hover = true;
            MouseExited += () => _hover = false;
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } button) return;
            Clicked?.Invoke(button.ButtonIndex == MouseButton.Right);
            AcceptEvent();
        }

        public override void _Draw()
        {
            var who = Game.Party[Index];
            var color = TideProps.PartyColors[Index];
            bool gone = who.State is MemberState.Drowned or MemberState.Away, down = who.State == MemberState.Down, selected = Hud.Selected(Index) && !gone;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), selected ? C.Raised : _hover && !gone ? C.Panel.Lightened(0.08f) : C.Panel, down ? C.Bad : selected ? color : C.Edge, down || selected ? 2 : 1);
            Ui.DrawNumber(this, new Vector2(26, 26), 13, $"{Index + 1}", gone ? C.Dim : color);
            float x = 48 + Ui.Write(this, new Vector2(48, 33), who.First, Ui.Large, gone ? C.Dim : C.Text, bold: true);
            Ui.Write(this, new Vector2(x + 12, 32), who.Profile.Role, Ui.Small, C.Dim);
            if (gone)
            {
                bool away = who.State == MemberState.Away;
                Ui.Write(this, new Vector2(16, 78), away ? "In the boat" : "Taken by the sea", Ui.Large, away ? C.Good : C.Bad, bold: true);
                return;
            }
            if (who.Profile.Dressings > 0) Ui.WriteRight(this, new Vector2(Wide - 16, 32), $"{who.Dressings} dressing{(who.Dressings == 1 ? "" : "s")}", Ui.Small, C.Dim);

            Level(16, "Health", who.Wounds, who.Profile.Wounds, C.Good);
            Level(Wide / 2 + 6, "Nerve", who.Nerve, who.Profile.Nerve, Moonlight);

            var lamp = Game.LampOf(who);
            Ui.Write(this, new Vector2(16, 84), "Lantern", Ui.Small, C.Dim);
            if (lamp == null) Ui.Write(this, new Vector2(76, 84), "none", Ui.Small, C.Dim);
            else
            {
                int oil = TideGame.OilIn(lamp);
                float part = (float)oil / TideGame.Holds(lamp);
                Ui.DrawBar(this, new Rect2(76, 75, Wide - 76 - 66, 8), part, !lamp.IsOn ? C.Dim with { A = 0.6f } : part < 0.15f ? C.Bad : C.Aim);
                Ui.WriteRight(this, new Vector2(Wide - 16, 84), lamp.IsOn ? $"{oil / 60}:{oil % 60:00}" : oil > 0 ? "out" : "dry", Ui.Small, lamp.IsOn ? C.Text : C.Bad, bold: true);
            }

            var (word, tone) = Doing(who);
            float wide = Ui.Write(this, new Vector2(16, 110), word, Ui.Body, tone);
            string held = string.Join(", ", Game.RelicsOf(who.Agent).Select(Game.Label));
            if (held.Length > 0) Ui.Write(this, new Vector2(28 + wide, 109), $"has the {held}", Ui.Small, C.Accent, Wide - wide - 40);
        }

        /// <summary>How much of something is left: a word, a bar and the number.</summary>
        private void Level(float x, string name, double have, int most, Color color)
        {
            float part = (float)have / most, wide = Wide / 2 - 22;
            var tone = part <= 0.34f ? C.Bad : color;
            Ui.Write(this, new Vector2(x, 60), name, Ui.Small, C.Dim);
            Ui.DrawBar(this, new Rect2(x + 47, 51, wide - 47 - 16, 8), part, tone);
            Ui.WriteRight(this, new Vector2(x + wide, 60), $"{Math.Ceiling(have):0}", Ui.Small, tone, bold: true);
        }

        private (string, Color) Doing(Member who)
        {
            if (who.CarriedBy >= 0) return ($"Carried by {Game.Party[who.CarriedBy].First}", C.Bad);
            if (who.State == MemberState.Down) return (Game.DepthAt(who.Agent.Cell) > 0.4 ? "Down and drowning" : "Down", C.Bad);
            if (who.State == MemberState.Frightened) return ("Terrified, does not listen", C.Bad);
            var agent = who.Agent;
            if (who.Carrying is { } other) return ($"Carries {other.First}", C.Accent);
            string? work = agent.Moving ? null : agent.InteractVerb switch
            {
                TideVerbs.Search => "Searching", TideVerbs.Study => "Reading", TideVerbs.Force => "Forcing the door", TideVerbs.Fill => "Pouring oil",
                { } verb when verb.StartsWith(TideVerbs.NameOne, StringComparison.Ordinal) => "Naming", _ => agent.Job != null ? "Helping" : null,
            };
            if (work != null) return (work, C.Accent);
            if (!Game.IsLit(agent.Cell)) return Game.HasCompany(who) ? ("In the dark", Moonlight) : ("Alone in the dark", C.Warn);
            return (agent.Moving ? "Walking" : "Waiting", C.Text);
        }
    }

    /// <summary>What came out of the bag for a test of skill, against the chance there was.</summary>
    private partial class DrawCard : Control
    {
        public const float Wide = 480, Tall = 104;
        /// <summary>The token is of bone, with a dark face.</summary>
        private static readonly Color Bone = new(0.80f, 0.76f, 0.66f), Back = new(0.30f, 0.34f, 0.36f), Face = new(0.16f, 0.22f, 0.26f);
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
            float turn = (float)Math.Min(_age / 0.35, 1);
            var tone = c.Success ? C.Good : C.Bad;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, tone with { A = turn }, 2);
            // The token turns over.
            DrawSetTransform(new Vector2(54, Tall / 2), 0, new Vector2(Math.Abs(1 - 2 * turn) * 0.95f + 0.05f, 1));
            DrawCircle(Vector2.Zero, 36, Bone, antialiased: true);
            DrawCircle(Vector2.Zero, 31, turn < 0.5f ? Back : Face, antialiased: true);
            if (turn > 0.5f)
            {
                string sign = c.Token == "undertow" ? "under" : c.Token;
                int size = sign.Length > 2 ? Ui.Body : Ui.Large;
                Ui.Write(this, new Vector2(-Ui.Bold.GetStringSize(sign, fontSize: size).X / 2, size * 0.36f), sign, size, tone, bold: true);
            }
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            string what = c.Token switch
            {
                "gull" => "The gull: always succeeds.", "undertow" => "The undertow: always fails.",
                _ => $"{c.Skill} {c.Value} {(c.Modifier < 0 ? "-" : "+")} {Math.Abs(c.Modifier)} = {c.Value + c.Modifier}, needed {c.Difficulty}.",
            };
            Ui.Write(this, new Vector2(108, 35), $"{c.Who.First}: {(c.Success ? "it works" : "it fails")}", Ui.Large, tone, bold: true);
            Ui.Write(this, new Vector2(108, 61), what, Ui.Body, C.Text);
            Ui.Write(this, new Vector2(108, 84), $"The chance was {c.Percent} %.", Ui.Small, C.Dim);
        }
    }
}
