using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How much of the waves a hull takes (<see cref="Vehicle.SeaShare"/>, 0: it floats on flat water, 1: on the waves in full) and the water it
/// floats in for a physics step (<see cref="Water"/>, read through <see cref="IHullWaves"/>). The share follows where the hull lies at
/// <see cref="ShareRate"/> (the waves fade in and out, the hull is never frozen; a hull starts at none, also after a load, and the waves
/// appearing or going under it are eased in and out over two seconds): none without waves to read, close to something (its room, <see cref="HullRoom"/>: the shore, a pier, another hull, a
/// shallow bed), with its ramp coming down or down (what stands on an open deck is in the world), while it is boarded standing, and while an air
/// vehicle stands or comes down over it (a pitching deck under a helicopter's skids); all of it in open water, half of it at anchor. Serial phases.
/// </summary>
internal static class HullSea
{
    /// <summary>
    /// How fast a hull's share follows (per second), and the speed (units/s) under which a hull being boarded lies calm.
    /// </summary>
    const float ShareRate = 0.5f, BoardStill = VehicleExits.ExitSpeed;
    /// <summary>
    /// The room under which a hull lies calm, as a share of the room it takes the waves fully in (<see cref="HullRoom.Open"/>).
    /// </summary>
    const float CalmShare = 0.2f;
    /// <summary>
    /// The share of the waves a hull riding to an anchor takes of what it would take free (<see cref="VehicleAnchors.Holding"/>): its chain and
    /// the hold of its heave, roll and pitch it keeps on (<see cref="HullDynamics"/>' settle) steady it.
    /// </summary>
    const float AnchoredShare = 0.5f;
    /// <summary>
    /// How high over a hull's body an air vehicle counts as on or over its deck (units).
    /// </summary>
    const float AirOver = 300;
    /// <summary>
    /// How long (seconds) a hull lies tilted past <see cref="VehicleRecovery.GroundTilt"/> before it counts as capsized: rolling on the waves
    /// passes through such a tilt and back.
    /// </summary>
    public const float CapsizeSeconds = 3;
    /// <summary>
    /// How long (ticks) a hull settling onto waves that just came under it takes no crash without a touch (<see cref="VehicleCrashes"/>).
    /// </summary>
    const int SettleTicks = 90;
    /// <summary>
    /// The seconds the sea's roughness under a hull is averaged over (<see cref="Roughness"/>).
    /// </summary>
    const float RoughSeconds = 10;

    /// <summary>
    /// The share of the waves a hull with <paramref name="room"/> round it takes, of the <paramref name="open"/> room it takes them fully in:
    /// none close to something (<see cref="CalmShare"/> of it or less), all in open water, eased between.
    /// </summary>
    internal static float Openness(float room, float open)
    {
        if (!(room < open)) return 1;

        float x = Math.Clamp((room / open - CalmShare) / (1 - CalmShare), 0, 1);
        return x * x * (3 - 2 * x);
    }

    /// <summary>
    /// One tick of <paramref name="v"/>'s share (a hull only), among <paramref name="vehicles"/> (the air vehicles over it) and with the
    /// <paramref name="boarded"/> question of the orders.
    /// </summary>
    public static void Step(Vehicle v, IReadOnlyList<Vehicle> vehicles, bool boarded, float dt, IHullWaves? waves, double ticks)
    {
        bool covered = waves?.Covers(v.Id, ticks) == true;
        // Waves just come under it (a load, a hull coming into view): the jolts of its settling on them are no crash.
        if (covered && !v.WavesCovered) v.SeaSettle = SettleTicks;
        else if (v.SeaSettle > 0) v.SeaSettle--;
        v.WavesCovered = covered;
        Feel(v, dt, covered ? waves : null, ticks);
        float wanted = !covered || Calm(v, vehicles, boarded) ? 0 : Openness(v.Room, HullRoom.Open(v.Definition)) * (VehicleAnchors.Holding(v) ? AnchoredShare : 1);
        v.SeaShare += Math.Clamp(wanted - v.SeaShare, -ShareRate * dt, ShareRate * dt);
        v.TiltedTicks = VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.GroundTilt) ? v.TiltedTicks + 1 : 0;
        SeaFeel.Watch(v, dt);
    }

    /// <summary>
    /// One tick of the sea's roughness under <paramref name="v"/>: the mean square of the water's height over its level under the middle of its
    /// body and of its four sides (no waves to read: flat), averaged over <see cref="RoughSeconds"/>; a new average (a spawn, a load) takes its
    /// first ticks in full, so it is a fair figure within a second or two.
    /// </summary>
    static void Feel(Vehicle v, float dt, IHullWaves? waves, double ticks)
    {
        float squares = 0;
        if (waves is not null)
        {
            var half = v.Definition.Size / 2;
            var (forward, right) = (Vector3.Transform(Vector3.UnitZ, v.Rotation) with { Y = 0 }, Vector3.Transform(Vector3.UnitX, v.Rotation) with { Y = 0 });
            foreach (var offset in (ReadOnlySpan<Vector3>)[Vector3.Zero, forward * half.Z, -forward * half.Z, right * half.X, -right * half.X])
            {
                float lift = waves.At(v.Id, v.Position.X + offset.X, v.Position.Z + offset.Z, ticks) is { } wave ? wave.Height - WorldWater.Height : 0;
                squares += lift * lift / 5;
            }
        }

        v.RoughTicks = Math.Min(v.RoughTicks + 1, int.MaxValue - 1);
        float weight = MathF.Max(1f / v.RoughTicks, dt / RoughSeconds);
        v.SeaRough += (squares - v.SeaRough) * weight;
    }

    /// <summary>
    /// How rough the sea under <paramref name="v"/> is: the root mean square of the water's height over its level there of late (units).
    /// </summary>
    public static float Roughness(Vehicle v) => MathF.Sqrt(MathF.Max(v.SeaRough, 0));

    /// <summary>
    /// Whether the sea is too rough for hull <paramref name="v"/> to lower its ramp (<see cref="WaterHull.RampRoughness"/>): a hull with its
    /// ramp down lies calm, held still in the middle of the waves.
    /// </summary>
    public static bool TooRough(Vehicle v) =>
        v.Definition is { Medium: VehicleMedium.Water, Ramp: not null } d && Roughness(v) > (d.Hull ?? new WaterHull()).RampRoughness;

    /// <summary>
    /// Whether hull <paramref name="v"/> has lain tilted past <see cref="VehicleRecovery.GroundTilt"/> for <see cref="CapsizeSeconds"/>.
    /// </summary>
    public static bool Capsized(Vehicle v, float tickSeconds) =>
        VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.GroundTilt) && v.TiltedTicks * tickSeconds >= CapsizeSeconds;

    static bool Calm(Vehicle v, IReadOnlyList<Vehicle> vehicles, bool boarded) =>
        v.RampDown || v.RampLowered > 0 || VehicleRamps.AnyMoved(v) || boarded && MathF.Abs(v.Speed) < BoardStill
        || vehicles.Any(a => a.Definition.Medium == VehicleMedium.Air && Over(a, v));

    /// <summary>
    /// Whether air vehicle <paramref name="a"/> is over hull <paramref name="v"/>'s body (its footprint grown by the air vehicle's), not far above it.
    /// </summary>
    static bool Over(Vehicle a, Vehicle v)
    {
        var local = Vector3.Transform(a.Position - v.Position, Quaternion.Conjugate(v.Rotation));
        var reach = (v.Definition.Size + a.Definition.Size) / 2;
        return MathF.Abs(local.X) < reach.X && MathF.Abs(local.Z) < reach.Z && local.Y > -reach.Y && local.Y < reach.Y + AirOver;
    }

    /// <summary>
    /// The water <paramref name="v"/> floats in at the world's <paramref name="ticks"/> (each <paramref name="tickSeconds"/> long): the
    /// <paramref name="waves"/> (none: flat water) at its share.
    /// </summary>
    public static Water For(Vehicle v, IHullWaves? waves, double ticks, float tickSeconds) =>
        new(v.SeaShare > 0 ? waves : null, v.Id, ticks, v.SeaShare, 1 / tickSeconds);

    /// <summary>
    /// The water's surface under a point for one physics step: its height and how fast it rises (units, units a second), the waves' at the
    /// hull's share; flat where they have nothing to read.
    /// </summary>
    internal readonly struct Water(IHullWaves? waves, VehicleId hull, double ticks, float share, float perSecond)
    {
        /// <summary>
        /// Flat water at the world's level.
        /// </summary>
        public static Water Flat => default;

        public (float Height, float Rate) At(float x, float z)
        {
            if (waves?.At(hull, x, z, ticks) is not { } wave) return (WorldWater.Height, 0);

            return (WorldWater.Height + (wave.Height - WorldWater.Height) * share, wave.Rate * share * perSecond);
        }
    }
}
