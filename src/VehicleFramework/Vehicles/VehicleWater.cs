using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation.Navigation;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What keeps a steam vehicle from drawing water (<see cref="VehicleWater"/>), in the order it is told: of the vehicle, then of the water round it.
/// </summary>
internal enum DrawHindrance : byte
{
    None,
    Destroyed,
    Broken,
    NoDriver,
    Moves,
    NoTank,
    Full,
    NotTaken,
    NoWater,
    TooLow,
    Acid,
}

/// <summary>
/// A steam vehicle drawing water out of a lake, a river or the sea into its water tanks. The player has it begin (<see cref="DrawWater"/>), it never
/// does by itself (decided by the user); it is over once the tanks are full, the vehicle sets off or is moved, its driver leaves (a job doesn't call
/// them away meanwhile, <see cref="VehicleExits.MayLeave"/>, a fight does), it breaks or the player stops it. It needs no steam for it: a hand pump
/// does until there is some. <see cref="SteamPlant.DrawRate"/> litres a second go into the tanks that take, in the order workers fill them.
/// <para>The water must be open, at least <see cref="Depth"/> deep, no more than <see cref="Reach"/> from the edge of the body (a walker's too,
/// not its feet's) nor <see cref="Lift"/> below it there, and not acid; a hull afloat is always at it. It is looked for only round a vehicle that
/// stands and could draw, every <see cref="LookTicks"/> ticks, and as the order comes.</para>
/// Not saved: a load ends it. Serial phases.
/// </summary>
internal static class VehicleWater
{
    /// <summary>
    /// The limits of the water it draws from (units; decided by the user, and named in the texts).
    /// </summary>
    internal const float Reach = 10;
    const float Depth = 3, Lift = 50;
    /// <summary>
    /// The water a vehicle is driven to (units): a little deeper than it takes, for the bed is not even and it does not stop on the spot.
    /// </summary>
    internal const float Sure = 3.5f;
    /// <summary>
    /// How far apart the spots looked at along the body's edge are at most (units).
    /// </summary>
    const float Spacing = 10;
    const int LookTicks = 8;
    /// <summary>
    /// What its tanks must lack for it to begin (litres): a lit boiler always uses up a little, and it would begin for nothing.
    /// </summary>
    const float Least = 1;

    /// <summary>
    /// Whether a vehicle of <paramref name="d"/> draws its water where it drives to: its way to the water ends where it can (<see cref="RoutePlanner.Ask.Water"/>).
    /// </summary>
    public static bool Draws(VehicleDefinition d) => d.Medium == VehicleMedium.Ground && d.Walker is null && d.Power.Steam is not null && d.WaterCapacity > 0;

    /// <summary>
    /// Whether <paramref name="v"/> would stand where it can draw with its body <paramref name="ahead"/> units farther on (below 0: back), by the
    /// <paramref name="bed"/>'s height at a point: water deep enough in its reach, and none deeper than <see cref="GroundMap.Wade"/> under it.
    /// </summary>
    public static bool Within(Vehicle v, Func<float, float, float> bed, float ahead)
    {
        bool reached = false;
        foreach (var (spot, under) in Round(v.Definition.Size / 2))
        {
            var at = v.Position + v.Forward * ahead + Vector3.Transform(spot, v.Rotation);
            float depth = WorldWater.Height - bed(at.X, at.Z);
            if (under && depth > GroundMap.Wade) return false;

            reached |= depth >= Sure;
        }

        return reached;
    }

    /// <summary>
    /// The player's order: <paramref name="v"/> begins to draw water (or the player is told why it can't), or stops.
    /// </summary>
    public static void Order(World world, Vehicle v, bool on)
    {
        if (v.Boiler is not { } boiler || boiler.Draws == on) return;

        if (on)
        {
            var hindrance = Own(v, draws: false);
            if (hindrance == DrawHindrance.None) boiler.Shore = hindrance = Look(world, v);
            if (Text(hindrance) is { } why)
            {
                world.Post(why);
                return;
            }
        }

        boiler.Draws = on;
    }

    /// <summary>
    /// Why <paramref name="v"/> can't begin to draw water now, as the player reads it (null: it can, it draws already, or it has no boiler).
    /// </summary>
    public static string? Refusal(World world, Vehicle v)
    {
        if (v.Boiler is not { Draws: false } boiler) return null;

        var own = Own(v, draws: false);
        return Text(own != DrawHindrance.None ? own : boiler.Shore ?? Look(world, v));
    }

    /// <summary>
    /// One tick of <paramref name="v"/>: the water round it looked at when it is time to, and what it draws of it.
    /// </summary>
    public static void Step(World world, Vehicle v)
    {
        if (v.Boiler is not { } boiler) return;

        if (Own(v, boiler.Draws) != DrawHindrance.None)
        {
            (boiler.Draws, boiler.Shore) = (false, null);
            return;
        }

        if (boiler.Shore is null || (world.Tick + v.Id.Value) % LookTicks == 0) boiler.Shore = Look(world, v);
        if (!boiler.Draws) return;

        if (boiler.Shore == DrawHindrance.None && v.Definition.Power.Steam is { } plant)
        {
            float litres = plant.DrawRate * world.TickSeconds;
            litres -= FuelTanks.Pour(v, FuelPool.Water, spare: false, litres, world.Tick);
            FuelTanks.Pour(v, FuelPool.Water, spare: true, litres, world.Tick);
        }

        boiler.Draws = boiler.Shore == DrawHindrance.None && Room(v) > 0;
    }

    /// <summary>
    /// <paramref name="v"/>'s driver has something else to do: it draws no more.
    /// </summary>
    public static void Stop(Vehicle v)
    {
        if (v.Boiler is { } boiler) boiler.Draws = false;
    }

    /// <summary>
    /// What of <paramref name="v"/> itself keeps it from beginning to draw, or with <paramref name="draws"/> from going on.
    /// </summary>
    static DrawHindrance Own(Vehicle v, bool draws)
    {
        if (v.Destroyed) return DrawHindrance.Destroyed;
        if (v.Broken) return DrawHindrance.Broken;
        if (v.Driver.IsNone) return DrawHindrance.NoDriver;
        if (!Stands(v)) return DrawHindrance.Moves;
        if (!(v.Definition.WaterCapacity > 0)) return DrawHindrance.NoTank;
        if (Room(v) > (draws ? 0 : Least)) return DrawHindrance.None;

        return v.Definition.WaterCapacity - FuelTanks.Total(v, FuelPool.Water) > Least ? DrawHindrance.NotTaken : DrawHindrance.Full;
    }

    /// <summary>
    /// Whether <paramref name="v"/> stands and nobody has sent it anywhere, or it still waits for steam to go there (<see cref="Vehicle.Awaits"/>); a hull
    /// afloat however the waves move it.
    /// </summary>
    static bool Stands(Vehicle v) => !v.Airborne && (v.Awaits || v.Route.Goal is null && v.Route.Final is null && v.PlayerMove is null) && !v.Stops
        && (v.Definition.Medium == VehicleMedium.Water || v.GroundSpeed <= VehicleExits.ExitSpeed);

    static float Room(Vehicle v) => FuelTanks.Room(v, FuelPool.Water, spare: false) + FuelTanks.Room(v, FuelPool.Water, spare: true);

    /// <summary>
    /// What is wrong with the water round <paramref name="v"/> (<see cref="DrawHindrance.None"/>: it can draw from it).
    /// </summary>
    static DrawHindrance Look(World world, Vehicle v)
    {
        // The ground knows nothing of a deck it stands on, and would have the water under that one for open.
        if (v.Carrier is not null || v.Under != 0) return DrawHindrance.NoWater;
        if (v.Definition.Medium == VehicleMedium.Water && !VehicleSystem.Grounded(world, v)) return Acid(world, v.Position) ? DrawHindrance.Acid : DrawHindrance.None;

        var walk = world.Walkability;
        var found = DrawHindrance.NoWater;
        foreach (var (spot, _) in Round(v.Definition.Size / 2))
        {
            var at = v.Position + Vector3.Transform(spot, v.Rotation);
            if (WorldWater.Height - walk.TerrainHeight(at.X, at.Z) < Depth) continue;
            // The mesh of the water itself lies up to that much over it where it meets the bank: what is higher is a floor or a rock.
            if (walk.GroundHeight(at.X, at.Z, at.Y) >= WorldWater.Height + NavmeshWalkability.WaterSurfaceBand) continue;

            if (Acid(world, at)) found = DrawHindrance.Acid;
            else if (at.Y - WorldWater.Height <= Lift) return DrawHindrance.None;
            else if (found == DrawHindrance.NoWater) found = DrawHindrance.TooLow;
        }

        return found;
    }

    static bool Acid(World world, Vector3 at) => world.Weather?.At(at.X, at.Z) is { AcidicWater: > 0 };

    /// <summary>
    /// The spots looked at round a body half of whose size is <paramref name="half"/>, in its own space: along the edge of its underside
    /// (Under), and <see cref="Reach"/> out from it.
    /// </summary>
    static IEnumerable<(Vector3 Spot, bool Under)> Round(Vector3 half)
    {
        foreach (var away in (Vector3[])[Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitX])
        {
            var along = new Vector3(away.Z, 0, away.X);
            float side = Vector3.Dot(Vector3.Abs(along), half);
            int steps = Math.Max(1, (int)MathF.Ceiling(2 * side / Spacing));
            for (int i = 0; i <= steps; i++)
            {
                var edge = away * half + along * (side * (2f * i / steps - 1)) - Vector3.UnitY * half.Y;
                yield return (edge, true);
                yield return (edge + away * Reach, false);
            }
        }
    }

    static string? Text(DrawHindrance hindrance) => hindrance switch
    {
        DrawHindrance.None => null,
        DrawHindrance.Destroyed => Texts.Tr("The vehicle is destroyed and can't be repaired."),
        DrawHindrance.Broken => Texts.Tr("The vehicle is broken and needs repair."),
        DrawHindrance.NoDriver => Texts.Tr("Drawing water needs a driver."),
        DrawHindrance.Moves => Texts.Tr("Water can only be drawn when the vehicle stands still."),
        DrawHindrance.NoTank => Texts.Tr("The vehicle has no water tank."),
        DrawHindrance.Full => Texts.Tr("The vehicle's water tanks are full."),
        DrawHindrance.NotTaken => Texts.Tr("The vehicle's water tanks that lack water do not take any."),
        DrawHindrance.NoWater => Texts.Tr("There is no open water at least 0.3 m deep within 1 m of the vehicle."),
        DrawHindrance.TooLow => Texts.Tr("The water is more than 5 m below the vehicle."),
        _ => Texts.Tr("The water here is acid."),
    };
}
