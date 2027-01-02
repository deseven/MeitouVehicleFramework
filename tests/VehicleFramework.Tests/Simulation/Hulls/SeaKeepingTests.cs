using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A hull's navigation in a seaway (<see cref="SeaFeel"/>): a fast skiff sent across a big swell eases off and stays in the water where it
/// was thrown clear without it; where the sea throws none, and steered by hand, nothing holds it.
/// </summary>
public class SeaKeepingTests(ITestOutputHelper output)
{
    /// <summary>
    /// A 5.5 m skiff of a tonne laden with a 247 kW engine: it planes at about 95 km/h on calm water.
    /// </summary>
    static readonly VehicleDefinition Skiff = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(18, 6, 55), Mass = 1300, CentreOfMass = new Vector3(0, -1.5f, -3), Health = 350, Power = VehiclePower.Engine(247_000),
        Hull = new WaterHull { Draft = 1.5f, SideDrag = 25, TurnRate = 0.9f, Form = new HullForm { Deadrise = 0.05f, Entrance = 0.3f, BowRise = 0.5f, Transom = 1 } },
        Seats = [new SeatDefinition(new Vector3(-3.6f, 0, -13.5f)) { Driver = true }],
    };

    static VehicleDefinition Unkept(VehicleDefinition d) => d with { Hull = d.Hull! with { SeaKeeping = 0 } };

    /// <summary>
    /// A swell of long waves (40 to 90 m) running toward +x, <paramref name="scale"/> times about 0.9 units high (root mean square): 1.6 is about
    /// the open sea's at the default wave scale, 8 a storm's.
    /// </summary>
    static HullRide.Waves Swell(float scale) => new((scale, 900, 0.2f), (0.6f * scale, 600, -0.4f), (0.4f * scale, 400, 0.5f));

    /// <summary>
    /// The way the skiff is sent: into the swell, which runs toward +x.
    /// </summary>
    static readonly Vector3 HeadSea = -Vector3.UnitX;

    /// <summary>
    /// A ride of <paramref name="seconds"/> under an order toward <paramref name="way"/> (sent again whenever it arrives): how long it was clear
    /// of the water (no part of it in it), the highest its bottom got over the sea, its speed and the sea's speed for it each tick.
    /// </summary>
    sealed record Ride(float Clear, float Air, List<float> Speeds, List<float> Safe, ulong Hash);

    static Ride Sail(VehicleDefinition hull, IHullWaves? sea, Vector3 way, float seconds, bool steered = false)
    {
        using var sim = HullRide.Sea(hull, sea);
        var id = sim.Spawn(TestVehicles.Boat);
        var boat = sim.Get(id);
        Assert.True(sim.Seat(id, sim.AddCharacter(0, 0)));
        sim.RunSeconds(5);
        float clear = 0, air = float.MinValue;
        var (speeds, safe) = (new List<float>(), new List<float>());
        for (int t = 0; t < seconds / sim.World.TickSeconds; t++)
        {
            if (steered) sim.InTick(_ => HullRide.Steer(boat, boat.Position + way * 3000));
            else
            {
                if (boat.Route.Goal is null) sim.Vehicles.DriveTo(id, boat.Position + way * 6000);
                sim.Run(1);
            }

            var s = HullRide.Of(sim, boat, sea);
            air = MathF.Max(air, s.Bottom - s.Surface);
            if (boat.Added.Linear == default) clear += sim.World.TickSeconds;
            speeds.Add(boat.Speed);
            safe.Add(SeaFeel.Safe(boat));
        }

        return new Ride(clear, air, speeds, safe, sim.Hash());
    }

    /// <summary>
    /// The highest of its speeds averaged over a second at a time.
    /// </summary>
    static float Sustained(List<float> speeds) => Enumerable.Range(0, speeds.Count - 30).Max(i => speeds.Skip(i).Take(30).Average());

    [Fact]
    public void ASkiffSentAcrossABigSwellEasesOffAndStaysInTheWater()
    {
        var sea = Swell(8);
        var wild = Sail(Unkept(Skiff), sea, HeadSea, 40);
        var kept = Sail(Skiff, sea, HeadSea, 40);
        float makes = TopSpeeds.Of(Skiff.Stocked);
        output.WriteLine($"unkept: clear {wild.Clear:0.0} s, air {wild.Air:0.0}, fastest {Sustained(wild.Speeds):0}; kept: clear {kept.Clear:0.0} s, air {kept.Air:0.0}, fastest {Sustained(kept.Speeds):0}, sea's speed {kept.Safe.Min():0}, makes {makes:0}");

        Assert.True(wild.Clear > 3 && wild.Air > 10, $"without it the skiff was not thrown ({wild.Clear} s clear, {wild.Air} over the sea)");
        Assert.True(kept.Clear < 0.2f * wild.Clear && kept.Air < 5, $"thrown clear for {kept.Clear} s, {kept.Air} over the sea");
        // Held where the sea throws it, under it but no crawl.
        float held = kept.Safe.Min();
        Assert.True(held < 0.6f * makes, $"the sea's speed {held} of its {makes}");
        Assert.True(Sustained(kept.Speeds) < 1.15f * kept.Safe.Max(), $"it went {Sustained(kept.Speeds)} where the sea's speed was {kept.Safe.Max()}");
        Assert.True(Sustained(kept.Speeds) > 0.8f * held, $"it crawled at {Sustained(kept.Speeds)}");
    }

    /// <summary>
    /// The skiff on a sea as rough as the open sea's at the default wave scale and with no waves to read, and a long ship in the sea that throws the
    /// skiff: driven exactly as with the rule off.
    /// </summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1.6f)]
    [InlineData(true, 8)]
    public void WhereTheSeaThrowsNoneNothingChanges(bool ship, float scale)
    {
        var hull = ship ? TestHulls.Ship : Skiff;
        var sea = scale > 0 ? Swell(scale) : null;
        var kept = Sail(hull, sea, HeadSea, 30);
        var unkept = Sail(Unkept(hull), sea, HeadSea, 30);

        Assert.All(kept.Safe, s => Assert.Equal(float.MaxValue, s));
        Assert.Equal(unkept.Hash, kept.Hash);
    }

    [Fact]
    public void ThePlayerSteeringByHandIsNeverHeld()
    {
        var sea = Swell(8);
        var kept = Sail(Skiff, sea, HeadSea, 20, steered: true);
        var unkept = Sail(Unkept(Skiff), sea, HeadSea, 20, steered: true);

        Assert.Equal(unkept.Hash, kept.Hash);
        Assert.True(Sustained(kept.Speeds) > 1.2f * kept.Safe.Min(), $"steered at {Sustained(kept.Speeds)}, the sea's speed {kept.Safe.Min()}");
    }

    /// <summary>
    /// Thrown clear of the water under way it eases off one step of what it is held to, and comes back up to free after a steady ride (on
    /// waves of no height, where the sea's roughness holds it to nothing).
    /// </summary>
    [Fact]
    public void AHullThrownClearEasesOffOneStepAndComesBackOnceTheRideIsSteady()
    {
        using var sim = HullRide.Sea(Skiff, new HullRide.Waves());
        var id = sim.Spawn(TestVehicles.Boat);
        var boat = sim.Get(id);
        Assert.True(sim.Seat(id, sim.AddCharacter(0, 0)));
        sim.RunSeconds(3);
        sim.Vehicles.DriveTo(id, boat.Position + HeadSea * 6000);
        sim.RunSeconds(12);
        Assert.Equal(float.MaxValue, SeaFeel.Safe(boat));

        sim.InTick(_ =>
        {
            var body = sim.Vehicles.Scene!.Simulation.Bodies[boat.Body];
            body.Pose.Position += new Vector3(0, 40, 0);
            body.Velocity.Linear.Y = 30;
        });
        sim.RunSeconds(3);
        float eased = SeaFeel.Safe(boat);
        Assert.InRange(eased, 0.8f * boat.Makes, 0.9f * boat.Makes);
        sim.RunSeconds(5);
        Assert.True(boat.Speed < 1.05f * eased, $"still at {boat.Speed} eased to {eased}");

        // Steady again: it comes back up, then is free.
        sim.RunSeconds(10);
        Assert.True(SeaFeel.Safe(boat) > eased, "it did not come back up");
        sim.RunSeconds(30);
        Assert.Equal(float.MaxValue, SeaFeel.Safe(boat));
    }

    /// <summary>
    /// A planing skiff hops off the crests of an ordinary sea (half a second clear of the water, a few tenths of a metre up): its normal
    /// ride, no throw. Taken for throws, it was held to its floor at the default wave scale.
    /// </summary>
    [Fact]
    public void APlaningSkiffHoppingOnAnOrdinarySeaIsNeverEased()
    {
        var sea = new HullRide.Waves((1.2f, 160, 0.2f), (0.8f, 110, -0.5f), (0.6f, 70, 0.7f));
        using var sim = HullRide.Sea(Skiff, sea);
        var id = sim.Spawn(TestVehicles.Boat);
        var boat = sim.Get(id);
        Assert.True(sim.Seat(id, sim.AddCharacter(0, 0)));
        sim.RunSeconds(5);
        float clear = 0, fastest = 0;
        for (int t = 0; t < 40 / sim.World.TickSeconds; t++)
        {
            if (boat.Route.Goal is null) sim.Vehicles.DriveTo(id, boat.Position + HeadSea * 6000);
            sim.Run(1);
            if (boat.Added.Linear == default) clear += sim.World.TickSeconds;
            fastest = MathF.Max(fastest, boat.Speed);
            Assert.Equal(float.MaxValue, boat.SeaEased);
            Assert.Equal(float.MaxValue, SeaFeel.Safe(boat));
        }

        output.WriteLine($"roughness {HullSea.Roughness(boat):0.0}, clear {clear:0.0} s, fastest {fastest:0} of {boat.Makes:0}");
        Assert.True(clear > 0.5f, $"it did not hop ({clear} s clear)");
        Assert.True(fastest > 0.85f * boat.Makes, $"only {fastest} of {boat.Makes}");
    }
}
