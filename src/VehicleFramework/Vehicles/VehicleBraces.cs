using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's braces (<see cref="BracesDefinition"/>): ordered down, its legs come down to the ground (<see cref="Planting"/>) and then stand it
/// upright where it is (<see cref="Level"/>), its body held and put along the way there each tick; drawn in, it goes back to how its wheels stood.
/// It drives only with them drawn in, and they move only while its ramps are up. Serial phases.
/// </summary>
internal static class VehicleBraces
{
    /// <summary>
    /// The share of their time the legs take to come down to the ground, before the vehicle is raised.
    /// </summary>
    const float Planting = 0.3f;
    /// <summary>
    /// The steps between as it leans and upright that are tried when the legs do not reach far enough for upright.
    /// </summary>
    const int LevelSteps = 20;
    /// <summary>
    /// How many points of the body's underside each way are kept out of the ground.
    /// </summary>
    const int UnderPoints = 5;
    /// <summary>
    /// How far down the ground under a doorway's steps is looked for, in the braces' reaches (it may fall away under them), and in what steps (units).
    /// </summary>
    const float StepsReach = 3, StepsStep = 1;

    /// <summary>
    /// Whether they are drawn in and staying in: the vehicle may drive (one without braces always).
    /// </summary>
    public static bool Up(Vehicle v) => v.Braces is { Down: false, Share: <= 0 };

    /// <summary>
    /// Whether they stand on the ground and hold the vehicle.
    /// </summary>
    public static bool Set(Vehicle v) => v.Braces is { Down: true, Share: >= 1 };

    /// <summary>
    /// Whether they are on their way down or in.
    /// </summary>
    public static bool Moving(Vehicle v) => !Up(v) && !Set(v);

    /// <summary>
    /// How the vehicle stands on its wheels: where it is, or while it is braced where it will be let down again.
    /// </summary>
    public static (Vector3 Position, Quaternion Rotation) OnWheels(Vehicle v) => Up(v) ? (v.Position, v.Rotation) : v.Braces.From;

    /// <summary>
    /// The driver's order: the braces go down or in when the rules let them; the player is told why when they do not.
    /// </summary>
    public static void Order(World world, VehiclePhysics physics, Vehicle v, bool down)
    {
        if (v.Definition.Braces is null || v.Braces.Down == down) return;

        if (Refusal(v) is { } refused)
        {
            world.Post(refused);
            return;
        }

        v.Route.Set(null);
        if (!down) Retract(v);
        else if (!Extend(v, Ground)) world.Post(Texts.Tr("The braces do not reach the ground here."));

        float? Ground(float x, float z) => physics.Top(x, z, v.Position.Y, v.Id.Value)?.Y;
    }

    /// <summary>
    /// Why the braces can't be moved now (null: they can). The order and the menu both go by it.
    /// </summary>
    public static string? Refusal(Vehicle v) =>
        !VehicleRamps.Up(v) ? Texts.Tr("The braces can only be moved with the ramp raised.")
        : Up(v) && VehicleExits.Moving(v) ? Texts.Tr("The braces can only be extended when the vehicle stands still.")
        : null;

    /// <summary>
    /// Starts the braces down onto <paramref name="ground"/> (the height at a world x, z); false, and nothing moved, where they can't raise the
    /// vehicle at all. It is raised to <paramref name="stance"/>, or as it stands (<see cref="Level"/>).
    /// </summary>
    public static bool Extend(Vehicle v, Func<float, float, float?> ground, (Vector3 Position, Quaternion Rotation)? stance = null)
    {
        var state = v.Braces;
        if (v.Definition.Braces is not { } braces || v.Destroyed || v.Carrier is not null) return false;

        // On their way in: down again onto where they stood.
        if (!Up(v))
        {
            state.Down = true;
            return true;
        }

        if ((stance ?? Level(v.Definition, v.Position, v.Rotation, ground)) is not { } to) return false;

        (state.From, state.To, state.Down) = ((v.Position, v.Rotation), to, true);
        state.Pressed = [.. v.Wheels.Select(w => w.Compression)];
        state.Steps = Steps(v.Definition, to, ground);
        state.Feet = [.. braces.Legs.Select(leg => Foot(leg, to, ground) ?? default)];
        return true;
    }

    /// <summary>
    /// Starts the braces in, where the ramps are up.
    /// </summary>
    public static void Retract(Vehicle v)
    {
        if (VehicleRamps.Up(v)) v.Braces.Down = false;
    }

    /// <summary>
    /// One tick of the braces' way down or in. One sent somewhere draws them in; a wreck and a vehicle on another's deck have them no more.
    /// </summary>
    public static void Move(Vehicle v, float dt)
    {
        var state = v.Braces;
        if (Up(v)) return;

        if (v.Definition.Braces is not { } braces || v.Destroyed || v.Carrier is not null || state.Feet.Length != braces.Legs.Count)
        {
            (state.Down, state.Share) = (false, 0);
            return;
        }

        if (state.Down && !v.Driver.IsNone && (v.Route.Goal is not null || v.Route.Final is not null)) Retract(v);
        state.Share = Math.Clamp(state.Share + (state.Down ? dt : -dt) / braces.Seconds, 0, 1);
    }

    /// <summary>
    /// After the step, before the vehicle is read back: its held body put where the braces have it now, its wheels hanging as far as they are off
    /// the ground.
    /// </summary>
    public static void Put(VehiclePhysics physics, Vehicle v)
    {
        var state = v.Braces;
        if (Up(v)) return;

        var (position, rotation) = Between(state.From, state.To, Raised(state.Share));
        physics.Simulation.Bodies[v.Body].Pose = new RigidPose(position + Vector3.Transform(v.Definition.CentreOfMass, rotation), rotation);
        for (int i = 0; i < v.Wheels.Length && i < state.Pressed.Length; i++)
        {
            var mount = v.Definition.Wheels[i].Mount;
            float lift = (position + Vector3.Transform(mount, rotation)).Y - (state.From.Position + Vector3.Transform(mount, state.From.Rotation)).Y;
            v.Wheels[i].Compression = MathF.Max(0, state.Pressed[i] - lift);
        }
    }

    /// <summary>
    /// How far the vehicle is raised (0 on its wheels, 1 on its braces) with the braces <paramref name="share"/> on their way: gently at both ends.
    /// </summary>
    static float Raised(float share)
    {
        float t = Math.Clamp((share - Planting) / (1 - Planting), 0, 1);
        return t * t * (3 - 2 * t);
    }

    static (Vector3 Position, Quaternion Rotation) Between((Vector3 Position, Quaternion Rotation) from, (Vector3 Position, Quaternion Rotation) to, float share) =>
        (Vector3.Lerp(from.Position, to.Position, share), Quaternion.Normalize(Quaternion.Slerp(from.Rotation, to.Rotation, share)));

    /// <summary>
    /// Where leg <paramref name="index"/> is mounted and where its foot is, <paramref name="share"/> on its way, with the vehicle at
    /// <paramref name="position"/> turned <paramref name="rotation"/>: drawn in, straight down its side; standing, to where it stands on the ground.
    /// </summary>
    public static (Vector3 Mount, Vector3 Foot) Leg(BracesDefinition braces, int index, Vector3 foot, float share, Vector3 position, Quaternion rotation)
    {
        var mount = position + Vector3.Transform(braces.Legs[index].Mount, rotation);
        var drawn = mount - Vector3.Transform(Vector3.UnitY, rotation) * braces.DrawnIn;
        return (mount, Vector3.Lerp(drawn, foot, Math.Clamp(share / Planting, 0, 1)));
    }

    /// <summary>
    /// How a foot <paramref name="share"/> on its way is turned: with the body drawn in, flat on the ground.
    /// </summary>
    public static Quaternion Sole(float share, Quaternion rotation) =>
        Quaternion.Normalize(Quaternion.Slerp(rotation, Upright(rotation), Math.Clamp(share / Planting, 0, 1)));

    /// <summary>
    /// How <paramref name="d"/> stands on its braces when it stands at <paramref name="position"/> turned <paramref name="rotation"/> on its wheels:
    /// upright over the same spot, facing the same way, and as high as its highest wheel and what lies highest under its body need (so that the
    /// low side is raised); where a leg does not reach the ground then, only as far upright as they all do. Null without braces, where they reach
    /// nowhere, or where the ground is not known. <paramref name="yaw"/>: the way it is turned to face instead.
    /// </summary>
    public static (Vector3 Position, Quaternion Rotation)? Level(VehicleDefinition d, Vector3 position, Quaternion rotation, Func<float, float, float?> ground,
        float? yaw = null)
    {
        if (d.Braces is not { } braces) return null;

        var upright = yaw is { } facing ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing) : Upright(rotation);
        for (int i = LevelSteps; i > 0; i--)
        {
            var turn = Quaternion.Normalize(Quaternion.Slerp(rotation, upright, i / (float)LevelSteps));
            if (Rests(d, position, turn, ground) is not { } y) return null;

            var pose = (position with { Y = y }, turn);
            if (Reach(braces, pose, ground)) return pose;
        }

        return null;
    }

    /// <summary>
    /// Whether all legs reach the ground with the vehicle at <paramref name="pose"/>.
    /// </summary>
    public static bool Reach(BracesDefinition braces, (Vector3 Position, Quaternion Rotation) pose, Func<float, float, float?> ground) =>
        braces.Legs.All(leg => Foot(leg, pose, ground) is { } foot && Vector3.Distance(foot, Mount(leg, pose)) <= braces.Reach);

    /// <summary>
    /// <paramref name="rotation"/>'s heading, standing straight up.
    /// </summary>
    static Quaternion Upright(Quaternion rotation)
    {
        var ahead = Vector3.Transform(Vector3.UnitZ, rotation);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(ahead.X, ahead.Z));
    }

    static Vector3 Mount(BraceLeg leg, (Vector3 Position, Quaternion Rotation) pose) => pose.Position + Vector3.Transform(leg.Mount, pose.Rotation);

    /// <summary>
    /// Where <paramref name="leg"/> stands on the ground, straight under its mount (null: the ground there is not known).
    /// </summary>
    static Vector3? Foot(BraceLeg leg, (Vector3 Position, Quaternion Rotation) pose, Func<float, float, float?> ground)
    {
        var mount = Mount(leg, pose);
        return ground(mount.X, mount.Z) is { } y ? mount with { Y = y } : null;
    }

    /// <summary>
    /// How much farther down than on level ground (<see cref="DeckDoor.Drop"/>) the steps out of the doorways of <paramref name="d"/> go to meet the
    /// ground with it raised to <paramref name="pose"/>: the most of any of them.
    /// </summary>
    static float Steps(VehicleDefinition d, (Vector3 Position, Quaternion Rotation) pose, Func<float, float, float?> ground)
    {
        float farther = 0;
        foreach (var door in d.Deck?.Doors ?? [])
        {
            var outward = door.Outward(d.Deck!);
            float floor = VehicleDeckNav.DoorFloor(d.Deck!, door), drop = 0;
            for (; drop < door.Drop + d.Braces!.Reach * StepsReach; drop += StepsStep)
            {
                float run = drop / MathF.Tan(DeckDoor.StepSlope);
                var at = pose.Position + Vector3.Transform(new Vector3(door.At.X + outward.X * run, floor - drop, door.At.Y + outward.Y * run), pose.Rotation);
                if (ground(at.X, at.Z) >= at.Y) break;
            }

            farther = MathF.Max(farther, drop - door.Drop);
        }

        return farther;
    }

    /// <summary>
    /// The height at which the vehicle turned <paramref name="turn"/> over <paramref name="over"/> has none of its wheels, at rest on their springs,
    /// nor its body's underside in the ground.
    /// </summary>
    static float? Rests(VehicleDefinition d, Vector3 over, Quaternion turn, Func<float, float, float?> ground)
    {
        float highest = float.MinValue;
        bool Raise(Vector3 local)
        {
            var off = Vector3.Transform(local, turn);
            if (ground(over.X + off.X, over.Z + off.Z) is not { } y) return false;

            highest = MathF.Max(highest, y - off.Y);
            return true;
        }

        foreach (var w in d.Wheels)
            if (!Raise(w.Mount - new Vector3(0, w.Travel * (1 - w.Rest) + w.Radius, 0))) return null;

        var half = d.Size / 2;
        for (int i = 0; i < UnderPoints; i++)
        {
            for (int k = 0; k < UnderPoints; k++)
            {
                var share = new Vector2(i, k) * 2 / (UnderPoints - 1) - Vector2.One;
                if (!Raise(new Vector3(half.X * share.X, -half.Y, half.Z * share.Y))) return null;
            }
        }

        return highest;
    }
}

/// <summary>
/// A vehicle's braces as they stand (<see cref="VehicleBraces"/>).
/// </summary>
internal sealed class BraceState
{
    /// <summary>
    /// Whether they are going down (or are down) rather than in, and how far they are on their way (0 drawn in, 1 standing).
    /// </summary>
    public bool Down;
    public float Share;
    /// <summary>
    /// How the vehicle stood on its wheels, and how it stands on its braces.
    /// </summary>
    public (Vector3 Position, Quaternion Rotation) From = (default, Quaternion.Identity), To = (default, Quaternion.Identity);
    /// <summary>
    /// Where each leg stands on the ground (world), and how far each wheel's spring was pressed when it stood on them.
    /// </summary>
    public Vector3[] Feet = [];
    public float[] Pressed = [];

    /// <summary>
    /// How much farther down than on level ground the steps out of its deck's doorways reach while it stands on them (units).
    /// </summary>
    public float Steps;

    const int PoseNumbers = 7, HeadNumbers = 3 + 2 * PoseNumbers;

    /// <summary>
    /// It as numbers for a save (null while they are drawn in): down, how far, the steps, the two poses, the feet, the wheels.
    /// </summary>
    public float[]? Write()
    {
        if (!Down && Share <= 0) return null;

        static float[] Pose((Vector3 Position, Quaternion Rotation) p) =>
            [p.Position.X, p.Position.Y, p.Position.Z, p.Rotation.X, p.Rotation.Y, p.Rotation.Z, p.Rotation.W];
        return [Down ? 1 : 0, Share, Steps, .. Pose(From), .. Pose(To), .. Feet.SelectMany(f => new[] { f.X, f.Y, f.Z }), .. Pressed];
    }

    /// <summary>
    /// It out of a save's numbers (<see cref="Write"/>) for <paramref name="legs"/> legs and <paramref name="wheels"/> wheels: drawn in when they are
    /// absent or another vehicle's.
    /// </summary>
    public static BraceState Read(float[]? saved, int legs, int wheels)
    {
        if (saved is null || legs == 0 || saved.Length != HeadNumbers + legs * 3 + wheels || !saved.All(float.IsFinite)) return new BraceState();

        (Vector3, Quaternion) Pose(int at) => (new Vector3(saved.AsSpan(at)), Quaternion.Normalize(new Quaternion(saved[at + 3], saved[at + 4], saved[at + 5], saved[at + 6])));
        return new BraceState
        {
            Down = saved[0] > 0,
            Share = Math.Clamp(saved[1], 0, 1),
            Steps = MathF.Max(0, saved[2]),
            From = Pose(3),
            To = Pose(3 + PoseNumbers),
            Feet = [.. Enumerable.Range(0, legs).Select(i => new Vector3(saved.AsSpan(HeadNumbers + i * 3)))],
            Pressed = saved[(HeadNumbers + legs * 3)..],
        };
    }
}
