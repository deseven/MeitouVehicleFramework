namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's choice in an option slot changed (README.md "Options"): it takes its definition with the new choice
/// (<see cref="VehicleDefinition.With(string, string)"/>), its body the new mass and its wheels the new travel. Serial phases.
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

        v.Redefine(v.Definition.With(slot, choice));
        Settle(physics, v);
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
