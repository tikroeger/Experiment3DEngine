namespace Sim;

// Goods. A kind of goods is a carriable entity type, nothing more: what lies about or is carried
// is an entity, standing for as many as its "count" says, and what is in a machine, in a box of
// counted goods or on a belt is a number beside the type. Nothing but the calls here and in
// MachineSim turns the one into the other, so that none are lost or doubled.

/// <summary>So many of one kind of goods, by the name of the entity type.</summary>
public readonly record struct GoodsAmount(string Good, int Count)
{
    public override string ToString() => $"{Good}:{Count}";

    /// <summary>Reads <c>plate:5</c>, or <c>plate</c> for one of them. False if it is not that.</summary>
    public static bool TryParse(string text, out GoodsAmount amount)
    {
        amount = default;
        int colon = text.LastIndexOf(':');
        string good = colon < 0 ? text : text[..colon];
        int count = 1;
        if (good.Length == 0 || (colon >= 0 && (!int.TryParse(text.AsSpan(colon + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out count) || count < 1)))
            return false;
        amount = new(good, count);
        return true;
    }
}

public sealed partial class EntityStore
{
    /// <summary>The most one entity stands for, whatever its state says.</summary>
    public const int MaxCount = 1_000_000;

    /// <summary>How many an entity stands for: its "count", or 1.</summary>
    public int CountOf(Entity e)
    {
        if (e.Def.Stack == 1 || !e.StateBag.TryGetValue(StateKeys.Count, out var v)) return 1;
        double n = v.AsNumber;
        return n >= 1 ? (int)Math.Min(n, MaxCount) : 1;
    }

    /// <summary>Does somebody keep more about an entity than it says itself? The machines ask for what is in one.</summary>
    internal Func<Entity, bool>? HoldsMore;

    /// <summary>
    /// Is there nothing to an entity but its type and its count, so that it can be counted among others without losing
    /// anything? A crate with something in it, or a machine that is damaged or at work, is a thing of its own.
    /// </summary>
    public bool IsPlainGoods(Entity e)
    {
        if (e.Store != this || !e.Def.Carriable || ContentsOf(e).Count > 0 || HoldsMore?.Invoke(e) == true) return false;
        int known = 0;
        foreach (var (key, value) in e.StateBag)
        {
            if (key == StateKeys.Count && e.Def.Stack > 1) continue;
            if (!e.Def.InitialState.TryGetValue(key, out var first) || first != value) return false;
            known++;
        }
        return known == e.Def.InitialState.Count(p => p.Key != StateKeys.Count || e.Def.Stack == 1);
    }

    /// <summary>
    /// Creates a stack lying in a cell. Null if it cannot lie there. Stacks may count no more than
    /// <see cref="EntityDef.Stack"/>; for more, see <see cref="SpawnGoods"/>.
    /// </summary>
    public Entity? SpawnStack(EntityDef def, Int3 cell, int count)
    {
        if (count < 1 || count > def.Stack) throw new ArgumentOutOfRangeException(nameof(count), count, $"A stack of '{def.Name}' counts 1 to {def.Stack}");
        if (!def.Carriable || !CanPlaceInCells(def, cell)) return null;
        Entity? made = null;
        _world.InOneGo(() =>
        {
            made = Spawn(def.Name, cell);
            if (made != null) SetCount(made, count);
        });
        return made;
    }

    /// <summary>Puts goods down in a cell: first on top of plain stacks of them that lie there, then as new ones. Returns how many found a place.</summary>
    public int SpawnGoods(EntityDef def, Int3 cell, int count)
    {
        if (count < 1 || !def.Carriable) return 0;
        int left = count;
        _world.InOneGo(() =>
        {
            if (def.Stack > 1)
                foreach (var there in At(cell).ToArray())
                {
                    if (there.Def != def || left == 0 || !IsPlainGoods(there)) continue;
                    int more = Math.Min(left, def.Stack - CountOf(there));
                    if (more <= 0) continue;
                    SetCount(there, CountOf(there) + more);
                    left -= more;
                }
            while (left > 0)
            {
                int n = Math.Min(left, def.Stack);
                if (SpawnStack(def, cell, n) == null) break;
                left -= n;
            }
        });
        return count - left;
    }

    /// <summary>Lays goods down in a cell or as near it as there is room, so that none are lost. Adds the cells they lie in now.</summary>
    internal void LayDown(EntityDef good, int count, Int3 at, List<Int3>? into = null)
    {
        while (count > 0)
        {
            var cell = FreeCell(good, at);
            count -= SpawnGoods(good, cell, count);
            into?.Add(cell);
        }
    }

    /// <summary>The first cell around another, and then above it, where something fits. Above everything there is room.</summary>
    internal Int3 FreeCell(EntityDef what, Int3 at)
    {
        for (int up = 0; ; up++)
            for (int z = 0; z < 3; z++)
                for (int x = 0; x < 3; x++)
                {
                    var cell = at + new Int3(x == 2 ? -1 : x, up, z == 2 ? -1 : z);
                    if (CanPlaceInCells(what, cell)) return cell;
                }
    }

    /// <summary>Takes some off a stack and makes them an entity of their own, which is nowhere yet. The stack itself if all are asked for.</summary>
    public Entity Split(Entity stack, int count)
    {
        int all = CountOf(stack);
        if (stack.Store != this) throw new ArgumentException("The stack is gone", nameof(stack));
        if (count < 1 || count > all) throw new ArgumentOutOfRangeException(nameof(count), count, $"The stack counts {all}");
        if (count == all) return stack;
        Entity? part = null;
        _world.InOneGo(() =>
        {
            part = Create(stack.Def);
            foreach (var (key, value) in stack.StateBag.ToArray()) SetState(part, key, value);
            SetCount(part, count);
            SetCount(stack, all - count);
        });
        return part!;
    }

    /// <summary>Adds one plain stack to another of its kind as far as that has room; a stack of which nothing is left is removed. Returns how many changed over.</summary>
    public int Merge(Entity into, Entity from)
    {
        if (into == from || into.Def != from.Def || !IsPlainGoods(into) || !IsPlainGoods(from)) return 0;
        int moved = Math.Min(CountOf(from), into.Def.Stack - CountOf(into));
        if (moved <= 0) return 0;
        _world.InOneGo(() =>
        {
            SetCount(into, CountOf(into) + moved);
            RemoveGoods(from, moved);
        });
        return moved;
    }

    /// <summary>Takes goods out of the world, as part of a change that counts them somewhere else.</summary>
    internal void RemoveGoods(Entity stack, int count)
    {
        int left = CountOf(stack) - count;
        if (left > 0) SetCount(stack, left);
        else Remove(stack);
    }

    /// <summary>A stack of one says nothing of it, so that one of a kind looks the same however it came about.</summary>
    private void SetCount(Entity e, int count) => SetState(e, StateKeys.Count, count > 1 ? count : default(EntityValue));
}

/// <summary>Counted goods: type (its place in the entity table) and number, in order of type. No zeros.</summary>
internal sealed class Stock
{
    private readonly List<(int Good, int Count)> _list = new();

    public int Kinds => _list.Count;
    public (int Good, int Count) this[int i] => _list[i];

    public int Of(int good)
    {
        foreach (var (g, n) in _list) if (g == good) return n;
        return 0;
    }

    public void Add(int good, int count)
    {
        if (count == 0) return;
        int i = 0;
        while (i < _list.Count && _list[i].Good < good) i++;
        if (i == _list.Count || _list[i].Good != good) _list.Insert(i, (good, count));
        else if (_list[i].Count + count == 0) _list.RemoveAt(i);
        else _list[i] = (good, _list[i].Count + count);
    }

    /// <summary>How many slots it fills, each holding one stack.</summary>
    public int Slots(EntityDefTable defs)
    {
        int slots = 0;
        foreach (var (good, count) in _list) slots += (count - 1) / defs.All[good].Stack + 1;
        return slots;
    }

    /// <summary>How many more of a kind find room in so many slots.</summary>
    public int Room(EntityDefTable defs, int good, int slots)
    {
        int stack = defs.All[good].Stack;
        long free = (long)Math.Max(0, slots - Slots(defs)) * stack;
        int here = Of(good);
        if (here % stack != 0) free += stack - here % stack;
        return (int)Math.Min(free, EntityStore.MaxCount);
    }

    public void Clear() => _list.Clear();
}
