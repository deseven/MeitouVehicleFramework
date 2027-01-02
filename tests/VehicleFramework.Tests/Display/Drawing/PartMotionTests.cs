using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A moving part as a mod describes it (<see cref="PartMotion"/>): where it is drawn by its input.
/// </summary>
public class PartMotionTests
{
    const float Tolerance = 1e-4f;
    static readonly Vector3 Pivot = new(1, 2, 3), Offset = new(4, 2, 7);
    static readonly Quaternion Rotation = Quaternion.CreateFromYawPitchRoll(0.4f, 0.2f, 0.1f);
    static readonly VehiclePart Part = new("mesh") { Offset = Offset, Rotation = Rotation };

    static void Near(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"{actual} is not {expected}");

    static void Near(Quaternion expected, Quaternion actual) =>
        Assert.True(2 * MathF.Acos(Math.Min(1, MathF.Abs(Quaternion.Dot(expected, actual)))) < 1e-3f, $"{actual} is not {expected}");

    /// <summary>
    /// The axis of any length, and a motion without one only slides.
    /// </summary>
    [Fact]
    public void ItTurnsAboutItsPivotAndSlidesByItsInputFromWhereThePartIs()
    {
        var swing = new PartMotion(PartInput.Steer) { Pivot = Pivot, Axis = new Vector3(0, 5, 0), Turn = MathF.PI / 2, Slide = new Vector3(0, 3, 0) };

        var (turn, at) = PartMotions.Moved(Part, swing, 0);
        Near(Offset, at);
        Near(Rotation, turn);

        // A quarter turn about the upright pivot: 3 to its side and 4 ahead become 4 to its side and 3 back.
        (turn, at) = PartMotions.Moved(Part, swing, 1);
        Near(new Vector3(1 + 4, 2 + 3, 3 - 3), at);
        Near(Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2) * Rotation, turn);

        (turn, at) = PartMotions.Moved(Part, swing with { Axis = Vector3.Zero }, 2);
        Near(Offset + new Vector3(0, 6, 0), at);
        Near(Rotation, turn);
    }

    /// <summary>
    /// A screw turning on its shaft, swung with its outboard motor: both motions are placed with the slot it lies in.
    /// </summary>
    [Fact]
    public void AChainedMotionIsPlacedWholeAtItsSlotsMount()
    {
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var slot = new SlotDefinition("screw") { Mount = new Vector3(5, -3, -40), Rotation = turned };
        var motion = new PartMotion(PartInput.Screw) { Pivot = Vector3.UnitZ, Axis = Vector3.UnitZ, Then = new PartMotion(PartInput.Rudder) { Pivot = Vector3.UnitX, Axis = Vector3.UnitZ } };

        var placed = slot.Place(new VehiclePart("mesh") { Motion = motion }).Motion!;

        Near(slot.Place(Vector3.UnitZ), placed.Pivot);
        Near(slot.Place(Vector3.UnitX), placed.Then!.Pivot);
        Near(Vector3.Transform(Vector3.UnitZ, turned), placed.Then.Axis);
    }

    [Fact]
    public void ARampsPartFollowsTheRampItNames()
    {
        var v = new VehicleSnapshot(new VehicleId(1), Simulation.DeckLevelTests.PlatformDefinition, Vector3.Zero, Quaternion.Identity, [], [Meitou.Simulation.CharacterId.None])
        {
            Ramps = [new RampView(0.25f, true, 1), new RampView(0.75f, true, 1)],
        };

        Assert.Equal((0.25f, 0.75f, 0f), (PartMotions.RampInput(v, 0), PartMotions.RampInput(v, 1), PartMotions.RampInput(v, 2)));
    }

    static VehicleSnapshot Coupled(float turn = 0, float tilt = 0, bool towed = false) =>
        new(new VehicleId(2), Simulation.TestTrailers.WagonDefinition, Vector3.Zero, Quaternion.Identity, [], [Meitou.Simulation.CharacterId.None])
        {
            Coupling = new CouplingView(towed ? new VehicleId(1) : VehicleId.None, VehicleId.None, new VehicleId(towed ? 1 : 2)) { Turn = turn, Tilt = tilt },
        };

    /// <summary>
    /// Over the back, the short way is through half a turn.
    /// </summary>
    [Fact]
    public void ADrawbarTurnsTheShortWayFromTickToTick()
    {
        var motions = new PartMotions(new EngineRevs());
        float Between(PartInput input, VehicleSnapshot before, VehicleSnapshot now) => motions.Value(now, before, 0.5f, 0.1f, new PartMotion(input), (2, 0, 0));

        Assert.Equal(0.3f, Between(PartInput.DrawbarTurn, Coupled(turn: 0.2f), Coupled(turn: 0.4f)), Tolerance);
        Assert.Equal(MathF.PI, MathF.Abs(Between(PartInput.DrawbarTurn, Coupled(turn: 3), Coupled(turn: -3))), Tolerance);
        Assert.Equal(-0.1f, Between(PartInput.DrawbarTilt, Coupled(tilt: 0.1f), Coupled(tilt: -0.3f)), Tolerance);
    }

    [Fact]
    public void WhatFollowsTheCouplingTakesItsTimeButNotAsItIsFirstSeen()
    {
        var motions = new PartMotions(new EngineRevs());
        float Jack(int vehicle, VehicleSnapshot now, VehicleSnapshot? before, float seconds) =>
            motions.Value(now, before, 1, seconds, new PartMotion(PartInput.Coupled) { Rate = 2 }, (vehicle, 0, 0));

        // One loaded in tow; one that stood and is coupled.
        Assert.Equal(1, Jack(1, Coupled(towed: true), null, 0.1f));
        Assert.Equal(0, Jack(2, Coupled(), null, 0.1f));
        Assert.Equal(0.2f, Jack(2, Coupled(towed: true), Coupled(), 0.1f), Tolerance);
        Assert.Equal(1, Jack(2, Coupled(towed: true), Coupled(towed: true), 1));
        Assert.Equal(0.8f, Jack(2, Coupled(), Coupled(towed: true), 0.1f), Tolerance);
    }

    /// <summary>
    /// Going ahead, the water thrown off the blade's trailing edge turns the nose the other way.
    /// </summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(-0.4f)]
    public void ARudderSwingsItsTrailingEdgeToTheSideItsHelmTurnsTheNose(float steer)
    {
        var v = new Vehicle(new VehicleId(1), Simulation.TestVehicles.CarDefinition, default) { Rudder = steer * VehicleSystem.HardOver };

        var edge = Vector3.Transform(-Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, VehicleSystem.Ruddered(v)));

        Assert.Equal(MathF.Sign(steer), MathF.Sign(edge.X));
    }
}
