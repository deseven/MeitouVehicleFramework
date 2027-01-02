using System.Numerics;

namespace VehicleFramework.Display;

/// <summary>
/// A rope or chain drawn as a physical thing (display only: nothing of it is read by the simulation, saved or hashed): a line of nodes between
/// two ends held where they are given, of a given length, hanging and swinging under gravity, damped as its medium says (<see cref="RopeMedium"/>),
/// lying on a floor where it has slack and straight where its ends are as far apart as it is long (it stretches rather than pull them), kept
/// out of the solids its medium names (<see cref="RopeObstacle"/>: its nodes and the pieces between them, by its <see cref="Radius"/>) and
/// coming out of a hole in one at its first end when it is told so (<see cref="Clear"/>: a chain out of its hawse, which turns down at once
/// under its weight and hangs along the plating).
/// Position-based (Verlet nodes and distance constraints), stepped in short fixed substeps; a long frame is cut short, and an end moved further
/// than a step can follow lays the rope again. Far fewer nodes than links: <see cref="ChainLinks"/> lays links along the smoothed line.
/// </summary>
sealed class Rope
{
    /// <summary>
    /// The substep (seconds), the most substeps a step takes (past them they are lengthened, so that at a game speed of 2 or 3 it keeps up
    /// with what it hangs from), the longest step (a longer frame is cut short) and the constraint passes per substep.
    /// </summary>
    const float Substep = 1 / 60f, MostStep = 0.2f;
    const int MostSubsteps = 6, Passes = 24;
    /// <summary>
    /// How far an end may move in one step, as a share of the rope's length (with <see cref="LeastJump"/> units at least), before the rope is
    /// laid again rather than dragged after it.
    /// </summary>
    const float JumpShare = 0.5f, LeastJump = 30;
    /// <summary>
    /// The slack (a share of the ends' distance) under which the rope is drawn toward the straight line, fully with none: the passes alone
    /// leave a taut rope sagging by a few percent, which only infinite tension takes out.
    /// </summary>
    const float TautSlack = 0.02f;
    /// <summary>
    /// The stretch (a share of its length) past which a rope round a solid is given more length, the share of its length it gives back a
    /// second once it is not stretched, the share of what it was given it gives back a second once the way is clear, and the most it is given (a
    /// share of the length asked).
    /// </summary>
    const float StretchShare = 0.005f, GiveBack = 0.02f, GiveUp = 8, MostGive = 0.5f;
    /// <summary>
    /// How much longer than its length the rope may be drawn (a share) before it is laid again: a safety net, which nothing should reach.
    /// </summary>
    const float Overdrawn = 0.2f;
    /// <summary>
    /// How far over the floor its second end still lies on it as the rope is laid (a share of its length), and the substeps that settle it then.
    /// </summary>
    const float LyingShare = 0.05f;
    const int SettleSteps = 10;
    /// <summary>
    /// The length a solid in its way takes up (units, <see cref="Give"/>).
    /// </summary>
    float _give;

    /// <summary>
    /// The points along each piece that are kept out of the solids besides its nodes (a piece cut a corner of a hull between them): a few
    /// in the passes, more after the last (a piece taut round a sharp edge cut it between the few).
    /// </summary>
    static readonly float[] PieceSamples = [0.25f, 0.5f, 0.75f], FinePieceSamples = [.. Enumerable.Range(1, 9).Select(k => k / 10f)];
    /// <summary>
    /// Every how many passes the pieces are kept out (the nodes every other pass), and always after the last.
    /// </summary>
    const int PieceEvery = 4;

    readonly Vector3[] _nodes, _was;
    /// <summary>
    /// The solids it is kept out of this step, and whether its second end lies against each (nearer than its radius: its last piece is then
    /// not minded, as the first out of a hole is not; pushed out next to an end held there, it threw the rope about).
    /// </summary>
    readonly List<(RopeObstacle Solid, bool Against)> _obstacles = [];
    /// <summary>
    /// The solids left out because its second end lies deeper in them than its radius (an anchor carried through a hull's bow, to which no way
    /// leads from outside: pushed out of it, the rope's last nodes were thrown about and its length ran away), until the end is out again: an
    /// anchor hanging on the plating's face is in it and out of it from frame to frame, and the chain sank into the hull and came back.
    /// </summary>
    readonly List<RopeShape> _through = [];
    /// <summary>
    /// The surface and the floor under each node, read once a step.
    /// </summary>
    readonly float[] _surface, _floor;
    bool _laid;

    /// <summary>
    /// A rope of <paramref name="segments"/> pieces (2 at least).
    /// </summary>
    public Rope(int segments)
    {
        int count = Math.Max(2, segments) + 1;
        (_nodes, _was, _surface, _floor) = (new Vector3[count], new Vector3[count], new float[count], new float[count]);
    }

    /// <summary>
    /// The nodes, from the first end to the second.
    /// </summary>
    public ReadOnlySpan<Vector3> Nodes => _nodes;

    /// <summary>
    /// Its length as last stepped (units): the length asked, or its ends' distance where that is more, and what a solid in its way takes up.
    /// </summary>
    public float Length { get; private set; }

    /// <summary>
    /// How far its middle line keeps from the solids (units): half its thickness.
    /// </summary>
    public float Radius { get; set; }

    /// <summary>
    /// The hole its first end lies in (units; 0: none): the end lies in a solid's surface (a hawse), its first piece, twice this long, goes
    /// out through the hole and over its lip unminded, and from its first node on the rope is kept out as anywhere, so that it turns where it
    /// comes out (hanging down along the plating) with no more lead than takes its first node off the surface.
    /// </summary>
    public float Clear { get; set; }

    /// <summary>
    /// Whether it has been laid (stepped once since it was made or <see cref="Forget"/>).
    /// </summary>
    public bool Laid => _laid;

    /// <summary>
    /// Forgets its shape: the next step lays it again.
    /// </summary>
    public void Forget()
    {
        _laid = false;
        _through.Clear();
    }

    /// <summary>
    /// One step of <paramref name="seconds"/> with its ends at <paramref name="from"/> and <paramref name="to"/> and its length
    /// <paramref name="length"/> (units).
    /// </summary>
    public void Step(float seconds, Vector3 from, Vector3 to, float length, in RopeMedium medium)
    {
        Obstacles(medium, to);
        float span = Vector3.Distance(from, to), asked = MathF.Max(length, span);
        bool wrapped = Wrapped(from, to);
        _give = _laid ? MathF.Min(_give, MostGive * asked) : 0;
        Length = asked + _give;
        // What its first and last nodes stand off a solid by comes on top: a short chain on the plating would be laid again every frame.
        if (!_laid || Jumped(from, to) || Drawn() > Length * (1 + Overdrawn) + 2 * Radius) Lay(from, to, medium);
        else Carry(from, to);

        // Paused: it stays as it is (a step of no time would still carry the nodes on by their speed).
        if (!(seconds > 0)) return;

        Read(medium);
        float left = Math.Min(seconds, MostStep);
        int steps = Math.Clamp((int)MathF.Ceiling(left / Substep - 1e-3f), 1, MostSubsteps);
        float h = left / steps;
        for (int s = 0; s < steps; s++) Substeps(h, from, to, medium);
        Give(left, asked, wrapped);
    }

    /// <summary>
    /// The free nodes off the floor carried along with its ends since the last step (each by its share of the way between their two moves),
    /// their speed kept: its own motion is what it has besides theirs, which its medium damps. Left where they were in the world and dragged
    /// after ends moving fast together (a chain from a hull under way), the nodes lagged behind them and hooked round the end.
    /// </summary>
    void Carry(Vector3 from, Vector3 to)
    {
        Vector3 byFrom = from - _nodes[0], byTo = to - _nodes[^1];
        for (int i = 1; i < _nodes.Length - 1; i++)
        {
            if (_nodes[i].Y <= _floor[i] + 1e-3f) continue;

            var by = Vector3.Lerp(byFrom, byTo, Share(i));
            _nodes[i] += by;
            _was[i] += by;
        }

        // The ends taken along too: a paused step stops here, and with an end left behind the next one carried the nodes again by the same
        // move, frame after frame (an end moved once as the game paused sent the rope off sideways until it was laid again).
        Pin(from, to);
    }

    void Obstacles(in RopeMedium medium, Vector3 to)
    {
        _obstacles.Clear();
        if (medium.Obstacles is not { } all) return;

        foreach (var o in all)
        {
            var end = to;
            bool inside = o.Out(ref end, 0), left = _through.Contains(o.Shape);
            if (inside && (left || Vector3.Distance(end, to) > Radius))
            {
                if (!left) _through.Add(o.Shape);
                continue;
            }

            if (left) _through.Remove(o.Shape);
            end = to;
            _obstacles.Add((o, o.Out(ref end, Radius)));
        }
    }

    /// <summary>
    /// Whether the straight way between its ends runs through a solid deeper than its radius (only then is it given length,
    /// <see cref="Give"/>: not a chain hanging on the plating's face).
    /// </summary>
    bool Wrapped(Vector3 from, Vector3 to)
    {
        foreach (var (o, _) in _obstacles)
            for (int k = 1; k < 16; k++)
            {
                var p = Vector3.Lerp(from, to, k / 16f);
                if (o.Out(ref p, -Radius)) return true;
            }

        return false;
    }

    /// <summary>
    /// Its length as its nodes lie (units).
    /// </summary>
    float Drawn()
    {
        float drawn = 0;
        for (int i = 1; i < _nodes.Length; i++) drawn += Vector3.Distance(_nodes[i - 1], _nodes[i]);
        return drawn;
    }

    /// <summary>
    /// The length a solid in its way takes up: a rope stretched round one (the straight way between its ends runs through it) is given what
    /// it is drawn over the length asked, up to <see cref="MostGive"/> of the length <paramref name="asked"/>, and gives it back slowly once nothing
    /// stretches it, soon once the way is clear (at once, a way along a solid's edge had the rope bow out and back from frame to frame). Held
    /// to its length, a taut rope round a hull fought the solid and stood out from it.
    /// </summary>
    void Give(float seconds, float asked, bool wrapped)
    {
        if (!wrapped)
        {
            _give *= MathF.Max(0, 1 - GiveUp * seconds);
            return;
        }

        float drawn = Drawn();
        _give = drawn - Length > StretchShare * Length ? MathF.Min(drawn - asked, MostGive * asked) : MathF.Max(0, _give - GiveBack * Length * seconds);
    }

    /// <summary>
    /// How far along the rope node <paramref name="i"/> lies, as a share of its length: evenly, but for a rope out of a hole
    /// (<see cref="Clear"/>), whose first piece is no longer than twice the hole, so that its first node lies just out of it and the rope turns
    /// where it comes out rather than a whole piece further on (a long first piece held off the surface by its radius at its end leaned out).
    /// </summary>
    float Share(int i)
    {
        int pieces = _nodes.Length - 1;
        if (i <= 0) return 0;

        float first = Clear > 0 && Length > 0 ? MathF.Min(2 * Clear / Length, 1f / pieces) : 1f / pieces;
        return first + (i - 1) * (1 - first) / (pieces - 1);
    }

    /// <summary>
    /// Piece <paramref name="i"/>'s length at rest.
    /// </summary>
    float Rest(int i) => Length * (Share(i + 1) - Share(i));

    /// <summary>
    /// Whether an end moved further than the rope follows in a step.
    /// </summary>
    bool Jumped(Vector3 from, Vector3 to)
    {
        float most = MathF.Max(LeastJump, JumpShare * Length);
        return Vector3.DistanceSquared(from, _nodes[0]) > most * most || Vector3.DistanceSquared(to, _nodes[^1]) > most * most;
    }

    /// <summary>
    /// Lays the rope near its rest between its ends, each piece at its own length: down to the floor and along it where its second end lies on
    /// it, else hanging in an arc; then settles it against the floor and the solids with no speed. Laid with its pieces pressed together (a
    /// parabola cut off at the floor), it sprang apart and flew about for seconds.
    /// </summary>
    void Lay(Vector3 from, Vector3 to, in RopeMedium medium)
    {
        if (medium.Floor is { } floor && to.Y - floor(to.X, to.Z) < Length * LyingShare) LayOnFloor(from, to, floor);
        else LayHanging(from, to, medium.Floor);

        _laid = true;
        _nodes.CopyTo(_was, 0);
        Read(medium);
        for (int s = 0; s < SettleSteps; s++)
        {
            Substeps(Substep, from, to, medium);
            _nodes.CopyTo(_was, 0);
        }
    }

    /// <summary>
    /// Laid straight down to the floor, as far toward its second end as its slack leaves it, and on along the floor to it; slack past a way
    /// straight down lies in a loop to one side.
    /// </summary>
    void LayOnFloor(Vector3 from, Vector3 to, Func<float, float, float> floor)
    {
        var way = new Vector3(to.X - from.X, 0, to.Z - from.Z);
        float along = way.Length(), drop = MathF.Max(0, from.Y - to.Y), slack = Length - along;
        way = along > 1e-3f ? way / along : Vector3.UnitX;

        // The way down and the rest of the floor's way are as long as the rope: sqrt(drop² + reach²) + along - reach = Length.
        float reach = slack < drop ? MathF.Min(along, (drop * drop - slack * slack) / MathF.Max(2 * slack, 1e-3f)) : 0;
        float down = MathF.Sqrt(drop * drop + reach * reach);
        var touch = new Vector3(from.X, to.Y, from.Z) + way * reach;
        var loop = new Arc(touch, to, Vector3.Cross(way, Vector3.UnitY), Length - down);
        for (int i = 0; i < _nodes.Length; i++)
        {
            float at = Share(i) * Length;
            var p = at < down ? Vector3.Lerp(from, touch, at / down) : loop.At(at - down);
            float under = floor(p.X, p.Z);
            _nodes[i] = p with { Y = at < down ? MathF.Max(p.Y, under) : under };
        }

        Pin(from, to);
    }

    /// <summary>
    /// Laid in an arc under the straight line between its ends, no lower than the floor.
    /// </summary>
    void LayHanging(Vector3 from, Vector3 to, Func<float, float, float>? floor)
    {
        var way = to - from;
        var under = -Vector3.UnitY + (way.LengthSquared() > 1e-6f ? way * (way.Y / way.LengthSquared()) : Vector3.Zero);
        var arc = new Arc(from, to, under.LengthSquared() > 1e-6f ? Vector3.Normalize(under) : Vector3.UnitX, Length);
        for (int i = 0; i < _nodes.Length; i++)
        {
            var p = arc.At(Share(i) * Length);
            _nodes[i] = p with { Y = MathF.Max(p.Y, floor?.Invoke(p.X, p.Z) ?? float.NegativeInfinity) };
        }

        Pin(from, to);
    }

    /// <summary>
    /// The circle's arc of a given length between two points, bowed out to <c>side</c> (a unit vector across the line between them).
    /// </summary>
    readonly struct Arc
    {
        readonly Vector3 _from, _middle, _along, _side;
        readonly float _half, _radius;

        public Arc(Vector3 from, Vector3 to, Vector3 side, float length)
        {
            var way = to - from;
            float chord = way.Length();
            (_from, _middle, _side) = (from, (from + to) / 2, side);
            _along = chord > 1e-3f ? way / chord : Vector3.Normalize(Vector3.Cross(side, MathF.Abs(side.Y) < 0.5f ? Vector3.UnitY : Vector3.UnitX));
            _half = HalfAngle(length > 0 ? chord / length : 1);
            _radius = _half > 0 ? length / (2 * _half) : 0;
        }

        /// <summary>
        /// Half the angle an arc turns through whose chord is <paramref name="share"/> of its length: where sin(x) / x is that share (0: straight).
        /// </summary>
        static float HalfAngle(float share)
        {
            if (share > 0.9999f) return 0;

            float low = 0, high = MathF.PI;
            for (int k = 0; k < 20; k++)
            {
                float x = (low + high) / 2;
                if (MathF.Sin(x) / x > share) low = x;
                else high = x;
            }

            return (low + high) / 2;
        }

        /// <summary>
        /// The point <paramref name="distance"/> along it.
        /// </summary>
        public Vector3 At(float distance)
        {
            if (_half == 0) return _from + _along * distance;

            float angle = distance / _radius - _half;
            return _middle + _along * (_radius * MathF.Sin(angle)) + _side * (_radius * (MathF.Cos(angle) - MathF.Cos(_half)));
        }
    }

    /// <summary>
    /// The surface and the floor under each node, once a step: they change little within a frame.
    /// </summary>
    void Read(in RopeMedium medium)
    {
        for (int i = 0; i < _nodes.Length; i++)
        {
            _surface[i] = medium.Surface?.Invoke(_nodes[i].X, _nodes[i].Z) ?? float.NegativeInfinity;
            _floor[i] = medium.Floor?.Invoke(_nodes[i].X, _nodes[i].Z) ?? float.NegativeInfinity;
        }
    }

    void Substeps(float h, Vector3 from, Vector3 to, in RopeMedium medium)
    {
        Move(h, medium);
        for (int pass = 0; pass < Passes; pass++)
        {
            Pin(from, to);
            Constrain((pass & 1) == 0);
            Floor();
            // The solids every other pass, the pieces every few: most of the cost, and the passes between keep them near.
            if (pass % 2 == 1) Collide(pass % PieceEvery == PieceEvery - 1 ? PieceSamples : null);
        }

        Pin(from, to);
        Straighten(to);
        Collide(FinePieceSamples);
        Bound(to);
        Rub(medium);
    }

    /// <summary>
    /// A rope with little slack drawn toward the straight line between its ends (<see cref="TautSlack"/>), its nodes evenly along it; their
    /// speed kept.
    /// </summary>
    void Straighten(Vector3 to)
    {
        var from = _nodes[0];
        int last = _nodes.Length - 1;
        float span = Vector3.Distance(from, to);
        if (!(span > 1e-3f)) return;

        float pull = 1 - (Length / span - 1) / TautSlack;
        if (!(pull > 0)) return;

        pull = MathF.Min(1, pull);
        for (int i = 1; i < last; i++)
        {
            var shift = (Vector3.Lerp(from, to, Share(i)) - _nodes[i]) * pull;
            _nodes[i] += shift;
            _was[i] += shift;
        }
    }

    /// <summary>
    /// Each free node kept within reach of both ends along the rope (as far from each as its length to it): a hard bound over the passes,
    /// which a rope whose ends and solids move fast together left behind.
    /// </summary>
    void Bound(Vector3 to)
    {
        var from = _nodes[0];
        for (int i = 1; i < _nodes.Length - 1; i++)
        {
            float share = Share(i);
            Within(ref _nodes[i], from, share * Length);
            Within(ref _nodes[i], to, (1 - share) * Length);
        }

        static void Within(ref Vector3 node, Vector3 end, float reach)
        {
            var d = node - end;
            float apart = d.Length();
            if (apart > reach) node = end + d * (reach / apart);
        }
    }

    /// <summary>
    /// Each free node carried on by its speed, damped by its medium, and pulled down by its weight there.
    /// </summary>
    void Move(float h, in RopeMedium medium)
    {
        for (int i = 1; i < _nodes.Length - 1; i++)
        {
            bool wet = _nodes[i].Y < _surface[i];
            float damping = wet ? medium.WaterDamping : medium.AirDamping;
            float weight = wet ? medium.WaterWeight : 1;
            var speed = (_nodes[i] - _was[i]) * MathF.Max(0, 1 - damping * h);
            _was[i] = _nodes[i];
            _nodes[i] += speed - Vector3.UnitY * (medium.Gravity * weight * h * h);
        }
    }

    void Pin(Vector3 from, Vector3 to) => (_nodes[0], _nodes[^1]) = (from, to);

    /// <summary>
    /// One pass of the pieces' lengths, swept one way or the other (alternating keeps the sag even); a piece next to an end moves only its free
    /// node.
    /// </summary>
    void Constrain(bool forward)
    {
        int count = _nodes.Length - 1;
        for (int k = 0; k < count; k++)
        {
            int i = forward ? k : count - 1 - k;
            var (a, b) = (_nodes[i], _nodes[i + 1]);
            var d = b - a;
            float apart = d.Length();
            if (apart < 1e-6f) continue;

            var fix = d * ((apart - Rest(i)) / apart);
            bool aFree = i > 0, bFree = i + 1 < count;
            if (aFree && bFree)
            {
                _nodes[i] += fix / 2;
                _nodes[i + 1] -= fix / 2;
            }
            else if (aFree) _nodes[i] += fix;
            else if (bFree) _nodes[i + 1] -= fix;
        }
    }

    /// <summary>
    /// The free nodes kept on the floor, going no further down into it.
    /// </summary>
    void Floor()
    {
        for (int i = 1; i < _nodes.Length - 1; i++)
        {
            if (_nodes[i].Y >= _floor[i]) continue;

            _nodes[i].Y = _floor[i];
            _was[i].Y = MathF.Max(_was[i].Y, _floor[i]);
        }
    }

    /// <summary>
    /// The floor's friction: each node lying on it keeps only <see cref="RopeMedium.FloorSlide"/> of its slide (once a substep, after the passes).
    /// </summary>
    void Rub(in RopeMedium medium)
    {
        for (int i = 1; i < _nodes.Length - 1; i++)
        {
            if (_nodes[i].Y > _floor[i] + 1e-3f) continue;

            var slide = _nodes[i] - _was[i];
            _was[i] = _nodes[i] - new Vector3(slide.X * medium.FloorSlide, slide.Y, slide.Z * medium.FloorSlide);
        }
    }

    /// <summary>
    /// The free nodes and the pieces between them kept out of the solids by the radius: a node pushed out over the nearest face, a piece's
    /// point pushed out moving its two nodes by their shares of it (a held one not at all).
    /// </summary>
    void Collide(float[]? samples)
    {
        if (_obstacles.Count == 0) return;

        int last = _nodes.Length - 1;
        foreach (var (o, against) in _obstacles)
        {
            // The pieces first: a piece pushed out over one face can carry a node in over another, which the nodes then take back.
            // The first piece goes out through the hole and over its lip.
            int pieces = against ? last - 1 : last;
            for (int i = 1; i < pieces && samples is not null; i++) Piece(o, i, i + 1 < last, samples);
            for (int i = 1; i < last; i++) o.Out(ref _nodes[i], Radius);
        }
    }

    void Piece(RopeObstacle o, int i, bool bFree, float[] samples)
    {
        foreach (float t in samples)
        {
            var at = Vector3.Lerp(_nodes[i], _nodes[i + 1], t);

            var moved = at;
            if (!o.Out(ref moved, Radius)) continue;

            float wa = 1 - t, wb = bFree ? t : 0, sum = wa * wa + wb * wb;
            if (sum < 1e-6f) continue;

            var push = moved - at;
            _nodes[i] += push * (wa / sum);
            _nodes[i + 1] += push * (wb / sum);
        }
    }

    /// <summary>
    /// The rope as a smooth line into <paramref name="into"/>: each piece cut into <paramref name="cuts"/> along a Catmull-Rom curve through the
    /// nodes (links laid along the bare nodes kinked at each).
    /// </summary>
    public void Smooth(int cuts, List<Vector3> into)
    {
        into.Clear();
        int last = _nodes.Length - 1;
        cuts = Math.Max(1, cuts);
        for (int i = 0; i < last; i++)
        {
            var (p0, p1, p2, p3) = (_nodes[Math.Max(0, i - 1)], _nodes[i], _nodes[i + 1], _nodes[Math.Min(last, i + 2)]);
            for (int c = 0; c < cuts; c++)
            {
                var point = CatmullRom(p0, p1, p2, p3, c / (float)cuts);
                into.Add(i > 0 ? Kept(point) : point);
            }
        }

        into.Add(_nodes[last]);
    }

    /// <summary>
    /// A point of the smoothed line kept out of the solids as the nodes are (the curve bows a little past them).
    /// </summary>
    Vector3 Kept(Vector3 point)
    {
        foreach (var (o, _) in _obstacles) o.Out(ref point, Radius);
        return point;
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (3 * p1 - p0 - 3 * p2 + p3) * t3);
    }
}
