using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a pilot flies an air vehicle (README.md "Flight"), each tick: sent somewhere, it runs its rotor up, rises straight up, flies
/// straight there at its cruise height over the ground and clear of what stands on it ahead (<see cref="Level"/>), slowing where it
/// cannot climb in time, and at the end hovers or, in <see cref="FlightMode.Land"/>, finds the nearest spot that takes it
/// (<see cref="FlightSpots"/>), moves over it and comes down slowly until its wheels stand. Move orders in quick succession are flown
/// straight at, by hand. Without a pilot or broken it falls. What it asks of the body is in its <see cref="FlightState"/>.
/// </summary>
internal static class FlightPilot
{
    /// <summary>
    /// How far ahead it looks at the ground (seconds of its speed, past two rotor radii) and how far apart (units).
    /// </summary>
    const float LookSeconds = 3, LookStep = 50;
    /// <summary>
    /// How near its goal (units) and how slow (units per second) it has arrived.
    /// </summary>
    const float ArriveRadius = 30, ArriveSpeed = 40;
    /// <summary>
    /// Holding over a point: the speed per unit off it (per second) and the most (units per second).
    /// </summary>
    const float HoldGain = 0.8f, HoldSpeed = 60;
    /// <summary>
    /// Flown by hand: how far the point asks for its full speed (units), how near it asks for none, and the seconds of it after which
    /// the end of the orders ends the move.
    /// </summary>
    const float ManualFull = 600, ManualNear = 25, ManualSeconds = 1;
    /// <summary>
    /// How far off the straight line to its goal a leg heads at first (radians), and the distances to the goal (units) between which
    /// that comes down to nothing.
    /// </summary>
    const float CruiseBend = 0.3f, BendNear = 150, BendFar = 900;
    /// <summary>
    /// The least lift over its weight and the least climb (units per second) it takes off with.
    /// </summary>
    const float LiftMargin = 1.04f, LeastClimb = 4;
    /// <summary>
    /// Taking off: the rise it starts with (units per second), what each unit of height adds, and the share of its cruise height from
    /// which it sets off.
    /// </summary>
    const float LiftOffRise = 12, LiftOffGain = 0.5f, SetOffShare = 0.6f;
    /// <summary>
    /// Landing: how near its spot (units) and how slow (units per second) it starts down, the height from which it comes down at its
    /// touch rate, the height over which it comes down at its full sink rate, the ticks most of its wheels must stand and the ticks after the first touch it is down whatever stands.
    /// </summary>
    const float OverSpot = 6, OverSpeed = 12, TouchHeight = 25, SinkHeight = 150;
    const int DownTicks = 8, SettleTicks = 45;
    /// <summary>
    /// Looking for a spot: how far round (units), the seconds between two looks, how far from it (units) it turns its nose to it, and
    /// the looks after which the player is told.
    /// </summary>
    const float SpotReach = 250, SpotEvery = 1.5f, MoveFar = 60;
    const int SpotTold = 3;
    /// <summary>
    /// The slowest the ground ahead holds it to (units per second), the speed (units per second) under which a falling one lies still
    /// and the ticks of that, and how many spool times a falling one's rotor takes to run down.
    /// </summary>
    const float LeastSpeed = 20, RestSpeed = 5, FallSpool = 4;
    const int RestTicks = 15;
    /// <summary>
    /// The height from which it wanders in full, and under which not at all (units over what lies under it).
    /// </summary>
    const float WanderFrom = 20, WanderFull = 100;

    /// <summary>
    /// What the pilot does this tick; the input returned is only what is published (the rotor's lift as its throttle).
    /// </summary>
    public static DriveInput Fly(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, float dt)
    {
        var f = v.Flight!;
        var flight = v.Definition.Flight!;
        var route = v.Route;
        route.SinceOrder += dt;
        (f.Velocity, f.Rise) = (Vector2.Zero, 0);
        f.Above = v.Position.Y + FlightSpots.Bottom(v.Definition) - FlightSpots.Surface(world, physics, v, v.Position.X, v.Position.Z);

        bool crewed = !v.Driver.IsNone && !v.Broken;
        bool turning = crewed && f.Phase is not (FlightPhase.Parked or FlightPhase.Falling);
        // Falling, the air keeps it turning longer.
        float down = f.Phase == FlightPhase.Falling ? FallSpool : 2;
        f.Rotor = turning ? MathF.Min(1, f.Rotor + dt / flight.SpoolSeconds) : MathF.Max(0, f.Rotor - dt / (down * flight.SpoolSeconds));

        if (!crewed || f.Phase == FlightPhase.Falling)
        {
            Fall(world, v, f);
            if (RouteTrace.On && f.Airborne && world.Tick % 10 == 0) Trace(world, v, f);
            return DriveInput.Hold;
        }

        Legs(v, f, route);
        switch (f.Phase)
        {
            case FlightPhase.Parked: Parked(world, physics, v, f); break;
            case FlightPhase.Spool: Spool(f, route); break;
            case FlightPhase.Climb: Climb(world, physics, v, f, dt); break;
            case FlightPhase.Cruise: Cruise(world, physics, v, f, dt); break;
            case FlightPhase.Hover: Hover(world, system, physics, v, f, dt); break;
            case FlightPhase.Descend: Descend(world, v, f); break;
        }

        if (RouteTrace.On && f.Airborne && world.Tick % 10 == 0) Trace(world, v, f);
        return new DriveInput(f.Flown ? f.Lift : 0.3f * f.Rotor, 0, 0);
    }

    /// <summary>
    /// A line of the route trace (README.md "Debugging"): where it is, how it moves and what its pilot asks.
    /// </summary>
    static void Trace(World world, Vehicle v, FlightState f)
    {
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"flight {v.Definition.Id}#{v.Id.Value} tick {world.Tick} {f.Phase} at=({v.Position.X:0},{v.Position.Y:0},{v.Position.Z:0}) above={f.Above:0} "
            + $"vel=({v.Velocity.X:0},{v.Velocity.Y:0},{v.Velocity.Z:0}) asks=({f.Velocity.X:0},{f.Velocity.Y:0}) rise={f.Rise:0} lift={f.Lift:0.00} "
            + $"up=({up.X:0.00},{up.Z:0.00}) yaw={v.Yaw:0.00}/{f.Yaw:0.00} station=({f.Station.X:0},{f.Station.Z:0}) "
            + $"spot={(f.Spot is { } s ? $"({s.X:0},{s.Y:0},{s.Z:0})" : "none")} landing={f.Landing} tries={f.SpotTries} health={1 - v.Damage / v.Definition.Health:0.00}"));
    }

    /// <summary>
    /// Without lift: on the ground it is parked; in the air it falls (its order dropped, lurching off as its controls are let go) until
    /// it lies still.
    /// </summary>
    static void Fall(World world, Vehicle v, FlightState f)
    {
        if (f.Phase is FlightPhase.Parked or FlightPhase.Spool)
        {
            f.Phase = FlightPhase.Parked;
            return;
        }

        if (f.Phase != FlightPhase.Falling)
        {
            (f.Phase, f.Landing, f.Spot, f.LandAsked, f.Target, f.Still) = (FlightPhase.Falling, false, null, false, null, 0);

            // Nobody holds it any more: it lurches off some way (by the tick and the vehicle: the same in every run of the same game).
            ulong mixed = (world.Seed ^ (ulong)world.Tick * 0x9E3779B97F4A7C15UL ^ (ulong)v.Id.Value * 0xBF58476D1CE4E5B9UL) * 0x94D049BB133111EBUL;
            f.Lurch = (mixed >> 40) / (float)(1 << 24) * MathF.Tau;
            if (v.Route.Goal is not null) v.Route.Set(null);
        }

        bool down = v.Touching || v.Wheels.Any(w => w.Grounded);
        f.Still = down && v.Velocity.Length() < RestSpeed ? f.Still + 1 : 0;
        if (f.Still >= RestTicks) f.Phase = FlightPhase.Parked;
    }

    /// <summary>
    /// A new goal starts a new leg (one in the air sets off for it at once); a goal dropped (a stop) leaves it hovering where it is.
    /// </summary>
    static void Legs(Vehicle v, FlightState f, VehicleRoute route)
    {
        if (route.Goal == f.Target) return;

        f.Target = route.Goal;
        (f.Landing, f.Spot, f.SpotTries, f.SpotClock) = (false, null, 0, 0);
        if (route.Goal is not null)
        {
            f.LandAsked = false;
            if (f.Phase is FlightPhase.Hover or FlightPhase.Descend) f.Phase = FlightPhase.Cruise;

            // Each leg bends to one side or the other (not one flown by hand: its goal moves every tick).
            var goal = route.Goal.Value;
            if (!route.Steering) f.Bend = ((v.Id.Value + (int)MathF.Floor(goal.X / 7) + (int)MathF.Floor(goal.Z / 7)) & 1) == 0 ? CruiseBend : -CruiseBend;
        }
        else if (f.Phase is FlightPhase.Cruise or FlightPhase.Descend) Stay(v, f);
    }

    /// <summary>
    /// Hovers where it comes to a stop from here.
    /// </summary>
    static void Stay(Vehicle v, FlightState f)
    {
        (f.Phase, f.Station, f.Yaw) = (FlightPhase.Hover, v.Position + new Vector3(v.Velocity.X, 0, v.Velocity.Z) * 0.8f, v.Yaw);
    }

    /// <summary>
    /// Down with a goal: it starts its rotor, unless it is too heavy to fly (the player is told and the order ends).
    /// </summary>
    static void Parked(World world, VehiclePhysics physics, Vehicle v, FlightState f)
    {
        if (v.Route.Goal is null) return;

        var flight = v.Definition.Flight!;
        float watts = v.Definition.Power.Watts;
        if (flight.Thrust(watts) < v.Mass * VehiclePhysics.Gravity * LiftMargin || flight.Climb(watts, v.Mass) < LeastClimb)
        {
            Tell(world, v, Texts.Tr("{1} is too heavy to take off.", v.Definition.Name));
            v.Route.Set(null);
            f.Target = null;
            return;
        }

        VehicleLoads.LetGo(physics, v);
        (f.Phase, f.Station, f.Yaw, f.Down) = (FlightPhase.Spool, v.Position, v.Yaw, 0);
    }

    /// <summary>
    /// The rotor comes up to speed; a stop meanwhile leaves it down.
    /// </summary>
    static void Spool(FlightState f, VehicleRoute route)
    {
        if (route.Goal is null) f.Phase = FlightPhase.Parked;
        else if (f.Rotor >= 1) f.Phase = FlightPhase.Climb;
    }

    /// <summary>
    /// Straight up over where it stood, slowly at first, until high enough to set off.
    /// </summary>
    static void Climb(World world, VehiclePhysics physics, Vehicle v, FlightState f, float dt)
    {
        var flight = v.Definition.Flight!;
        Hold(v, f, f.Station, Vector3.Zero);
        var (floor, _) = Level(world, physics, v, Heading(v), ClimbRate(v));
        f.Rise = MathF.Min(Rise(v, floor), LiftOffRise + MathF.Max(0, f.Above) * LiftOffGain);
        if (f.Above < flight.CruiseHeight * SetOffShare && v.Position.Y < floor - flight.CruiseHeight * (1 - SetOffShare)) return;

        if (v.Route.Goal is null) f.Station = v.Position;
        f.Phase = v.Route.Goal is null ? FlightPhase.Hover : FlightPhase.Cruise;
    }

    /// <summary>
    /// On its way: straight at the goal, slowing to stop there and for ground it cannot climb over in time; there, it hovers, and in
    /// <see cref="FlightMode.Land"/> looks for its spot. Flown by hand (<see cref="VehicleRoute.Steering"/>) it never arrives: faster the
    /// farther the point, and when the orders end it stays where it is.
    /// </summary>
    static void Cruise(World world, VehiclePhysics physics, Vehicle v, FlightState f, float dt)
    {
        var d = v.Definition;
        var flight = d.Flight!;
        var route = v.Route;
        if (route.Goal is not { } goal)
        {
            Stay(v, f);
            return;
        }

        if (route.Steering && route.SinceOrder > VehicleRoute.SteerGap)
        {
            route.Steering = false;
            if (route.Steered >= ManualSeconds)
            {
                Arrive(v, f, v.Position + new Vector3(v.Velocity.X, 0, v.Velocity.Z) * 0.8f);
                return;
            }
        }

        var to = Flat(goal - v.Position);
        float far = to.Length();
        var way = far > 1 ? to / far : Heading(v);
        float brake = 0.5f * VehiclePhysics.Gravity * MathF.Tan(flight.MaxTilt);
        float speed;
        if (route.Steering)
        {
            route.Steered += dt;
            speed = far < ManualNear ? 0 : d.TopSpeed * MathF.Min(1, far / ManualFull);
        }
        else
        {
            if (far < ArriveRadius && v.GroundSpeed < ArriveSpeed)
            {
                Arrive(v, f, goal);
                return;
            }

            speed = MathF.Min(d.TopSpeed, MathF.Sqrt(2 * brake * MathF.Max(0, far - ArriveRadius / 2)));
        }

        // No pilot flies a ruler's line: it heads off to one side of its goal and comes round to it as it nears.
        if (!route.Steering)
        {
            float bend = f.Bend * Math.Clamp((far - BendNear) / (BendFar - BendNear), 0, 1);
            (float sin, float cos) = MathF.SinCos(bend);
            way = new Vector2(way.X * cos - way.Y * sin, way.X * sin + way.Y * cos);
        }

        // Its nose leads: it sets off once it has turned most of the way.
        if (far > 2 * ArriveRadius) f.Yaw = MathF.Atan2(way.X, way.Y);
        float facing = MathF.Cos(f.Yaw - v.Yaw);
        speed *= Math.Clamp((facing - 0.2f) / 0.6f, 0.1f, 1);

        float climb = ClimbRate(v);
        var (floor, limit) = Level(world, physics, v, way, climb);
        speed = MathF.Min(MathF.Min(speed, limit), v.SpeedCap);

        var (off, rate) = Wander(world, v, f, dt);
        f.Velocity = way * speed + Flat(rate);
        f.Rise = Rise(v, floor + off.Y);
    }

    /// <summary>
    /// The leg ends at <paramref name="at"/>: it hovers there, and in <see cref="FlightMode.Land"/> looks for a spot to land on.
    /// </summary>
    static void Arrive(Vehicle v, FlightState f, Vector3 at)
    {
        v.Route.Arrive();
        (f.Target, f.Station, f.Phase, f.Yaw) = (null, at, FlightPhase.Hover, v.Yaw);
        (f.Landing, f.Spot, f.SpotClock, f.SpotTries) = (f.Mode == FlightMode.Land, null, 0, 0);
    }

    /// <summary>
    /// Staying in the air over its station; to land, it looks for the nearest spot that takes it (again every
    /// <see cref="SpotEvery"/> while it finds none, the player told once), moves over it and starts down. Its pilot in a fight with
    /// nowhere to go lands too.
    /// </summary>
    static void Hover(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, FlightState f, float dt)
    {
        if (Fights(world, v)) f.LandAsked = true;
        if (f.LandAsked && !f.Landing)
            (f.Landing, f.LandAsked, f.Spot, f.SpotClock, f.SpotTries, f.Station) = (true, false, null, 0, 0, v.Position);

        if (f.Landing && f.Spot is null && (f.SpotClock -= dt) <= 0) Look(world, system, physics, v, f);

        var over = f.Station;
        var (off, _) = Wander(world, v, f, dt);
        if (f.Spot is { } spot)
        {
            (over, off) = (spot, Vector3.Zero);
            if (Flat(spot - v.Position).Length() < OverSpot && v.GroundSpeed < OverSpeed)
            {
                (f.Phase, f.Station, f.Down) = (FlightPhase.Descend, spot, 0);
                return;
            }
        }

        // On its way over to a spot it turns its nose there and looks at the ground that way.
        var to = Flat(over - v.Position);
        bool moving = to.Length() > MoveFar;
        if (moving) f.Yaw = MathF.Atan2(to.X, to.Y);

        Hold(v, f, over, off);
        var (floor, _) = Level(world, physics, v, moving ? Vector2.Normalize(to) : Heading(v), ClimbRate(v));
        f.Rise = Rise(v, floor + off.Y);
    }

    /// <summary>
    /// One look for a landing spot round its station, once the ground there is in the physics scene.
    /// </summary>
    static void Look(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, FlightState f)
    {
        float reach = SpotReach * MathF.Min(2, 1 + 0.5f * f.SpotTries);
        float needed = reach + v.Definition.Flight!.RotorRadius + v.Definition.Radius;
        if (!physics.Tiles.Covered(f.Station, needed))
        {
            system.Cover(world, f.Station, needed);
            return;
        }

        f.SpotClock = SpotEvery;
        f.Spot = FlightSpots.Find(world, system, physics, v, f.Station, reach);
        if (f.Spot is null && ++f.SpotTries == SpotTold)
            Tell(world, v, Texts.Tr("{1} finds no place to land and stays in the air.", v.Definition.Name));
    }

    /// <summary>
    /// Coming down over its spot: at its sink rate from high up, slower the lower, at its touch rate over the last stretch. Once a wheel
    /// touches, the pilot lets the lift go (the body then lies as the ground does: held level by the rotor on a slope, only two wheels
    /// ever stood), and when most wheels have stood for <see cref="DownTicks"/>, or any for <see cref="SettleTicks"/>, the rotor stops
    /// lifting and the order has ended.
    /// </summary>
    static void Descend(World world, Vehicle v, FlightState f)
    {
        var flight = v.Definition.Flight!;
        Hold(v, f, f.Station, Vector3.Zero);
        float share = Math.Clamp((f.Above - TouchHeight) / (SinkHeight - TouchHeight), 0, 1);
        f.Rise = -float.Lerp(flight.TouchRate, flight.SinkRate, share);

        int standing = v.Wheels.Count(w => w.Grounded);
        f.Down = standing > 0 ? f.Down + 1 : 0;
        if (standing > 0) (f.Velocity, f.Rise) = (Vector2.Zero, -flight.SinkRate);
        if (f.Down < DownTicks || standing < v.Wheels.Length - 1 && f.Down < SettleTicks) return;

        (f.Phase, f.Landing, f.Spot, f.LandAsked, f.Target) = (FlightPhase.Parked, false, null, false, null);
        if (v.Route.Goal is not null) v.Route.Arrive();
    }

    /// <summary>
    /// Asks for the velocity that brings it over <paramref name="over"/> (moved by <paramref name="off"/>, its wandering) and stops it
    /// there.
    /// </summary>
    static void Hold(Vehicle v, FlightState f, Vector3 over, Vector3 off)
    {
        var to = Flat(over + off - v.Position);
        float far = to.Length();
        float brake = 0.5f * VehiclePhysics.Gravity * MathF.Tan(v.Definition.Flight!.MaxTilt);
        float speed = MathF.Min(MathF.Min(far * HoldGain, HoldSpeed), MathF.Sqrt(2 * brake * far));
        f.Velocity = far > 1e-3f ? to / far * speed : Vector2.Zero;
    }

    /// <summary>
    /// The rise that brings its origin to <paramref name="height"/>: no faster up than it climbs, nor down than its sink rate.
    /// </summary>
    static float Rise(Vehicle v, float height) => Math.Clamp(height - v.Position.Y, -v.Definition.Flight!.SinkRate, ClimbRate(v));

    /// <summary>
    /// How fast it climbs as loaded (units per second; a little at least, so one at its limit still gets over the ground).
    /// </summary>
    static float ClimbRate(Vehicle v) => MathF.Max(LeastClimb, v.Definition.Flight!.Climb(v.Definition.Power.Watts, v.Mass));

    /// <summary>
    /// The height its origin needs over the ground it is over and has ahead along <paramref name="way"/> (<see cref="LookSeconds"/> of
    /// its speed, under the middle and both edges of its rotor's sweep): its cruise height over the ground or the water, its clearance
    /// over what stands there; and the fastest it may go to be clear of each point (its clearance over the ground, half of it over what
    /// stands there) by the time its rotor is over it, climbing at <paramref name="climb"/>.
    /// </summary>
    internal static (float Floor, float Limit) Level(World world, VehiclePhysics physics, Vehicle v, Vector2 way, float climb)
    {
        var flight = v.Definition.Flight!;
        float cruise = flight.CruiseHeight, clearance = flight.Clearance;
        float bottom = FlightSpots.Bottom(v.Definition), radius = flight.RotorRadius;
        float far = 2 * radius + v.GroundSpeed * LookSeconds;
        var at = Flat(v.Position);
        var side = new Vector2(way.Y, -way.X) * radius;
        float floor = float.MinValue, limit = float.MaxValue;
        for (float s = -radius; s <= far; s += LookStep)
        {
            for (int k = -1; k <= 1; k++)
            {
                var p = at + way * s + side * k;
                float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                float need = ground + cruise, least = ground + MathF.Min(cruise, clearance);
                if (physics.Top(p.X, p.Y, v.Position.Y, v.Id.Value) is { } top)
                    (need, least) = (MathF.Max(need, top.Y + clearance), MathF.Max(least, top.Y + clearance / 2));

                floor = MathF.Max(floor, need - bottom);
                float lacking = least - bottom - v.Position.Y;
                if (s > radius && lacking > 0) limit = MathF.Min(limit, MathF.Max(LeastSpeed, (s - radius) * climb / lacking));
            }
        }

        return (floor, limit);
    }

    /// <summary>
    /// How far off its line it wanders now and how fast that moves (README.md "Flight"): two slow waves each way of its own phases,
    /// <see cref="FlightDefinition.Wander"/> at most, less near the ground.
    /// </summary>
    static (Vector3 Off, Vector3 Rate) Wander(World world, Vehicle v, FlightState f, float dt)
    {
        float size = v.Definition.Flight!.Wander * Math.Clamp((f.Above - WanderFrom) / (WanderFull - WanderFrom), 0, 1);
        if (size <= 0) return (Vector3.Zero, Vector3.Zero);

        float t = world.Tick * world.TickSeconds, phase = v.Id.Value * 1.618f;
        var now = Sway(t, phase) * size;
        return (now, (Sway(t + dt, phase) * size - now) / dt);
    }

    /// <summary>
    /// The waves at <paramref name="t"/> seconds, each axis within 1 (the height's within 0.7).
    /// </summary>
    static Vector3 Sway(float t, float phase) => new(
        0.6f * MathF.Sin(MathF.Tau * t / 5.3f + phase) + 0.4f * MathF.Sin(MathF.Tau * t / 8.9f + 2.1f * phase),
        0.7f * (0.6f * MathF.Sin(MathF.Tau * t / 4.1f + 2.9f * phase) + 0.4f * MathF.Sin(MathF.Tau * t / 7.3f + 1.7f * phase)),
        0.6f * MathF.Sin(MathF.Tau * t / 6.1f + 1.3f * phase) + 0.4f * MathF.Sin(MathF.Tau * t / 9.7f + 0.7f * phase));

    /// <summary>
    /// Whether its pilot is in a fight with no order to fly on, past the boarding grace: it lands and the pilot gets out
    /// (<see cref="VehicleExits"/>).
    /// </summary>
    static bool Fights(World world, Vehicle v)
    {
        if (v.Flight!.Landing || v.Definition.DriverSeat is not (>= 0 and var seat)) return false;
        if (world.Tick - v.SeatedAt[seat] < VehicleExits.GraceSeconds / world.TickSeconds) return false;

        return world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { InCombat: true };
    }

    /// <summary>
    /// Tells the player, when its pilot is the player's.
    /// </summary>
    static void Tell(World world, Vehicle v, string text)
    {
        if (world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { IsPlayer: true }) world.Post(text);
    }

    /// <summary>
    /// Its nose's way over the ground.
    /// </summary>
    static Vector2 Heading(Vehicle v) => new(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw));

    /// <summary>
    /// A point's X and Z.
    /// </summary>
    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
