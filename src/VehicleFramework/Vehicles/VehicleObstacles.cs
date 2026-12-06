using System.Numerics;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles in the ragdoll scene: each body that hits characters or has a deck is
/// put there where it is now, moving as it does (<see cref="MovingObstacles"/>), as its solid boxes (the main box, the others, a deck's fence) and
/// its ramp's plate, so a ragdoll it threw lands on it, slides off it or is swept by it, and one thrown on its deck stays inside its fence. The
/// ragdoll of a character it struck passes through it a moment (<see cref="RagdollSystem"/>, <see cref="BodyTag.Passes"/>).
/// </summary>
internal sealed class VehicleObstacles
{
    /// <summary>
    /// The obstacle's boxes of each definition.
    /// </summary>
    readonly Dictionary<VehicleDefinition, MovingObstacles.Part[]> _parts = [];

    /// <summary>
    /// After the step: each vehicle's body and plate put where they are now.
    /// </summary>
    public void Step(World world, IReadOnlyList<Vehicle> vehicles, VehiclePhysics physics)
    {
        if (world.SystemOf<RagdollSystem>() is not { } ragdolls) return;

        foreach (var v in vehicles)
        {
            if (v.Definition.Impacts is null && v.Definition.Deck is null) continue;

            var body = physics.Simulation.Bodies[v.Body];
            var spin = body.Velocity.Angular;
            var linear = body.Velocity.Linear + Vector3.Cross(spin, v.Position - body.Pose.Position);
            ragdolls.Obstacles.Set(v.Id.Carrier, PartsOf(v.Definition), v.Position, v.Rotation, linear, spin);
            Plate(ragdolls.Obstacles, v, body);
            ragdolls.Obstacles.SetUnrest(v.Id.Carrier, UnrestOf(v));
        }
    }

    public static void Remove(World world, VehicleId id)
    {
        if (world.SystemOf<RagdollSystem>() is not { } ragdolls) return;

        ragdolls.Obstacles.Remove(id.Carrier);
    }

    /// <summary>
    /// The ramp's plate where it is drawn now, moving with the body (none without a ramp).
    /// </summary>
    static void Plate(MovingObstacles obstacles, Vehicle v, BepuPhysics.BodyReference body)
    {
        if (VehicleRamps.PlateBox(v) is not { } plate) return;

        var motion = body.Velocity;
        var linear = motion.Linear + Vector3.Cross(motion.Angular, plate.Centre - body.Pose.Position);
        var parts = new[] { new MovingObstacles.Part(Vector3.Zero, plate.Size) };
        obstacles.Set(v.Id.Carrier, parts, plate.Centre, plate.Rotation, linear, motion.Angular, shifting: true);
    }

    /// <summary>
    /// The speed (units per second) over which a vehicle counts as moving to those lying on it.
    /// </summary>
    const float MovingSpeed = 1;

    /// <summary>
    /// How <paramref name="v"/> moves those lying on it now: its jolt, its tilt, its ramp between raised and lowered, and whether it moves at all
    /// (not held, or faster than <see cref="MovingSpeed"/>).
    /// </summary>
    static MovingObstacles.Unrest UnrestOf(Vehicle v)
    {
        float upY = Vector3.Transform(Vector3.UnitY, v.Rotation).Y;
        bool ramp = v.Definition.Ramp is not null && v.RampLowered is > 0 and < 1;
        return new MovingObstacles.Unrest(v.Crash.Last, upY, ramp, !v.Held && v.GroundSpeed > MovingSpeed);
    }

    /// <summary>
    /// The boxes of <paramref name="d"/> the ragdolls meet: its main box, its other boxes (those that carry, <see cref="BodyBox.Carries"/>), its deck's fence and pocket floors (as its physics body
    /// has them). A deck of several levels has people standing inside the main box, so in its place it has what its open deck's navmesh has
    /// (<see cref="VehicleDeckNav"/>): the hull under the lowest level, a floor slab per level, the levels' fences and the stairs' rails. Its stairs
    /// are left out (an obstacle's boxes cannot turn): a body on them falls to the floor below.
    /// </summary>
    MovingObstacles.Part[] PartsOf(VehicleDefinition d)
    {
        if (_parts.TryGetValue(d, out var known)) return known;

        var others = d.Boxes.Where(b => b.Carries).Concat(VehicleDeckNav.Fence(d));
        var boxes = d.Deck is { Levels.Count: > 0 } deck
            ? others.Concat(VehicleDeckNav.Keel(d))
                .Concat(VehicleDeckNav.Floors(d).Where(f => f.Turn is null).Select(f => f.Box))
                .Concat(VehicleDeckNav.LevelFences(deck))
                .Concat(VehicleDeckNav.Rails(deck))
            : others.Prepend(new BodyBox(Vector3.Zero, d.Size)).Concat(VehicleDeckNav.PocketFloors(d));
        return _parts[d] = [.. boxes.Select(b => new MovingObstacles.Part(b.Centre, b.Size))];
    }
}
