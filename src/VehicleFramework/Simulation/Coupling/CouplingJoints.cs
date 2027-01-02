using System.Numerics;
using BepuPhysics.Constraints;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What holds two coupled bodies together in the physics scene. The physics drop a joint between two held bodies by themselves and know nothing of a body
/// that got another centre of mass, so the joints are taken away before either happens (<see cref="Drop"/>) and made again for the next step
/// (<see cref="Make"/>).
/// </summary>
internal static class CouplingJoints
{
    /// <summary>
    /// A joint gives by hundredths of a unit under any load.
    /// </summary>
    static readonly SpringSettings Stiff = new(30, 1);

    /// <summary>
    /// Joins <paramref name="v"/> to the one ahead of it. A drawbar that steers is a rod between its pivot and the ball, which carries nothing of the
    /// vehicle and is kept from turning too far aside at both ends; any other is the body's own, with the ball as its joint.
    /// </summary>
    public static void Make(VehiclePhysics physics, Vehicle v)
    {
        var coupling = v.Coupling!;
        var ahead = coupling.Ahead;
        var (puller, towed) = (ahead.Definition, v.Definition);
        var bar = towed.Drawbar!;
        var ball = puller.Hitch!.Position - puller.CentreOfMass;
        float swing = MathF.Cos(CouplingShape.Swing(puller, towed));
        var solver = physics.Simulation.Solver;
        if (!bar.Steers)
        {
            var eye = CouplingShape.Eye(towed, 0, CouplingShape.Raise(puller, towed)) - towed.CentreOfMass;
            coupling.Joints.Add(solver.Add(ahead.Body, v.Body, new BallSocket { LocalOffsetA = ball, LocalOffsetB = eye, SpringSettings = Stiff }));
            coupling.Joints.Add(solver.Add(ahead.Body, v.Body, new SwingLimit { AxisLocalA = Vector3.UnitZ, AxisLocalB = Vector3.UnitZ, MinimumDot = swing, SpringSettings = Stiff }));
            return;
        }

        var pivot = bar.Pivot - towed.CentreOfMass;
        coupling.Joints.Add(solver.Add(ahead.Body, v.Body, new DistanceServo(ball, pivot, bar.Length, Stiff, ServoSettings.Default)));
        coupling.Joints.Add(solver.Add(ahead.Body, v.Body, Aside(ball, pivot, -Vector3.UnitZ, swing)));
        coupling.Joints.Add(solver.Add(v.Body, ahead.Body, Aside(pivot, ball, Vector3.UnitZ, MathF.Cos(towed.MaxSteer))));

        // The rod turned aside by an angle is its length times that angle's cosine long along the body it turns at.
        LinearAxisLimit Aside(Vector3 from, Vector3 to, Vector3 along, float least) => new()
        {
            LocalOffsetA = from, LocalOffsetB = to, LocalAxis = along, MinimumOffset = bar.Length * least, MaximumOffset = 2 * bar.Length, SpringSettings = Stiff,
        };
    }

    /// <summary>
    /// Takes the joints of <paramref name="v"/> away, to the one ahead of it and to the one behind (nothing where there are none).
    /// </summary>
    public static void Drop(VehiclePhysics physics, Vehicle v)
    {
        Drop(physics, v.Coupling);
        Drop(physics, v.Towing?.Coupling);
    }

    static void Drop(VehiclePhysics physics, Coupling? coupling)
    {
        if (coupling is not { Joints.Count: > 0 }) return;

        foreach (var joint in coupling.Joints) physics.Simulation.Solver.Remove(joint);
        coupling.Joints.Clear();
    }
}
