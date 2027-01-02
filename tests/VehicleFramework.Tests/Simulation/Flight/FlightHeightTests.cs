using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The height the player sets an air vehicle to fly at (<see cref="SetFlightHeight"/>): taken off to, gone to from any other, on its way and hovering,
/// and the lowest still flown clear of the ground and what stands on it.
/// </summary>
public class FlightHeightTests
{
    const float UnitsPerMetre = 10;
    /// <summary>
    /// How far off its height a hovering one may sway (units): gusts and its loose controls.
    /// </summary>
    const float Sway = 25;

    public static TheoryData<float> LowestAndHighest => [FlightHeights.Steps[0], FlightHeights.Steps[^1]];

    /// <summary>
    /// How high <paramref name="v"/>'s lowest point is over the ground under it (units).
    /// </summary>
    static float Above(SimWorld sim, Vehicle v) => v.Position.Y + FlightSpots.Bottom(v.Definition) - sim.Walk.TerrainHeight(v.Position.X, v.Position.Z);

    static (SimWorld Sim, Vehicle V) Manned(string kind = TestVehicles.Heli, FlightMode mode = FlightMode.Hover, Func<float, float, float>? shape = null)
    {
        var sim = new SimWorld(shape: shape);
        var v = sim.Get(sim.Spawn(kind));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(-100, 0, player: true)));
        sim.Send(tick => new FlightModeOrder(v.Id, mode) { Tick = tick });
        sim.RunSeconds(1);
        return (sim, v);
    }

    static void Set(SimWorld sim, Vehicle v, float metres) => sim.Send(tick => new SetFlightHeight(v.Id, metres) { Tick = tick });

    [Theory]
    [MemberData(nameof(LowestAndHighest))]
    public void ItTakesOffToTheHeightItIsSetAndHoversAtIt(float metres)
    {
        var (sim, v) = Manned();
        using var _ = sim;
        Set(sim, v, metres);
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, 600));
        sim.RunSeconds(40);

        Assert.Equal(FlightPhase.Hover, v.Flight!.Phase);
        for (int second = 0; second < 10; second++)
        {
            sim.RunSeconds(1);
            Assert.Equal(metres * UnitsPerMetre, Above(sim, v), Sway);
        }
    }

    /// <summary>
    /// Its nose points at a 60 m rise that starts 40 m on: on its way there it would be going over it by now, in its place it has no need to.
    /// </summary>
    [Fact]
    public void HoveringItKeepsItsHeightBesideHigherGround()
    {
        var (sim, v) = Manned(shape: (_, z) => 600 * Math.Clamp((z - 1000) / 300, 0, 1));
        using var _ = sim;
        Set(sim, v, 20);
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, 600));
        sim.RunSeconds(40);

        Assert.Equal(FlightPhase.Hover, v.Flight!.Phase);
        Assert.True(MathF.Cos(v.Yaw) > 0.8f, $"its nose points elsewhere: {v.Yaw}");
        Assert.Equal(200, Above(sim, v), Sway);
    }

    [Theory]
    [InlineData(TestVehicles.Heli, 10, 50, false)]
    [InlineData(TestVehicles.Heli, 50, 10, true)]
    [InlineData(TestVehicles.Airship, 30, 10, true)]
    public void AHeightChangedInTheAirIsGoneToAtOnce(string kind, float from, float to, bool hovering)
    {
        bool airship = kind == TestVehicles.Airship;
        var (sim, v) = Manned(kind);
        using var _ = sim;
        Set(sim, v, from);
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, hovering ? 300 : 20000));
        sim.RunSeconds(airship ? 90 : 30);
        Assert.Equal(hovering ? FlightPhase.Hover : FlightPhase.Cruise, v.Flight!.Phase);
        Assert.Equal(from * UnitsPerMetre, Above(sim, v), 2 * Sway);
        var over = v.Position;

        Set(sim, v, to);
        sim.RunSeconds(2);
        Assert.True((to > from ? 1 : -1) * v.Velocity.Y > 2, $"not on its way after 2 s: {v.Velocity.Y}");
        sim.RunSeconds(airship ? 60 : 20);

        Assert.Equal(to * UnitsPerMetre, Above(sim, v), 2 * Sway);
        if (hovering) Assert.True(Vector2.Distance(new(v.Position.X, v.Position.Z), new(over.X, over.Z)) < 60, $"went from {over} to {v.Position}");
        else Assert.True(v.Route.Goal is not null && v.GroundSpeed > 0.7f * v.Makes, $"at {v.GroundSpeed}");
    }

    /// <summary>
    /// Hills and dips of 15 m over a hundred metres or two past a level pad, with buildings lower than it flies, as high and higher in its way.
    /// </summary>
    [Fact]
    public void AtTheLowestStepItFliesOverUnevenGroundAndBuildingsClearOfThem()
    {
        static float Hills(float x, float z, float part) =>
            Math.Clamp(z / 400, 0, 1) * (50 * MathF.Sin(z / 180 + part) + 25 * MathF.Sin(x / 130 + z / 260 + 2 * part));

        float[] heights = [60, 120, 200, 40, 160];
        var low = new List<string>();
        for (int part = 0; part < 2; part++)
        {
            float ground = part;
            var (sim, v) = Manned(shape: (x, z) => Hills(x, z, ground));
            using var _ = sim;
            for (int k = 0; k < heights.Length; k++)
            {
                float z = 1200 + k * 900, x = part * 20 - 30, floor = sim.Walk.TerrainHeight(x, z);
                sim.Environment.Build(new Vector3(x - 60, floor - 60, z - 50), new Vector3(x + 60, floor + heights[k], z + 50));
            }

            Set(sim, v, FlightHeights.Steps[0]);
            var goal = new Vector3(0, SimWorld.Ground, 6500);
            sim.Vehicles.DriveTo(v.Id, goal);
            sim.RunSeconds(8);
            float least = float.MaxValue;
            var at = Vector3.Zero;
            for (int tick = 0; tick < 150 / sim.World.TickSeconds && v.Flight!.Phase != FlightPhase.Hover; tick++)
            {
                sim.Run(1);
                float above = Above(sim, v);
                if (above < least) (least, at) = (above, v.Position);
            }

            if (v.Flight!.Phase != FlightPhase.Hover || v.Damage > 0 || least < v.Definition.Flight!.Clearance)
                low.Add($"ground {part}: {v.Flight.Phase} at {v.Position}, damage {v.Damage}, as low as {least:0} at {at}");
        }

        Assert.True(low.Count == 0, string.Join("; ", low));
    }

    [Fact]
    public void AtTheLowestStepItStillLandsAtItsGoal()
    {
        var (sim, v) = Manned(mode: FlightMode.Land);
        using var _ = sim;
        Set(sim, v, FlightHeights.Steps[0]);
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, 1500));
        sim.RunSeconds(60);

        Assert.Equal(FlightPhase.Parked, v.Flight!.Phase);
        Assert.Equal(0, v.Damage);
        Assert.True(MathF.Abs(v.Position.Z - 1500) < 200, $"landed at {v.Position}");
    }

    /// <summary>
    /// A wedge flies at one ceiling, the highest its members need: one of them told to go lower goes once the rest are.
    /// </summary>
    [Fact]
    public void AWedgeSetLowerOnItsWayGoesDownTogether()
    {
        using var sim = new SimWorld();
        var flown = new List<Vehicle>();
        var pilots = new List<Meitou.Simulation.CharacterId>();
        for (int i = 0; i < 3; i++)
        {
            flown.Add(sim.Get(sim.Spawn(TestVehicles.Heli, i * 200)));
            pilots.Add(sim.AddCharacter(i * 200 - 20, 0, player: true));
            Assert.True(sim.Seat(flown[i].Id, pilots[i]));
        }

        sim.Send(tick => new Meitou.Simulation.MoveOrder([.. pilots], new Vector3(200, SimWorld.Ground, 20000)) { Tick = tick });
        sim.RunSeconds(35);
        Assert.All(flown, v => Assert.Equal(300, Above(sim, v), 2 * Sway));

        foreach (var v in flown) Set(sim, v, 10);
        sim.RunSeconds(25);

        Assert.All(flown, v => Assert.Equal(100, Above(sim, v), 2 * Sway));
        Assert.All(flown, v => Assert.NotNull(v.Route.Goal));
    }
}
