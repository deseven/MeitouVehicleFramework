using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Hulls bigger than the test boat.
/// </summary>
static class TestHulls
{
    /// <summary>
    /// A 40 m, 400 t ship.
    /// </summary>
    public static readonly VehicleDefinition Ship = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(80, 50, 400), Mass = 400_000, Health = 5000, Power = VehiclePower.Engine(1_500_000), Braking = 1,
        Hull = new WaterHull { Draft = 15, TurnRate = 0.3f, Form = new HullForm { Deadrise = 0.2f, Entrance = 0.45f, BowRise = 0.15f, Transom = 0.6f } },
    };

    /// <summary>
    /// A 90 m, 6,000 t barge, as slow to turn as a hull of its size can be described: the size of the largest stock hull.
    /// </summary>
    public static readonly VehicleDefinition Barge = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(280, 55, 906), Mass = 6_000_000, Health = 25000, Power = VehiclePower.Engine(1_800_000), Braking = 0.3f,
        CentreOfMass = new Vector3(0, -8, 0),
        Hull = new WaterHull
        {
            Draft = 32, SideDrag = 35, TurnRate = 0.06f, TurnLengths = 1.5f, ScrewDiameter = 35,
            Form = new HullForm { Deadrise = 0, Entrance = 0, BowRise = 0, Transom = 1 },
        },
    };

    /// <summary>
    /// <paramref name="d"/> with side thrusters of <paramref name="watts"/>.
    /// </summary>
    public static VehicleDefinition Thrusting(this VehicleDefinition d, float watts) => d with { Hull = d.Hull! with { Thrusters = new HullThrusters(watts) } };
}
