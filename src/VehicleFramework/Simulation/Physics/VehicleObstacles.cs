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

    public static void Remove(World world, VehicleId id, int ramps)
    {
        if (world.SystemOf<RagdollSystem>() is not { } ragdolls) return;

        ragdolls.Obstacles.Remove(id.Carrier);
        for (int i = 1; i < ramps; i++) ragdolls.Obstacles.Remove(RampCarrier(id, i));
    }

    /// <summary>
    /// The most ramps a vehicle's obstacles are numbered for.
    /// </summary>
    const int MostRamps = 16;

    /// <summary>
    /// The obstacle of ramp <paramref name="index"/> past the first (the first is the body's shifting part): an obstacle of its own under a
    /// carrier id no vehicle has, since the engine gives an obstacle one shifting part.
    /// </summary>
    static Meitou.Simulation.Carriers.CarrierId RampCarrier(VehicleId id, int index) => new(id.Carrier.Owner, int.MinValue + id.Value * MostRamps + index);

    /// <summary>
    /// The ramps' plates where they are drawn now, moving with the body (none without a ramp).
    /// </summary>
    static void Plate(MovingObstacles obstacles, Vehicle v, BepuPhysics.BodyReference body)
    {
        for (int i = 0; i < v.Ramps.Length && i < MostRamps; i++)
        {
            if (VehicleRamps.PlateBox(v, i) is not { } plate) continue;

            var motion = body.Velocity;
            var linear = motion.Linear + Vector3.Cross(motion.Angular, plate.Centre - body.Pose.Position);
            var parts = new[] { new MovingObstacles.Part(Vector3.Zero, plate.Size) };
            if (i == 0)
            {
                obstacles.Set(v.Id.Carrier, parts, plate.Centre, plate.Rotation, linear, motion.Angular, shifting: true);
                continue;
            }

            var own = RampCarrier(v.Id, i);
            float lowered = v.Ramps[i].Lowered;
            obstacles.Set(own, parts, plate.Centre, plate.Rotation, linear, motion.Angular);
            obstacles.SetUnrest(own, new MovingObstacles.Unrest(v.Crash.Last, Vector3.Transform(Vector3.UnitY, v.Rotation).Y, lowered is > 0 and < 1,
                !v.Held && v.GroundSpeed > MovingSpeed));
        }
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
        bool ramp = false;
        foreach (var r in v.Ramps) ramp |= r.Lowered is > 0 and < 1;
        return new MovingObstacles.Unrest(v.Crash.Last, upY, ramp, !v.Held && v.GroundSpeed > MovingSpeed);
    }

    /// <summary>
    /// The boxes of <paramref name="d"/> the ragdolls meet: its main box, its other boxes (those that carry, <see cref="BodyBox.Carries"/>), its deck's fence, pocket floors and levels (as its physics body
    /// has them, a sloped level in steps).
    /// </summary>
    MovingObstacles.Part[] PartsOf(VehicleDefinition d)
    {
        if (_parts.TryGetValue(d, out var known)) return known;

        var boxes = d.Boxes.Where(b => b.Carries).Prepend(new BodyBox(Vector3.Zero, d.Size)).Concat(VehicleDeckNav.Fence(d)).Concat(VehicleDeckNav.PocketFloors(d))
            .Concat(VehicleDeckNav.LevelSteps(d));
        return _parts[d] = [.. boxes.Select(b => new MovingObstacles.Part(b.Centre, b.Size))];
    }
}
