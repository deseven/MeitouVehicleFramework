using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The water's model of a hull (<see cref="HullDynamics"/> on its <see cref="HullShape"/>) as properties: it floats level at its draft, the
/// water damps what disturbs it within a few swings, and a heavier, longer hull swings slower.
/// </summary>
public class HullModelTests(ITestOutputHelper output)
{
    static readonly VehicleDefinition Boat = TestVehicles.BoatDefinition;

    static readonly VehicleDefinition Barge = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(60, 20, 160), Mass = 20_000, Health = 3000, Power = VehiclePower.Engine(200_000),
        Hull = new WaterHull { Draft = 6, Form = new HullForm { Deadrise = 0, Entrance = 0, BowRise = 0.3f, Transom = 1 } },
    };

    static readonly VehicleDefinition Ship = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(80, 50, 400), Mass = 400_000, Health = 5000, Power = VehiclePower.Engine(4_000_000),
        Hull = new WaterHull { Draft = 15, Form = new HullForm { Deadrise = 0.2f, Entrance = 0.5f, BowRise = 0.1f, Transom = 0.6f } },
    };

    /// <summary>
    /// A box of the boat's size as a mesh of its own: twelve triangles.
    /// </summary>
    static VehicleDefinition Boxed => TestVehicles.BoatDefinition with
    {
        Hull = new WaterHull { Draft = TestVehicles.BoatDraft, Form = new HullForm { Vertices = Box(TestVehicles.BoatDefinition.Size), Triangles = BoxTriangles } },
    };

    static Vector3[] Box(Vector3 size)
    {
        var h = size / 2;
        return [new(-h.X, -h.Y, -h.Z), new(h.X, -h.Y, -h.Z), new(h.X, h.Y, -h.Z), new(-h.X, h.Y, -h.Z),
            new(-h.X, -h.Y, h.Z), new(h.X, -h.Y, h.Z), new(h.X, h.Y, h.Z), new(-h.X, h.Y, h.Z)];
    }

    static readonly int[] BoxTriangles = Outward(Box(Vector3.One),
    [
        0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5,
    ]);

    /// <summary>
    /// <paramref name="triangles"/> of a convex shape round its middle, each wound to face out.
    /// </summary>
    static int[] Outward(Vector3[] corners, int[] triangles)
    {
        var wound = (int[])triangles.Clone();
        for (int i = 0; i < wound.Length; i += 3)
        {
            var (a, b, c) = (corners[wound[i]], corners[wound[i + 1]], corners[wound[i + 2]]);
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) < 0) (wound[i + 1], wound[i + 2]) = (wound[i + 2], wound[i + 1]);
        }

        return wound;
    }

    public static TheoryData<string> Hulls => ["boat", "barge", "ship", "boxed"];

    /// <summary>
    /// A sea through the seam with no waves at all: a hull on it has its full share of the sea, so it is never held as a parked one is.
    /// </summary>
    static readonly HullRide.Waves Calm = new();

    static VehicleDefinition Named(string name) => name switch
    {
        "boat" => Boat,
        "barge" => Barge,
        "ship" => Ship,
        _ => Boxed,
    };

    [Theory]
    [MemberData(nameof(Hulls))]
    public void AHullIsMadeAsAClosedShape(string name)
    {
        var shape = HullShape.Of(Named(name));

        Assert.Null(HullShape.MeshProblem(shape.Vertices, shape.Triangles));
    }

    /// <summary>
    /// A sheer over the body box's top (a raised forecastle) adds to the hull over the water only: under it, and so its displacement, its
    /// waterline and its wetted area, it is the hull made without one; over it, its deck stands at the sheer.
    /// </summary>
    [Fact]
    public void ASheerRaisesTheDeckAndChangesNothingUnderTheWater()
    {
        var sheered = Ship with { Hull = Ship.Hull! with { Form = Ship.Hull.Form! with { Sheer = [new(0, 25), new(200, 45)] } } };
        var (plain, raised) = (HullShape.Of(Ship), HullShape.Of(sheered));

        Assert.Null(HullShape.MeshProblem(raised.Vertices, raised.Triangles));
        Assert.Equal(plain.Density, raised.Density, plain.Density * 1e-4f);
        Assert.Equal(plain.Length, raised.Length, 1e-3f);
        Assert.Equal(plain.WetArea, raised.WetArea, plain.WetArea * 1e-4f);
        Assert.Equal(Ship.Size.Y / 2, plain.Vertices.Max(p => p.Y), 1e-3f);
        Assert.InRange(raised.Vertices.Max(p => p.Y), 40, 45);
        Assert.All(raised.Vertices.Where(p => p.Z < 0), p => Assert.True(p.Y <= Ship.Size.Y / 2 + 1e-3f, $"raised aft at {p}"));
    }

    [Theory]
    [MemberData(nameof(Hulls))]
    public void AHullFloatsLevelAtItsDraftOnFlatWater(string name)
    {
        var d = Named(name);
        using var sim = HullRide.Sea(d, Calm);
        var hull = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(20);
        var ride = HullRide.Run(sim, hull, 5);
        HullRide.Trace("level-" + name, ride);

        float draft = -ride.Average(s => s.Bottom);
        output.WriteLine($"{name}: draft {draft:0.00} of {d.Hull!.Draft}, pitch {ride.Max(s => MathF.Abs(s.Pitch)):0.00}, roll {ride.Max(s => MathF.Abs(s.Roll)):0.00}");
        Assert.InRange(draft, 0.85f * d.Hull.Draft, 1.15f * d.Hull.Draft);
        Assert.All(ride, s => Assert.True(MathF.Abs(s.Pitch) < 0.5f && MathF.Abs(s.Roll) < 0.5f, $"tilted {s.Pitch} {s.Roll}"));
        Assert.All(ride, s => Assert.True(MathF.Abs(s.Rise) < 0.5f, $"still bobbing at {s.Rise}"));
    }

    [Theory]
    [InlineData("boat", "roll")]
    [InlineData("barge", "pitch")]
    [InlineData("ship", "heave")]
    public void TheWaterDampsADisturbedHullWithinAFewSwings(string name, string motion)
    {
        var d = Named(name);
        using var sim = HullRide.Sea(d, Calm);
        var hull = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(15);
        var body = sim.Vehicles.Scene!.Simulation.Bodies[hull.Body];
        float tilt = 15 * MathF.PI / 180;
        if (motion == "roll") body.Pose.Orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, tilt) * body.Pose.Orientation);
        else if (motion == "pitch") body.Pose.Orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, tilt / 3) * body.Pose.Orientation);
        else body.Pose.Position += new Vector3(0, d.Hull!.Draft / 2, 0);
        body.Awake = true;

        var ride = HullRide.Run(sim, hull, 20);
        HullRide.Trace($"damped-{name}-{motion}", ride);
        Func<HullRide.Sample, float> of = motion switch
        {
            "roll" => s => s.Roll,
            "pitch" => s => s.Pitch,
            _ => s => s.Bottom + d.Hull!.Draft,
        };

        float first = ride.Take(ride.Count / 4).Max(s => MathF.Abs(of(s)));
        float last = ride.Skip(3 * ride.Count / 4).Max(s => MathF.Abs(of(s)));
        output.WriteLine($"{name} {motion}: first quarter {first:0.000}, last {last:0.000}, period {Period(ride, of):0.00} s");
        Assert.True(last < 0.1f * first, $"still {last} of {first}");
        Assert.All(ride, s => Assert.True(MathF.Abs(s.Roll) < 30 && MathF.Abs(s.Pitch) < 30, $"thrown to {s.Roll} {s.Pitch}"));
    }

    [Fact]
    public void ABiggerHullRollsSlower()
    {
        float Rolls(VehicleDefinition d)
        {
            using var sim = HullRide.Sea(d, Calm);
            var hull = sim.Get(sim.Spawn(TestVehicles.Boat));
            sim.RunSeconds(15);
            var body = sim.Vehicles.Scene!.Simulation.Bodies[hull.Body];
            body.Pose.Orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 10 * MathF.PI / 180) * body.Pose.Orientation);
            body.Awake = true;
            return Period(HullRide.Run(sim, hull, 20), s => s.Roll);
        }

        float boat = Rolls(Boat), barge = Rolls(Barge), ship = Rolls(Ship);
        output.WriteLine($"roll periods: boat {boat:0.00} s (beam {Boat.Size.X / 10} m), barge {barge:0.00} s ({Barge.Size.X / 10} m), ship {ship:0.00} s ({Ship.Size.X / 10} m)");
        Assert.True(boat < barge && barge < ship, $"{boat} {barge} {ship}");
        // A hull rolls in about a second per metre of its beam, from a stiff one's half that to a tender one's twice.
        foreach (var (period, beam) in new[] { (boat, Boat.Size.X / 10), (barge, Barge.Size.X / 10), (ship, Ship.Size.X / 10) })
            Assert.InRange(period, 0.4f * beam, 2.5f * beam);
    }

    [Fact]
    public void AWreckFillsAndSinksToTheBedAndStaysThere()
    {
        using var sim = HullRide.Sea(Barge, Calm);
        var hull = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(5);
        sim.Hit(hull.Id, Barge.Health);
        Assert.True(hull.Destroyed);
        var ride = HullRide.Run(sim, hull, 60, Calm);
        HullRide.Trace("wreck-barge", ride);

        float bed = HullRide.Deep(0, 0) + SimWorld.Ground - WorldWater.Height;
        Assert.True(ride[^1].Bottom < bed + 5, $"its bottom at {ride[^1].Bottom}, the bed at {bed}");
        // Its blast may kick it, not lift it out of the water.
        Assert.All(ride, s => Assert.True(s.Bottom < 0, $"its bottom up at {s.Bottom} at {s.Time}"));
        Assert.True(hull.Velocity.Length() < 1, $"still moving at {hull.Velocity}");
    }

    [Fact]
    public void AHullInWaterShallowerThanItsDraftLiesStillOnTheBed()
    {
        // Deep water, and from x 500 on half its draft of it.
        float draft = Barge.Hull!.Draft;
        var definitions = TestVehicles.All.ToDictionary();
        definitions[TestVehicles.Boat] = Barge;
        using var sim = new SimWorld(definitions: definitions, waves: Calm,
            shape: (x, z) => (x < 500 ? WorldWater.Height - 300 : WorldWater.Height - draft / 2) - SimWorld.Ground);
        var hull = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(2);
        var body = sim.Vehicles.Scene!.Simulation.Bodies[hull.Body];
        body.Pose.Position += new Vector3(1000, draft / 2, 0);
        body.Awake = true;
        sim.RunSeconds(10);
        var ride = HullRide.Run(sim, hull, 20, Calm);

        Assert.All(ride, s => Assert.True(MathF.Abs(s.Rise) < 0.5f && MathF.Abs(s.Speed) < 0.5f && MathF.Abs(s.Roll) < 2 && MathF.Abs(s.Pitch) < 2,
            $"restless aground: rise {s.Rise} speed {s.Speed} roll {s.Roll} pitch {s.Pitch} at {s.Time}"));
        Assert.True(ride[^1].Bottom > -Barge.Hull.Draft / 2 - 1, $"sank into the bed to {ride[^1].Bottom}");
    }

    /// <summary>
    /// The mean time between the swings' peaks of <paramref name="of"/> (s): twice the mean time between its crossings of its mean.
    /// </summary>
    static float Period(List<HullRide.Sample> ride, Func<HullRide.Sample, float> of)
    {
        float mean = ride.Skip(ride.Count / 2).Average(of);
        var crossings = new List<float>();
        for (int i = 1; i < ride.Count; i++)
            if ((of(ride[i - 1]) - mean) * (of(ride[i]) - mean) < 0) crossings.Add(ride[i].Time);

        return crossings.Count < 2 ? float.NaN : 2 * (crossings[^1] - crossings[0]) / (crossings.Count - 1);
    }
}
