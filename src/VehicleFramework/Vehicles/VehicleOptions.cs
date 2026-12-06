using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's choice in an option slot changed: it takes its definition with the new choice
/// (<see cref="VehicleDefinition.With(string, string)"/>), its body the new shape and mass and its wheels the new travel, and stands as much
/// higher as bigger or lower wheels have it. Serial phases.
/// </summary>
internal static class VehicleOptions
{
    /// <summary>
    /// Makes <paramref name="choice"/> in <paramref name="slot"/> of <paramref name="v"/>; nothing for a slot or choice its definition does not
    /// have, or one already made.
    /// </summary>
    public static void Fit(VehiclePhysics physics, Vehicle v, string slot, string choice)
    {
        if (v.Definition.Bare.Options.FirstOrDefault(o => o.Id == slot) is not { } known || known.Choices.All(c => c.Id != choice)) return;
        if (v.Definition.Chosen.TryGetValue(slot, out var made) && made == choice) return;

        Refit(physics, v, v.Definition.With(slot, choice));
    }

    /// <summary>
    /// Gives <paramref name="v"/> the definition <paramref name="next"/> (another choice or attachment): its body's shape, mass and
    /// centre of mass, its wheels, and its stance. One that no longer balances is no longer down as a balanced one is: it lies
    /// overturned as any other.
    /// </summary>
    internal static void Refit(VehiclePhysics physics, Vehicle v, VehicleDefinition next)
    {
        float stood = Stance(v.Definition);
        bool grounded = v.Wheels.Any(w => w.Grounded);
        v.Redefine(next);
        physics.Reshape(v.Body, next, v.Position);
        if (next.Balance is null) v.Down = false;
        if (grounded && v.Carrier is null) Raise(physics, v, Stance(next) - stood);
        Settle(physics, v);
    }

    /// <summary>
    /// How high a definition's origin stands over level ground at rest (units): its wheels' radius and rest drop under their mounts, the
    /// lowest wheel's.
    /// </summary>
    internal static float Stance(VehicleDefinition d) =>
        d.Wheels.Count == 0 ? 0 : d.Wheels.Max(w => w.Radius + w.Travel * (1 - w.Rest) - w.Mount.Y);

    /// <summary>
    /// Lifts the body by <paramref name="rise"/> along its own up when its new wheels reach further down (bigger ones, a lift): left where it
    /// stood, they started inside the ground and their bump stops threw the vehicle. One that now stands lower drops onto its springs by itself.
    /// </summary>
    static void Raise(VehiclePhysics physics, Vehicle v, float rise)
    {
        if (!(rise > 0)) return;

        var up = Vector3.Transform(Vector3.UnitY, v.Rotation) * rise;
        v.Position += up;
        physics.Simulation.Bodies[v.Body].Pose.Position += up;
    }

    /// <summary>
    /// After a new definition: the body's mass and inertia its (a held body, kinematic, takes them when it is let go), each wheel's compression
    /// within its travel, and its still count restarted, so a parked vehicle is let go for <see cref="VehicleSystem.ParkTicks"/> and settles
    /// on its new suspension and mass before it parks again.
    /// </summary>
    static void Settle(VehiclePhysics physics, Vehicle v)
    {
        if (!v.Held)
        {
            physics.Simulation.Bodies[v.Body].SetLocalInertia(VehiclePhysics.InertiaOf(v.Definition, v.Mass));
            v.BodyMass = v.Mass;
        }
        for (int w = 0; w < v.Wheels.Length; w++)
            v.Wheels[w].Compression = MathF.Min(v.Wheels[w].Compression, v.Definition.Wheels[w].Travel);
        v.StillTicks = 0;
    }
}
