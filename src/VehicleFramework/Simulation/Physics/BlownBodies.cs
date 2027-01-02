using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Bodies the solver broke: a pose or a motion no vehicle has. Each is put back where its vehicle was, standing still, before anything reads it.
/// </summary>
static class BlownBodies
{
    /// <summary>
    /// The speed (units a second, 1 km/s) and spin (radians a second) past which a body counts as broken by the solver (<see cref="Blown"/>).
    /// </summary>
    const float BlownSpeed = 10000, BlownSpin = 200;

    /// <summary>
    /// Whether the solver left a body with a pose or a velocity that is no number, or a speed or spin no vehicle comes near (three vehicles
    /// squeezed together flew off at millions of units a second): its speed then reached for every ground tile of the world and the tick
    /// never ended (a car crawling over rocks hung the game).
    /// </summary>
    static bool Blown(BodyReference body) =>
        !float.IsFinite(body.Pose.Position.LengthSquared()) || !float.IsFinite(body.Pose.Orientation.LengthSquared())
        || !(body.Velocity.Linear.LengthSquared() < BlownSpeed * BlownSpeed) || !(body.Velocity.Angular.LengthSquared() < BlownSpin * BlownSpin);

    /// <summary>
    /// Puts <paramref name="v"/> back if its body or a fallen walker's leg broke (<see cref="Blown"/>), the legs to be locked anew as they last lay.
    /// Round every physics step and not once a tick: Bepu's tree overflows the stack on a body that is no number, which ends the game without a word
    /// in its log.
    /// </summary>
    internal static void Mend(VehiclePhysics physics, Vehicle v)
    {
        var body = physics.Simulation.Bodies[v.Body];
        bool blown = Blown(body);
        if (v.Limbs is { } limbs && v.Walk is { } walk && (blown || limbs.Any(physics, Blown)))
        {
            if (!blown) Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: a leg's body broke; made again at {v.Position}");
            limbs.Remove(physics);
            v.Limbs = null;
            for (int i = 0; i < walk.Legs.Length; i++) walk.Legs[i].Jointed = false;
        }

        if (blown) PutBack(v, body);
    }

    /// <summary>
    /// The same of its body alone, once the tick's steps are over and before its pose is taken from it.
    /// </summary>
    internal static void Mend(Vehicle v, BodyReference body)
    {
        if (Blown(body)) PutBack(v, body);
    }

    /// <summary>
    /// Puts a body the solver broke (<see cref="Blown"/>) back where the vehicle was a tick ago, standing still, and logs what it had.
    /// </summary>
    static void PutBack(Vehicle v, BodyReference body)
    {
        Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: its body broke (position {body.Pose.Position}, velocity {body.Velocity.Linear}, "
            + $"spin {body.Velocity.Angular}); put back at {v.Position}, speed {v.Speed:0.0}, touching {v.Touching}, input {v.Input}");
        body.Pose = new RigidPose(v.Position + Vector3.Transform(v.Definition.CentreOfMass, v.Rotation), v.Rotation);
        body.Velocity = default;
    }
}
