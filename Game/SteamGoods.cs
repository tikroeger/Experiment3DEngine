using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Steam;

/// <summary>
/// What the neighbours make of the power they get, in the street beside the works: each who has signed has a place there with their sign, and their goods pile up over the
/// day. After a good day the pile is whole; while they get too little it does not grow. Overnight it is fetched. Only looks at the game.
/// </summary>
public sealed partial class SteamGoods : Node3D
{
    private sealed record Place(Customer Of, Node3D Node, Node3D[] Pieces);

    private readonly List<Place> _places = new();
    private SteamGame _game = null!;

    /// <param name="at">Where the goods lie, in the order of the customers; those beyond the last have none.</param>
    public static SteamGoods Create(SteamGame game, params Vector3[] at)
    {
        var goods = new SteamGoods { Name = "Goods", _game = game };
        for (int i = 0; i < Math.Min(at.Length, game.Customers.Count); i++)
        {
            var node = new Node3D { Position = at[i] };
            goods.AddChild(node);
            var sign = SteamProps.MarkPost(bulbs: game.Customers[i].Name == "fair");
            sign.Position = game.Customers[i].Name == "fair" ? new(-1.45f, 0, 1.7f) : new(-1.25f, 0, 1.05f); // beside the last horse
            var signs = new SteamSigns();
            signs["mark"] = i + 1;
            node.AddChild(sign);
            sign.Show(signs, 0);
            var pieces = new Node3D[SteamScenery.Pieces];
            for (int k = 0; k < pieces.Length; k++)
            {
                node.AddChild(pieces[k] = SteamScenery.Goods(game.Customers[i].Name, k));
                pieces[k].Visible = false;
            }
            goods._places.Add(new(game.Customers[i], node, pieces));
        }
        return goods;
    }

    /// <summary>How much of a whole good day's goods they have made, 0 to 1.</summary>
    public static float Made(Customer c, long timeOfDay)
    {
        if (!c.Signed || c.WantedToday <= 0) return 0;
        long all = c.Def.Hours.Sum(h => (long)h.To - h.From), gone = c.Def.Hours.Sum(h => Math.Clamp(timeOfDay - h.From, 0, h.To - h.From));
        return all <= 0 ? 0 : (float)((double)gone / all * c.GotToday / c.WantedToday);
    }

    public override void _Process(double delta)
    {
        foreach (var (of, node, pieces) in _places)
        {
            node.Visible = of.Signed;
            if (!of.Signed) continue;
            // The last piece lies there a little before closing time, for one who got 95 parts in a hundred.
            int whole = Mathf.FloorToInt(Made(of, _game.Clock.TimeOfDay) * 1.06f * pieces.Length + 0.02f);
            for (int k = 0; k < pieces.Length; k++)
            {
                bool there = k < whole;
                if (pieces[k].Visible == there) continue;
                pieces[k].Visible = there;
                if (!there) continue;
                // It is set down, so that the eye is drawn there for a moment.
                pieces[k].Position = Vector3.Up * 0.5f;
                pieces[k].CreateTween().TweenProperty(pieces[k], "position", Vector3.Zero, 0.45).SetTrans(Tween.TransitionType.Bounce).SetEase(Tween.EaseType.Out);
            }
        }
    }
}
