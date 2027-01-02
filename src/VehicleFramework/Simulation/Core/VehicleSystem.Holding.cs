using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// When a body is held still and when it is let go: parked, waiting for the ground under it, its deck open as a building, run into.
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// The squared speed (units squared per second squared) over which a destroyed hull still counts as moving.
    /// </summary>
    const float SinkingSpeedSquared = 4;
    /// <summary>
    /// The speed (units per second) over which a vehicle is not still, and over which a hold change is traced.
    /// </summary>
    const float MovingSpeed = 1, TraceHoldSpeed = 5;

    /// <summary>
    /// Holds the bodies of <paramref name="head"/>'s train for the coming step or lets them go, all as one: held once every one of them is parked, or one of
    /// them has to be. In a train of a held and a free one the joint would pull at a wall.
    /// </summary>
    void HoldOrFree(World world, Vehicle head)
    {
        _holdReasons.Clear();
        foreach (var v in head.Train) _holdReasons.Add(ReasonsOf(world, v));

        bool hold = false, parks = true, still = true, uncovered = false, kept = false;
        foreach (var one in _holdReasons)
            (hold, parks, still, uncovered, kept) = (hold | one.Held, parks & one.Parks, still & one.Parked, uncovered | one.Uncovered, kept | one.Moved | one.Open | one.Away);
        hold |= parks;
        // Held only for ground not ready while it drives: a pause, its motion kept for when the ground is there.
        bool pause = hold && !head.Held && uncovered && !kept && !still && head.GroundSpeed > VehicleExits.ExitSpeed;

        int i = 0;
        foreach (var v in head.Train)
        {
            var why = _holdReasons[i++];
            if (RouteTrace.On && hold != v.Held && (v.Route.Goal is not null || v.GroundSpeed > TraceHoldSpeed || v.Destroyed))
            {
                RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"hold {v.Definition.Id}#{v.Id.Value} {(hold ? "held" : "let go")} at tick {world.Tick} at=({v.Position.X:0},{v.Position.Z:0}) speed={v.Speed:0} why: moved={why.Moved} tiles-not-ready={why.Uncovered} parked={why.Parked} ramp-open={why.Open} driver-asleep={why.Away} collision-generation={_environment!.Generation}"));
            }

            if (v.Paused && world.Tick - v.KeptAt > KeepTicks) v.Kept = null;
            Hold(v, hold, pause, world.Tick);
        }
    }

    /// <summary>
    /// How a vehicle stands: put where it is by a test, its carrier or its way to a hitch (<paramref name="Moved"/>), its ground not built, parked, its deck
    /// open, its driver away; and whether it has to be held for one of these, or may be as it is parked.
    /// </summary>
    readonly record struct HoldReasons(bool Moved, bool Uncovered, bool Parked, bool Open, bool Away, bool Held, bool Parks);

    readonly List<HoldReasons> _holdReasons = [];

    /// <summary>
    /// Counts how long <paramref name="v"/> has stood still and finds what has its body held: put somewhere, its ground isn't built, its deck is a building
    /// while its ramp is down, its driver is out of the world's step. A push is the body's own for a while (<see cref="Loose"/>), and nothing holds a hull
    /// the waves move.
    /// </summary>
    HoldReasons ReasonsOf(World world, Vehicle v)
    {
        bool bobbing = Bobbing(v);
        v.StillTicks = Going(v) || Kneeling(v) || Riding(v) || bobbing || MathF.Abs(v.Speed) > MovingSpeed ? 0 : v.StillTicks + 1;
        bool open = v.DeckOpen;   // a building while its ramp is down: it does not drift off its navmesh
        bool parked = v.StillTicks > ParkTicks && UnderParked(v);
        if (v.Tilt is { Done: true }) v.Tilt = null;
        bool moved = v.Tilt is not null || v.Carrier is not null || v.Coupling is { Move: not null };
        bool uncovered = !High(world, v) && !_physics!.Tiles.Covered(v.Position, SceneNeeded(v)), away = DriverAway(world, v);
        bool held = moved || uncovered || Stowing(world, v);
        // A blast's push is the body's own for a while: a parked one, a deck open as a building.
        // So is a wreck's hull until it lies on the bed: afloat with its ramp down it would hang there as a building.
        bool free = world.Tick >= v.ThrownUntil && !Sinking(world, v);
        return new HoldReasons(moved, uncovered, parked, open, away, held || free && (open || away) && !bobbing && !Riding(v), free && parked);
    }

    /// <summary>
    /// How long a vehicle held in mid drive keeps its motion (ticks).
    /// </summary>
    const int KeepTicks = 90;

    /// <summary>
    /// Whether <paramref name="v"/> is on its way or about to be: so is a walker that has not set its feet down yet, or is asked to kick. One that waits
    /// for steam isn't: its brakes alone would let it creep downhill.
    /// </summary>
    static bool Going(Vehicle v) =>
        v.Route.Goal is not null && !v.Driver.IsNone && !v.Awaits || v.Airborne || v.Walk is { Settled: false } or { StrikeAsk: not null };

    /// <summary>
    /// Whether a kneeling ramp is on the move, which keeps the body free: held, it would not sink or rise on its springs.
    /// </summary>
    static bool Kneeling(Vehicle v)
    {
        for (int i = 0; i < v.Ramps.Length && i < v.Definition.Ramps.Count; i++)
            if (v.Definition.Ramps[i] is { Kneel: > 0 } && v.Ramps[i].Lowered is > 0 and < 1) return true;

        return false;
    }

    /// <summary>
    /// Whether the water still moves hull <paramref name="v"/>. One riding waves is never held (they move it standing), and one afloat only lying still on
    /// the still water, settled to its draft and level (<see cref="HullDynamics.Still"/>): held as soon as it stood still, one in a trough stayed there
    /// and one shoved across froze sliding.
    /// </summary>
    bool Bobbing(Vehicle v) => v.Definition.Medium == VehicleMedium.Water && !v.Destroyed && !v.Held
        && (v.GroundSpeed > MovingSpeed || !HullDynamics.Still(v, _physics!.Simulation.Bodies[v.Body].Velocity) || HullDynamics.Turning(v));

    /// <summary>
    /// Whether <paramref name="v"/> is in the air, clear enough of the bare ground to go on without the scene under it. One flying well over it is not
    /// stopped for a scene not built yet: frozen in the air it was run into by the ones behind it and let go without its speed (its pilot slows for
    /// ground not ready instead, <see cref="FlightPilot"/>). Nor one that falls (shot down, blown up, thrown by a blast): with no character near, the
    /// scene under it is not built, and it hung in the air until somebody came.
    /// </summary>
    static bool High(World world, Vehicle v)
    {
        float over = v.Position.Y - v.Definition.Size.Y / 2 - MathF.Max(world.Walkability.TerrainHeight(v.Position.X, v.Position.Z), WorldWater.Height);
        return v.Flight is { Flown: true } && v.Definition.Flight is { } wings && over + v.Definition.Size.Y / 2 + FlightSpots.Bottom(v.Definition) > wings.Clearance
            || over > FallClear && (v.Flight is { Phase: FlightPhase.Falling or FlightPhase.Emergency } || world.Tick < v.ThrownUntil);
    }

    /// <summary>
    /// Whether <paramref name="v"/> is a destroyed hull still going down: not on the bed yet, or still moving there.
    /// </summary>
    static bool Sinking(World world, Vehicle v) =>
        v.Destroyed && v.Definition.Medium == VehicleMedium.Water && (!Grounded(world, v) || v.Velocity.LengthSquared() > SinkingSpeedSquared);

    /// <summary>
    /// Whether hull <paramref name="v"/> takes any of the waves now (<see cref="HullSea"/>).
    /// </summary>
    static bool Riding(Vehicle v) => v.Definition.Medium == VehicleMedium.Water && !v.Destroyed && v.SeaShare > 0;

    /// <summary>
    /// Whether what <paramref name="v"/> stands on stays put: the ground, or another vehicle that is parked (one standing on a vehicle that
    /// drives off is let go).
    /// </summary>
    bool UnderParked(Vehicle v) => v.Under == 0 || Find(new VehicleId(v.Under)) is not { } under || under.Held;

    /// <summary>
    /// Whether the driver is out of the world's step (its zone asleep): the vehicle waits for it.
    /// </summary>
    static bool DriverAway(World world, Vehicle v) =>
        !v.Driver.IsNone && world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Next[slot].Dormant;

    /// <summary>
    /// The ticks a vehicle whose cargo was just stowed waits at most for the host's collision without it.
    /// </summary>
    const int StowTicks = 120;

    /// <summary>
    /// Whether <paramref name="v"/> still waits for the static scene to lose the buildings it just stowed: they stood in the world on its deck,
    /// inside its body's box, and the scene has them until the host's collision is made again (then the tiles are not covered, and that holds
    /// it). Let go before, its body was pushed out of them at the solver's full speed, and kept that push through the wait for the tiles.
    /// </summary>
    bool Stowing(World world, Vehicle v)
    {
        if (v.StowedAt < 0) return false;
        if (_environment!.Generation == v.StowedGeneration && world.Tick - v.StowedAt < StowTicks) return true;

        v.StowedAt = -1;
        return false;
    }

    /// <summary>
    /// How far over the bare ground a falling body's underside must be for it to fall on without its scene (units): there it stops, on the terrain as near as the eye tells.
    /// </summary>
    const float FallClear = 10;

    /// <summary>
    /// How long a push's motion is a body's own (seconds).
    /// </summary>
    const float ThrownSeconds = 10;

    void Hold(Vehicle v, bool held, bool pause = false, long tick = 0)
    {
        if (held == v.Held) return;

        var body = _physics!.Simulation.Bodies[v.Body];
        if (held)
        {
            CouplingJoints.Drop(_physics, v);
            (v.Kept, v.KeptAt) = (pause ? body.Velocity : null, tick);
            body.Velocity = default;
            body.BecomeKinematic();
            // A fallen walker's legs wait as their state, without bodies; its step makes them again.
            if (v.Limbs is { } limbs)
            {
                limbs.Remove(_physics);
                v.Limbs = null;
                if (!pause && v.Walk is { } walk)
                    for (int i = 0; i < walk.Legs.Length; i++) (walk.Legs[i].UpperMotion, walk.Legs[i].LowerMotion) = (default, default);
            }
        }
        else
        {
            body.SetLocalInertia(VehiclePhysics.InertiaOf(v.Definition, v.Mass));
            v.BodyMass = v.Mass;
            if (v.Kept is { } kept) body.Velocity = kept;
            else if (v.Walk is { Fallen: false, Toppling: false } walk) WalkerDynamics.Rest(walk);

            v.Kept = null;
        }

        v.Held = held;
    }

    /// <summary>
    /// Frees <paramref name="pushed"/>'s body for a push (a blast's, a leg's, a crash's), with those coupled to it: off its carrier's deck, no longer held, and
    /// not held again as parked or as a building, nor stopped as a broken one, for <see cref="ThrownSeconds"/>.
    /// </summary>
    internal void Loose(World world, Vehicle pushed)
    {
        foreach (var v in pushed.Train)
        {
            VehicleLoads.LetGo(_physics!, v);
            Hold(v, false);
            v.StillTicks = 0;
            v.ThrownUntil = world.Tick + (long)(ThrownSeconds / world.TickSeconds);
        }
    }

    /// <summary>
    /// Lets go the held vehicles <paramref name="v"/> is about to crash into, going as <paramref name="motion"/> has it, and those these are pushed
    /// into at once, so that they give way and take their share: a held body is a wall to the physics, and once a contact shows, the other has
    /// stopped dead at it. A touch too soft for a crash leaves them held, so that a parked one stays put in a jostling convoy. Cargo on a
    /// closed deck stays with its carrier.
    /// </summary>
    void Ram(World world, Vehicle v, in BepuPhysics.BodyVelocity motion)
    {
        float ahead = RamTicks * world.TickSeconds, reach = Extent(v), speed = motion.Linear.Length() + reach * motion.Angular.Length();
        float mine = VehicleCrashes.LeastSpeed(v.Definition, world.TickSeconds);
        foreach (var other in _vehicles)
        {
            if (!other.Held || other.Paused || other.Carrier is not null || other.Tilt is not null || other.Under == v.Id.Value || other.Train.Moving) continue;

            float least = MathF.Min(mine, VehicleCrashes.LeastSpeed(other.Definition, world.TickSeconds)), near = reach + Extent(other) + speed * ahead;
            if (speed < least || Vector3.DistanceSquared(v.Position, other.Position) > near * near) continue;
            if (MathF.Max(_physics!.Closing(v, motion, other, ahead), WalkerLegs.Closing(other, v, motion, ahead, _physics)) < least) continue;
            if (!_physics.Tiles.Covered(other.Position, SceneNeeded(other))) continue;

            Loose(world, other);
            foreach (var one in other.Train) one.Crash.Stood(one.Rotation);
            Ram(world, other, new BepuPhysics.BodyVelocity(motion.Linear));
        }

        static float Extent(Vehicle v)
        {
            float most = v.Definition.Size.Length() / 2;
            foreach (var box in v.Definition.Boxes) most = MathF.Max(most, box.Centre.Length() + box.Size.Length() / 2);
            return v.Definition.Walker is { } walker ? MathF.Max(most, WalkerLegs.Reach(v, walker)) : most;
        }
    }

    /// <summary>
    /// How many ticks before it is run into a held vehicle is let go: the one under way, and one for a contact made ahead of the touch.
    /// </summary>
    const int RamTicks = 2;
}
