using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A body that lies flat on one big face (a floor, a rock) is held by all its friction (<see cref="VehiclePhysics.Friction"/>), as it is on open
/// ground, where it lies on several, and by nothing else: the face has no edge where the scene's tiles meet (<see cref="SceneTiles"/>). Under
/// water it is held by a share of it (<see cref="VehiclePhysics.WetFriction"/>).
/// </summary>
public class LyingTests
{
    const float Degree = MathF.PI / 180;

    /// <summary>
    /// How far <paramref name="definition"/> slides over a floor, put down there at speed turned over its nose and its right side (degrees): in
    /// ways its friction takes to stop it.
    /// </summary>
    static float Slid(string definition, float nose, float side)
    {
        const float Speed = 100, Floor = SimWorld.Ground + 20, Off = 0.2f;
        using var sim = new SimWorld();
        // It slides within one of the two faces of its top.
        sim.Environment.Build(new Vector3(-100, SimWorld.Ground - 10, -100), new Vector3(500, Floor, 500));
        var id = sim.Spawn(definition, x: -200);
        sim.RunSeconds(1);
        var v = sim.Get(id);
        var turn = Quaternion.CreateFromYawPitchRoll(0, nose * Degree, side * Degree);
        float under = Vector3.Dot(v.Definition.Size / 2, Vector3.Abs(Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(turn))));
        var from = new Vector3(300, Floor + under + Off, 0);
        sim.Send(tick => new PlaceVehicle(id, from, turn) { Velocity = Vector3.UnitZ * Speed, Tick = tick });

        sim.RunSeconds(5);

        Assert.True(v.GroundSpeed < 1, $"it still goes {v.GroundSpeed} units a second");
        return Vector3.Distance(from, v.Position) / (Speed * Speed / (2 * VehiclePhysics.Friction * VehiclePhysics.Gravity));
    }

    [Theory]
    [InlineData(90f)]
    [InlineData(180f)]
    public void ACarOnAFloorSlidesAsFarAsItsFrictionLetsIt(float side)
    {
        float ways = Slid(TestVehicles.Car, 0, side);
        Assert.True(ways is > 0.9f and < 1.2f, $"it slid {ways} times as far");
    }

    /// <summary>
    /// While it tumbles a walker is held by less, but no longer than that.
    /// </summary>
    [Fact]
    public void AWalkerThatFellOnAFloorIsSoonHeldByAllOfItToo()
    {
        float ways = Slid(TestVehicles.Walker, 95, 0);
        Assert.True(ways < 2, $"it slid {ways} times as far");
    }

    /// <summary>
    /// Whether a car on its side lies still on a slope (<paramref name="degrees"/>), high above the water's level or as deep under it; else it slides down.
    /// </summary>
    static bool Holds(float degrees, bool tumbles = false, bool underWater = false)
    {
        using var physics = new VehiclePhysics();
        var laid = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -degrees * Degree);
        var up = Vector3.Transform(Vector3.UnitY, laid);
        var at = Vector3.UnitY * (WorldWater.Height + (underWater ? -500 : 500));
        physics.Simulation.Statics.Add(new StaticDescription(at - 5 * up, laid, physics.Simulation.Shapes.Add(new Box(10000, 10, 10000))));
        var d = TestVehicles.CarDefinition;
        var body = physics.AddBody(d, at + up * (d.Size.X / 2 + 0.1f), laid * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 90 * Degree), 1);
        physics.SetTumbles(body, tumbles);

        for (int step = 0; step < 240; step++) physics.Step(1 / 60f);

        float speed = physics.Simulation.Bodies[body].Velocity.Linear.Length();
        Assert.True(speed is < 1 or > 10, $"it goes {speed} units a second");
        return speed < 1;
    }

    /// <summary>
    /// The steepest slope a friction holds a body on (degrees).
    /// </summary>
    static float Steepest(float friction) => MathF.Atan(friction) / Degree;

    /// <summary>
    /// On a slope it lies still as steep as its friction holds it, and slides down a steeper one; one that tumbles slides down either.
    /// </summary>
    [Theory]
    [InlineData(-5f, false, true)]
    [InlineData(5f, false, false)]
    [InlineData(-5f, true, false)]
    public void ItLiesStillAsSteepAsItsFrictionHoldsIt(float beyond, bool tumbles, bool holds) =>
        Assert.Equal(holds, Holds(Steepest(VehiclePhysics.Friction) + beyond, tumbles));

    /// <summary>
    /// Under water less friction is left: it slides down a slope it lies still on on dry land, and lies still on a gentler one.
    /// </summary>
    [Fact]
    public void UnderWaterItIsHeldByLess()
    {
        float steepest = Steepest(VehiclePhysics.Friction * VehiclePhysics.WetFriction);
        Assert.True(Holds(steepest + 3));
        Assert.False(Holds(steepest + 3, underWater: true));
        Assert.True(Holds(steepest - 3, underWater: true));
    }
}
