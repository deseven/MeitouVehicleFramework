using System.Numerics;
using Meitou.Data.Gameplay.Combat;
using VehicleFramework.Display;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A game's turret on a tilted vehicle drawn along its upright simulated line of fire.
/// </summary>
public class WeaponStabiliserTests
{
    static float Degrees(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)) * 180 / MathF.PI;

    /// <summary>
    /// A game's turret: a part turning about its up on the building, a part tilting on it.
    /// </summary>
    static readonly TurretPart[] Parts = [new(-1, true, new Vector3(0, 5, 0)), new(0, false, new Vector3(0, 2, 1))];

    [Fact]
    public void AGameTurretDrawnTiltedIsAimedAlongItsUprightSimulatedBarrel()
    {
        float[] angles = [0.8f, -0.2f];
        var position = new Vector3(400, 30, -200);
        const float yaw = 0.5f;
        var (simulatedAt, simulatedTurn) = TurretRig.Derived(Parts, angles, position, yaw, 1, Parts.Length - 1);
        var forward = Vector3.Transform(Vector3.UnitZ, simulatedTurn);
        // On a slope or a rolling hull: turned to its heading, then pitched and rolled.
        var drawn = Matrix4x4.CreateFromYawPitchRoll(0, 0.25f, 0.15f) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position);
        Assert.True(WeaponStabiliser.Tilted(drawn));

        var into = new float[2];
        WeaponStabiliser.Turret(Parts, 1, angles, simulatedAt, forward, drawn, into);
        var (_, turn) = TurretRig.Derived(Parts, into, Vector3.Zero, 0, 1, Parts.Length - 1);
        var drawnForward = Vector3.Normalize(Vector3.TransformNormal(Vector3.Transform(Vector3.UnitZ, turn), drawn));

        Assert.True(Degrees(forward, drawnForward) < 0.1f, $"drawn {Degrees(forward, drawnForward)} degrees off");
        Assert.False(WeaponStabiliser.Tilted(Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position)));
    }
}
