using System.Numerics;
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
    /// A wheel that isn't drawn is there for the physics only, unless a unit's belt is drawn in its place.
    /// </summary>
    [Fact]
    public void AWheelAndATrackUnitPressOnceAsWideAsTheirTreads()
    {
        Assert.Equal(Tyre.Width, Assert.Single(Contacts(Standing([Tyre]))).Width);
        Assert.Empty(Contacts(Standing([Tyre with { Mesh = null }])));
        Assert.Equal(3, Assert.Single(Contacts(Standing([Tyre with { Width = 3, Mesh = null, Track = Unit }]))).Width);
    }

    /// <summary>
    /// Its front and its rear half, end to end from the first wheel to the last under the belt's own line, however many wheels stand there and
    /// whether or not they are drawn.
    /// </summary>
    [Theory]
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
    public void ABeltDrivenStraightLeavesATrailAsWideAsItselfAndDraggedAsideOneAsWideAsItsRun()
    {
        var v = Standing(Belted(null, 10, -20), yaw: 2.1f);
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
    /// Those of an axle its drawbar has turned too, and a belt's from its first wheel to its last.
    /// </summary>
    [Fact]
    public void AWheelsTrailLiesUnderItAsItIsDrawn()
    {
        const float turn = 0.6f;
        var wagon = Simulation.TestTrailers.WagonDefinition;
        VehicleSnapshot Turned(WheelDefinition[] wheels)
        {
            var v = Standing(wheels, yaw: 0.9f);
            return v with { Definition = wagon with { Wheels = wheels }, Wheels = [.. v.Wheels.Select((view, w) => view with { Steer = wheels[w].Steers ? turn : 0 })] };
        }

        Vector2 Drawn(VehicleSnapshot v, int w) => Flat(v.World(VehiclePieces.WheelPose(v.Definition, v.Definition.Wheels[w], v.Wheels[w]).Centre));

        var v = Turned([.. wagon.Wheels.Select(w => w with { Mesh = "wheel" })]);
        var contacts = Contacts(v);
        Assert.Equal(4, contacts.Count);
        Assert.All(contacts, c => Assert.True(Vector2.Distance(Drawn(v, c.Wheel), Flat(c.At)) < Tolerance, $"wheel {c.Wheel}'s trail at {Flat(c.At)}, the wheel at {Drawn(v, c.Wheel)}"));

        v = Turned([.. Belted(null, 22, 10).Select(w => w with { Mount = w.Mount with { X = BeltX }, Steers = true })]);
        contacts = Contacts(v);
        Assert.Equal(2, contacts.Count);
        foreach (var (half, w) in new[] { (contacts.Single(c => !c.Rear), 0), (contacts.Single(c => c.Rear), 1) })
        {
            var end = Flat(half.At) + (w == 0 ? 1 : -1) * half.Run / 2 * half.Along;
            Assert.True(Vector2.Distance(Drawn(v, w), end) < Tolerance, $"the belt ends at {end}, its wheel stands at {Drawn(v, w)}");
        }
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
