using System.Numerics;
using BepuPhysics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// A line from a body to a far end as a semi-hard leash (<see cref="Tether"/>), as properties: free inside its reach, growing in from nothing past
/// it with no jump, pulling toward the end at the body's point, never pushing, bounded, and level when asked.
/// </summary>
public class TetherTests
{
    const float Mass = 100_000;
    static readonly Tether Line = new(new Vector3(0, 5, 100), new Vector3(0, -200, 0), 50) { Give = 10, Period = 5 };

    /// <summary>
    /// A body whose centre of mass sits at the vehicle's origin, at rest at <paramref name="at"/>, unturned.
    /// </summary>
    static (Vector3 Force, Vector3 At) PullAt(Tether line, Vector3 at, Vector3 velocity = default) =>
        line.Pull(new RigidPose(at, Quaternion.Identity), new BodyVelocity(velocity, Vector3.Zero), Vector3.Zero, Mass);

    [Fact]
    public void InsideItsReachItDoesNothing()
    {
        var level = Line with { Level = true };
        foreach (float angle in (float[])[0, 1, 2, 3, 4, 5])
        {
            var off = new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * 49;
            // The point is the body's at 100 ahead: the body stands so that the point lies within the reach.
            var body = level.End - new Vector3(0, 0, 100) + off + new Vector3(0, 300, 0);
            Assert.Equal(Vector3.Zero, PullAt(level, body, new Vector3(30, 5, -20)).Force);
        }
    }

    [Fact]
    public void PastItsReachItGrowsInFromNothingWithNoJumpAndPullsTowardTheEnd()
    {
        var level = Line with { Level = true };
        float last = 0, stiffness = Mass * MathF.Pow(2 * MathF.PI / level.Period, 2);
        for (float past = 0.01f; past < 40; past += 0.25f)
        {
            var point = level.End + new Vector3(level.Reach + past, 77, 0);
            var (force, at) = PullAt(level, point - level.Local);
            Assert.Equal(point.X, at.X, 3);
            Assert.True(force.X < 0 && MathF.Abs(force.Y) < 1e-3f && MathF.Abs(force.Z) < 1e-3f * MathF.Abs(force.X), $"{force} at {past}");
            float pull = -force.X, step = pull - last;
            Assert.True(step >= 0, $"weaker further out at {past}");
            // No jump: the first steps are small, and it never steps up faster than the spring's own stiffness.
            if (past < 0.3f) Assert.True(pull < 1e-3f * Mass * VehiclePhysics.Gravity, $"a jerk at the limit: {pull}");
            Assert.True(step <= stiffness * 0.25f * 1.01f, $"a jump at {past}");
            last = pull;
        }
    }

    [Fact]
    public void ItNeverPushesAndIsBounded()
    {
        var level = Line with { Level = true };
        var point = level.End + new Vector3(level.Reach + 1, 0, 0);
        // Coming back fast: the damper would push; a line does not.
        Assert.Equal(Vector3.Zero, PullAt(level, point - level.Local, new Vector3(-500, 0, 0)).Force);
        // Far past it and going away fast: no more than its most.
        var far = PullAt(level, level.End + new Vector3(10_000, 0, 0), new Vector3(500, 0, 0)).Force;
        Assert.InRange(far.Length(), 0, level.MostPull * VehiclePhysics.Gravity * Mass * 1.0001f);
    }

    [Fact]
    public void ALevelLineIgnoresHeightAndAFullOneDoesNot()
    {
        // Right over the end, far above it: a level line is slack, a full one is stretched and pulls down.
        var over = Line.End + new Vector3(0, 400, 0) - Line.Local;
        Assert.Equal(Vector3.Zero, PullAt(Line with { Level = true }, over).Force);
        var (force, _) = PullAt(Line, over);
        Assert.True(force.Y < 0);
        Assert.Equal(1, Line.Tension(Line.End + new Vector3(0, 400, 0)));
        Assert.Equal(0, (Line with { Level = true }).Tension(Line.End + new Vector3(0, 400, 0)));
    }

    [Fact]
    public void ItsDragAndPullTogetherStayBoundedAndASlopePullsDownByItsShare()
    {
        var chain = Line with { Level = true, Drag = 0.5f, Slope = 2, MostPull = 0.2f };
        // The bound is the line's whole tension: running down steeply, less of it pulls across.
        float most = chain.MostPull * VehiclePhysics.Gravity * Mass / MathF.Sqrt(1 + chain.Slope * chain.Slope);
        // Slack and going fast: its drag alone at the bound.
        var slack = PullAt(chain, chain.End - chain.Local, new Vector3(0, 0, 500)).Force;
        Assert.InRange(slack.Length(), 0, most * 1.0001f);
        // Taut and going away fast: across at the bound, down by the slope's share of the line's pull.
        var taut = PullAt(chain, chain.End - chain.Local + new Vector3(chain.Reach + 30, 0, 0), new Vector3(500, 0, 0)).Force;
        Assert.InRange(new Vector2(taut.X, taut.Z).Length(), 0, most * 1.0001f);
        Assert.Equal(-chain.Slope * most, taut.Y, most * 1e-4f);
    }

    [Fact]
    public void AtItsYieldTheSpringAloneReachesItsBound()
    {
        foreach (var line in new[] { Line with { Level = true, MostPull = 0.05f }, Line with { Level = true, MostPull = 0.5f } })
        {
            float most = line.MostPull * VehiclePhysics.Gravity * Mass;
            var Pull = (float past) => PullAt(line, line.End - line.Local + new Vector3(line.Reach + past, 0, 0)).Force.Length();
            float yield = line.Yield(Mass);
            Assert.Equal(most, Pull(yield), most * 1e-3f);
            Assert.True(Pull(yield * 0.9f) < most * 0.999f);
        }
    }

    /// <summary>
    /// A line that comes bar taut (<see cref="Tether.Taut"/>): a body running out at a crawl is taken up by its sag and never gets there; one
    /// running out fast gets there and is snatched to a stop within a short stretch past it (its give, not a wall), far harder than the sag
    /// stops a slow one, its pull still within the bound.
    /// </summary>
    [Fact]
    public void ABodyRunningOutFastIsSnatchedOnABarTautLineAndASlowOneTakenUpByItsSag()
    {
        var line = Line with { Level = true, Give = 10, Period = 6, Taut = 30, TautPeriod = 0.5f, MostPull = 20 };
        (float Furthest, float Hardest) Run(float speed)
        {
            float x = line.Reach, v = speed, furthest = 0, hardest = 0, dt = 1 / 240f;
            for (int i = 0; i < 4 / dt && v > 0; i++)
            {
                var point = line.End + new Vector3(x, 0, 0);
                float a = PullAt(line, point - line.Local, new Vector3(v, 0, 0)).Force.X / Mass;
                Assert.True(float.IsFinite(a) && a <= 0);
                (v, x) = (v + a * dt, x + (v + a * dt) * dt);
                (furthest, hardest) = (MathF.Max(furthest, x - line.Reach), MathF.Max(hardest, -a));
            }

            return (furthest, hardest);
        }

        var slow = Run(15);
        var fast = Run(100);
        Assert.True(slow.Furthest < line.Taut, $"a slow body went {slow.Furthest} past its reach");
        Assert.True(fast.Furthest > line.Taut && fast.Furthest < line.Taut + 100 * line.TautPeriod / 2, $"a fast one went {fast.Furthest}");
        Assert.True(fast.Hardest > 10 * slow.Hardest, $"snatched at {fast.Hardest}, the slow one stopped at {slow.Hardest}");
        Assert.InRange(fast.Hardest, 0, line.MostPull * VehiclePhysics.Gravity * 1.0001f);
    }
}
