using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The arc of one direct-fire weapon station as a walker's combat AI reads it (<see cref="MechSight.Arcs"/>): the bearings its carriage turns
/// through in the vehicle's space (radians from the nose toward +x, <see cref="From"/> to <see cref="To"/>, at most a full turn apart) and
/// how far it reaches (units, from the vehicle's middle).
/// </summary>
internal readonly record struct FireArc(float From, float To, float Range)
{
    public bool AllRound => To - From >= MathF.Tau - 1e-3f;

    /// <summary>
    /// Whether a point at <paramref name="bearing"/> (radians off the nose) and <paramref name="distance"/> (units) lies in the arc and reach.
    /// </summary>
    public bool Holds(float bearing, float distance)
    {
        if (distance > Range) return false;
        if (AllRound) return true;

        float off = GroundFeel.Angle(bearing - From);
        if (off < 0) off += MathF.Tau;
        return off <= To - From;
    }
}

/// <summary>
/// What a walker's combat AI reads of its weapons and the hostiles round it, as pure functions of the picture: whether it is armed
/// (<see cref="Unarmed"/>), its direct-fire arcs (<see cref="Arcs"/>; a weapon that launches shells turns all round and does not cover its
/// rear), who stands in them, who stands outside them close by (<see cref="Behind"/>), how closed the ring round it is (<see cref="Ring"/>)
/// and how near and fast the nearest pursuer comes (<see cref="Chase"/>). Ranged hostiles are targets, not pursuers.
/// </summary>
internal static class MechSight
{
    /// <summary>
    /// The most stations read.
    /// </summary>
    public const int MostArcs = 16;
    /// <summary>
    /// How near outside every arc a hostile counts as at its back (units from the footprint), and how near the melee hostiles of the ring are
    /// counted (units).
    /// </summary>
    public const float BehindReach = 300, RingReach = 400;

    /// <summary>
    /// What a look saw, for the trace: whether it is armed and why not, the hostiles in its arcs and reach, the melee
    /// hostiles at its back (<see cref="BehindReach"/>), the melee hostiles of the ring (<see cref="RingReach"/>) and its widest open sector
    /// (radians), the nearest melee hostile's gap (units; <see cref="CombatPicture.Radius"/> without one) and how fast it closes (units a
    /// second), how far the ground is open behind it (units), and its pursuers and the nearest one's gap (<see cref="Pursuit"/>).
    /// </summary>
    public readonly record struct Seen(bool Armed, string? Why, int InArcs, int Behind, int Ringed, float Open, float ChaseGap, float Closing,
        float BackRoom, int Pursuers = 0, float PursuitGap = CombatPicture.Radius);

    /// <summary>
    /// Why <paramref name="v"/> has no weapon it can fight with now (null: it has one): a station with an armed weapon
    /// (<see cref="WeaponSwitch.Armed"/>) that works (an operator who acts, its electricity) and is fed (<see cref="Fed"/>). The reason is the
    /// furthest any station got.
    /// </summary>
    public static string? Unarmed(World world, Vehicle v)
    {
        string? why = "no weapon";
        int stage = 0;
        for (int i = 0; i < v.Stations.Length; i++)
        {
            if (v.Definition.Stations[i].Weapons.Count == 0) continue;

            int reached;
            string reason;
            if (!v.Stations[i].Armed) (reached, reason) = (1, "disarmed");
            else if (VehicleWeapons.Seat(v, i) < 0) (reached, reason) = (2, "no operator");
            else if (!VehicleWeapons.Works(v, i)) (reached, reason) = (3, "no power");
            else if (!Fed(world, v, i)) (reached, reason) = (4, "no ammunition");
            else return null;

            if (reached > stage) (stage, why) = (reached, reason);
        }

        return why;
    }

    /// <summary>
    /// Whether an armed weapon of station <paramref name="index"/> has ammunition or needs none (<see cref="VehicleWeapons.Fed"/>).
    /// </summary>
    static bool Fed(World world, Vehicle v, int index)
    {
        for (int k = 0; k < v.Stations[index].Weapons.Length; k++)
            if (v.Stations[index].Weapons[k].Armed && VehicleWeapons.Fed(world, v, index, k)) return true;

        return false;
    }

    /// <summary>
    /// Whether an armed weapon of station <paramref name="index"/> shoots straight (launches no shells).
    /// </summary>
    static bool Direct(Vehicle v, int index)
    {
        var weapons = v.Definition.Stations[index].Weapons;
        for (int k = 0; k < weapons.Count; k++)
            if (v.Stations[index].Weapons[k].Armed && weapons[k].Weapon.Shells.Count == 0) return true;

        return false;
    }

    /// <summary>
    /// The arcs of <paramref name="v"/>'s direct-fire stations it can fight with now (armed, worked, fed, a reach known), into
    /// <paramref name="into"/>; how many. A carriage's arc is its turn either side of the way the station faces, a game's turret's all round,
    /// a fixed mount's its weapon's tolerance.
    /// </summary>
    public static int Arcs(World world, Vehicle v, Span<FireArc> into)
    {
        int n = 0;
        for (int i = 0; i < v.Stations.Length && n < into.Length; i++)
        {
            var station = v.Definition.Stations[i];
            var state = v.Stations[i];
            if (!Direct(v, i) || !VehicleWeapons.Works(v, i) || state.Range <= 0 || !Fed(world, v, i)) continue;

            float yaw = station.Definition.Yaw;
            into[n++] = station.Carriage is { } carriage ? new FireArc(yaw - carriage.Left, yaw + carriage.Right, state.Range)
                : station.Building is not null ? new FireArc(-MathF.PI, MathF.PI, state.Range)
                : new FireArc(yaw - Tolerance(state), yaw + Tolerance(state), state.Range);
        }

        return n;
    }

    static float Tolerance(StationState state) => (state.Weapons.Length > 0 ? state.Weapons[0].Tolerance : 1) * (MathF.PI / 180);

    /// <summary>
    /// The bearing of <paramref name="p"/> from <paramref name="at"/> off a nose heading <paramref name="nose"/> (radians, atan2 of x over z),
    /// toward the vehicle's +x positive.
    /// </summary>
    public static float Bearing(Vector2 at, float nose, Vector2 p) => GroundFeel.Angle(MathF.Atan2(p.X - at.X, p.Y - at.Y) - nose);

    /// <summary>
    /// How many of <paramref name="arcs"/> hold a point at <paramref name="bearing"/> and <paramref name="distance"/>.
    /// </summary>
    public static int Covering(ReadOnlySpan<FireArc> arcs, float bearing, float distance)
    {
        int n = 0;
        foreach (var arc in arcs)
            if (arc.Holds(bearing, distance)) n++;

        return n;
    }

    /// <summary>
    /// The hostiles in an arc and its reach of a walker at <paramref name="at"/> with its nose at <paramref name="nose"/>.
    /// </summary>
    public static int InArcs(ReadOnlySpan<FireArc> arcs, ReadOnlySpan<Hostile> hostiles, Vector2 at, float nose)
    {
        int n = 0;
        foreach (var h in hostiles)
            if (Covering(arcs, Bearing(at, nose, h.At), Vector2.Distance(at, h.At)) > 0) n++;

        return n;
    }

    /// <summary>
    /// The melee hostiles within <paramref name="reach"/> of the footprint outside every arc (its back, whatever its reach).
    /// </summary>
    public static int Behind(ReadOnlySpan<FireArc> arcs, ReadOnlySpan<Hostile> hostiles, Vector2 at, float nose, float reach)
    {
        int n = 0;
        foreach (var h in hostiles)
            if (!h.Ranged && h.Gap <= reach && Covering(arcs, Bearing(at, nose, h.At), 0) == 0) n++;

        return n;
    }

    /// <summary>
    /// The melee hostiles within <paramref name="reach"/> of the footprint and the widest sector round <paramref name="at"/> with none of them
    /// (radians; a full turn with none, one with one).
    /// </summary>
    public static (int Count, float Open) Ring(ReadOnlySpan<Hostile> hostiles, Vector2 at, float reach)
    {
        Span<float> angles = stackalloc float[hostiles.Length];
        int n = 0;
        foreach (var h in hostiles)
            if (!h.Ranged && h.Gap <= reach) angles[n++] = MathF.Atan2(h.At.X - at.X, h.At.Y - at.Y);

        if (n < 2) return (n, MathF.Tau);

        var sorted = angles[..n];
        sorted.Sort();
        float open = sorted[0] + MathF.Tau - sorted[n - 1];
        for (int k = 1; k < n; k++) open = MathF.Max(open, sorted[k] - sorted[k - 1]);

        return (n, open);
    }

    /// <summary>
    /// The nearest melee hostile's gap from the footprint (units; <see cref="CombatPicture.Radius"/> without one) and how fast it closes on a
    /// walker at <paramref name="at"/> going at <paramref name="velocity"/> (units a second; negative: it falls behind).
    /// </summary>
    public static (float Gap, float Closing) Chase(ReadOnlySpan<Hostile> hostiles, Vector2 at, Vector2 velocity)
    {
        float gap = CombatPicture.Radius, closing = 0;
        foreach (var h in hostiles)
        {
            if (h.Ranged || h.Gap >= gap) continue;

            var to = at - h.At;
            gap = h.Gap;
            closing = to.LengthSquared() > 1e-6f ? Vector2.Dot(h.Velocity - velocity, Vector2.Normalize(to)) : 0;
        }

        return (gap, closing);
    }

    /// <summary>
    /// How far a pursuer may be (units from the footprint), and the least speed at which a melee hostile comes at it to be one (units a second,
    /// its own: a walker that outruns it backing is still pursued).
    /// </summary>
    public const float PursuitReach = 450, PursuitSpeed = 20;

    /// <summary>
    /// Its pursuers (melee hostiles within <paramref name="reach"/> that come at a walker at <paramref name="at"/> at
    /// <see cref="PursuitSpeed"/> or more, or stand at its body) and the nearest one's gap (units; <see cref="CombatPicture.Radius"/> without one).
    /// </summary>
    public static (int Count, float Gap) Pursuit(ReadOnlySpan<Hostile> hostiles, Vector2 at, float reach = PursuitReach)
    {
        int n = 0;
        float gap = CombatPicture.Radius;
        foreach (var h in hostiles)
        {
            if (h.Ranged || h.Gap > reach) continue;

            var to = at - h.At;
            float coming = to.LengthSquared() > 1e-6f ? Vector2.Dot(h.Velocity, Vector2.Normalize(to)) : 0;
            if (coming < PursuitSpeed && h.Gap > MechForecast.Reach) continue;

            n++;
            gap = MathF.Min(gap, h.Gap);
        }

        return (n, gap);
    }

    /// <summary>
    /// What a walker in a fight sees, for the trace: its picture read against its arcs and the ground behind it. Its modes ask for each themselves, but
    /// it looks with the trace off too (<see cref="CombatNotes"/>).
    /// </summary>
    public static Seen Look(in TacticContext c)
    {
        var v = c.Vehicle;
        Span<FireArc> arcs = stackalloc FireArc[MostArcs];
        int count = Arcs(c.World, v, arcs);
        var mine = arcs[..count];
        var hostiles = c.Picture.Hostiles.AsSpan(0, c.Picture.Count);
        float nose = MathF.Atan2(c.Forward.X, c.Forward.Y);
        var (ringed, open) = Ring(hostiles, c.At, RingReach);
        var (gap, closing) = Chase(hostiles, c.At, c.Forward * v.Speed);
        string? why = Unarmed(c.World, v);
        var (pursuers, pursuit) = Pursuit(hostiles, c.At);
        return new Seen(why is null, why, InArcs(mine, hostiles, c.At, nose), Behind(mine, hostiles, c.At, nose, BehindReach), ringed, open, gap,
            closing, WalkerGround.Behind(c, GroundHeadings.ProbeLength), pursuers, pursuit);
    }
}
