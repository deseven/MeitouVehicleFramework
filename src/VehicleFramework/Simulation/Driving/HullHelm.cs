using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A helmsman's work that is not following a way: a short order carried out by the zone its point lies in (<see cref="HelmZones"/>: backed
/// to, slid to), a slide, and taking a hull's way off.
/// </summary>
internal static class HullHelm
{
    /// <summary>
    /// The share of its top speed a hull's order backs it at, and how far off its way (radians) a point asks for all its rudder.
    /// </summary>
    internal const float HelmAstern = 0.5f, HelmTurn = 0.6f;

    /// <summary>
    /// How a hull's order takes its goal (<see cref="VehicleRoute.Helm"/>), decided on the first look by its helm's zones from where it lies
    /// then (<see cref="HelmZones"/>), and only for a hull sent alone: a group's, a column's and the combat AI's hulls navigate (null). A
    /// hull that beaches lands bow first, so a goal on dry ground (<paramref name="bed"/>) is navigated to.
    /// </summary>
    internal static Helm? Helmed(Vehicle v, Vector3 goal, Func<float, float, float>? bed)
    {
        var route = v.Route;
        if (route.Helm is { } helm) return helm;
        if (route.Group || route.Trailing || route.Lenient || route.Chase is not null || route.Final is not null || route.Forced != 0
            || route.Tactic is not null) return null;

        var d = v.Definition;
        var zone = HelmZones.Of(goal, v.Position, v.Rotation, d.Size, HullDynamics.Strafes(d));
        if (d.Hull is { Beaches: true } && bed is not null && bed(goal.X, goal.Z) > Meitou.Data.World.WorldWater.Height) zone = Helm.Navigate;
        return route.Helm = zone;
    }

    /// <summary>
    /// A hull's order to a point in a strafe or its astern zone (<see cref="VehicleRoute.Helm"/>): no path, straight there, sliding
    /// (<see cref="Strafe"/>) or backing (<see cref="Astern"/>), never nearer another vehicle than its room (<see cref="Vehicle.HelmRoom"/>).
    /// Done once any part of the hull touches the point; pressed against something (a shore, a pier, a hull alongside: touching it, or held
    /// short of it by its room) and getting no nearer for <see cref="PressSeconds"/>, it is as near as it gets and done too, neither stuck
    /// nor aground: that is how a side is laid against a shore. Getting no nearer with nothing in the way for <see cref="Arrival.ProgressSeconds"/>
    /// (and the time it takes to gather way), it gives the order up.
    /// </summary>
    internal static DriveInput Manoeuvre(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        var d = v.Definition;
        if (Arrival.Touches(v, goal)) return VehicleDriver.Arrive(v);

        float far = Arrival.Outside(v, goal), gathering = HullDynamics.Gathering(d, v.Mass, v.Watts, StuckWatch.StuckSpeed);
        if (far < route.Best - HelmStep * d.Size.X || route.Best == float.MaxValue) (route.Best, route.SinceBest) = (far, 0);
        else route.SinceBest += dt;
        bool pressed = v.Touching || v.HelmRoom <= RoomMargin(d);
        if (pressed && route.SinceBest > PressSeconds(v, gathering))
        {
            if (RouteTrace.On) RouteTrace.Write($"helm {d.Id}#{v.Id.Value} pressed {route.Helm} {far:0}");
            return VehicleDriver.Arrive(v);
        }

        if (route.SinceBest > Arrival.ProgressSeconds + gathering)
        {
            RouteTrace.GiveUp(v, "no progress");
            route.Fail(RouteFailure.NoWay);
            return DriveInput.Hold;
        }

        route.Backing = route.Helm == Helm.Astern;
        route.Aim = Flat(goal);
        return route.Helm == Helm.Strafe ? Strafe(v, goal) : Astern(v, route, goal, far, dt);
    }

    /// <summary>
    /// A hull brought to a stop by its screws, turned against its way only as far as they come back to idle by the time it stops (they follow
    /// at their response's rate: from <c>s</c> of full, the way they still take off is half <c>s</c> times what they push it at that share
    /// over their response; held hard astern to the last, a ship's screw pushed it off again as it wound down, and a gentler loop let it
    /// coast through its place), its slide stopped by its thrusters where it has them: they are the slide's (<see cref="DriveInput.Slide"/>), or
    /// they went to holding the heading and a barge slid on.
    /// </summary>
    internal static DriveInput Stop(Vehicle v)
    {
        var d = v.Definition;
        float push = StopShare * HullDynamics.Stopping(d, v.Mass, v.Watts, MathF.Sign(v.Speed)) * HullDynamics.ResponseOf(d);
        float against = push > 0 ? MathF.Min(1, MathF.Sqrt(2 * MathF.Abs(v.Speed) / push)) : 1;
        float throttle = -MathF.Sign(v.Speed) * against, strafe = HullDynamics.StrafeSpeed(d, v.Mass);
        if (strafe <= 0) return new DriveInput(throttle, 0, 0);

        float slide = Vector3.Transform(v.Velocity, Quaternion.Conjugate(v.Rotation)).X;
        return new DriveInput(throttle, 0, 0, Math.Clamp(-slide / strafe * StopGain, -1, 1), Slide: true);
    }

    /// <summary>
    /// How slow a hull at its goal must be for its order to end (units a second): on still water what it is parked at, riding waves what they
    /// move it at anyway.
    /// </summary>
    const float ArrivedStill = 1, ArrivedSea = 5;

    internal static float Arrived(Vehicle v) => v.SeaShare > 0 ? ArrivedSea : ArrivedStill;

    /// <summary>
    /// Whether a hull has no way left that <see cref="Stop"/> could take off, for what it makes along and across (<see cref="StilledShare"/>,
    /// <see cref="StilledSlide"/>; no slide without thrusters), nor will have once its screws have wound down (a ship was off astern again on what
    /// they still pushed): at the speed an order ends at, a barge let go of slid on at half its best. What it still makes once it could have been
    /// stopped from its top speed is the waves' doing: a gale drove a barge sideways faster than its thrusters go, and they worked on for good.
    /// </summary>
    internal static bool Stilled(Vehicle v)
    {
        var d = v.Definition;
        if (v.Route.StoppingFor > HullDynamics.StopSeconds(d, v.Mass, v.Watts, d.TopSpeed)) return true;

        float most = Arrived(v), strafe = HullDynamics.StrafeSpeed(d, v.Mass), still = Math.Clamp(d.TopSpeed * StilledShare, StilledLeast, most);
        float screw = HullDynamics.Screw(v), pushes = screw * MathF.Abs(screw) / 2 * HullDynamics.Stopping(d, v.Mass, v.Watts, -MathF.Sign(screw)) * HullDynamics.ResponseOf(d);
        return MathF.Abs(v.Speed) <= still && MathF.Abs(v.Speed + pushes) <= still
            && (strafe <= 0 || MathF.Abs(Vector3.Transform(v.Velocity, Quaternion.Conjugate(v.Rotation)).X) <= Math.Clamp(strafe * StilledSlide, StilledLeast, most));
    }

    /// <summary>
    /// The shares of its top speed and of its strafe speed at which a hull counts as stopped, and the least of either (units a second).
    /// </summary>
    const float StilledShare = 0.01f, StilledSlide = 0.05f, StilledLeast = 0.2f;

    /// <summary>
    /// The share of its screws' push <see cref="Stop"/> counts on (the rest is its margin), and how hard its thrusters answer the slide (per its
    /// strafe speed: all they have down to a tenth of it).
    /// </summary>
    const float StopShare = 0.8f, StopGain = 10;

    /// <summary>
    /// How much nearer a hull's manoeuvre must get to count as getting nearer (beams).
    /// </summary>
    const float HelmStep = 0.05f;

    /// <summary>
    /// How long a hull pressed against something may get no nearer before it is done: the cars' stuck seconds, the time it takes to gather
    /// way, and to slide its progress step from rest at its strafe speed.
    /// </summary>
    static float PressSeconds(Vehicle v, float gathering)
    {
        float strafe = HullDynamics.StrafeSpeed(v.Definition, v.Mass);
        return StuckWatch.StuckSeconds + gathering + (strafe > 0 ? HelmStep * v.Definition.Size.X / strafe : 0);
    }

    /// <summary>
    /// How near another vehicle a hull's manoeuvre stops (units): a tenth of its beam, no less than <see cref="VehicleDriver.Touch"/>.
    /// </summary>
    internal static float RoomMargin(VehicleDefinition d) => MathF.Max(VehicleDriver.Touch, RoomBeams * d.Size.X);

    const float RoomBeams = 0.1f;

    /// <summary>
    /// A hull's order sliding to <paramref name="goal"/> (<see cref="Slide"/>): toward the side it lies on until its side reaches it, ahead
    /// or astern on its screw until it lies within <see cref="AbeamShare"/> of the hull's half length off its middle. Sideways at its
    /// strafe speed, slower over the last <see cref="EaseBeams"/> to the point or to the room it has; along at no more than an order backs
    /// it at.
    /// </summary>
    static DriveInput Strafe(Vehicle v, Vector3 goal)
    {
        var d = v.Definition;
        var left = SlideLeft(v, goal);
        float across = MathF.Abs(left.X), along = MathF.Abs(left.Y), strafe = MathF.Max(HullDynamics.StrafeSpeed(d, v.Mass), 1);
        float room = MathF.Max(0, v.HelmRoom - RoomMargin(d));
        float sideways = across <= 0 ? 0 : MathF.Sign(left.X) * MathF.Min(strafe, MathF.Min(Eased(d, strafe, across, EaseFloor), Eased(d, strafe, room, 0)));
        float ahead = along <= 0 ? 0 : MathF.Sign(left.Y) * MathF.Min(d.TopSpeed * HelmAstern, Pedals.StopSpeed(v, along, MathF.Sign(left.Y)));
        return Slide(v, new Vector2(sideways, ahead));
    }

    /// <summary>
    /// A hull taken <paramref name="asked"/> (units per second in its own frame: X across on its thrusters, <see cref="DriveInput.Side"/>,
    /// Y along on its screw) with its heading kept (<see cref="SlideSteer"/>). One with way on is slowed first: the thrusters fade with its
    /// way (<see cref="HullDynamics"/>).
    /// </summary>
    internal static DriveInput Slide(Vehicle v, Vector2 asked)
    {
        float strafe = MathF.Max(HullDynamics.StrafeSpeed(v.Definition, v.Mass), 1), moving = Vector3.Transform(v.Velocity, Quaternion.Conjugate(v.Rotation)).X;
        float side = Math.Clamp(asked.X / strafe + (asked.X - moving) / strafe * SideGain, -1, 1);
        float throttle = Math.Clamp((asked.Y - v.Speed) * Pedals.Gain(true), -1, 1);
        float steer = SlideSteer(v, v.Route, throttle, out float kept);
        return new DriveInput(throttle, 0, steer, kept * side, Slide: true);
    }

    /// <summary>
    /// How far a hull has still to slide to <paramref name="goal"/>, in its own frame: across (X) until its side reaches it, and along (Y) until it
    /// lies within <see cref="AbeamShare"/> of the hull's half length off its middle.
    /// </summary>
    internal static Vector2 SlideLeft(Vehicle v, Vector3 goal)
    {
        var size = v.Definition.Size;
        var local = Vector3.Transform(goal - v.Position, Quaternion.Conjugate(v.Rotation));
        float reach = AbeamShare * size.Z / 2;
        return new Vector2(MathF.Sign(local.X) * MathF.Max(0, MathF.Abs(local.X) - size.X / 2),
            MathF.Abs(local.Z) > reach ? local.Z - MathF.Sign(local.Z) * reach : 0);
    }

    /// <summary>
    /// The turn a sliding hull asks to keep its heading (<see cref="VehicleRoute.Heading"/>, the one it had as the slide started): none while it
    /// lies within <see cref="SlideDrift"/> of it, so the thrusters go to the slide and the sea swings it as it will (the helmsman that held
    /// the rate against every swing of the waves had nothing left to slide with); past that it is brought back toward
    /// <see cref="SlideSettle"/> of it, at a rate falling to none there (its turn hardly damped lying still, a hull let go at a rate swings on
    /// through its band), until it is within <see cref="SlideBack"/>. The slide keeps all its side to the band's edge and less the further
    /// past it (<paramref name="kept"/>), none past <see cref="SlideLost"/>, so the turn gets more of the thrusters: else a sea yawing a hull
    /// harder than the turn's share of them, or a slide's own moment, would turn it round for good.
    /// </summary>
    static float SlideSteer(Vehicle v, VehicleRoute route, float throttle, out float kept)
    {
        var d = v.Definition;
        float off = MathF.IEEERemainder((route.Heading ??= v.Yaw) - v.Yaw, MathF.Tau), drift = MathF.Abs(off);
        route.Correcting = drift > (route.Correcting ? SlideBack : SlideDrift);
        kept = Math.Clamp((SlideLost - drift) / (SlideLost - SlideDrift), 0, 1);
        if (!route.Correcting) return 0;

        float rate = MathF.Sign(off) * (drift - SlideSettle) / SlideSeconds;
        float described = HullDynamics.Described(d, d.Hull!, v.Speed, throttle);
        return described > 0 ? Math.Clamp(rate / described, -1, 1) : 0;
    }

    /// <summary>
    /// A slide's heading (<see cref="SlideSteer"/>, radians): how far it may drift (a few degrees: several times what the waves swing a hull
    /// by, and a 90 m hull's ends still within 2.5 m of their line), how near it is brought back and where its turn back comes to none, the
    /// seconds a degree past that takes to come back, and how far off the slide has given all its thrusters to the turn.
    /// </summary>
    const float SlideDrift = 3 * MathF.PI / 180, SlideBack = 1.5f * MathF.PI / 180, SlideSettle = MathF.PI / 180, SlideSeconds = 5;
    const float SlideLost = 10 * MathF.PI / 180;

    /// <summary>
    /// How far along its half length off its middle (a share) a point counts as abeam of a sliding hull, over how many of its beams before
    /// the point or what is in its way it slows its slide, the least share of its strafe speed it keeps toward the point, and how hard the
    /// thrusters answer the sideways speed it lacks (per its strafe speed).
    /// </summary>
    const float AbeamShare = 0.8f, EaseBeams = 0.5f, EaseFloor = 0.2f, SideGain = 2;

    /// <summary>
    /// The sideways speed that eases a slide of <paramref name="strafe"/> down over the last <see cref="EaseBeams"/> of <paramref name="left"/>,
    /// to <paramref name="floor"/> of it at least.
    /// </summary>
    static float Eased(VehicleDefinition d, float strafe, float left, float floor) =>
        strafe * Math.Clamp(left / (EaseBeams * d.Size.X), floor, 1);

    /// <summary>
    /// A hull's order backing to <paramref name="goal"/> in its astern zone: its stern steered toward it, at no more than
    /// <see cref="HelmAstern"/> of its top speed, slowing to stop as its stern comes to the point or to the room it has.
    /// </summary>
    static DriveInput Astern(Vehicle v, VehicleRoute route, Vector3 goal, float far, float dt)
    {
        var d = v.Definition;
        var at = Flat(v.Position);
        float angle = PathPursuit.Pursuit(v, at, Flat(goal)).Angle, rear = angle - MathF.PI * MathF.Sign(angle);
        // Its rudder works the other way round as long as it still goes ahead.
        float steer = Math.Clamp(rear / HelmTurn, -1, 1) * (v.Speed > 1 ? 1 : -1);
        float room = MathF.Max(0, v.HelmRoom - RoomMargin(d));
        float wanted = MathF.Min(MathF.Min(d.TopSpeed * HelmAstern, Pedals.StopSpeed(v, far, -1)), room < float.MaxValue / 2 ? Pedals.StopSpeed(v, room, -1) - Pedals.StopLead : float.MaxValue);
        wanted = MathF.Max(0, MathF.Min(wanted, VehicleDriver.Cap(v)));
        float speed = -v.Speed;
        float throttle = Math.Clamp((wanted - speed) * Pedals.Gain(true), 0, 1);
        float brake = Math.Clamp((speed - wanted - Pedals.SlopeBand) * Pedals.BrakeGain, 0, 1);
        throttle = Pedals.Starting(v, route, throttle, wanted, brake, dt);
        return new DriveInput(brake > 0 ? 0 : -throttle, brake, steer);
    }
}
