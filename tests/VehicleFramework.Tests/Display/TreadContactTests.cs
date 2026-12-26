using System.Numerics;
using Meitou.Game.Rendering.Terrain;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// What of a vehicle presses the ground trails, where and how wide: its wheels, its track units, its long belts and a walker's feet.
/// </summary>
public class TreadContactTests
{
    const float Tolerance = 1e-3f, BeltWidth = 4, BeltX = 10, Mass = 6000;
    static readonly Vector3 Place = new(300, 50, -200);

    static readonly WheelDefinition Tyre = new(new Vector3(6, -3, 8), 3) { Width = 2, Mesh = "tyre" };

    static TrackDefinition Unit => new("link") { Wheels = [new(new Vector2(0, 0), 2), new(new Vector2(4, -3), 1), new(new Vector2(-4, -3), 1)] };

    /// <summary>
    /// Road wheels at <paramref name="zs"/> under one belt from the first of them, the others standing off the belt's line and narrower than it.
    /// </summary>
    static WheelDefinition[] Belted(string? mesh, params float[] zs) =>
    [
        .. zs.Select((z, i) => new WheelDefinition(new Vector3(i == 0 ? BeltX : BeltX - 1, -3, z), 3)
        {
            Width = i == 0 ? BeltWidth : 1, Mesh = mesh,
            Track = i > 0 ? null : new TrackDefinition("link")
            {
                Wheels =
                [
                    new(new Vector2(6, 2), 2),
                    .. zs.Select((_, k) => new TrackWheel(default, 2) { Rides = k }),
                    new(new Vector2(-40, 2), 2),
                ],
            },
        }),
    ];

    /// <summary>
    /// A vehicle on those of its wheels that <paramref name="stand"/> (all, unless told), the others hanging.
    /// </summary>
    static VehicleSnapshot Standing(WheelDefinition[] wheels, float yaw = 0, params bool[] stand) =>
        new(new VehicleId(1), new VehicleDefinition("tracked") { Mass = Mass, Wheels = wheels }, Place, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw),
            [.. wheels.Select((_, w) => w >= stand.Length || stand[w] ? new WheelView(0, 0, 1) { Grounded = true } : new WheelView(0, 0, 3))], []);

    static List<TreadContact> Contacts(VehicleSnapshot v)
    {
        var contacts = new List<TreadContact>();
        TreadContact.Of(v, contacts);
        return contacts;
    }

    static Vector2 Flat(Vector3 at) => new(at.X, at.Z);

    /// <summary>
    /// How far a point lies beside a furrow's middle line.
    /// </summary>
    static float Beside(TrailStamp furrow, Vector2 at)
    {
        var off = at - furrow.Centre;
        return MathF.Abs(off.X * furrow.Along.Y - off.Y * furrow.Along.X);
    }

    [Fact]
    public void AWheelPressesAFurrowAsWideAsItsTreadFromWhereItStoodToWhereItStands()
    {
        var contact = Assert.Single(Contacts(Standing([Tyre])));

        var furrow = contact.Furrow(contact.At - new Vector3(3, 0, 4), 1800);

        Assert.True(Vector3.Distance(Place + new Vector3(6, -7, 8), contact.At) < Tolerance);
        Assert.True(Vector2.Distance(Flat(contact.At) - new Vector2(1.5f, 2), furrow.Centre) < Tolerance);
        Assert.True(Vector2.Distance(new Vector2(0.6f, 0.8f), furrow.Along) < Tolerance);
        Assert.Equal(6, furrow.Length, Tolerance);
        Assert.Equal(2, furrow.Width);
        Assert.Equal(0.6f, furrow.Strength, Tolerance);
        Assert.Equal(TrailKind.Drag, furrow.Kind);
    }

    [Fact]
    public void AWheelNotDrawnPressesNothing() => Assert.Empty(Contacts(Standing([Tyre with { Mesh = null }])));

    [Theory]
    [InlineData(null)]
    [InlineData("frame")]
    public void ATrackUnitPressesOnceAsWideAsItsBelt(string? frame)
    {
        var contact = Assert.Single(Contacts(Standing([Tyre with { Width = 3, Mesh = frame, Track = Unit }])));

        Assert.True(contact.Stands);
        Assert.Equal(3, contact.Furrow(contact.At - Vector3.UnitX, Mass).Width);
    }

    /// <summary>
    /// Its front and its rear half, end to end from the first wheel to the last under the belt's own line, however many wheels stand there and
    /// whether or not they are drawn.
    /// </summary>
    [Theory]
    [InlineData(null, new float[] { 10, -20 })]
    [InlineData(null, new float[] { 10, 4, -3, -12, -20 })]
    [InlineData("road", new float[] { 10, 4, -3, -12, -20 })]
    public void ALongBeltPressesItsRunOnceHoweverManyWheelsItRides(string? mesh, float[] zs)
    {
        var contacts = Contacts(Standing(Belted(mesh, zs)));

        Assert.Equal(2, contacts.Count);
        Assert.All(contacts, c => Assert.True(c.Stands));
        Assert.All(contacts, c => Assert.Equal(BeltWidth, c.Width));
        Assert.All(contacts, c => Assert.Equal(Place.X + BeltX, c.At.X, Tolerance));
        Assert.Equal(Place.Z + 10, contacts.Max(c => c.At.Z + c.Run / 2), Tolerance);
        Assert.Equal(Place.Z - 20, contacts.Min(c => c.At.Z - c.Run / 2), Tolerance);
        Assert.Equal(30, contacts.Sum(c => c.Run), Tolerance);
    }

    [Fact]
    public void AHalfOfABeltStandsWhileAnyOfItsWheelsDoes()
    {
        var wheels = Belted(null, 10, 4, -12, -20);

        Assert.All(Contacts(Standing(wheels, 0, false, true, false, false)), c => Assert.Equal(!c.Rear, c.Stands));
        Assert.All(Contacts(Standing(wheels, 0, false, false, false, true)), c => Assert.Equal(c.Rear, c.Stands));
        Assert.All(Contacts(Standing(wheels, 0, false, false, false, false)), c => Assert.False(c.Stands));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2.1f)]
    public void ABeltDrivenStraightLeavesATrailAsWideAsItselfAndDraggedAsideOneAsWideAsItsRun(float yaw)
    {
        var v = Standing(Belted(null, 10, -20), yaw);
        Vector3 ahead = v.World(Vector3.UnitZ) - v.Position, aside = v.World(Vector3.UnitX) - v.Position;

        var contacts = Contacts(v);
        Assert.NotEmpty(contacts);
        foreach (var contact in contacts)
        {
            Assert.Equal(BeltWidth, contact.Furrow(contact.At - 2 * ahead, Mass).Width, Tolerance);
            Assert.Equal(BeltWidth, contact.Furrow(contact.At + 2 * ahead, Mass).Width, Tolerance);
            Assert.InRange(contact.Furrow(contact.At - 2 * aside, Mass).Width, contact.Run, contact.Run + BeltWidth);
        }
    }

    /// <summary>
    /// Each end goes its own way, and the ground it sweeps is within its half's furrow.
    /// </summary>
    [Fact]
    public void TurningOnTheSpotABeltSweepsTheGroundUnderItsEnds()
    {
        var wheels = Belted(null, 20, 0, -20);
        var (before, after) = (Contacts(Standing(wheels)), Contacts(Standing(wheels, 0.05f)));

        var furrows = after.Zip(before, (now, last) => now.Furrow(last.At, Mass)).ToList();
        var turned = Standing(wheels, 0.025f);

        Assert.All(new[] { 20f, -20f }, end => Assert.Contains(furrows, f => Beside(f, Flat(turned.World(new Vector3(BeltX, -7, end)))) <= f.Width / 2));
        Assert.True(Vector2.Dot(furrows[0].Along, furrows[1].Along) < 0.9f, "both ends went the same way");
        Assert.All(furrows, f => Assert.True(f.Length < 3, $"a furrow {f.Length} long"));
    }

    [Fact]
    public void ABeltPressesShallowerThanATyreUnderTheSameMassAndDeeperUnderMore()
    {
        var tyre = Contacts(Standing([Tyre]))[0];
        var belt = Contacts(Standing(Belted(null, 5, -5)))[0];
        float Depth(TreadContact contact, float mass) => contact.Furrow(contact.At - Vector3.UnitZ, mass).Strength;

        Assert.True(Depth(belt, Mass) < Depth(tyre, Mass));
        Assert.True(Depth(belt, 2 * Mass) > Depth(belt, Mass));
    }

    [Fact]
    public void AFootsPrintLiesUnderItsSoleAsItIsDrawn()
    {
        var leg = new LegDefinition(new Vector3(10, 0, 0)) { Sole = new Vector2(11, 20), SoleAhead = 3 };
        var foot = new LegView(new Vector3(12, -33, 4), 0.7f, Vector3.UnitY, true);

        var print = TyreTracks.Print(leg, foot, Mass);
        var drawn = LegDrawing.Of(leg, foot, Vector3.Zero, Quaternion.Identity);
        Vector2 Sole(float x, float z) => Flat(drawn.Ankle + Vector3.Transform(new Vector3(x, -leg.Ankle, leg.SoleAhead + z), drawn.Foot));

        Assert.True(Vector2.Distance(Sole(0, 0), print.Centre) < Tolerance, $"the print at {print.Centre}, the sole at {Sole(0, 0)}");
        Assert.True(Vector2.Distance(Sole(0, 10), print.Centre + print.Along * print.Length / 2) < Tolerance, "the toes are elsewhere");
        Assert.Equal(11, print.Width);
    }
}
