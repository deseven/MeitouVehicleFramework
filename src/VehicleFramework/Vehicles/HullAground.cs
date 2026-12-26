using System.Numerics;
using Meitou.Simulation;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull that runs aground under an order (<see cref="VehicleRoute.Grounded"/>): one that lies on the bed making no way for
/// <see cref="SettleSeconds"/> is taken from its driver, and its helmsman tries what a helmsman would, for a bounded time
/// (<see cref="TrySeconds"/>): its screws full toward the deeper end and its thrusters, if it has them, toward the deeper side. Off,
/// it goes back to its driver with the spot closed for its searches and its way asked again; still on when the time is up, or aground
/// <see cref="MostGroundings"/> times on one order already, the order ends and its player is told it ran aground
/// (<see cref="RouteFailure.Aground"/>). A hull left to its driver on the bed backed off and went ahead again for good: its way off was
/// longer than the driver's "near one spot", so its tries never added up, and nothing told the player. One that beaches too: its order ends as
/// it lands, so aground under one it is on its way off, and its driver, backing with its rudder hard over, turned it round the end that lay on the
/// beach until it lay across. Not one steered by hand, by the combat AI, on a deck's lane or laid against a shore by its helmsman on purpose
/// (<see cref="Helm.Strafe"/>, <see cref="Helm.Astern"/>).
/// </summary>
internal static class HullAground
{
    /// <summary>
    /// How long a hull lies on the bed making no way (slower than <see cref="StuckSpeed"/>, units a second) before it counts as aground.
    /// </summary>
    const float SettleSeconds = 1, StuckSpeed = 3;
    /// <summary>
    /// How long its helmsman tries to get it off: its screw's response twice (idle to full astern and the push building) and
    /// <see cref="PushSeconds"/> of pushing, no more than <see cref="MostTry"/>.
    /// </summary>
    const float PushSeconds = 30, MostTry = 90;
    /// <summary>
    /// How often a hull may go aground on one order and be got off; the next time ends it.
    /// </summary>
    const int MostGroundings = 2;
    /// <summary>
    /// How far from where it went aground a hull off the bed must be to count as off it (a share of its beam, and the least, units).
    /// </summary>
    const float OffShare = 0.25f, LeastOff = 20;
    /// <summary>
    /// How far past its ends and sides the bed is read for the deeper way (a share of its length and beam).
    /// </summary>
    const float Probe = 0.75f;

    /// <summary>
    /// The seconds the helmsman of <paramref name="d"/> tries to get it off the bed.
    /// </summary>
    public static float TrySeconds(VehicleDefinition d) => MathF.Min(MostTry, 2 * HullDynamics.ResponseOf(d) + PushSeconds);

    /// <summary>
    /// What hull <paramref name="v"/>'s helmsman does this tick in its driver's place (null: its driver drives): watching for it to go aground
    /// (<paramref name="grounded"/>: whether its bottom lies on the bed) and getting it off, or ending its order.
    /// </summary>
    public static DriveInput? Refloat(World world, Vehicle v, Func<World, Vehicle, bool> grounded)
    {
        var d = v.Definition;
        var route = v.Route;
        if (d.Medium != VehicleMedium.Water || route.Goal is null || route.Steering || route.Tactic is not null
            || route.Forced != 0 || route.Helm is Helm.Strafe or Helm.Astern)
        {
            (route.Grounded, route.Refloat) = (0, 0);
            return null;
        }

        float dt = world.TickSeconds;
        bool down = grounded(world, v);
        var at = new Vector2(v.Position.X, v.Position.Z);
        if (route.Refloat > 0)
        {
            float off = MathF.Max(LeastOff, OffShare * d.Size.X);
            if (!down && route.GroundedAt is { } spot && Vector2.Distance(at, spot) > off)
            {
                Freed(v, route, spot);
                return null;
            }

            route.Refloat -= dt;
            if (route.Refloat <= 0)
            {
                GiveUp(v, route, "aground: not got off");
                return DriveInput.Hold;
            }

            return new DriveInput(route.RefloatWay, 0, 0, route.RefloatSide);
        }

        route.Grounded = down && v.GroundSpeed < StuckSpeed ? route.Grounded + dt : 0;
        if (route.Grounded < SettleSeconds) return null;

        route.Grounded = 0;
        if (++route.Groundings > MostGroundings)
        {
            GiveUp(v, route, "aground again");
            return DriveInput.Hold;
        }

        route.GroundedAt = at;
        (route.RefloatWay, route.RefloatSide) = Deeper(world, v);
        route.Refloat = TrySeconds(d);
        RouteTrace.Stuck(v, route.Groundings);
        return new DriveInput(route.RefloatWay, 0, 0, route.RefloatSide);
    }

    /// <summary>
    /// The way toward deeper water from where <paramref name="v"/> lies: ahead or astern by the bed past its ends, and across by the bed past
    /// its sides (0 without thrusters: it cannot push sideways).
    /// </summary>
    static (float Way, float Side) Deeper(World world, Vehicle v)
    {
        var d = v.Definition;
        var forward = Vector3.Normalize(v.Forward with { Y = 0 } + new Vector3(0, 0, 1e-6f));
        var across = new Vector3(forward.Z, 0, -forward.X);
        float Bed(Vector3 offset) => world.Walkability.TerrainHeight(v.Position.X + offset.X, v.Position.Z + offset.Z);
        float ahead = Bed(forward * (Probe * d.Size.Z)), astern = Bed(-forward * (Probe * d.Size.Z));
        float way = ahead > astern ? -1 : 1;
        if (!HullThrust.Fitted(d)) return (way, 0);

        float right = Bed(across * (Probe * d.Size.X + d.Size.X / 2)), left = Bed(-across * (Probe * d.Size.X + d.Size.X / 2));
        return (way, right < left ? 1 : right > left ? -1 : 0);
    }

    /// <summary>
    /// Off the bed: back to its driver, the spot it went aground at closed for its searches and its way asked again from here.
    /// </summary>
    static void Freed(Vehicle v, VehicleRoute route, Vector2 spot)
    {
        var d = v.Definition;
        (route.Refloat, route.Grounded, route.Reversing, route.Stuck) = (0, 0, 0, 0);
        // The end that lay on the bed, the other one from the way it came off.
        var forward = Vector2.Normalize(new Vector2(v.Forward.X, v.Forward.Z) + new Vector2(0, 1e-6f));
        float round = d.HalfWidth + Probe * d.Size.X;
        route.Blocked = (spot - forward * (route.RefloatWay * (d.Size.Z / 2 + round / 2)), round);
        (route.Path, route.Next, route.Request, route.Stale, route.SinceAsk) = ([], 0, 0, false, float.MaxValue);
        (route.Best, route.SinceBest) = (float.MaxValue, 0);
    }

    static void GiveUp(Vehicle v, VehicleRoute route, string why)
    {
        RouteTrace.GiveUp(v, why);
        route.Set(null);
        route.Failure = RouteFailure.Aground;
    }
}
