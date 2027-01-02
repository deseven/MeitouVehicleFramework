using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A hull's helmsman by its zones (<see cref="HelmZones"/>, <see cref="VehicleDriver"/>), sent and under direct control: one with thrusters slides
/// to a point abeam, close astern any backs, elsewhere it navigates. And every vehicle's direct control backs to a point as near behind it as a
/// hull's.
/// </summary>
public class HelmTests(ITestOutputHelper output)
{
    const float Degree = MathF.PI / 180;

    static readonly VehicleDefinition Ship = TestHulls.Ship.Thrusting(40_000);

    static float Heading(Vehicle v) => MathF.Atan2(v.Forward.X, v.Forward.Z);

    static float Turned(float from, float to) => MathF.Abs(MathF.IEEERemainder(to - from, MathF.Tau));

    /// <summary>
    /// How far <paramref name="point"/> lies outside the hull's footprint (units, 0 over it).
    /// </summary>
    static float Outside(Vehicle v, Vector3 point)
    {
        var local = Vector3.Transform(point - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        return new Vector2(MathF.Max(0, MathF.Abs(local.X) - half.X), MathF.Max(0, MathF.Abs(local.Z) - half.Z)).Length();
    }

    /// <summary>
    /// The order run until it ends or <paramref name="seconds"/> pass; its time, the most its heading swung off where it started and its
    /// fastest ahead and astern.
    /// </summary>
    static (float Time, float Swing, float Ahead, float Astern) Run(SimWorld sim, Vehicle v, float seconds)
    {
        float start = Heading(v), swing = 0, ahead = 0, astern = 0, time = 0, dt = sim.World.TickSeconds;
        for (; time < seconds && v.Route.Goal is not null; time += dt)
        {
            sim.Run(1);
            swing = MathF.Max(swing, Turned(start, Heading(v)));
            (ahead, astern) = (MathF.Max(ahead, v.Speed), MathF.Min(astern, v.Speed));
        }

        return (time, swing, ahead, astern);
    }

    /// <summary>
    /// Sent alone to a point beside it (by <paramref name="abeam"/> of its beams and <paramref name="along"/> of its lengths from its middle; -1:
    /// close astern of it) a hull goes there by that place's helm. However it comes to its goal, its captain takes its way off there, with the crew
    /// staying aboard for that, and then it lies where that leaves it. With the order over and its screw still turning, a ship backed to a point ran
    /// on for its own length and more.
    /// </summary>
    [Theory]
    [InlineData(true, 1.5f, 0, 0, 5)]
    [InlineData(true, 0, -1, 0, 30)]
    [InlineData(true, 0, -3.5f, 120, 180)]
    [InlineData(true, 0, 6, 0, 10)]
    [InlineData(false, 0, 20, 0, 10)]
    public void AHullGoesToAPointByItsZonesHelmAndIsStoppedThere(bool ship, float abeam, float along, float least, float most)
    {
        var (sim, v) = HullRide.Crewed(ship ? Ship : TestVehicles.BoatDefinition);
        using var _ = sim;
        var size = v.Definition.Size;
        var goal = v.Position + new Vector3(abeam * size.X, 0, along == -1 ? -(size.Z / 2 + 0.5f * HelmZones.Depth(size)) : along * size.Z);
        var helm = abeam > 0 ? Helm.Strafe : along == -1 ? Helm.Astern : Helm.Navigate;
        Assert.Equal(helm, HullHelm.Helmed(v, goal, null));
        sim.Vehicles.DriveTo(v.Id, goal);
        var (time, swing, ahead, astern) = Run(sim, v, 900);
        output.WriteLine($"there in {time:0} s, {Outside(v, goal) / 10:0.0} m off, swung {swing / Degree:0.0} deg, {ahead:0} ahead {astern:0} astern");
        Assert.Null(v.Route.Goal);
        Assert.Equal(RouteFailure.None, v.Route.Failure);
        Assert.InRange(swing / Degree, least, most);
        Assert.True(helm == Helm.Astern ? ahead < 10 && astern < -10 : astern > -10, $"ahead {ahead}, astern {astern}");

        var ended = v.Position;
        bool left = false;
        for (float stopping = 0; stopping < 60 && v.Route.Stopping; stopping += sim.World.TickSeconds)
        {
            sim.InTick(world => left |= v.Route.Stopping && VehicleExits.MayLeave(world, v, 0, ordered: false));
            sim.Run(1);
        }

        var stood = v.Position;
        sim.RunSeconds(60);
        float on = Vector3.Distance(ended, stood), off = Vector3.Distance(stood, v.Position);
        Assert.True(on < size.Z / 3, $"it ran on {on / 10:0.0} m");
        Assert.True(Outside(v, goal) < MathF.Max(20, size.Z / 3), $"it lies {Outside(v, goal)} off the point");
        Assert.True(off < 10, $"it did not stay: {off / 10:0.0} m off");
        Assert.False(v.Route.Stopping);
        Assert.False(left, "its captain might leave the helm before it was stopped");
    }

    /// <summary>
    /// A barge with weak thrusters, two of about 23 kN as the largest stock hull's: they turn it slower than waves yaw it.
    /// </summary>
    static readonly VehicleDefinition Barge = TestHulls.Barge.Thrusting(350_000);

    /// <summary>
    /// A sea of standing waves (a pair of trains each way, so it does not drift a hull) of <paramref name="scale"/>: at 1 it swings the
    /// barge back and forth at about what a lake's waves do in the game; at 2 it also turns it with nearly all its thrusters' moment.
    /// </summary>
    static HullRide.Waves Chop(float scale) =>
        new((scale, 500, 0.4f), (scale, 500, 0.4f + MathF.PI), (0.75f * scale, 250, 1.9f), (0.75f * scale, 250, 1.9f - MathF.PI));

    /// <summary>
    /// The barge slides on waves with its thrusters on the slide first, its heading left to the sea within a few degrees and brought back
    /// past them: holding the rate against every swing, it slid nowhere and gave the order up, and it turned 21 degrees and stayed there; the
    /// slide gives the turn more of its thrusters the further it drifts.
    /// </summary>
    [Fact]
    public void ABargeWithWeakThrustersSlidesAbeamOnWavesWithItsHeadingKept()
    {
        var (sim, v) = HullRide.Crewed(Barge, waves: Chop(2));
        using var _ = sim;
        var goal = v.Position - new Vector3(1.5f * v.Definition.Size.X, 0, 0);
        sim.Vehicles.DriveTo(v.Id, goal);
        float start = Heading(v);
        var (time, swing, _, _) = Run(sim, v, 600);

        output.WriteLine($"done in {time:0} s, {Outside(v, goal) / 10:0.0} m off, swung {swing / Degree:0.0} deg, now {Turned(start, Heading(v)) / Degree:0.0} deg");
        Assert.Null(v.Route.Goal);
        Assert.Equal(RouteFailure.None, v.Route.Failure);
        Assert.True(Outside(v, goal) < 20, $"ended {Outside(v, goal)} off the point");
        Assert.True(swing < 12 * Degree, $"its heading swung {swing / Degree} degrees");
        Assert.True(Turned(start, Heading(v)) < 3 * Degree, $"it ended {Turned(start, Heading(v)) / Degree} degrees off");
    }

    /// <summary>
    /// Steered by hand at a point abeam on waves, the barge keeps the heading it had as the slide started (every tick's order takes it
    /// back) and goes there.
    /// </summary>
    [Fact]
    public void UnderDirectControlABargeSlidesOnWavesWithItsHeadingKept()
    {
        var (sim, v) = HullRide.Crewed(Barge, waves: Chop(1));
        using var _ = sim;
        var at = v.Position;
        var goal = at + new Vector3(-(v.Definition.Size.X / 2 + v.Definition.Size.X), 0, 0);
        float start = Heading(v), swing = 0;
        Steer(sim, v, goal);
        var kept = v.Route.Heading;
        for (int tick = 0; tick < 120 / sim.World.TickSeconds; tick++)
        {
            Steer(sim, v, goal);
            Assert.Equal(Helm.Strafe, v.Route.Helm);
            Assert.Equal(kept, v.Route.Heading);
            swing = MathF.Max(swing, Turned(start, Heading(v)));
        }

        float slid = at.X - v.Position.X;
        output.WriteLine($"slid {slid / 10:0.0} m, swung {swing / Degree:0.0} deg");
        Assert.NotNull(kept);
        Assert.True(slid > 15 * 10, $"it slid {slid / 10} m");
        Assert.True(swing < 6 * Degree, $"its heading swung {swing / Degree} degrees");
    }

    /// <summary>
    /// A gale that drives a barge sideways faster than its thrusters go never leaves it still: its captain lets it have the barge once that could
    /// have been stopped. Its screw and thrusters worked on for good.
    /// </summary>
    [Fact]
    public void AStopEndsThoughTheSeaNeverLeavesTheHullStill()
    {
        var (sim, v) = HullRide.Crewed(Barge, waves: new HullRide.Waves((16, 900, 1.9f), (12, 560, 1.2f), (6, 300, 2.4f)));
        using var _ = sim;
        sim.RunSeconds(60);   // until the sea has it
        sim.Vehicles.DriveTo(v.Id, null);

        int stopping = 0;
        for (; stopping < 300 && v.Route.Stopping; stopping++) sim.RunSeconds(1);
        output.WriteLine($"let go after {stopping} s, sliding at {Vector3.Transform(v.Velocity, Quaternion.Conjugate(v.Rotation)).X / 10:0.00} m/s");
        Assert.False(v.Route.Stopping);
    }

    [Fact]
    public void AShipSlidOntoAShoreStopsAgainstItDoneAndNotStuck()
    {
        // A short ship (a spawn keeps its whole turning room off the land), and land to starboard from x 0 on, a cliff 5 m over the water:
        // put down clear of it, its side lies a beam or so off the shore.
        var ship = Ship with { Size = new Vector3(80, 50, 240), Mass = 240_000 };
        var (sim, v) = HullRide.Crewed(ship, (x, z) => (x > 0 ? WorldWater.Height + 50 : WorldWater.Height - 400) - SimWorld.Ground);
        using var _ = sim;
        v = sim.Get(v.Id);
        var goal = new Vector3(20, v.Position.Y, v.Position.Z);
        Assert.Equal(Helm.Strafe, HelmZones.Of(goal, v.Position, v.Rotation, ship.Size, true));
        sim.Vehicles.DriveTo(v.Id, goal);
        var (time, swing, _, _) = Run(sim, v, 600);

        float gap = -(v.Position.X + ship.Size.X / 2);
        output.WriteLine($"done in {time:0} s, its side {gap / 10:0.0} m off the shore, swung {swing / Degree:0.0} deg, tries {v.Route.Retries}");
        Assert.Null(v.Route.Goal);
        Assert.Equal(RouteFailure.None, v.Route.Failure);
        Assert.True(v.Route.Reached, "the order was not done");
        Assert.True(gap < 10, $"its side stopped {gap} off the shore");
        Assert.True(swing < 5 * Degree, $"its heading swung {swing / Degree} degrees");
    }

    /// <summary>
    /// One tick of <paramref name="v"/> steered by hand at <paramref name="goal"/>: a move order as the game gives one every tick of a held
    /// button (a new goal set, what the route kept taken back).
    /// </summary>
    static void Steer(SimWorld sim, Vehicle v, Vector3 goal) => sim.InTick(_ =>
    {
        var kept = v.Route.Keep();
        v.Route.Set(goal);
        v.Route.Resume(kept, steer: true);
    });

    [Fact]
    public void UnderDirectControlEachZoneGivesItsHelm()
    {
        var (sim, v) = HullRide.Crewed(Ship);
        using var _ = sim;
        var size = v.Definition.Size;
        DriveInput Held(Vector3 local)
        {
            for (int k = 0; k < 10; k++) Steer(sim, v, v.Position + Vector3.Transform(local, v.Rotation));
            return v.Input;
        }

        var abeam = Held(new Vector3(-(size.X / 2 + size.X), 0, 0));
        Assert.Equal(Helm.Strafe, v.Route.Helm);
        Assert.True(abeam.Side < 0 && abeam.Steer == 0, $"abeam to port: {abeam}");

        var astern = Held(new Vector3(0, 0, -(size.Z / 2 + 0.5f * HelmZones.Depth(size))));
        Assert.Equal(Helm.Astern, v.Route.Helm);
        Assert.True(astern.Throttle < 0 && astern.Side == 0, $"astern: {astern}");

        var ahead = Held(new Vector3(0, 0, size.Z / 2 + 2 * size.Z));
        Assert.Equal(Helm.Navigate, v.Route.Helm);
        Assert.True(ahead.Throttle > 0 && ahead.Side == 0, $"ahead: {ahead}");

        // On its own deck: it stops there.
        Held(Vector3.Zero);
        Assert.Equal(Helm.Aboard, v.Route.Helm);
    }

    [Fact]
    public void UnderDirectControlAPointOnAZoneBorderDoesNotFlipTheHelm()
    {
        var (sim, v) = HullRide.Crewed(Ship);
        using var _ = sim;
        var size = v.Definition.Size;
        // Just inside the side zone's outer edge, then wandering a little past it: it keeps sliding.
        var inside = new Vector3(size.X / 2 + HelmZones.Reach(size) - 0.05f * size.X, 0, 0);
        for (int k = 0; k < 5; k++) Steer(sim, v, v.Position + Vector3.Transform(inside, v.Rotation));
        Assert.Equal(Helm.Strafe, v.Route.Helm);
        for (int k = 0; k < 20; k++)
        {
            var wobble = inside + new Vector3((k % 2 == 0 ? 0.1f : -0.05f) * size.X, 0, 0);
            Steer(sim, v, v.Position + Vector3.Transform(wobble, v.Rotation));
            Assert.Equal(Helm.Strafe, v.Route.Helm);
        }
    }

    /// <summary>
    /// Whether <paramref name="definition"/>'s driver, steered by hand at a point <paramref name="behind"/> units behind its body, backs to it; one
    /// that <paramref name="backs"/> already, to a point nearer behind it.
    /// </summary>
    static bool BacksTo(string id, VehicleDefinition definition, float behind, bool backs = false)
    {
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [id] = definition });
        var vehicle = sim.Spawn(id);
        Assert.True(sim.Seat(vehicle, sim.AddCharacter(-40, 0)));
        sim.RunSeconds(2);
        var v = sim.Get(vehicle);
        Vector3 Behind(float far) => v.Position - Vector3.Normalize(v.Forward with { Y = 0 }) * (definition.Size.Z / 2 + far);
        if (backs) Steer(sim, v, Behind(behind / 2));
        for (int k = 0; k < 3; k++) Steer(sim, v, Behind(behind));
        return v.Route.Backing;
    }

    /// <summary>
    /// A car 2.4 m long and one of 30 m, a walker as well. The point of full power lies on the border for a short vehicle: one that backs already
    /// goes on to 2 m past it, and no further.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car, null, 100)]
    [InlineData(TestVehicles.Car, 300f, 450)]
    [InlineData(TestVehicles.Walker, null, 100)]
    public void DirectControlBacksWithinOneAndAHalfOfTheBodysLengthsNoLessThanTenMetres(string kind, float? length, float border)
    {
        var d = TestVehicles.All[kind];
        if (length is { } z) d = d with { Size = d.Size with { Z = z } };
        Assert.True(BacksTo(kind, d, border - 10));
        Assert.False(BacksTo(kind, d, border + 10));
        Assert.True(BacksTo(kind, d, border + 15, backs: true));
        Assert.False(BacksTo(kind, d, 1.25f * border, backs: true));
    }
}
