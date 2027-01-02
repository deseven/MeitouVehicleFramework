using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a vehicle can stand or float, and putting one there: a new one, one recovered, one that got up or was found stuck in a rock.
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// How near the terrain a beaching hull's bottom counts as touching it (units).
    /// </summary>
    const float GroundTouch = 1;
    /// <summary>
    /// Recovers a vehicle that may be (<see cref="Recoverable"/>): set upright, facing its heading, on the nearest level spot round it
    /// (a hull on the nearest water deep enough), still and with its goal dropped; a tilted one's riders stay seated. Nothing happens when
    /// it may not be or no spot is near. With <see cref="RecoverVehicle.At"/> any vehicle is put on the nearest spot round that point
    /// instead, and whoever stands on it is left where they stand. A train is moved as one; without a point the foremost of it that lies is set up, a towed one
    /// at the hitch it hangs on, and those behind it with it.
    /// </summary>
    void Recover(World world, Vehicle v, Vector3? at)
    {
        if (at is not null) v = v.Head;
        else if (!Recoverable(world, v)) return;
        else
        {
            foreach (var one in v.Train)
                if (Recoverable(world, one))
                {
                    v = one;
                    break;
                }

            if (v.Coupling is { } coupling)
            {
                coupling.Astray = true;
                return;
            }
        }

        var d = v.Definition;
        // A hull that touches the ground or lies capsized goes onto the nearest water deep enough for it, upright.
        if (at is null && d.Medium == VehicleMedium.Water) at = v.Position;

        float yaw = VehicleRecovery.Heading(v.Rotation);
        var round = at ?? v.Position;
        if (VehicleRecovery.Spot(world.Walkability, d, round, yaw) is not { } spot || _spots.Origin(world, d, spot) is not { } origin)
        {
            Console.Error.WriteLine($"vehicles  vehicle {v.Id.Value} not recovered near {round}: no level ground or water in reach");
            return;
        }

        if (at is not null) VehicleDecks.LeaveAll(world, v);
        var (put, turn) = VehicleSpots.Put(world, d, origin, yaw);
        Place(v, new PlaceVehicle(v.Id, put, turn) { Tick = world.Tick });
        v.Route.Set(null);
    }

    /// <summary>
    /// Puts a vehicle that turns out to stand inside a rock or a tree (<see cref="VehicleRoom"/>) on the nearest free spot, upright, with whoever
    /// and whatever is on it: once the scene round it is there after it was loaded or put there, and again when the collision changed round one
    /// that stands. One that carries other vehicles stays.
    /// </summary>
    void Unstick(World world, Vehicle v)
    {
        var environment = _environment!;
        if (v.RoomChecked == environment.Generation || v.RoomChecked is not null && v.GroundSpeed > MovingSpeed) return;
        if (v.Destroyed || v.Airborne || v.Carrier is not null || v.Tilt is not null || v.Under != 0 || v.Coupling is { Move: not null }) return;
        if (!_physics!.Tiles.Covered(v.Position, SceneNeeded(v))) return;

        v.RoomChecked = environment.Generation;
        if (!VehicleRoom.Stuck(environment, v.Definition, v.Position, v.Rotation) || _vehicles.Any(o => o.Under == v.Id.Value || o.Carrier?.Vehicle == v.Id)) return;

        float yaw = VehicleRecovery.Heading(v.Rotation);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        Vector3 from = v.Position;
        if (_spots.Free(world, v, yaw, turn) is not { } origin)
        {
            Console.Error.WriteLine($"vehicles  vehicle {v.Id.Value} is stuck in a rock or a tree at {from}, with no free spot near");
            return;
        }

        Couplings.Uncouple(world, v);
        (origin, turn) = VehicleSpots.Put(world, v.Definition, origin, yaw);
        Place(v, new PlaceVehicle(v.Id, origin, turn) { Tick = world.Tick });
        v.RoomChecked = environment.Generation;
        Console.Error.WriteLine($"vehicles  vehicle {v.Id.Value} was stuck in a rock or a tree at {from}: put at {origin}");
    }

    /// <summary>
    /// Stands a balanced vehicle that lies fallen up where it lies, facing its heading, still (taking a seat does it).
    /// </summary>
    internal void Raise(World world, Vehicle v)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, VehicleRecovery.Heading(v.Rotation));
        Place(v, new PlaceVehicle(v.Id, _spots.Origin(world, v.Definition, v.Position) ?? v.Position, turn) { Tick = world.Tick });
    }

    /// <summary>
    /// Sets vehicle <paramref name="v"/>'s body where <paramref name="place"/> puts it, moving as it says (a held body let go first, so it moves;
    /// its anchors back in their places at once; serial phases). Those it tows are put at its hitch there in the next step.
    /// </summary>
    void Place(Vehicle v, PlaceVehicle place)
    {
        if (!float.IsFinite(place.Position.LengthSquared() + place.Velocity.LengthSquared()) || !(place.Rotation.LengthSquared() is > 0 and < float.PositiveInfinity)) return;

        var rotation = Quaternion.Normalize(place.Rotation);
        VehicleAnchors.Stow(v);
        VehicleLoads.LetGo(_physics!, v);
        CouplingJoints.Drop(_physics!, v);
        if (v.Coupling is { } coupling) coupling.Astray = true;
        if (v.Towing?.Coupling is { } behind) behind.Astray = true;
        Hold(v, false);
        var body = _physics!.Simulation.Bodies[v.Body];
        body.Pose = new BepuPhysics.RigidPose(place.Position + Vector3.Transform(v.Definition.CentreOfMass, rotation), rotation);
        body.Velocity = new BepuPhysics.BodyVelocity(place.Velocity, Vector3.Zero);
        body.Awake = true;
        var flat = new Vector2(place.Velocity.X, place.Velocity.Z);
        (v.Position, v.Rotation, v.Speed, v.GroundSpeed, v.StillTicks, v.Velocity) = (place.Position, rotation, 0, flat.Length(), 0, place.Velocity);
        // Put upright, a balanced one that lay fallen stands again (one put down on its side falls as any, with its riders).
        if (!VehicleBalance.Fallen(v.Definition, rotation)) v.Down = false;
        // A walker stands on its feet where it is put (one put down past its fall tilt lies).
        if (v.Definition.Walker is not null) v.Walk = WalkerDynamics.Standing(v.Definition, place.Position, rotation);
        v.Crash.Clear();   // put there: no jolt
        v.RoomChecked = null;
    }

    /// <summary>
    /// Changes the velocity of <paramref name="v"/>'s body by <paramref name="velocity"/> (a held body let go first, with those coupled to it; serial
    /// phases).
    /// </summary>
    void Shove(Vehicle v, Vector3 velocity, Vector3? at = null)
    {
        if (!float.IsFinite(velocity.LengthSquared()) || at is { } hit && !float.IsFinite(hit.LengthSquared())) return;

        foreach (var one in v.Train) Hold(one, false);
        var body = _physics!.Simulation.Bodies[v.Body];
        if (at is { } point && !body.Kinematic) HullInertia.Strike(v, body, velocity * v.Mass, point - body.Pose.Position);
        else body.Velocity.Linear += velocity;
        body.Awake = true;
        v.StillTicks = 0;
    }

    /// <summary>
    /// The turn a tilt test starts from: its heading's (level) when it gives one, else the vehicle's own.
    /// </summary>
    static Quaternion TiltTurn(TiltVehicle tilt, Vehicle v) => tilt.Yaw is { } yaw ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) : v.Rotation;

    /// <summary>
    /// Whether the vehicle may be recovered (its menu's Recover): a ground vehicle tilted past <see cref="VehicleRecovery.GroundTilt"/>
    /// (one with a deck never: what stands on it would be left in the air; a walker only once it is down: on its feet it leans with the
    /// hillside), a water vehicle that touches the ground or is tilted as
    /// far (capsized), an air vehicle
    /// on the ground tilted past <see cref="VehicleRecovery.AirTilt"/>. A wreck never. A hull counts as tilted once it has lain so for
    /// <see cref="HullSea.CapsizeSeconds"/>: rolling on the waves it passes through that tilt.
    /// </summary>
    internal static bool Recoverable(World world, Vehicle v) => !v.Destroyed && v.Definition.Medium switch
    {
        VehicleMedium.Water => Grounded(world, v) || HullSea.Capsized(v, world.TickSeconds),
        VehicleMedium.Air => !v.Airborne && VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.AirTilt),
        _ => v.Definition.Deck is null && (v.Walk is { } walk ? walk.Fallen : VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.GroundTilt)),
    };

    /// <summary>
    /// Whether a water vehicle lies on the ground, standing: any hull's, one that beaches on purpose too. Its menu
    /// then offers Recover.
    /// </summary>
    static bool Stranded(World world, Vehicle v) =>
        v.Definition.Medium == VehicleMedium.Water && v.GroundSpeed <= VehicleExits.ExitSpeed && v.Route.Goal is null && Grounded(world, v);

    /// <summary>
    /// Whether the terrain is within <see cref="GroundTouch"/> of a point of the body box's bottom (its corners, edge middles and middle).
    /// </summary>
    internal static bool Grounded(World world, Vehicle v)
    {
        var d = v.Definition;
        var half = d.Size / 2;
        for (int i = -1; i <= 1; i++)
        {
            for (int k = -1; k <= 1; k++)
            {
                var at = v.Position + Vector3.Transform(new Vector3(i * half.X, -half.Y, k * half.Z), v.Rotation);
                if (world.Walkability.TerrainHeight(at.X, at.Z) >= at.Y - GroundTouch) return true;
            }
        }

        return false;
    }

    /// <summary>
    /// How long a fallen walker lies still before it gets up (seconds), and before it looks for a way to roll again after it found none, and the speed
    /// under which it lies still (units per second).
    /// </summary>
    const float RiseWait = 1.5f, LainSpeed = 3;
    /// <summary>
    /// The turn under which a fallen walker slides rather than tumbles (radians per second): only then the ground holds it with all its friction
    /// (<see cref="VehicleTag.Tumbles"/>). Held so from the start, it caught on the ground and tumbled on, and a fall broke it sooner.
    /// </summary>
    const float SlideSpin = 0.5f;

    /// <summary>
    /// A fallen walker's getting up: whether it could from where it lies (working, on ground it gets up on, with room to roll onto its belly), and
    /// with its driver aboard and lain still a while, the start of it (<see cref="WalkerDynamics.Rise"/>). One that loses its
    /// driver or breaks while at it gives up and lies.
    /// </summary>
    void GetUp(World world, Vehicle v)
    {
        if (v.Walk is not { Fallen: true } walk || v.Definition.Walker is not { } walker) return;

        bool works = walker.RiseSeconds > 0 && !v.Destroyed && !v.Broken && v.Carrier is null;
        if (walk.Rise > 0)
        {
            walk.Rises = works;
            v.StillTicks = 0;
            if (!works || v.Driver.IsNone) walk.Rise = 0;
            return;
        }

        float yaw = VehicleRecovery.Heading(v.Rotation), before = walk.Lain;
        bool Level(Vector3 at) => VehicleRecovery.Level(world.Walkability, v.Definition, at, yaw, GroundAt(at.X, at.Z, 0));
        walk.Lain = v.Velocity.LengthSquared() < LainSpeed * LainSpeed ? before + world.TickSeconds : 0;
        // Until it has lain still a while it is taken to: its riders stay in as it slides and tumbles. Whether it has room is only looked for now and then.
        bool looks = (int)(walk.Lain / RiseWait) > (int)(before / RiseWait);
        walk.Rises = works && (walk.Lain < RiseWait || Level(v.Position) && (looks || walk.Rises));
        if (!looks || !walk.Rises) return;

        walk.Rises = WalkerDynamics.Rise(v, _physics!, new VehicleDynamics.Surfaces(_ground, world.Walkability), Level, starts: !v.Driver.IsNone);
        if (walk.Rise > 0) Hold(v, false);
    }
}
