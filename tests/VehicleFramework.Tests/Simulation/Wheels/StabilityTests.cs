using System.Numerics;
using Sim = VehicleFramework.Tests.Simulation.TestVehicles;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// How easily a vehicle goes over (<see cref="Stability.Tip"/>), as properties: wider wheels and a lower centre of mass tip later, three wheels
/// with the mass off their middle sooner than four, and what does not go over by its wheels has no tip.
/// </summary>
public class StabilityTests
{
    static readonly VehicleDefinition Car = Sim.CarDefinition;

    /// <summary>
    /// The car on three wheels: two in line and one out to its side, its mass between them as a sidecar rig's.
    /// </summary>
    static VehicleDefinition Rig(float side) => Car with
    {
        Id = "test-rig-" + side,
        Wheels =
        [
            Car.Wheels[0] with { Mount = Car.Wheels[0].Mount with { X = 0 } },
            Car.Wheels[2] with { Mount = Car.Wheels[2].Mount with { X = 0 } },
            Car.Wheels[2] with { Mount = Car.Wheels[2].Mount with { X = -side } },
        ],
        CentreOfMass = new Vector3(-side / 4, Car.CentreOfMass.Y, 0),
    };

    [Fact]
    public void WiderTipsLaterAndHigherOrOnThreeWheelsSooner()
    {
        float tip = Stability.Tip(Car);
        var wide = Car with { Id = "test-wide", Wheels = [.. Car.Wheels.Select(w => w with { Mount = w.Mount with { X = w.Mount.X * 1.5f } })] };
        var high = Car with { Id = "test-high", CentreOfMass = Car.CentreOfMass with { Y = Car.CentreOfMass.Y + 3 } };

        Assert.True(tip > 0 && tip < Stability.None);
        Assert.True(Stability.Tip(wide) > tip);
        Assert.True(Stability.Tip(high) < tip);
        Assert.True(Stability.Tip(Rig(8)) < Stability.Tip(Rig(16)) && Stability.Tip(Rig(16)) < tip);
    }

    [Fact]
    public void OneThatDoesNotGoOverByItsWheelsHasNoTip()
    {
        Assert.Equal(Stability.None, Stability.Tip(Sim.BikeDefinition));
        Assert.Equal(Stability.None, Stability.Tip(Car with { Id = "test-wheelless", Wheels = [] }));
        Assert.Equal(float.MaxValue, Stability.Push(Sim.BikeDefinition, 0.5f, 1, 0.6f));
    }

    /// <summary>
    /// A pull straight out over each edge uses all the rig takes at that edge's tip and its least edge's is the tip; a pull it takes at
    /// rest in every direction is no use at all.
    /// </summary>
    [Fact]
    public void EachEdgeGoesOverAtItsOwnTipAndTheLeastIsTheTip()
    {
        var rig = Rig(12);
        var edges = Stability.Edges(rig);

        Assert.Equal(3, edges.Length);
        Assert.Equal(edges.Min(e => e.Tip), Stability.Tip(rig));
        foreach (var e in edges) Assert.Equal(1, Stability.Use(rig, e.Out * e.Tip), 3);
        Assert.Equal(0, Stability.Use(rig, Vector2.Zero));
    }

    /// <summary>
    /// The rig's brake pushes it ahead over its front corner: the push a brake may give at a share of what it takes, with the ground leaning
    /// it toward its sidecar, uses exactly that share, and leaning it that way leaves less of it.
    /// </summary>
    [Fact]
    public void TheBrakesPushLeavesItsShareOfTheFrontCorner()
    {
        const float side = -0.4f;
        var rig = Rig(12);
        float push = Stability.Push(rig, side, 1, 0.6f);

        Assert.True(push < Stability.None);
        Assert.Equal(0.6f, Stability.Use(rig, new Vector2(side, push)), 3);
        Assert.True(push < Stability.Push(rig, 0, 1, 0.6f));
    }

    /// <summary>
    /// A column's leader chooses its ways by the column's least tip, its follower by its own (<see cref="Stability.Ways"/>).
    /// </summary>
    [Fact]
    public void AColumnsLeaderMindsItsLeastStableMember()
    {
        var rig = Rig(12);
        using var sim = TestDrives.World(more: [rig]);
        string[] order = [Car.Id, rig.Id, Car.Id];
        var column = order.Select((id, i) => TestDrives.Manned(sim, id, z: -i * 120)).ToList();
        sim.RunSeconds(1);
        TestDrives.Order(sim, new Vector3(0, SimWorld.Ground, 5000), [.. column.Select(c => c.Driver)]);
        sim.RunSeconds(8);

        var (leads, follows) = (column[0].V, column[2].V);
        Assert.True(leads.Route is { Goal: not null, Trailing: false } && follows.Route is { Goal: not null, Trailing: true });
        Assert.Equal(Stability.Tip(rig), Stability.Ways(leads));
        Assert.Equal(Stability.Tip(Car), Stability.Ways(follows));
    }
}
