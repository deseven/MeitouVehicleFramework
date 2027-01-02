using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The player's direct control of a vehicle on the ground and of a hull that turns (one that slides, backs or comes to lie is
/// <see cref="HullHelm"/>'s): straight at the point, as hard as it is far from the body, with no path, no protection and no planning ahead
/// (decided by the user).
/// </summary>
internal static class DirectControl
{
    /// <summary>
    /// Direct control (<see cref="Power"/>): how far from the body the point stops the vehicle (units, 1 m), and the least and the most of what it
    /// must be for full power (10 and 20 m, else the body's width; decided with the user).
    /// </summary>
    const float DirectStop = 10, LeastFull = 100, MostFull = 200;

    /// <summary>
    /// Backing under direct control starts with the point past a right angle off the nose and ends once it is within this of it (radians, about 80
    /// degrees).
    /// </summary>
    const float DirectAhead = 1.4f;

    /// <summary>
    /// Direct control: straight at <paramref name="goal"/>, whatever lies between, its nose turned toward it, or its rear when it backs
    /// (<see cref="Takes"/>); a hull by its helm's zones (<see cref="Steered"/>). How far the point is from the body sets how hard it drives
    /// (<see cref="Power"/>) and nothing else does (user): it slows for no turn, slope, edge nor for the point itself, and full power is full
    /// throttle whatever speed that gives. No path, no arrival, no stuck handling: the player drives.
    /// </summary>
    internal static DriveInput Drive(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        var d = v.Definition;
        (route.Reversing, route.Swing, route.Stuck) = (0, 0, 0);

        float far = Arrival.Outside(v, goal), power = Power(d, far);
        (route.Helm, route.Backing) = Takes(v, goal, far);
        if (d.Medium == VehicleMedium.Water) return Steered(v, route, goal, power, dt);

        if (power <= 0)
        {
            route.Stall = 0;
            return DriveInput.Hold;
        }

        // The turn is that of a point no farther than the driver looks along a path: toward a far point the pursuit's arc hardly turned.
        var at = Flat(v.Position);
        var to = Flat(goal) - at;
        float reach = MathF.Max(d.Size.Z, MathF.Abs(v.Speed) * VehicleDriver.LookAheadSeconds), length = to.Length();
        var aim = length > reach ? at + to * (reach / length) : at + to;
        route.Aim = aim;
        var (angle, turn) = PathPursuit.Pursuit(v, at, aim);
        if (route.Backing) angle -= MathF.PI * MathF.Sign(angle);
        // A walker's is what its legs make: along the nose of its body, tilted and coming down over an edge, it seemed faster, and it was braked.
        float way = route.Backing ? -1 : 1, speed = (v.Walk?.Speed ?? v.Speed) * way, steer;
        if (d.Turning is { } skid) steer = Cornering.SkidSteer(skid, angle);
        else if (route.Backing)
        {
            float back = MathF.Atan(2 * Cornering.Wheelbase(d) * MathF.Sin(angle) / MathF.Max(Vector2.Distance(aim, at), 1)), most = TipGuard.TippyLock(v, speed);
            steer = -Math.Clamp(back / d.MaxSteer, -most, most);
        }
        else steer = TipGuard.Turned(v, angle, turn, speed).Steer;

        // Rolling the other way than it wants: the brakes stop it first.
        if (speed < -StuckWatch.StuckSpeed) return new DriveInput(0, 1, steer);

        var input = Driven(v, route, d.Turning is not null && TurnsFirst(angle, speed) ? 0 : power, way, speed, steer, dt);
        return !route.Backing && TipGuard.Tippy(v) ? input with { Brake = MathF.Min(input.Brake, TipGuard.TipBrake(v, Pedals.Downhill(v, way) / MathF.Max(d.Braking, 1))) } : input;
    }

    /// <summary>
    /// How hard direct control drives with the point <paramref name="far"/> from the body (units), as a share of what the vehicle makes the way
    /// it goes: none within <see cref="DirectStop"/>, growing evenly to all of it at the body's width, no less than <see cref="LeastFull"/> and no
    /// more than <see cref="MostFull"/>. The display shows it (<see cref="SteeredCourse.Power"/>).
    /// </summary>
    static float Power(VehicleDefinition d, float far) =>
        Math.Clamp((far - DirectStop) / (Math.Clamp(d.Size.X, LeastFull, MostFull) - DirectStop), 0, 1);

    /// <summary>
    /// Whether a vehicle that turns on the spot stands and turns there under direct control: it sets off once the point is within
    /// <see cref="Cornering.SkidPivot"/> of the way it goes (<paramref name="angle"/> off it). One under way (<paramref name="speed"/>)
    /// turns as it goes: nothing slows it.
    /// </summary>
    static bool TurnsFirst(float angle, float speed) => MathF.Abs(angle) > Cornering.SkidPivot && speed < SetOff;

    /// <summary>
    /// The speed (units per second, a slow walk) up to which such a vehicle counts as standing.
    /// </summary>
    const float SetOff = 10;

    /// <summary>
    /// The input of direct control for <paramref name="power"/> of what the vehicle makes going <paramref name="way"/> (1 ahead, -1 backing), its
    /// <paramref name="speed"/> counted that way: it holds that share of the speed, braking when faster; all of it is full throttle and no brake.
    /// Only those it goes with hold it back (<see cref="VehicleDriver.Cap"/>).
    /// </summary>
    static DriveInput Driven(Vehicle v, VehicleRoute route, float power, float way, float speed, float steer, float dt)
    {
        float most = way > 0 ? v.Makes : TopSpeeds.Astern(v.Definition), cap = VehicleDriver.Cap(v);
        if (power >= 1 && cap >= most)
        {
            route.Stall = 0;
            return new DriveInput(way, 0, steer);
        }

        // Nothing pulls a walker down a slope but its own legs: it goes as fast as it is asked to. A hull loses its way by itself.
        bool hull = v.Definition.Medium == VehicleMedium.Water;
        float wanted = MathF.Min(power * most, cap), hold = wanted > StuckWatch.StuckSpeed ? Pedals.Holding(v, speed, wanted, way) : 0;
        float throttle = Math.Clamp(hold + (wanted - speed) * Pedals.Gain(hull), 0, 1);
        float brake = hull ? Math.Clamp((speed - wanted - Pedals.SlopeBand) * Pedals.BrakeGain, 0, 1) : Pedals.Brake(v, speed, wanted, way, holds: v.Definition.Walker is null);
        throttle = Pedals.Starting(v, route, throttle, wanted, brake, dt);
        return new DriveInput(brake > 0 ? 0 : way * throttle, brake, steer);
    }

    /// <summary>
    /// A hull under direct control, by the zone its point lies in now (<see cref="HelmZones"/>): it slides toward it at all its thrusters give
    /// (<see cref="HullHelm.Slide"/>), or goes ahead or astern with <paramref name="power"/> of what it makes (<see cref="Power"/>), its
    /// bow or its stern turned to the point. With the point at its hull it stops. It neither slows to stop at the point nor backs off one
    /// it can only circle: that is the player's to steer (user).
    /// </summary>
    static DriveInput Steered(Vehicle v, VehicleRoute route, Vector3 goal, float power, float dt)
    {
        route.Aim = Flat(goal);
        if (route.Helm != Helm.Strafe) (route.Heading, route.Correcting) = (null, false);
        if (power <= 0)
        {
            route.Stall = 0;
            return HullHelm.Stilled(v) ? default : HullHelm.Stop(v);
        }

        if (route.Helm == Helm.Strafe) return HullHelm.Slide(v, Vector2.Normalize(HullHelm.SlideLeft(v, goal)) * HullDynamics.StrafeSpeed(v.Definition, v.Mass));

        float angle = PathPursuit.Pursuit(v, Flat(v.Position), route.Aim).Angle, way = route.Backing ? -1 : 1, speed = v.Speed * way;
        if (route.Backing) angle -= MathF.PI * MathF.Sign(angle);
        // Its rudder works the other way round as long as it still goes the other way.
        float steer = Math.Clamp(angle / HullHelm.HelmTurn, -1, 1) * way * (speed < -1 ? -1 : 1);
        if (HullDynamics.TurnsOnSpot(v.Definition) && TurnsFirst(angle, MathF.Abs(speed)))
        {
            route.Stall = 0;
            return HullHelm.Stilled(v) ? new DriveInput(0, 0, steer) : HullHelm.Stop(v) with { Steer = steer, Slide = false };
        }

        return Driven(v, route, power, way, speed, steer, dt);
    }

    /// <summary>
    /// How direct control takes <paramref name="goal"/>, <paramref name="far"/> from the body: a hull by its helm's zones, taken again every tick
    /// (<see cref="HelmZones"/>); anything else backs to a point behind as near as a hull does (<see cref="HelmZones.Depth"/>), and goes on
    /// backing a little past that and past a right angle.
    /// </summary>
    static (Helm? Helm, bool Backs) Takes(Vehicle v, Vector3 goal, float far)
    {
        var d = v.Definition;
        var route = v.Route;
        if (d.Medium == VehicleMedium.Water)
        {
            var helm = HelmZones.Of(goal, v.Position, v.Rotation, d.Size, HullDynamics.Strafes(d), route.Helm ?? Helm.Navigate);
            return (helm, helm == Helm.Astern);
        }

        float off = MathF.Abs(PathPursuit.Pursuit(v, Flat(v.Position), Flat(goal)).Angle);
        return (route.Helm, far <= HelmZones.Depth(d.Size, held: route.Backing) && off > (route.Backing ? DirectAhead : MathF.PI / 2));
    }

    /// <summary>
    /// The course <see cref="Drive"/> (in flight <see cref="FlightPilot"/>) steers <paramref name="v"/> on now, for the display
    /// (<see cref="VehicleSnapshot.Course"/>).
    /// </summary>
    internal static SteeredCourse? Course(Vehicle v)
    {
        var route = v.Route;
        if (!route.Steering || route.Goal is not { } goal) return null;
        if (v.Flight is { } flight) return FlightPilot.Course(v, flight, goal);
        if (route.Trailing || route.Chase is not null || route.Forced != 0) return null;

        float far = Arrival.Outside(v, goal), power = Power(v.Definition, far);
        if (power <= 0) return null;

        var (helm, backs) = Takes(v, goal, far);
        if (helm == Helm.Strafe)
        {
            var left = HullHelm.SlideLeft(v, goal);
            var way = Vector2.Normalize(Flat(Vector3.Transform(new Vector3(left.X, 0, left.Y), v.Rotation)));
            return new SteeredCourse(way, way);
        }

        var nose = Nose(v);
        return new SteeredCourse(backs ? -nose : nose, Vector2.Normalize(Flat(goal - v.Position))) { Power = power };
    }
}
