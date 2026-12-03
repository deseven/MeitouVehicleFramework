using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where an air vehicle lands (README.md "Flight", landing): the spot nearest the point it was sent to, that point itself when it will
/// do, read off the physics scene by looks straight down. A spot is on the bare ground (dry, where a character can stand) or on the
/// open deck of a vehicle with its ramp down; what lies under its wheels is level, nothing rises under its body, and nothing reaches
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
    /// How far the ground under the wheels may differ in height, as a share of the wheels' spread, and how far it may rise under the
    /// body over what the middle stands on (units).
    /// </summary>
    const float LevelShare = 0.1f, BodyRise = 6;
    /// <summary>
    /// How far past the rotor's tips the sweep is kept clear (units), how far under the blades (units), and the points looked at round
    /// it.
    /// </summary>
    const float TipGap = 8, BladeGap = 8;
    const int SweepPoints = 10;
    /// <summary>
    /// How far over the terrain the ground's surface may lie and still be the bare ground (units), and the least it lies over the water.
    /// </summary>
    const float GroundSlack = 4, Dry = 3;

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
    /// The spot nearest <paramref name="round"/> within <paramref name="reach"/> that takes <paramref name="v"/> as it is turned now: its
    /// origin's X and Z there and the surface's height; null for none. The ground there must be in the scene.
    /// </summary>
    public static Vector3? Find(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector3 round, float reach)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, v.Yaw);
        for (int ring = 0; ring * RingStep <= reach; ring++)
        {
            int count = ring == 0 ? 1 : Math.Min(8 * ring, RingMost);
            for (int k = 0; k < count; k++)
            {
                float angle = MathF.Tau * k / count;
                var p = round + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * (ring * RingStep);
                if (Takes(world, system, physics, v, p, turn) is { } surface) return p with { Y = surface };
            }
        }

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
        if (Stand(world, system, physics, v, p) is not { } middle) return null;

        // Under each wheel: the same kind of surface, level with the middle.
        float low = middle.Y, high = middle.Y;
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var w in d.Wheels)
        {
            var at = p + Vector3.Transform(w.Mount with { Y = 0 }, turn);
            if (Stand(world, system, physics, v, at) is not { } under || under.Vehicle != middle.Vehicle) return null;

            (low, high) = (MathF.Min(low, under.Y), MathF.Max(high, under.Y));
            (min, max) = (Vector2.Min(min, new Vector2(w.Mount.X, w.Mount.Z)), Vector2.Max(max, new Vector2(w.Mount.X, w.Mount.Z)));
        }

        if (high - low > LevelShare * (max - min).Length()) return null;

        // Under the body's ends and sides nothing rises; round the rotor's sweep nothing reaches up to the blades.
        var half = d.Size / 2;
        foreach (var (x, z) in (ReadOnlySpan<(float, float)>)[(0, half.Z), (0, -half.Z), (half.X, 0), (-half.X, 0)])
        {
            var at = p + Vector3.Transform(new Vector3(x, 0, z), turn);
            if (Surface(world, physics, v, at.X, at.Z) > middle.Y + BodyRise) return null;
        }

        float blades = middle.Y - Bottom(d) + flight.Hub.Y - BladeGap;
        var hub = p + Vector3.Transform(flight.Hub with { Y = 0 }, turn);
        foreach (float share in (ReadOnlySpan<float>)[1, 0.55f])
        {
            float radius = (flight.RotorRadius + TipGap) * share;
            for (int k = 0; k < SweepPoints; k++)
            {
                float angle = MathF.Tau * (k + 0.5f * share) / SweepPoints;
                if (Surface(world, physics, v, hub.X + MathF.Cos(angle) * radius, hub.Z + MathF.Sin(angle) * radius) > blades) return null;
            }
        }

        return middle.Y;
    }

    /// <summary>
    /// What a wheel would stand on at <paramref name="p"/>, when it may: the bare ground (the terrain itself, dry, walkable: the pilot
    /// gets out there) or the open deck of a vehicle with its ramp down; null for anything else, or where the scene has nothing yet.
    /// </summary>
    static TopHit? Stand(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector3 p)
    {
        if (physics.Top(p.X, p.Z, v.Position.Y, v.Id.Value) is not { } top) return null;

        if (top.Vehicle != 0)
        {
            if (system.Find(new VehicleId(top.Vehicle)) is not { Definition: { Deck: { } deck, Ramp: not null } } carrier) return null;
            if (!(carrier.RampDown && carrier.RampLowered >= 1)) return null;

            var local = Vector3.Transform(new Vector3(p.X, top.Y, p.Z) - carrier.Position, Quaternion.Conjugate(carrier.Rotation));
            return deck.Holds(local) ? top : null;
        }

        var walk = world.Walkability;
        if (top.Building || top.Y > walk.TerrainHeight(p.X, p.Z) + GroundSlack || top.Y < WorldWater.Height + Dry) return null;

        return walk.IsWalkable(p.X, p.Z, top.Y) ? top : null;
    }
}
