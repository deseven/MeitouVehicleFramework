using System.Numerics;
using VehicleFramework.Display;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The links drawn along a chain's line (<see cref="ChainLinks"/>): as a chain's lie, and each in its place as more of it runs out.
/// </summary>
public class ChainLinksTests
{
    static Vector3 Z(Quaternion q) => Vector3.Transform(Vector3.UnitZ, q);

    static Vector3 X(Quaternion q) => Vector3.Transform(Vector3.UnitX, q);

    /// <summary>
    /// A bent line: down 60 and then along the floor 60.
    /// </summary>
    static List<Vector3> Bent()
    {
        var line = new List<Vector3>();
        for (int i = 0; i <= 30; i++) line.Add(new Vector3(0, 60 - 2 * i, 0));
        for (int i = 1; i <= 30; i++) line.Add(new Vector3(2 * i, 0, 0));

        return line;
    }

    [Fact]
    public void LinksAtThePitchAlongTheLineAlternatelyTurned()
    {
        var links = new List<LinkPose>();

        ChainLinks.Lay(Bent(), 1.6f, null, 1000, links);

        Assert.Equal((int)(120 / 1.6f), links.Count);
        Assert.All(links, l => Assert.Equal(1, l.Stands));
        for (int i = 1; i < links.Count; i++)
        {
            float apart = Vector3.Distance(links[i - 1].At, links[i].At);
            // A link across the bend is nearer its neighbours than the pitch.
            Assert.InRange(apart, 1.6f * 0.7f, 1.6f + 1e-3f);
            Assert.Equal(0, Vector3.Dot(X(links[i - 1].Turn), X(links[i].Turn)), 3);
        }

        Assert.Equal(-1, Z(links[0].Turn).Y, 3);
        Assert.Equal(1, Z(links[^1].Turn).X, 3);
    }

    /// <summary>
    /// A screen's sight: a unit at 100 units' distance spans 10 pixels.
    /// </summary>
    static ChainSight Sight(Vector3 eye) => new(eye, 1000);

    static List<Vector3> Away(float length) => [new(0, 0, 0), new(0, 0, length)];

    [Fact]
    public void HeldToTheBudget()
    {
        var links = new List<LinkPose>();

        ChainLinks.Lay(Away(500), 1, Sight(new Vector3(0, 0, -10)), 64, links);

        Assert.InRange(links.Count, 1, 64);
        // The strides were doubled to fit rather than the chain cut short.
        Assert.True(links[^1].At.Z > 400, $"the chain ends at {links[^1].At.Z}");
    }

    /// <summary>
    /// A line from its fixed end (an anchor) straight up to where it runs out (a hawse) <paramref name="length"/> over it.
    /// </summary>
    static List<Vector3> Up(float length) => [Vector3.Zero, new(0, length, 0)];

    [Theory]
    [InlineData(0.05f)]
    [InlineData(-0.05f)]
    public void PaidOutOrHauledInNothingJumpsAndLinksComeAndGoInsideTheHawse(float step)
    {
        const float pitch = 0.6f;
        List<LinkPose> was = [], now = [];
        float length = step > 0 ? 10 : 14;
        ChainLinks.Lay(Up(length), pitch, null, 1000, was, Vector3.UnitX);
        for (int n = 0; n < 80; n++)
        {
            float next = length + step;
            ChainLinks.Lay(Up(next), pitch, null, 1000, now, Vector3.UnitX);

            Assert.InRange(now.Count - was.Count, -1, 1);
            for (int k = 0; k < Math.Min(was.Count, now.Count); k++) Assert.Equal(was[k], now[k]);
            // A link comes out of the hawse (its near end where the line ends) and goes back into it whole.
            if (now.Count > was.Count) Assert.InRange(now[^1].At.Y - pitch / 2, length - 1e-3f, next + 1e-3f);
            if (now.Count < was.Count) Assert.InRange(was[^1].At.Y - pitch / 2, next - 1e-3f, length + 1e-3f);
            // The last reaches on past the hawse by less than a pitch.
            Assert.InRange(now[^1].At.Y + pitch / 2, next - 1e-3f, next + pitch + 1e-3f);

            (was, now, length) = (now, was, next);
        }
    }

    [Fact]
    public void FarLinksStayPutAsTheChainRunsOut()
    {
        List<LinkPose> was = [], now = [];
        var sight = Sight(new Vector3(0, 0, -10));
        // The anchor far off, the line running out toward the eye.
        static List<Vector3> Toward(float length) => [new(0, 0, 1500), new(0, 0, 1500 - length)];
        ChainLinks.Lay(Toward(1000), 1, sight, 100000, was);
        for (float length = 1000.25f; length < 1040; length += 0.25f)
        {
            ChainLinks.Lay(Toward(length), 1, sight, 100000, now);

            Assert.Contains(was, l => l.Stands > 1);
            for (int k = 0; k < was.Count; k++) Assert.Equal(was[k], now[k]);
            (was, now) = (now, was);
        }
    }
}
