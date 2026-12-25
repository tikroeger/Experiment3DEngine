namespace Sim;

// Working out the runs from the pieces, and the step.
//
// A splitter or a merger is a node: the runs that come in end in its middle and those that go out
// begin there. Everything between nodes is a line, cut after LongestRun pieces and where the kind of
// belt changes; such a cut makes no difference to the goods. Runs are found starting from nodes and beginnings in order
// of the cells, circles without either from their first cell, so the same pieces always give the same runs.
//
// The step goes through the runs so that whoever takes goods in has moved before whoever hands them on,
// and a row of goods moves as one. In a circle somebody has to begin: what comes into a run that has not
// moved yet waits beside it (Coming) and is put on when it has, so nothing moves twice. A circle without
// any free space would stand for ever; so nothing gets onto one unless a place is still free on it afterwards.
public sealed partial class BeltSim
{
    /// <summary>Takes the runs apart into items by piece, before an edit.</summary>
    private void Unravel()
    {
        Revision++;
        if (_loose != null) return;
        _loose = new();
        foreach (var run in _runs)
            Walk(run, (piece, offset, side, good, _) =>
            {
                if (!_loose.TryGetValue(piece.Cell, out var here)) _loose[piece.Cell] = here = new();
                here.Add(new Placed(piece.Cell, offset, piece.IsNode ? Code(side) : 0, good));
            });
        _runs.Clear();
        _order.Clear();
    }

    private static int Code(Int3 side) => side == default ? 0 : side.X + 1 + (side.Y + 1) * 3 + (side.Z + 1) * 9 + 1;

    private static IEnumerable<(Int3 Cell, int Filter)> OutCells(Piece p)
    {
        var ahead = p.Cell + Turning.Ahead(p.Rotation);
        if (p.Splits)
        {
            yield return (ahead, p.Filters[0]);
            yield return (p.Cell + Turning.Ahead(p.Rotation + 1), p.Filters[1]);
            yield return (p.Cell + Turning.Ahead(p.Rotation + 3), p.Filters[2]);
            yield break;
        }
        yield return (p.Way switch
        {
            BeltWay.Up => ahead + Int3.Up,
            BeltWay.Down => ahead + Int3.Down,
            BeltWay.Lift => p.Cell + Int3.Up,
            BeltWay.Drop => p.Cell + Int3.Down,
            _ => ahead,
        }, -1);
    }

    /// <summary>Works out the runs after edits, and puts the items back on.</summary>
    private void Ravel()
    {
        if (_loose == null) return;
        var loose = _loose;
        _loose = null;
        var pieces = InOrder();
        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            p.Index = i;
            p.Feeders.Clear(); p.Outs.Clear(); p.InRuns.Clear(); p.OutRuns.Clear();
            p.Run = null;
        }
        foreach (var p in pieces)
            foreach (var (cell, filter) in OutCells(p))
                if (_pieces.TryGetValue(cell, out var to) && !OutCells(to).Any(o => o.Cell == p.Cell))
                {
                    p.Outs.Add((to, filter));
                    to.Feeders.Add(p);
                }
        foreach (var p in pieces) p.IsNode = p.Splits || p.Feeders.Count > 1;

        var ends = new List<(Run Run, Piece Next)>();
        foreach (var p in pieces)
        {
            if (p.IsNode)
            {
                foreach (var (to, _) in p.Outs) Begin(p, to);
                if (p.Outs.Count == 0 && !p.Splits) Begin(p, null);
            }
            else if (p.Feeders.Count == 0) Begin(p, null);
        }
        foreach (var p in pieces)
            if (!p.IsNode && p.Run == null) Begin(p, null); // only circles are left
        foreach (var (run, next) in ends) run.Next = next.Run;
        foreach (var p in pieces)
        {
            if (!p.IsNode) continue;
            p.InRuns.Sort(static (a, b) => a.Pieces[^2].Piece.Index.CompareTo(b.Pieces[^2].Piece.Index));
            p.InTurn %= Math.Max(1, p.InRuns.Count);
            p.OutTurn %= Math.Max(1, p.OutRuns.Count);
            if (p.Let >= p.InRuns.Count || p.InRuns.Count < 2) p.Let = -1;
        }
        FindCircles();
        PutInOrder();
        PutBack(pieces, loose);

        void Begin(Piece first, Piece? to)
        {
            for (var start = first; start != null;)
            {
                var run = new Run { Speed = _kinds.GetValueOrDefault(start.Kind)?.Speed ?? 0 };
                _runs.Add(run);
                int at;
                Piece? next;
                if (start.IsNode)
                {
                    run.Pieces.Add((start, -Middle));
                    start.OutRuns.Add(run);
                    (at, next) = (Middle, to);
                }
                else (at, next) = Take(run, start, 0);
                string kind = start.Kind;
                start = null;
                while (true)
                {
                    if (next == null) { run.Length = at - Stop; break; }
                    if (next.IsNode)
                    {
                        run.Pieces.Add((next, at));
                        run.Length = at + Middle;
                        run.Into = next;
                        next.InRuns.Add(run);
                        break;
                    }
                    if (next.Run != null || next.Kind != kind || run.Pieces.Count >= LongestRun)
                    {
                        run.Length = at;
                        ends.Add((run, next));
                        if (next.Run == null) start = next; // goes on as another
                        break;
                    }
                    (at, next) = Take(run, next, at);
                }
            }
        }

        static (int, Piece?) Take(Run run, Piece p, int at)
        {
            run.Pieces.Add((p, at));
            (p.Run, p.From) = (run, at);
            return (at + Cell, p.Outs.Count > 0 ? p.Outs[0].To : null);
        }
    }

    private static IReadOnlyList<Run> After(Run run) => run.Next != null ? new[] { run.Next } : run.Into != null ? run.Into.OutRuns : Array.Empty<Run>();

    /// <summary>Finds the runs from which one gets back to where one was (strongly connected parts, after Tarjan, without recursion).</summary>
    private void FindCircles()
    {
        var number = new Dictionary<Run, int>();
        var low = new Dictionary<Run, int>();
        var open = new Stack<Run>();
        var isOpen = new HashSet<Run>();
        var path = new Stack<(Run Run, IReadOnlyList<Run> After, int Next)>();
        foreach (var start in _runs)
        {
            if (!number.ContainsKey(start)) Enter(start);
            while (path.Count > 0)
            {
                var (run, after, next) = path.Pop();
                if (next < after.Count)
                {
                    path.Push((run, after, next + 1));
                    if (!number.TryGetValue(after[next], out int other)) Enter(after[next]);
                    else if (isOpen.Contains(after[next])) low[run] = Math.Min(low[run], other);
                    continue;
                }
                if (path.Count > 0) low[path.Peek().Run] = Math.Min(low[path.Peek().Run], low[run]);
                if (low[run] != number[run]) continue;
                var part = new List<Run>();
                Run last;
                do
                {
                    part.Add(last = open.Pop());
                    isOpen.Remove(last);
                }
                while (last != run);
                if (part.Count > 1 || after.Contains(run)) foreach (var r in part) r.Circle = part;
            }
        }

        void Enter(Run run)
        {
            number[run] = low[run] = number.Count;
            open.Push(run);
            isOpen.Add(run);
            path.Push((run, After(run), 0));
        }
    }

    /// <summary>Would there still be a place free on a circle with one item more? Yes for what is no circle.</summary>
    private static bool HasRoom(List<Run>? circle)
    {
        if (circle == null) return true;
        long free = 0;
        foreach (var run in circle) free += run.Length - (run.Items.Count + (run.Coming != null ? 1 : 0)) * Spacing;
        return free >= 2 * Spacing;
    }

    /// <summary>May goods go from one run into another beyond a node: does the filter let them, and are they on that circle already or is there room on it?</summary>
    private static bool MayGo(Piece node, Run from, Run to, int good) =>
        Allowed(node, to, good) && (to.Circle == null || to.Circle == from.Circle || HasRoom(to.Circle));

    private void PutInOrder()
    {
        _order.Clear();
        var number = new Dictionary<Run, int>();
        for (int i = 0; i < _runs.Count; i++) number[_runs[i]] = i;
        var waitsFor = new int[_runs.Count];
        var before = new List<int>[_runs.Count];
        for (int i = 0; i < before.Length; i++) before[i] = new();
        for (int i = 0; i < _runs.Count; i++)
        {
            var run = _runs[i];
            if (run.Next != null) Link(run.Next, i);
            else if (run.Into != null) foreach (var o in run.Into.OutRuns) Link(o, i);
        }
        var ready = new SortedSet<int>();
        var left = new SortedSet<int>();
        for (int i = 0; i < _runs.Count; i++)
        {
            left.Add(i);
            if (waitsFor[i] == 0) ready.Add(i);
        }
        while (left.Count > 0)
        {
            int i = ready.Count > 0 ? ready.Min : left.Min; // a circle: the first of them begins
            ready.Remove(i);
            left.Remove(i);
            _order.Add(_runs[i]);
            foreach (int b in before[i])
                if (--waitsFor[b] == 0 && left.Contains(b)) ready.Add(b);
        }

        void Link(Run to, int from)
        {
            waitsFor[from]++;
            before[number[to]].Add(from);
        }
    }

    private void PutBack(List<Piece> pieces, Dictionary<Int3, List<Placed>> loose)
    {
        var on = new Dictionary<Run, List<(int At, int Good, Int3 Cell)>>();
        foreach (var p in pieces)
        {
            if (!loose.TryGetValue(p.Cell, out var items)) continue;
            foreach (var item in items)
            {
                var (run, at) = PlaceFor(p, item);
                if (run == null) { _fallen.Add((p.Cell, item.Good)); continue; }
                if (!on.TryGetValue(run, out var list)) on[run] = list = new();
                list.Add((Math.Clamp(at, 0, run.Length), item.Good, p.Cell));
            }
        }
        foreach (var run in _runs)
        {
            run.LastMoved = 0;
            if (!on.TryGetValue(run, out var list)) continue;
            int ahead = run.Length + Spacing;
            foreach (var (at, good, cell) in list.OrderByDescending(x => x.At)) // stable: those at one place stay in their order
            {
                int place = Math.Min(at, ahead - Spacing);
                if (place < 0) { _fallen.Add((cell, good)); continue; } // pieces have changed and there is no room for it
                run.Items.Append(good, ahead - Spacing - place);
                ahead = place;
            }
        }

        static (Run?, int) PlaceFor(Piece p, Placed item)
        {
            if (!p.IsNode) return (p.Run, p.From + item.Offset);
            foreach (var run in p.InRuns)
                if (item.Side != 0 && Code(run.Pieces[^2].Piece.Cell - p.Cell) == item.Side) return (run, run.Length - Middle + item.Offset);
            foreach (var run in p.OutRuns)
                if ((run.Pieces.Count > 1 ? Code(run.Pieces[1].Piece.Cell - p.Cell) : 0) == item.Side && item.Offset >= Middle) return (run, item.Offset - Middle);
            if (item.Offset < Middle && p.InRuns.Count > 0) return (p.InRuns[0], p.InRuns[0].Length - Middle + item.Offset);
            return p.OutRuns.Count > 0 ? (p.OutRuns[0], Math.Max(0, item.Offset - Middle)) : p.InRuns.Count > 0 ? (p.InRuns[0], p.InRuns[0].Length) : (null, 0);
        }
    }

    // ---- the step ----

    internal void Step()
    {
        if (_pieces.Count == 0 && _fallen.Count == 0) return;
        Ravel();
        foreach (var run in _order) run.Stepped = false;
        foreach (var run in _order)
        {
            StepOne(run);
            run.Stepped = true;
            if (run.Coming is not { } coming) continue;
            run.Coming = null;
            run.Items.Append(coming.Good, run.Room - coming.At);
        }
        if (_fallen.Count > 0) LayDown();
    }

    private static void StepOne(Run run)
    {
        var items = run.Items;
        run.Slow.Clear();
        run.Stood = 0;
        run.LastMoved = run.Speed;
        if (items.Count == 0 || run.Speed == 0) { run.LastMoved = 0; return; }

        // How far the first may go, and whether it changes over into another run.
        var (good, gap) = items[0];
        int limit = gap;
        Run? to = run.Next;
        int turn = 0;
        if (run.Into is { } node)
        {
            if (node.InRuns.Count > 1 && !LetIn(node, run)) limit = Math.Max(0, gap - Spacing); // waits before the middle, clear of the others
            else to = ChooseOut(node, run, good, out turn);
        }
        int moved, first = 0;
        if (to != null && to.Room is var room && gap < run.Speed && room >= 0)
        {
            int into = Math.Min(run.Speed - gap, room);
            int behind = items.Count > 1 ? items[1].Gap : 0;
            items.PopFirst();
            if (to.Stepped) to.Items.Append(good, to.Room - into);
            else to.Coming = (good, into);
            if (run.Into is { } passed)
            {
                passed.OutTurn = turn;
                passed.InTurn = (passed.InRuns.IndexOf(run) + 1) % passed.InRuns.Count;
                passed.Let = -1;
            }
            run.Still = 0;
            if (items.Count == 0) return;
            moved = Math.Min(run.Speed, behind + gap + into); // it keeps its distance to the one that has left
        }
        else
        {
            if (to != null) limit = Math.Max(0, gap + Math.Min(0, to.Room));
            moved = Math.Min(run.Speed, limit);
        }
        if (moved > 0)
        {
            items.SetGap(0, items[0].Gap - moved);
            run.Still = 0;
            if (moved < run.Speed) run.Slow.Add(moved);
            first = 1;
        }
        else first = run.Stood = run.Still = Math.Max(1, run.Still);

        // Those behind: as soon as one goes the whole way all the others do as well.
        for (int i = first; i < items.Count && moved < run.Speed; i++)
        {
            int free = items[i].Gap + moved;
            moved = Math.Min(run.Speed, free);
            if (moved == 0)
            {
                run.Stood = run.Still = i + 1;
                continue;
            }
            items.SetGap(i, free - moved);
            if (moved < run.Speed) run.Slow.Add(moved);
        }
    }

    /// <summary>Has the first item of a run the way to the middle of a merger? Whoever comes near while nobody has gets it, by turns.</summary>
    private static bool LetIn(Piece node, Run run)
    {
        if (node.Let >= 0 && !Ready(node, node.InRuns[node.Let])) node.Let = -1;
        for (int k = 0; k < node.InRuns.Count && node.Let < 0; k++)
        {
            int i = (node.InTurn + k) % node.InRuns.Count;
            if (Ready(node, node.InRuns[i])) node.Let = i;
        }
        return node.Let >= 0 && node.InRuns[node.Let] == run;

        static bool Ready(Piece node, Run run)
        {
            if (run.Items.Count == 0 || run.Items[0].Gap - Spacing >= Math.Max(1, run.Speed)) return false;
            foreach (var to in node.OutRuns) if (MayGo(node, run, to, run.Items[0].Good)) return true;
            return false;
        }
    }

    /// <summary>
    /// The run goods leave a node by: of those they may take the next in turn that has room, or if none has the next in turn.
    /// <paramref name="next"/> is whose turn it is afterwards. That changes only if there was a choice: with three ways out filters leave
    /// a choice to one group of goods at most, and the others must not upset its turns.
    /// </summary>
    private static Run? ChooseOut(Piece node, Run from, int good, out int next)
    {
        int turn = -1, choices = 0;
        foreach (var run in node.OutRuns) if (Allowed(node, run, good)) choices++;
        for (int k = 0; k < node.OutRuns.Count; k++)
        {
            int i = (node.OutTurn + k) % node.OutRuns.Count;
            var run = node.OutRuns[i];
            if (!MayGo(node, from, run, good)) continue;
            if (turn < 0) turn = i;
            if (run.Room < 0) continue;
            turn = i;
            break;
        }
        next = choices > 1 ? (turn + 1) % node.OutRuns.Count : node.OutTurn;
        return turn < 0 ? null : node.OutRuns[turn];
    }

    private static bool Allowed(Piece node, Run run, int good)
    {
        if (!node.Splits) return true;
        int filter = node.Outs[node.OutRuns.IndexOf(run)].Filter;
        return filter == good || (filter == -1 && node.Filters[0] != good && node.Filters[1] != good && node.Filters[2] != good);
    }

    /// <summary>Lays down what has lost its belt.</summary>
    internal void LayDown()
    {
        if (_fallen.Count == 0) return;
        var fallen = _fallen.ToArray();
        _fallen.Clear();
        _world.InOneGo(() =>
        {
            foreach (var (cell, good) in fallen) _world.Entities.LayDown(_world.EntityDefs.All[good], 1, cell);
        });
    }
}
