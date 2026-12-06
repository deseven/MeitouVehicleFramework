using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where an air vehicle lands: the spot nearest the point it was sent to, that point itself when it will
/// do, read off the physics scene by looks straight down. A spot is on the bare ground (dry, where a character can stand), on a
/// roof a character can stand on, or on the open deck of a vehicle with its ramp down; what lies under its wheels is level, nothing rises under its body, and nothing reaches
/// up to its rotor's sweep.
/// </summary>
internal static class FlightSpots
{
    /// <summary>
    /// The rings of the search: their spacing (units) and the most points on one.
    /// </summary>
    const float RingStep = 25;
    const int RingMost = 24;
    /// <summary>
    /// The points a ring has per ring out, before <see cref="RingMost"/> and <see cref="RingApart"/> limit them.
    /// </summary>
    const int RingPoints = 8;
    /// <summary>
    /// How far apart the points of a wide ring are at most (units).
    /// </summary>
    const float RingApart = 100;
    /// <summary>
    /// How far the ground may rise under the body over what the middle stands on (units), and how far apart at most the points of
    /// the body's footprint are whose heights are compared with the wheels' (units; <see cref="Footprint"/>).
    /// </summary>
    const float BodyRise = 6, FootprintStep = 40;

    /// <summary>
    /// The points of the vehicle's space (y 0) whose ground must be level for it to land: under each wheel, and over its body's
    /// footprint a grid no wider than <see cref="FootprintStep"/> (its corners at least), so a long body is not set down across a
    /// rise or a dip its wheels happen to miss.
    /// </summary>
    static IEnumerable<Vector3> Footprint(VehicleDefinition d)
    {
        foreach (var w in d.Wheels) yield return w.Mount with { Y = 0 };

        int across = Math.Max(1, (int)MathF.Ceiling(d.Size.X / FootprintStep)), along = Math.Max(1, (int)MathF.Ceiling(d.Size.Z / FootprintStep));
        for (int i = 0; i <= across; i++)
            for (int k = 0; k <= along; k++)
                yield return new Vector3(d.Size.X * ((float)i / across - 0.5f), 0, d.Size.Z * ((float)k / along - 0.5f));
    }
    /// <summary>
    /// How far past the rotor's tips the sweep is kept clear (units), how far under the blades (units), and the points looked at round
    /// it.
    /// </summary>
    const float TipGap = 8, BladeGap = 8;
    const int SweepPoints = 10;
    /// <summary>
    /// The inner circle of looks over the sweep, as a share of the outer one's radius.
    /// </summary>
    const float InnerSweepShare = 0.55f;
    /// <summary>
    /// The distance from the search's centre inside which a refused point is counted as near, in the trace (units).
    /// </summary>
    const float NearRange = 600;
    /// <summary>
    /// How far over the terrain the ground's surface may lie and still be the bare ground (units), and the least it lies over the water.
    /// </summary>
    const float GroundSlack = 4, Dry = 0.5f;
    /// <summary>
    /// A roof: how far over the terrain the topmost floor a character can stand on lies at least
    /// (units), and how far the scene's top there may differ from that floor.
    /// </summary>
    const float RoofOver = 20, RoofSlack = 8;

    /// <summary>
    /// The lowest point of its wheels at rest in the vehicle's space (negative: under its origin).
    /// </summary>
    public static float Bottom(VehicleDefinition d)
    {
        float bottom = -d.Size.Y / 2;
        foreach (var w in d.Wheels) bottom = MathF.Min(bottom, w.Mount.Y - w.Travel * (1 - w.Rest) - w.Radius);

        return bottom;
    }

    /// <summary>
    /// The height of what lies topmost at a point: the scene's (the ground, a roof, a rock, another vehicle), else the terrain's; the
    /// water's surface where that is higher.
    /// </summary>
    public static float Surface(World world, VehiclePhysics physics, Vehicle v, float x, float z)
    {
        float top = physics.Top(x, z, v.Position.Y, v.Id.Value)?.Y ?? world.Walkability.TerrainHeight(x, z);
        return MathF.Max(top, WorldWater.Height);
    }

    /// <summary>
    /// What lies topmost at a point of the search, looked for from over the ground there: from the vehicle's own height the look
    /// ended 150 m under it, so one that looked from its ceiling met nothing and took no spot until it hovered lower.
    /// </summary>
    static TopHit? Top(World world, VehiclePhysics physics, Vehicle v, float x, float z) =>
        physics.Top(x, z, MathF.Max(world.Walkability.TerrainHeight(x, z), WorldWater.Height), v.Id.Value);

    /// <summary>
    /// <see cref="Surface"/> for a landing spot: another air vehicle in the air over the point is not what lies there (the ones
    /// it came with hover all round it while it looks, and every spot under them was refused; their own spots are kept apart by
    /// <see cref="Taken"/>): the terrain's height then.
    /// </summary>
    static float Under(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, float x, float z)
    {
        float terrain = world.Walkability.TerrainHeight(x, z);
        float top = Top(world, physics, v, x, z) is { } hit && !Flying(system, hit) ? hit.Y : terrain;
        return MathF.Max(top, WorldWater.Height);
    }

    /// <summary>
    /// Whether another air vehicle within <paramref name="reach"/> of <paramref name="round"/> has a spot it has not come down
    /// onto yet: beside it there will be room once it stands.
    /// </summary>
    internal static bool Landing(VehicleSystem system, Vehicle v, Vector3 round, float reach)
    {
        foreach (var other in system.All)
        {
            if (other != v && other.Flight is { Spot: { } spot, Phase: FlightPhase.Hover or FlightPhase.Descend }
                && Vector2.Distance(new Vector2(spot.X, spot.Z), new Vector2(round.X, round.Z)) < reach)
                return true;
        }

        return false;
    }

    static bool Flying(VehicleSystem system, TopHit hit) => hit.Vehicle != 0 && system.Find(new VehicleId(hit.Vehicle)) is { Flight.Flown: true };

    /// <summary>
    /// The spot nearest <paramref name="round"/> within <paramref name="reach"/> that takes <paramref name="v"/> as it is turned now: its
    /// origin's X and Z there and the surface's height; null for none. The ground there must be in the scene.
    /// </summary>
    /// <remarks>
    /// The points are first judged by what is known without the scene (<see cref="Likely"/>: the ground and the trees' trunks);
    /// only round a likely one is the scene asked for, and <paramref name="waits"/> says the search stopped there until it is built
    /// (<paramref name="judged"/>: the likely ones judged so far, where the next call goes on). Before, the scene had to be built
    /// all round the search first: 150 m of it, on the tiles' small budget, for a spot a rotor wide.
    /// </remarks>
    public static Vector3? Find(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector3 round, float reach, ref int judged,
        out bool waits)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, v.Yaw);
        var taken = Taken(system, v);
        float room = v.Definition.Flight!.Sweep + TipGap + v.Definition.Radius;
        int likely = 0;
        waits = false;
        (s_taken, s_unlikely, s_refused, s_round) = (0, 0, 0, round);
        Array.Clear(s_why);
        Array.Clear(s_near);
        for (int ring = 0; ring * RingStep <= reach; ring++)
        {
            // Far out the points of a ring stay about RingApart apart: 24 of them left gaps a spot fell through.
            int count = ring == 0 ? 1 : Math.Max(Math.Min(RingPoints * ring, RingMost), (int)(MathF.Tau * ring * RingStep / RingApart));
            for (int k = 0; k < count; k++)
            {
                float angle = MathF.Tau * k / count;
                var p = round + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * (ring * RingStep);
                if (taken.Any(t => Vector2.Distance(new Vector2(p.X, p.Z), t.At) < t.Room))
                {
                    s_taken++;
                    continue;
                }

                if (!Likely(world, v, p, turn))
                {
                    s_unlikely++;
                    continue;
                }

                if (++likely <= judged) continue;

                if (!physics.Tiles.Covered(p, room))
                {
                    system.Cover(world, p, room);
                    if (RouteTrace.On && world.Tick % 30 == 0)
                        RouteTrace.Write($"flight-spot-waits #{v.Id.Value} tick {world.Tick} at=({p.X:0},{p.Z:0}) ring {ring} judged {judged} likely {likely}");
                    waits = true;
                    return null;
                }

                judged = likely;
                if (Takes(world, system, physics, v, p, turn) is { } surface) return p with { Y = surface };

                if (s_refused++ == 0) s_first = s_reason;
            }
        }

        return null;
    }

    /// <summary>
    /// The last search's points by what became of them, for the trace: another's room, not likely by the ground and the trunks
    /// (water, unwalkable, a slope, a trunk: <see cref="s_why"/> counts each), refused by the scene. The simulation's thread only.
    /// </summary>
    static int s_taken, s_unlikely, s_refused;
    static readonly int[] s_why = new int[4], s_near = new int[4];
    static Vector3 s_round;

    static void Note(int why, Vector3 p)
    {
        s_why[why]++;
        if (Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(s_round.X, s_round.Z)) < NearRange) s_near[why]++;
    }

    internal static string Why =>
        $"points: {s_taken} in another's room, {s_unlikely} unlikely (water {s_why[0]}, unwalkable {s_why[1]}, slope {s_why[2]}, trunk {s_why[3]}; within 60 m: water {s_near[0]}, unwalkable {s_near[1]}, slope {s_near[2]}, trunk {s_near[3]}), {s_refused} refused by the scene{(s_refused > 0 ? $" (the first: {s_reasons[s_first]})" : "")}";

    /// <summary>
    /// Whether <paramref name="p"/> may take the vehicle by what is known without the scene: dry ground a character can stand on,
    /// level under its wheels, no tree's trunk within its sweep.
    /// </summary>
    static bool Likely(World world, Vehicle v, Vector3 p, Quaternion turn)
    {
        var d = v.Definition;
        var walk = world.Walkability;
        float middle = walk.TerrainHeight(p.X, p.Z);
        if (Roofed(walk, d, p, turn)) return true;

        if (middle < WorldWater.Height + Dry - d.Flight!.Wade)
        {
            Note(0, p);
            return false;
        }

        if (!walk.IsWalkable(p.X, p.Z, MathF.Max(middle, WorldWater.Height)))
        {
            Note(1, p);
            return false;
        }

        float low = middle, high = middle;
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var point in Footprint(d))
        {
            var at = p + Vector3.Transform(point, turn);
            float under = walk.TerrainHeight(at.X, at.Z);
            (low, high) = (MathF.Min(low, under), MathF.Max(high, under));
            (min, max) = (Vector2.Min(min, new Vector2(point.X, point.Z)), Vector2.Max(max, new Vector2(point.X, point.Z)));
        }

        if (high - low > d.Flight!.SpotSlope * (max - min).Length())
        {
            Note(2, p);
            return false;
        }

        var hub = p + Vector3.Transform(d.Flight!.Hub with { Y = 0 }, turn);
        foreach (var post in FoliagePosts.Near(hub.X, hub.Z, d.Flight.Sweep + TipGap + PostRoom))
        {
            if (post.W <= middle + BodyRise) continue;

            Note(3, p);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="p"/> and what lies under each wheel is one level roof; the scene tells the rest (a rim, a canopy,
    /// what stands on it). Rough ground whose walkable surface lies well over the terrain's passes too, and the scene refuses it.
    /// </summary>
    static bool Roofed(IWalkability walk, VehicleDefinition d, Vector3 p, Quaternion turn)
    {
        if (Roof(walk, p.X, p.Z) is not { } roof) return false;

        foreach (var w in d.Wheels)
        {
            var at = p + Vector3.Transform(w.Mount with { Y = 0 }, turn);
            if (Roof(walk, at.X, at.Z) is not { } under || MathF.Abs(under - roof) > BodyRise) return false;
        }

        return true;
    }

    /// <summary>
    /// The height of the roof at a point: the topmost floor a character can stand on there (so the pilot can leave), well over the
    /// terrain; null for none.
    /// </summary>
    static float? Roof(IWalkability walk, float x, float z)
    {
        float top = walk.GroundHeight(x, z);
        // Over deep water the topmost "floor" is the water's surface.
        return top > walk.TerrainHeight(x, z) + RoofOver && top > WorldWater.Height + Dry && walk.IsOnSurface(x, z, top) ? top : null;
    }

    /// <summary>
    /// How far past its sweep and the gap round it a tree's trunk still rules a spot out (units; the trunk's own width).
    /// </summary>
    const float PostRoom = 15;

    /// <summary>
    /// The room two spots keep between them past the room two keep in the air (units): over spots nearer than that they pushed
    /// each other off and neither came down.
    /// </summary>
    const float SpotGap = 20;

    /// <summary>
    /// Where <paramref name="v"/> may not land for the other air vehicles: round each one's spot (the one it found, where it stands
    /// or comes down, or the point it looks for one round), both rotors' sweeps and <see cref="SpotGap"/>.
    /// </summary>
    static List<(Vector2 At, float Room)> Taken(VehicleSystem system, Vehicle v)
    {
        var taken = new List<(Vector2, float)>();
        foreach (var other in system.All)
        {
            if (other == v || other.Flight is not { } f || other.Carrier is not null) continue;

            // Not the point it looks for one round: the ones that came together look round one point.
            Vector3? at = f.Spot ?? (f.Phase is FlightPhase.Parked or FlightPhase.Spool or FlightPhase.Descend ? other.Position : null);
            if (at is { } p)
            {
                // Beside one that stands, rotor by rotor; from one still in the air, the room two keep there.
                bool stands = f.Phase is FlightPhase.Parked or FlightPhase.Spool;
                float room = stands ? v.Definition.Flight!.Sweep + other.Definition.Flight!.Sweep : FlightWedges.Room(v, other);
                taken.Add((new Vector2(p.X, p.Z), room + SpotGap));
            }
        }

        return taken;
    }

    /// <summary>
    /// Why the scene refused the search's first point, for the trace.
    /// </summary>
    static readonly string[] s_reasons = ["nothing to stand on at its middle", "nothing to stand on under a wheel", "not level", "something under the body", "a trunk", "something in the sweep"];
    static int s_reason, s_first;

    static float? No(int why)
    {
        s_reason = why;
        return null;
    }

    /// <summary>
    /// The surface's height at <paramref name="p"/> when the vehicle, turned by <paramref name="turn"/>, can stand with its origin over
    /// it; null when it cannot.
    /// </summary>
    static float? Takes(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector3 p, Quaternion turn)
    {
        var d = v.Definition;
        var flight = d.Flight!;
        if (Stand(world, system, physics, v, p) is not { } middle) return No(0);

        // Under each wheel: the same kind of surface, level with the middle.
        float low = middle.Y, high = middle.Y;
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var w in d.Wheels)
        {
            var at = p + Vector3.Transform(w.Mount with { Y = 0 }, turn);
            if (Stand(world, system, physics, v, at) is not { } under || under.Vehicle != middle.Vehicle || under.Building != middle.Building) return No(1);

            (low, high) = (MathF.Min(low, under.Y), MathF.Max(high, under.Y));
            (min, max) = (Vector2.Min(min, new Vector2(w.Mount.X, w.Mount.Z)), Vector2.Max(max, new Vector2(w.Mount.X, w.Mount.Z)));
        }

        // The ground under the rest of its footprint, as level (the bare ground's or a roof's: what stands there is the next look's).
        foreach (var point in Footprint(d).Skip(d.Wheels.Count))
        {
            var at = p + Vector3.Transform(point, turn);
            float under = Under(world, system, physics, v, at.X, at.Z);
            (low, high) = (MathF.Min(low, under), MathF.Max(high, under));
            (min, max) = (Vector2.Min(min, new Vector2(point.X, point.Z)), Vector2.Max(max, new Vector2(point.X, point.Z)));
        }

        if (high - low > flight.SpotSlope * (max - min).Length()) return No(2);

        // Under the body's ends and sides nothing rises; round the rotor's sweep nothing reaches up to the blades.
        var half = d.Size / 2;
        foreach (var (x, z) in (ReadOnlySpan<(float, float)>)[(0, half.Z), (0, -half.Z), (half.X, 0), (-half.X, 0)])
        {
            var at = p + Vector3.Transform(new Vector3(x, 0, z), turn);
            if (Under(world, system, physics, v, at.X, at.Z) > middle.Y + BodyRise) return No(3);
        }

        float blades = middle.Y - Bottom(d) + flight.Hub.Y - BladeGap;
        var hub = p + Vector3.Transform(flight.Hub with { Y = 0 }, turn);

        // No tree's trunk within its sweep: a trunk is too thin for the looks down below to find.
        foreach (var post in FoliagePosts.Near(hub.X, hub.Z, flight.Sweep + TipGap + PostRoom))
            if (post.W > middle.Y + BodyRise) return No(4);
        foreach (float share in (ReadOnlySpan<float>)[1, InnerSweepShare])
        {
            float radius = (flight.Sweep + TipGap) * share;
            for (int k = 0; k < SweepPoints; k++)
            {
                float angle = MathF.Tau * (k + 0.5f * share) / SweepPoints;
                if (Under(world, system, physics, v, hub.X + MathF.Cos(angle) * radius, hub.Z + MathF.Sin(angle) * radius) > blades) return No(5);
            }
        }

        return middle.Y;
    }

    /// <summary>
    /// What a wheel would stand on at <paramref name="p"/>, when it may: the bare ground (the terrain itself, dry, walkable: the pilot
    /// gets out there), a building's roof a character can stand on (<see cref="Roof"/>) or the open deck of a vehicle with its ramp
    /// down; null for anything else, or where the scene has nothing yet.
    /// </summary>
    static TopHit? Stand(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector3 p)
    {
        if (Top(world, physics, v, p.X, p.Z) is not { } top) return null;

        // Another one in the air over it: the bare ground under it, as far as the terrain tells.
        if (Flying(system, top)) top = new TopHit(world.Walkability.TerrainHeight(p.X, p.Z), 0, false);

        if (top.Vehicle != 0)
        {
            if (system.Find(new VehicleId(top.Vehicle)) is not { Definition: { Deck: { } deck, Ramp: not null } } carrier) return null;
            if (!(carrier.RampDown && carrier.RampLowered >= 1)) return null;

            var local = Vector3.Transform(new Vector3(p.X, top.Y, p.Z) - carrier.Position, Quaternion.Conjugate(carrier.Rotation));
            return deck.Holds(local) ? top : null;
        }

        var walk = world.Walkability;
        if (top.Building) return Roof(walk, p.X, p.Z) is { } roof && MathF.Abs(roof - top.Y) <= RoofSlack ? top : null;

        if (top.Y > walk.TerrainHeight(p.X, p.Z) + GroundSlack || top.Y < WorldWater.Height + Dry - v.Definition.Flight!.Wade)
            return null;

        // In the shallows a character stands on the water's surface as far as the navmesh goes.
        return walk.IsWalkable(p.X, p.Z, MathF.Max(top.Y, WorldWater.Height)) ? top : null;
    }
}
