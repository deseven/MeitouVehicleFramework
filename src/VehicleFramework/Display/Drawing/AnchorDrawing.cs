using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A hull's anchors drawn (<see cref="VehicleSnapshot.Anchors"/>, <see cref="AnchorGear"/>): each anchor's mesh where the simulation has it, in
/// or running out of its place with the drawn hull, out of it between the last two snapshots, a jump in its pose (hanging to lying on the bed,
/// lying to hanging, out of its place and back in) eased over <see cref="EaseSeconds"/>; foam laid where it goes into the water and comes out;
/// and its chain, a <see cref="Rope"/> from the hawse to the shackle of the length paid out, taut by the chain's tension, kept out of the hull
/// it hangs from (its shape as the water sees it, <see cref="HullShape"/>, as a <see cref="RopeLoft"/> at its drawn pose) but at the hawse,
/// out of which it comes and turns down at once under its weight, hanging along the plating; stowed, a short straight run from its shackle
/// (<see cref="StowedRun"/>); links laid along it (<see cref="ChainLinks"/>). Display only.
/// </summary>
sealed class AnchorDrawing(ModContext mod)
{
    /// <summary>
    /// The seconds a jump in an anchor's pose is eased over.
    /// </summary>
    const float EaseSeconds = 0.6f;
    /// <summary>
    /// The pieces of a chain's rope and how many cuts of the smoothed line each piece is drawn with.
    /// </summary>
    const int RopeSegments = 24, SmoothCuts = 4;
    /// <summary>
    /// Half a link's width as a share of its pitch (a common link is 3.6 bars wide, a bar a quarter of the pitch): how far the rope keeps its
    /// middle line from the hull, so that a hanging chain lies along the plating; a link's pitch round the hawse is its hole, where the hull is
    /// not minded (<see cref="Rope.Clear"/>).
    /// </summary>
    const float HalfWidth = 0.45f;
    /// <summary>
    /// The link budget: the most links one chain is drawn with, all chains in a frame together (the nearest first) and the least any chain is
    /// given however little is left (it is drawn coarser, never not at all). A chain's set of meshes is always <see cref="MostPerChain"/>
    /// of them and handed every frame while it is in range, the links it does not use shrunk to nothing: the engine makes a set's
    /// instances again when its list changes or it was not drawn for a frame, and fades new ones in over half a second (the chain vanished).
    /// </summary>
    internal const int MostPerChain = 128, MostPerFrame = 384, LeastPerChain = 16;
    /// <summary>
    /// How much nearer a chain is still handed (hidden) than where its links would show: past it they are under a pixel, and a chain's set is
    /// dropped and made again only out there, where its fade-in can't be seen.
    /// </summary>
    const float KeptNearer = 1.5f;
    /// <summary>
    /// A stowed chain's run on from a shackle back in its pipe or roller (toward its windlass), in links.
    /// </summary>
    const float StowedLinks = 3;
    /// <summary>
    /// The game's seconds a chain not drawn keeps its rope's shape: past it the rope is laid again.
    /// </summary>
    const double KeptSeconds = 0.5;
    /// <summary>
    /// The scale of a link not used: too small to see.
    /// </summary>
    internal const float Gone = 1e-3f;
    /// <summary>
    /// How long foam is laid where an anchor goes through the surface (seconds), its radius in the anchor's sizes and its strength.
    /// </summary>
    const float FoamSeconds = 0.8f, FoamSize = 0.6f, FoamStrength = 0.7f;

    /// <summary>
    /// One anchor as drawn: whether it was in its place and its phase (a change of either eases the pose), its pose last drawn, the jump being
    /// eased and how much of it is left, whether it was in the water, the foam being laid, its rope and when it was last stepped.
    /// </summary>
    internal sealed class Drawn
    {
        public bool Placed, Seen;
        public AnchorPhase Phase;
        public Vector3 Position, Jump;
        public Quaternion Rotation = Quaternion.Identity, Turn = Quaternion.Identity;
        public float Easing, Foam;
        public bool Wet, Dipped;
        public Vector3 FoamAt;
        public readonly Rope Rope = new(RopeSegments);
        public double Stepped;
        /// <summary>
        /// The x of the link at the anchor as last drawn: its roll carried on from frame to frame.
        /// </summary>
        public Vector3? Roll;
    }

    /// <summary>
    /// Each hull's shape as the rope sees it, in the vehicle's space.
    /// </summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VehicleDefinition, RopeLoft> s_hulls = new();

    /// <summary>
    /// How a chain is drawn this frame: handed with all its links hidden (off the screen or too small), stowed (<see cref="StowedRun"/>) or
    /// hanging from its hawse (its rope).
    /// </summary>
    internal enum ChainUse { Hidden, Stowed, Hanging }

    /// <summary>
    /// A chain to draw this frame: its link's mesh, pitch (at its scale) and scale; for a stowed one, the anchor's back (its +y) and the way
    /// into the hull at the hawse.
    /// </summary>
    internal readonly record struct Chain(string Key, Drawn Drawn, string Link, float Pitch, float Scale, ChainUse Use, Vector3 Hawse,
        Vector3 Shackle, float Length, float Tension, Vector3 Across, Vector3 Back, Vector3 Inward, RopeObstacle Hull, float Distance);

    readonly Dictionary<(int Vehicle, int Anchor), Drawn> _drawn = [];
    readonly List<Chain> _chains = [];
    readonly List<ModMesh> _meshes = [];
    readonly List<Vector3> _line = [];
    readonly List<LinkPose> _links = [];
    double _clock;

    /// <summary>
    /// <paramref name="now"/>'s anchors at the hull's drawn pose (<paramref name="position"/>, <paramref name="rotation"/>) this frame of
    /// <paramref name="seconds"/>: the anchors drawn, their chains kept for <see cref="Show"/>.
    /// </summary>
    internal void Offer(ModFrame frame, VehicleSnapshot now, VehicleSnapshot? before, Vector3 position, Quaternion rotation, float seconds)
    {
        if (VehicleAnchors.Gear(now.Definition) is not { } gear || now.Anchors.Count != gear.Places.Count) return;

        _meshes.Clear();
        var was = before is { } then && then.Anchors.Count == now.Anchors.Count ? then.Anchors : null;
        for (int i = 0; i < gear.Places.Count; i++)
        {
            var key = (now.Id.Value, i);
            if (!_drawn.TryGetValue(key, out var drawn)) _drawn[key] = drawn = new Drawn();

            var view = now.Anchors[i];
            var place = gear.Places[i];
            var hawse = position + Vector3.Transform(place.Hawse, rotation);
            var (at, turn) = Pose(place, view, was?[i], frame.Alpha, position, rotation, drawn, seconds);
            Splash(gear, drawn, at, seconds);
            if (gear.Mesh.Length > 0)
                _meshes.Add(new ModMesh(gear.Mesh, Matrix4x4.CreateScale(gear.Scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at)));

            if (gear.Link is not { } link) continue;

            float pitch = gear.LinkPitch * gear.Scale;
            float distance = MathF.Min(Vector3.Distance(frame.CameraEye, hawse), Vector3.Distance(frame.CameraEye, at));
            if (Use(view, InView(frame, hawse, at), pitch, Sight(frame, at).Focal / MathF.Max(1, distance)) is not { } use) continue;

            float chain = was?[i] is { } a && Placed(a) == Placed(view) ? float.Lerp(a.Chain, view.Chain, frame.Alpha) : view.Chain;
            var across = Vector3.Transform(Vector3.UnitX, rotation);
            var back = Vector3.Transform(Vector3.UnitY, rotation * place.StowedRotation);
            var inward = Vector3.Transform(Inward(place.Hawse), rotation);
            var hull = new RopeObstacle(HullOf(now.Definition), position, rotation);
            string chainKey = string.Create(CultureInfo.InvariantCulture, $"vehicle anchor chain {now.Id.Value} {i}");
            _chains.Add(new Chain(chainKey, drawn, link, pitch, gear.Scale, use, hawse, at, chain, view.Tension, across, back, inward, hull, distance));
        }

        if (_meshes.Count > 0) mod.Meshes.Draw(string.Create(CultureInfo.InvariantCulture, $"vehicle anchors {now.Id.Value}"), _meshes);
    }

    /// <summary>
    /// The hull of <paramref name="d"/> as the rope sees it: its shape as the water sees it (up to its sheer), in the body box's space.
    /// </summary>
    static RopeLoft HullOf(VehicleDefinition d) => s_hulls.GetValue(d, static d =>
    {
        var shape = HullShape.Of(d);
        return RopeLoft.Of([.. shape.Vertices.Select(v => v with { Z = v.Z - shape.Shift })], shape.Triangles);
    });

    /// <summary>
    /// Whether the anchor is in or running out of its place (drawn with the hull, no chain out).
    /// </summary>
    static bool Placed(AnchorView view) => view.Phase is AnchorPhase.Stowed or AnchorPhase.Waiting || view.Out < 1;

    /// <summary>
    /// The anchor's pose this frame: in its place with the drawn hull, out of it between the two snapshots; a change of phase or of being in
    /// its place starts an ease from where it was last drawn.
    /// </summary>
    internal static (Vector3 At, Quaternion Turn) Pose(AnchorPlace place, AnchorView view, AnchorView? was, float alpha, Vector3 position,
        Quaternion rotation, Drawn drawn, float seconds)
    {
        bool placed = Placed(view), same = was is { } w && w.Phase == view.Phase && Placed(w) == placed;
        Vector3 at;
        Quaternion turn;
        if (placed)
        {
            float out_ = same ? float.Lerp(was!.Value.Out, view.Out, alpha) : view.Out;
            at = position + Vector3.Transform(Vector3.Lerp(place.Shackle, place.Hawse, view.Phase is AnchorPhase.Stowed or AnchorPhase.Waiting ? 0 : out_), rotation);
            turn = rotation * place.StowedRotation;
        }
        else
        {
            at = same ? Vector3.Lerp(was!.Value.Position, view.Position, alpha) : view.Position;
            turn = same ? Quaternion.Slerp(was!.Value.Rotation, view.Rotation, alpha) : view.Rotation;
        }

        if (drawn.Seen && (drawn.Placed != placed || drawn.Phase != view.Phase))
            (drawn.Jump, drawn.Turn, drawn.Easing) = (drawn.Position - at, drawn.Rotation * Quaternion.Inverse(turn), 1);

        drawn.Easing = MathF.Max(0, drawn.Easing - seconds / EaseSeconds);
        float left = drawn.Easing * drawn.Easing * (3 - 2 * drawn.Easing);
        var easedAt = at + drawn.Jump * left;
        var easedTurn = Quaternion.Normalize(Quaternion.Slerp(turn, drawn.Turn * turn, left));
        (drawn.Seen, drawn.Placed, drawn.Phase, drawn.Position, drawn.Rotation) = (true, placed, view.Phase, easedAt, easedTurn);
        return (easedAt, easedTurn);
    }

    /// <summary>
    /// Foam laid for <see cref="FoamSeconds"/> where the anchor goes into the water or comes out of it.
    /// </summary>
    void Splash(AnchorGear gear, Drawn drawn, Vector3 at, float seconds)
    {
        bool wet = at.Y < mod.WaterSurface(at);
        if (drawn.Dipped && wet != drawn.Wet && !drawn.Placed) (drawn.Foam, drawn.FoamAt) = (FoamSeconds, at);
        (drawn.Wet, drawn.Dipped) = (wet, true);
        if (!(drawn.Foam > 0)) return;

        drawn.Foam -= seconds;
        mod.LayWaterFoam(drawn.FoamAt, drawn.FoamAt, MathF.Max(1, gear.Size * FoamSize), FoamStrength);
    }

    /// <summary>
    /// How a chain is drawn this frame (null: not at all, its links under a pixel even <see cref="KeptNearer"/> nearer) where it is
    /// <paramref name="inView"/> or not and a unit spans <paramref name="pixels"/>.
    /// </summary>
    internal static ChainUse? Use(AnchorView view, bool inView, float pitch, float pixels)
    {
        if (ChainLinks.Look(pitch, pixels * KeptNearer).Stride == 0) return null;
        if (!inView || ChainLinks.Look(pitch, pixels).Stride == 0) return ChainUse.Hidden;

        return Placed(view) ? ChainUse.Stowed : ChainUse.Hanging;
    }

    /// <summary>
    /// The way into the hull at a hawse (the vehicle's space): level, toward its middle.
    /// </summary>
    static Vector3 Inward(Vector3 hawse)
    {
        var way = new Vector3(-hawse.X, 0, -hawse.Z);
        return way.LengthSquared() > 1e-6f ? Vector3.Normalize(way) : -Vector3.UnitZ;
    }

    /// <summary>
    /// Whether either end of a chain or its middle is on the screen or near it (<see cref="ScreenView.Shows"/>).
    /// </summary>
    static bool InView(ModFrame frame, Vector3 a, Vector3 b) => frame.Shows(a) || frame.Shows(b) || frame.Shows((a + b) / 2);

    /// <summary>
    /// Once a frame, after every hull's <see cref="Offer"/>: each chain's rope stepped and its links drawn, the nearest chains first, within
    /// the budget (<see cref="MostPerChain"/>, <see cref="MostPerFrame"/>).
    /// </summary>
    internal void Show(ModFrame frame, float seconds)
    {
        _clock += Math.Max(0, seconds);
        _chains.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        int left = MostPerFrame;
        var medium = new RopeMedium(VehiclePhysics.Gravity, (x, z) => mod.WaterSurface(new Vector3(x, 0, z)), mod.Terrain.HeightAt);
        var sight = _chains.Count > 0 ? Sight(frame, _chains[0].Shackle) : default;
        foreach (var c in _chains)
        {
            Lay(c, sight, medium, seconds, _clock, Share(left), _line, _links);
            left -= _links.Count;
            Set(c, _links, _meshes);
            mod.Meshes.Draw(c.Key, _meshes);
        }

        _chains.Clear();
    }

    /// <summary>
    /// The links a chain is given out of the <paramref name="left"/> of the frame's budget.
    /// </summary>
    internal static int Share(int left) => Math.Clamp(left, LeastPerChain, MostPerChain);

    /// <summary>
    /// <paramref name="c"/>'s links this frame, no more than <paramref name="most"/>, into <paramref name="links"/> (none while hidden), its
    /// rope stepped while it hangs; <paramref name="clock"/> is the game's seconds so far.
    /// </summary>
    internal static void Lay(in Chain c, ChainSight sight, RopeMedium medium, float seconds, double clock, int most, List<Vector3> line,
        List<LinkPose> links)
    {
        links.Clear();
        if (c.Use == ChainUse.Hidden) return;

        if (c.Use == ChainUse.Stowed) StowedRun(c.Shackle, c.Hawse, c.Back, c.Inward, c.Pitch, line);
        else Hang(c, medium, seconds, clock, line);
        c.Drawn.Roll = ChainLinks.Lay(line, c.Pitch, sight, most, links, c.Drawn.Roll ?? c.Across);
    }

    /// <summary>
    /// A hanging chain's rope stepped and its smoothed line into <paramref name="line"/>, from the anchor to the hawse and a link on into the
    /// hull: paid out or hauled in, the chain runs out of the hawse and into it link by link.
    /// </summary>
    static void Hang(in Chain c, RopeMedium medium, float seconds, double clock, List<Vector3> line)
    {
        var rope = c.Drawn.Rope;
        // Less this frame's own time: a long frame is no time off the screen (the chain was laid again in plain view after every hitch).
        if (clock - c.Drawn.Stepped - seconds > KeptSeconds) rope.Forget();
        c.Drawn.Stepped = clock;
        (rope.Radius, rope.Clear) = (HalfWidth * c.Pitch, c.Pitch);
        var length = Taut(c.Hawse, c.Shackle, c.Length, c.Tension);
        rope.Step(seconds, c.Hawse, c.Shackle, length, medium with { Obstacles = [c.Hull] });

        rope.Smooth(SmoothCuts, line);
        line.Reverse();
        // On a link into the hull: at the hawse, with none out yet, it still shows; its last link goes in, not on up the plating.
        line.Add(c.Hawse + c.Inward * c.Pitch);
    }

    /// <summary>
    /// A stowed (or running out, or home again) anchor's chain from its <paramref name="shackle"/>, straight: up into the hawse and a link
    /// on into the hull (<paramref name="inward"/>) where it hangs under its hawse, else on along its <paramref name="back"/> (up its
    /// pipe, along its roller toward the windlass).
    /// </summary>
    internal static void StowedRun(Vector3 shackle, Vector3 hawse, Vector3 back, Vector3 inward, float pitch, List<Vector3> into)
    {
        into.Clear();
        into.Add(shackle);
        var up = hawse - shackle;
        float apart = up.Length();
        if (apart < pitch / 4) into.Add(shackle + inward * pitch);
        else if (Vector3.Dot(up, back) > 0)
        {
            into.Add(hawse);
            into.Add(hawse + inward * pitch);
        }
        else into.Add(shackle + back * (StowedLinks * pitch));
    }

    /// <summary>
    /// How the chains are seen this frame: the pixels a unit across the view spans at <paramref name="point"/>, times its distance (the
    /// screen's height for a quarter turn's view where the point is not on the screen).
    /// </summary>
    static ChainSight Sight(ModFrame frame, Vector3 point)
    {
        var eye = frame.CameraEye;
        var view = point - eye;
        var across = Vector3.Cross(view, Vector3.UnitY);
        across = across.LengthSquared() > 1e-6f ? Vector3.Normalize(across) : Vector3.UnitX;
        if (frame.Project(point) is { } a && frame.Project(point + across) is { } b && Vector2.Distance(a, b) > 0)
            return new ChainSight(eye, Vector2.Distance(a, b) * view.Length());

        return new ChainSight(eye, frame.ScreenSize.Y);
    }

    /// <summary>
    /// The length a chain's rope is given: what is paid out while it is slack, drawn in to its ends' distance as its
    /// <paramref name="tension"/> rises (0 to 1), never shorter than that distance.
    /// </summary>
    internal static float Taut(Vector3 hawse, Vector3 shackle, float length, float tension)
    {
        float span = Vector3.Distance(hawse, shackle);
        return length <= span ? span : float.Lerp(length, span, Math.Clamp(tension, 0, 1));
    }

    /// <summary>
    /// A chain's set of meshes into <paramref name="into"/>: always <see cref="MostPerChain"/>, its links and the rest shrunk to nothing at
    /// the shackle.
    /// </summary>
    internal static void Set(in Chain c, List<LinkPose> links, List<ModMesh> into)
    {
        into.Clear();
        foreach (var link in links.Take(MostPerChain))
        {
            var stretch = Matrix4x4.CreateScale(link.Stretch * c.Scale);
            into.Add(new ModMesh(c.Link, stretch * Matrix4x4.CreateFromQuaternion(link.Turn) * Matrix4x4.CreateTranslation(link.At)));
        }

        var hidden = Matrix4x4.CreateScale(Gone) * Matrix4x4.CreateTranslation(c.Shackle);
        while (into.Count < MostPerChain) into.Add(new ModMesh(c.Link, hidden));
    }

    internal void Forget(IReadOnlySet<int> present) => _drawn.KeepOnly(present, static k => k.Vehicle);
}
