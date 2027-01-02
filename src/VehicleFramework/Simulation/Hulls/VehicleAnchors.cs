using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's anchors (<see cref="AnchorGear"/>): the driver's order lets them go, each after a random wait of its own (seeded by the world, the
/// hull and the tick), to run out of its place to its hawse and fall from there through the water (<see cref="AnchorGear.SinkSpeed"/>) to the bed
/// (the terrain's height, <c>TerrainHeight</c>), into which it digs by half its size: hanging on its chain, it goes along under the hawse,
/// trailing behind it the faster the hull goes (<see cref="TrailSpeed"/>, never more than half the leash). Down, it is static and holds the hull
/// on its chain (<see cref="Tether"/>, level, <see cref="AnchorGear.Leash"/> round it from the hawse, a static radius), the chain's pull taken
/// along its line down to the bed (<see cref="Tether.Slope"/>, steep: pulled in, that end of the hull goes down and the other rises); its sag
/// takes up a crawl's way softly (<see cref="CalmSpeed"/>), past that it comes bar taut and hardly gives (<see cref="TautScale"/>), so a hull let
/// go fast is snatched as hard as the forces make it (decided by the user: an accident with its real consequences, not a safe stop), its
/// whole tension no more than the anchor holds (<see cref="Bound"/>); pulled past that,
/// the anchor drags over the bed (<see cref="Tether.Yield"/>) and holds where it comes to rest. Weighed, its line is hauled in at
/// <see cref="AnchorGear.HaulSpeed"/>, its reach shrinking with the line, so a hull nothing drives is drawn over its anchor and one that sets off
/// drags it along (<see cref="AnchorPhase.Heaving"/>), and once the line is nearly up and down it breaks out and comes up hanging under the hawse on the line
/// still out, trailing as a falling one does, and runs into its place: it never lies further from the hawse than the line out, and ends
/// stowed within the time the line takes to come in, whatever the hull does meanwhile (hauled straight toward where the hawse was, it was
/// left hanging in the air by a drifting hull for good). Not over a bed deeper than the chain reaches; never weighed while a ramp is down or moving. It may be let go at any speed (decided by
/// the user: dropped under way it stops the ship hard, its deck rears, and that may throw people): until one is down on the bed the hull is an
/// ordinary one under way in every respect (its order, its course and speed, new orders, the player's hand, the combat AI), and being at
/// anchor starts the moment the first takes hold and ends as it is weighed (decided by the user: nobody waits for a long line to come in): its
/// order ends silently and its screws idle while the chain arrests it (<see cref="Bite"/>). The jolt and the pitch reach the crash and deck rules as any other's; the hull itself takes no
/// crash damage from a line, only from touching something. While any anchor is down the hull takes no move order (all of a group refused with it),
/// its driver holds, the combat AI leaves it and it takes less of the waves (<see cref="HullSea"/>). A hull with anchors lowers a ramp only anchored (every anchor down) or touching the bottom, besides the sea's own rule
/// (<see cref="RampRefusal"/>). A hull without anchors is untouched. Serial phases.
/// <para>
/// Here: the orders, what they are refused for, what an anchor down means for the rest, how it is drawn and saved. Its motion and its chain are in <c>.Motion</c>.
/// </para>
/// </summary>
internal static partial class VehicleAnchors
{
    /// <summary>
    /// The salt of the let-go rolls.
    /// </summary>
    const ulong Salt = 0x616E63686F72;

    /// <summary>
    /// The anchors of <paramref name="d"/> (null: none; only a hull has them).
    /// </summary>
    public static AnchorGear? Gear(VehicleDefinition d) => d.Medium == VehicleMedium.Water && d.Hull?.Anchors is { Places.Count: > 0 } gear ? gear : null;

    /// <summary>
    /// A stowed state for each anchor of <paramref name="d"/>.
    /// </summary>
    public static AnchorState[] Make(VehicleDefinition d) => [.. Enumerable.Range(0, Gear(d)?.Places.Count ?? 0).Select(_ => new AnchorState())];

    /// <summary>
    /// Keeps <paramref name="v"/>'s anchors as many as its definition has (a refit): those it keeps as they are, the others stowed.
    /// </summary>
    public static void Fit(Vehicle v)
    {
        int count = Gear(v.Definition)?.Places.Count ?? 0;
        if (v.Anchors.Length == count) return;

        var fitted = Make(v.Definition);
        for (int i = 0; i < count && i < v.Anchors.Length; i++) fitted[i] = v.Anchors[i];
        v.Anchors = fitted;
    }

    /// <summary>
    /// Whether any anchor of <paramref name="v"/> is down: the hull is at anchor. One being weighed holds nobody back, on the bed or not.
    /// </summary>
    public static bool Holding(Vehicle v)
    {
        foreach (var a in v.Anchors)
            if (a.Phase == AnchorPhase.Down) return true;

        return false;
    }

    /// <summary>
    /// Whether an anchor in <paramref name="phase"/> lies on the bed.
    /// </summary>
    static bool OnBed(AnchorPhase phase) => phase is AnchorPhase.Down or AnchorPhase.Heaving;

    /// <summary>
    /// Whether <paramref name="v"/> lies fully at anchor: it has anchors and every one is down (what a ramp asks).
    /// </summary>
    public static bool Anchored(Vehicle v)
    {
        foreach (var a in v.Anchors)
            if (a.Phase != AnchorPhase.Down) return false;

        return v.Anchors.Length > 0;
    }

    /// <summary>
    /// Whether any anchor of <paramref name="v"/> is out of its place (waiting, falling, down or hauled): the hull stays where it is.
    /// </summary>
    public static bool Out(Vehicle v)
    {
        foreach (var a in v.Anchors)
            if (a.Phase != AnchorPhase.Stowed) return true;

        return false;
    }

    /// <summary>
    /// How far the hawse of <paramref name="d"/> goes freely from over its anchor (units).
    /// </summary>
    public static float LeashOf(VehicleDefinition d, AnchorGear gear) => gear.Leash ?? d.Size.X;

    /// <summary>
    /// The player's order to drop or weigh <paramref name="v"/>'s anchors: carried out, or refused with the reason told.
    /// </summary>
    public static void Order(World world, Vehicle v, bool drop, RngPurpose rolls)
    {
        if (Gear(v.Definition) is null || v.Destroyed) return;

        string? refused = drop ? DropRefusal(world, v) : WeighRefusal(v);
        if (refused is not null)
        {
            world.Post(refused);
            return;
        }

        if (drop) LetGo(world, v, rolls);
        else Weigh(v);
    }

    /// <summary>
    /// Why <paramref name="v"/>'s anchors can't be let go now (null: they can): the bed under one is deeper than its chain reaches.
    /// </summary>
    public static string? DropRefusal(World world, Vehicle v) => InReach(world, v) ? null : TooDeep();

    static string TooDeep() => Texts.Tr("The water is too deep to anchor here.");

    /// <summary>
    /// The first of <paramref name="v"/>'s anchors takes hold: whatever drove the hull (an order, the player's hand, the combat AI) ends there as a
    /// done order does, silently, and its screws go to idle (<see cref="HullDynamics.Idle"/>): the chain does the stopping.
    /// </summary>
    static void Bite(Vehicle v)
    {
        if (!Holding(v)) v.Route.Set(null);
    }

    /// <summary>
    /// Why <paramref name="v"/>'s anchors can't be weighed now (null: they can): a ramp is down or moving.
    /// </summary>
    public static string? WeighRefusal(Vehicle v) =>
        VehicleRamps.AnyMoved(v) ? Texts.Tr("The anchor can't be weighed while the ramp is down.") : null;

    /// <summary>
    /// Whether an anchor in <paramref name="phase"/> was let go by the last order (waiting, falling or down): the next order weighs it.
    /// </summary>
    public static bool Released(AnchorPhase phase) => phase is AnchorPhase.Waiting or AnchorPhase.Falling or AnchorPhase.Down;

    /// <summary>
    /// Whether the next order for <paramref name="v"/>'s anchors weighs them (any is <see cref="Released"/>), else it drops them.
    /// </summary>
    public static bool Weighs(Vehicle v) => v.Anchors.Any(a => Released(a.Phase));

    /// <summary>
    /// Why the next order for <paramref name="v"/>'s anchors (<see cref="Weighs"/>) would be refused now (null: it would not, or no anchors).
    /// </summary>
    public static string? NextRefusal(World world, Vehicle v) =>
        Gear(v.Definition) is null || v.Destroyed ? null : Weighs(v) ? WeighRefusal(v) : DropRefusal(world, v);

    /// <summary>
    /// Whether the bed under every anchor of <paramref name="v"/> not down yet lies within its chain's reach of its hawse.
    /// </summary>
    static bool InReach(World world, Vehicle v)
    {
        var gear = Gear(v.Definition)!;
        for (int i = 0; i < v.Anchors.Length; i++)
        {
            if (OnBed(v.Anchors[i].Phase)) continue;

            var hawse = World(v, gear.Places[i].Hawse);
            if (hawse.Y - world.Walkability.TerrainHeight(hawse.X, hawse.Z) > gear.ChainLength) return false;
        }

        return true;
    }

    /// <summary>
    /// Lets go every anchor of <paramref name="v"/> that hangs (the first at once, the others after random waits) and every one being hauled up
    /// (at once, from where it is). Until one takes hold (<see cref="Bite"/>) the hull is an ordinary one under way.
    /// </summary>
    public static void LetGo(World world, Vehicle v, RngPurpose rolls)
    {
        var gear = Gear(v.Definition)!;
        float first = float.PositiveInfinity;
        for (int i = 0; i < v.Anchors.Length; i++)
        {
            var a = v.Anchors[i];
            if (a.Phase == AnchorPhase.Stowed)
            {
                float roll = Rng.Float(Rng.Hash(world.Seed, Salt ^ (ulong)v.Id.Value, rolls, (ulong)world.Tick * 8 + (ulong)i));
                (a.Phase, a.Wait) = (AnchorPhase.Waiting, roll * gear.LetGoSpread);
                first = MathF.Min(first, a.Wait);
            }
            else if (a.Phase == AnchorPhase.Hauling) (a.Phase, a.Sink, a.Yaw) = (AnchorPhase.Falling, 0, a.Out < 1 ? v.Yaw : a.Yaw);
            // Still on the bed: its line is paid out again.
            else if (a.Phase == AnchorPhase.Heaving)
            {
                Bite(v);
                (a.Phase, a.Chain) = (AnchorPhase.Down, Paid(v, gear, gear.Places[i], a.Position.Y));
            }
        }

        // The spread is between the anchors, not before the first: a single anchor waited for nothing.
        if (float.IsFinite(first))
            foreach (var a in v.Anchors)
                if (a.Phase == AnchorPhase.Waiting) a.Wait -= first;
    }

    /// <summary>
    /// Weighs every anchor of <paramref name="v"/>: the line of one down is hauled in until it breaks out (<see cref="AnchorPhase.Heaving"/>); one falling is hauled up from where it hangs; one waiting stays in its place.
    /// </summary>
    public static void Weigh(Vehicle v)
    {
        if (Gear(v.Definition) is not { } gear) return;

        for (int i = 0; i < v.Anchors.Length; i++)
        {
            var a = v.Anchors[i];
            float line = Vector3.Distance(World(v, gear.Places[i].Hawse), a.Position);
            if (a.Phase == AnchorPhase.Down) (a.Phase, a.Chain) = (AnchorPhase.Heaving, MathF.Max(a.Chain, line));
            else if (a.Phase == AnchorPhase.Falling) (a.Phase, a.Chain, a.Sink) = (AnchorPhase.Hauling, a.Out < 1 ? 0 : line, 0);
            else if (a.Phase == AnchorPhase.Waiting) a.Phase = AnchorPhase.Stowed;
        }
    }

    /// <summary>
    /// Every anchor of <paramref name="v"/> back in its place at once (the hull is put somewhere else).
    /// </summary>
    public static void Stow(Vehicle v)
    {
        foreach (var a in v.Anchors) (a.Phase, a.Wait, a.Out, a.Sink, a.Chain) = (AnchorPhase.Stowed, 0, 0, 0, 0);
    }

    /// <summary>
    /// Why <paramref name="v"/> may not lower a ramp for its anchors (null: it may): one with anchors only lies at anchor or touching the bottom
    /// (<paramref name="grounded"/>).
    /// </summary>
    public static string? RampRefusal(World world, Vehicle v, Func<World, Vehicle, bool> grounded) =>
        Gear(v.Definition) is null || Anchored(v) || grounded(world, v) ? null : Texts.Tr("The ramp can only be lowered at anchor or aground.");

    /// <summary>
    /// Whether a ramp of <paramref name="v"/> falls by itself (spawned, broken) for its anchors: it has none, every one is let go (about to be,
    /// falling or down), or it touches the bottom (<paramref name="grounded"/>).
    /// </summary>
    public static bool RampFalls(World world, Vehicle v, Func<World, Vehicle, bool> grounded)
    {
        if (Gear(v.Definition) is null) return true;

        foreach (var a in v.Anchors)
            if (a.Phase is AnchorPhase.Stowed or AnchorPhase.Hauling or AnchorPhase.Heaving) return grounded(world, v);

        return true;
    }

    /// <summary>
    /// Anchor <paramref name="i"/> of <paramref name="v"/> as the display draws it.
    /// </summary>
    public static AnchorView View(Vehicle v, int i)
    {
        var gear = Gear(v.Definition)!;
        var place = gear.Places[i];
        var a = v.Anchors[i];
        var hawse = World(v, place.Hawse);
        if (a.Phase is AnchorPhase.Stowed or AnchorPhase.Waiting || a.Out < 1)
        {
            float out_ = a.Phase is AnchorPhase.Stowed or AnchorPhase.Waiting ? 0 : a.Out;
            return new AnchorView(a.Phase, World(v, Vector3.Lerp(place.Shackle, place.Hawse, out_)), v.Rotation * place.StowedRotation, hawse, 0, 0, out_);
        }

        float chain = a.Phase == AnchorPhase.Falling ? Vector3.Distance(hawse, a.Position) : a.Chain;
        float tension = TetherOf(v, i) is { } line ? line.Tension(hawse) : a.Phase is AnchorPhase.Hauling or AnchorPhase.Heaving ? 1 : 0;
        return new AnchorView(a.Phase, a.Position, OnBed(a.Phase) ? Lying(a.Yaw) : Hanging(a.Yaw), hawse, chain, tension, 1);
    }

    /// <summary>
    /// An anchor hanging from its shackle, its shank down, turned by <paramref name="yaw"/> about the up.
    /// </summary>
    static Quaternion Hanging(float yaw) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);

    /// <summary>
    /// An anchor lying on the bed from its shackle, its shank pointing to <paramref name="yaw"/> and down so that its crown lies half its size
    /// under the shackle (30 degrees).
    /// </summary>
    internal static Quaternion Lying(float yaw) => Hanging(yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 3);

    /// <summary>
    /// The point <paramref name="local"/> of <paramref name="v"/>'s space in the world.
    /// </summary>
    static Vector3 World(Vehicle v, Vector3 local) => v.Position + Vector3.Transform(local, v.Rotation);

    /// <summary>
    /// <paramref name="v"/>'s anchors for the save: each its phase, wait, how far out, shackle (x, y, z), sink, yaw and chain (null: it has none).
    /// </summary>
    public static float[][]? Saved(Vehicle v) => v.Anchors.Length == 0 ? null : [.. v.Anchors.Select(Saved)];

    static float[] Saved(AnchorState anchor)
    {
        List<float> written = [];
        var numbers = new StateNumbers(written);
        anchor.Pass(ref numbers);
        return [.. written];
    }

    /// <summary>
    /// <paramref name="v"/>'s anchors as <paramref name="saved"/> has them; one missing or malformed stays stowed.
    /// </summary>
    public static void Restore(Vehicle v, float[][] saved)
    {
        int count = Saved(new AnchorState()).Length;
        for (int i = 0; i < v.Anchors.Length && i < saved.Length; i++)
        {
            if (saved[i] is not { } s || s.Length != count || !s.All(float.IsFinite) || s[0] is < (float)AnchorPhase.Stowed or > (float)AnchorPhase.Heaving) continue;

            var numbers = new StateNumbers(s);
            v.Anchors[i].Pass(ref numbers);
            v.Anchors[i].Out = Math.Clamp(v.Anchors[i].Out, 0, 1);
        }
    }

    public static void Hash(ref StateHasher hasher, Vehicle v)
    {
        foreach (var a in v.Anchors)
        {
            hasher.Add((int)a.Phase);
            hasher.Add(a.Wait);
            hasher.Add(a.Out);
            hasher.Add(a.Position);
            hasher.Add(a.Sink);
            hasher.Add(a.Yaw);
            hasher.Add(a.Chain);
        }
    }
}
