namespace Sim;

// The state block "structure": settings of the world (support on or off, delay, budget,
// ground), the step counter, the counters, protected cells, partial damage, the checks and
// collapses still to come, and blueprints. Materials are written by name. Everything is in
// a fixed order, so the same state always gives the same bytes.
public sealed partial class StructureSim
{
    public const string StateKey = "structure";
    /// <summary>Layout version of the block. 1 is the first; 2 adds the explosions waiting to go off, at the end.</summary>
    public const int StateVersion = 2;

    private void SaveState(BinaryWriter w)
    {
        var names = new List<string>();
        var index = new Dictionary<ushort, int>();
        int Name(ushort mat)
        {
            if (!index.TryGetValue(mat, out int i))
            {
                index[mat] = i = names.Count;
                names.Add(_world.Materials[mat].Name);
            }
            return i;
        }

        // Damage on a piece that is no longer what it was is dead weight; leave it out.
        var damage = new List<(Piece Piece, int Name, CellShape Shape, int Damage)>();
        foreach (var (piece, record) in _damage)
        {
            var (mat, shape) = Read(piece);
            if (mat == record.Mat && shape == record.Shape) damage.Add((piece, 0, shape, record.Damage));
        }
        damage.Sort(static (a, b) => a.Piece.CompareTo(b.Piece));
        for (int i = 0; i < damage.Count; i++) damage[i] = damage[i] with { Name = Name(_damage[damage[i].Piece].Mat) };
        var blueprintNames = new List<int>();
        foreach (var bp in _blueprints.Values) blueprintNames.Add(Name(bp.Material));

        w.Write((byte)((_enabled ? 1 : 0) | (GroundY.HasValue ? 2 : 0)));
        w.Write(GroundY ?? 0);
        w.Write(_collapseDelay);
        w.Write(_maxCollapses);
        w.Write(_step);
        w.Write(DebrisPlaced);
        w.Write(DebrisLost);
        w.Write(FillDestroyed);
        w.Write(BrokenCount);
        w.Write(EntitiesUnseated);

        w.Write(names.Count);
        foreach (string name in names) w.Write(name);

        var chunks = new List<Int3>(_protected.Keys);
        chunks.Sort(CompareCells);
        w.Write(chunks.Count);
        foreach (var cc in chunks)
        {
            w.Write(cc.X);
            w.Write(cc.Y);
            w.Write(cc.Z);
            foreach (ulong word in _protected[cc].Bits) w.Write(word);
        }

        w.Write(damage.Count);
        foreach (var (piece, name, shape, amount) in damage)
        {
            Write(w, piece);
            w.Write(name);
            w.Write((byte)shape);
            w.Write(amount);
        }

        var pending = new List<Piece>(_pending);
        pending.Sort();
        w.Write(pending.Count);
        foreach (var piece in pending) Write(w, piece);

        var unstable = new List<Piece>(_unstable.Keys);
        unstable.Sort();
        w.Write(unstable.Count);
        foreach (var piece in unstable)
        {
            Write(w, piece);
            w.Write(_unstable[piece]);
        }

        w.Write(_nextBlueprint);
        w.Write(_blueprints.Count);
        int n = 0;
        foreach (var bp in _blueprints.Values)
        {
            w.Write(bp.Id);
            Write(w, bp.Piece);
            w.Write(blueprintNames[n++]);
            w.Write((byte)bp.Shape);
            w.Write(bp.Required);
            w.Write(bp.Progress);
            w.Write((byte)bp.Blocked);
        }

        w.Write(_maxExplosions);
        w.Write(_blastsWaiting.Count);
        foreach (var (centre, radius, power) in _blastsWaiting)
        {
            w.Write(centre.X);
            w.Write(centre.Y);
            w.Write(centre.Z);
            w.Write((byte)radius);
            w.Write(power);
        }
    }

    private static int CompareCells(Int3 a, Int3 b) =>
        a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X);

    private static void Write(BinaryWriter w, Piece piece)
    {
        w.Write(CellKey.Pack(piece.Cell));
        w.Write((byte)piece.Part);
    }

    private const int PieceBytes = sizeof(long) + 1;

    private static Piece ReadPiece(BinaryReader r)
    {
        long key = r.ReadInt64();
        byte part = r.ReadByte();
        if (key < 0 || part > (byte)PiecePart.FaceZ) throw Bad("a piece that cannot exist");
        var piece = new Piece(CellKey.Unpack(key), (PiecePart)part);
        if (CellKey.Pack(piece.Cell) != key) throw Bad("a piece that cannot exist");
        return piece;
    }

    private static InvalidDataException Bad(string what) => new($"Structure state is damaged: {what}");

    private static int Count(BinaryReader r, int bytesEach)
    {
        int count = r.ReadInt32();
        if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / bytesEach) throw Bad("a list longer than the data that holds it");
        return count;
    }

    /// <summary>Reads and checks the whole block without touching anything; the returned action puts it in place and cannot fail.</summary>
    private Action PrepareState(BinaryReader r, int version)
    {
        byte flags = r.ReadByte();
        if (flags > 3) throw Bad("unknown flags");
        int ground = r.ReadInt32(), delay = r.ReadInt32(), budget = r.ReadInt32();
        long step = r.ReadInt64(), placed = r.ReadInt64(), lost = r.ReadInt64(), fillDestroyed = r.ReadInt64(), brokenCount = r.ReadInt64(), unseated = r.ReadInt64();
        if (delay < 0 || budget < 1 || step < 0 || placed < 0 || lost < 0 || fillDestroyed < 0 || brokenCount < 0 || unseated < 0) throw Bad("a setting or counter out of range");
        if ((flags & 2) == 0 && ground != 0) throw Bad("a ground level that is not in use");

        int nameCount = Count(r, 1);
        var mats = new ushort[nameCount];
        for (int i = 0; i < nameCount; i++)
        {
            string name = r.ReadString();
            if (!_world.Materials.TryId(name, out mats[i])) throw new InvalidDataException($"Structure state uses the material '{name}', which this world does not have");
            if (mats[i] == MaterialTable.Air || _world.Materials[mats[i]].Kind != MaterialKind.Solid) throw Bad($"'{name}' is not a solid material");
        }
        ushort Mat()
        {
            int i = r.ReadInt32();
            if (i < 0 || i >= mats.Length) throw Bad("a material that is not in its list");
            return mats[i];
        }
        CellShape Shape(Piece piece)
        {
            byte shape = r.ReadByte();
            if (shape > (byte)CellShape.Slab || (piece.IsFace && shape != 0)) throw Bad("a shape that cannot exist");
            return (CellShape)shape;
        }

        const int words = Chunk.Volume / 64;
        int chunkCount = Count(r, 12 + words * 8);
        var protection = new List<(Int3 Chunk, ProtectedChunk Bits)>(chunkCount);
        int protectedCells = 0;
        for (int i = 0; i < chunkCount; i++)
        {
            var cc = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            if (i > 0 && CompareCells(protection[i - 1].Chunk, cc) >= 0) throw Bad("protected chunks out of order");
            var chunk = new ProtectedChunk();
            for (int k = 0; k < words; k++)
            {
                chunk.Bits[k] = r.ReadUInt64();
                chunk.Count += System.Numerics.BitOperations.PopCount(chunk.Bits[k]);
            }
            if (chunk.Count == 0) throw Bad("an empty protected chunk");
            protectedCells += chunk.Count;
            protection.Add((cc, chunk));
        }

        int damageCount = Count(r, PieceBytes + 9);
        var damage = new List<(Piece Piece, ushort Mat, CellShape Shape, int Damage)>(damageCount);
        for (int i = 0; i < damageCount; i++)
        {
            var piece = ReadPiece(r);
            if (i > 0 && damage[i - 1].Piece.CompareTo(piece) >= 0) throw Bad("damage out of order");
            ushort mat = Mat();
            var shape = Shape(piece);
            int amount = r.ReadInt32();
            if (amount < 1) throw Bad("damage out of range");
            damage.Add((piece, mat, shape, amount));
        }

        int pendingCount = Count(r, PieceBytes);
        var pending = new List<Piece>(pendingCount);
        for (int i = 0; i < pendingCount; i++)
        {
            var piece = ReadPiece(r);
            if (i > 0 && pending[i - 1].CompareTo(piece) >= 0) throw Bad("checks out of order");
            pending.Add(piece);
        }

        int unstableCount = Count(r, PieceBytes + 8);
        var unstable = new List<(Piece Piece, long Due)>(unstableCount);
        for (int i = 0; i < unstableCount; i++)
        {
            var piece = ReadPiece(r);
            if (i > 0 && unstable[i - 1].Piece.CompareTo(piece) >= 0) throw Bad("collapses out of order");
            long due = r.ReadInt64();
            if (due < 0 || due - step > int.MaxValue) throw Bad("a collapse at an impossible time");
            unstable.Add((piece, due));
        }
        if ((flags & 1) == 0 && (pendingCount > 0 || unstableCount > 0)) throw Bad("collapses in a world without support");

        int nextBlueprint = r.ReadInt32();
        int blueprintCount = Count(r, 4 + PieceBytes + 4 + 1 + 4 + 4 + 1);
        if (nextBlueprint < 1) throw Bad("a blueprint counter out of range");
        var blueprints = new List<Blueprint>(blueprintCount);
        var planned = new HashSet<Piece>();
        for (int i = 0; i < blueprintCount; i++)
        {
            int id = r.ReadInt32();
            if (id < 1 || id >= nextBlueprint || (i > 0 && blueprints[i - 1].Id >= id)) throw Bad("a blueprint number out of order");
            var piece = ReadPiece(r);
            if (!planned.Add(piece)) throw Bad("two blueprints for one piece");
            ushort mat = Mat();
            var shape = Shape(piece);
            int required = r.ReadInt32(), progress = r.ReadInt32();
            byte blocked = r.ReadByte();
            if (required < 1 || progress < 0 || progress > required) throw Bad("blueprint progress out of range");
            if (blocked > (byte)BuildResult.EntityInTheWay || (blocked != 0) != (progress == required)) throw Bad("a blueprint in an impossible state");
            blueprints.Add(new Blueprint(id, piece, mat, shape, required) { Progress = progress, Blocked = (BuildResult)blocked });
        }

        int maxExplosions = 4;
        var blasts = new List<(Int3, int, int)>();
        if (version >= 2)
        {
            maxExplosions = r.ReadInt32();
            if (maxExplosions < 1) throw Bad("a setting or counter out of range");
            int blastCount = Count(r, 17);
            for (int i = 0; i < blastCount; i++)
            {
                var centre = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                int radius = r.ReadByte(), power = r.ReadInt32();
                if (radius < 1 || radius > MaxBlastRadius || power < 1) throw Bad("an explosion that cannot be");
                blasts.Add((centre, radius, power));
            }
        }

        return () =>
        {
            Reset();
            _maxExplosions = maxExplosions;
            _blastsWaiting.AddRange(blasts);
            _enabled = (flags & 1) != 0;
            GroundY = (flags & 2) != 0 ? ground : null;
            _collapseDelay = delay;
            _maxCollapses = budget;
            _step = step;
            DebrisPlaced = placed;
            DebrisLost = lost;
            FillDestroyed = fillDestroyed;
            BrokenCount = brokenCount;
            EntitiesUnseated = unseated;
            foreach (var (cc, chunk) in protection) _protected[cc] = chunk;
            _protectedCount = protectedCells;
            foreach (var (piece, mat, shape, amount) in damage)
            {
                // The material may have been made weaker since the save: a piece is never loaded broken.
                int hp = HitPointsOf(_world.Materials[mat], piece, shape);
                if (hp > 1) _damage[piece] = (mat, shape, Math.Min(amount, hp - 1));
            }
            foreach (var piece in pending) _pending.Add(piece);
            foreach (var (piece, due) in unstable) _unstable[piece] = due;
            _nextBlueprint = nextBlueprint;
            foreach (var bp in blueprints)
            {
                _blueprints[bp.Id] = bp;
                _planned[bp.Piece] = bp.Id;
                if (bp.Blocked != BuildResult.Ok) _blocked.Add(bp.Id);
            }
        };
    }
}
