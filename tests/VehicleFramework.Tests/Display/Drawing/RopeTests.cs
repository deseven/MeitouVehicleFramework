using System.Numerics;
using VehicleFramework.Display;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A line drawn between two ends (<see cref="Rope"/>): where it comes to lie, whatever the frames, and still while the game is paused.
/// </summary>
public class RopeTests
{
    const float Gravity = 98.1f, Frame = 1 / 60f;

    static RopeMedium Sea(float surface, float floor) => new(Gravity, (_, _) => surface, (_, _) => floor);

    static float Measured(Rope rope)
    {
        var nodes = rope.Nodes;
        float total = 0;
        for (int i = 1; i < nodes.Length; i++) total += Vector3.Distance(nodes[i - 1], nodes[i]);

        return total;
    }

    static void Run(Rope rope, float seconds, Vector3 from, Vector3 to, float length, RopeMedium medium, float frame = Frame)
    {
        for (float t = 0; t < seconds; t += frame) rope.Step(frame, from, to, length, medium);
    }

    /// <summary>
    /// The greatest distance of a node from the straight line between the ends.
    /// </summary>
    static float OffLine(Rope rope)
    {
        var nodes = rope.Nodes;
        var (a, b) = (nodes[0], nodes[^1]);
        var way = Vector3.Normalize(b - a);
        float most = 0;
        foreach (var p in nodes)
        {
            var d = p - a;
            most = MathF.Max(most, (d - way * Vector3.Dot(d, way)).Length());
        }

        return most;
    }

    /// <summary>
    /// Whatever the frames (a hitch at a fast game is over two seconds): as long as asked, held at its ends, on the floor and not in it.
    /// </summary>
    [Theory]
    [InlineData(Frame)]
    [InlineData(2.5f)]
    public void SlackItLiesOnTheFloorBetweenItsEnds(float frame)
    {
        var rope = new Rope(20);
        Vector3 from = new(0, 50, 0), to = new(60, 0, 0);

        Run(rope, 30, from, to, 200, Sea(surface: 60, floor: 0), frame);

        Assert.Equal((from, to), (rope.Nodes[0], rope.Nodes[^1]));
        Assert.InRange(Measured(rope), 200 * 0.95f, 200 * 1.05f);
        Assert.All(rope.Nodes.ToArray(), p => Assert.True(p.Y >= -1e-3f, $"node under the floor at {p.Y}"));
        Assert.True(rope.Nodes.ToArray().Count(p => p.Y < 0.5f) >= 5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0.5f)]
    public void TautOrAskedShorterThanItsEndsAreApartItRunsStraight(float share)
    {
        var rope = new Rope(20);
        Vector3 from = new(0, 80, 0), to = new(120, 0, 40);
        float span = Vector3.Distance(from, to);

        Run(rope, 5, from, to, share * span, Sea(surface: 60, floor: -10));

        Assert.Equal(span, rope.Length, 0.1f);
        Assert.True(OffLine(rope) < 0.02f * span, $"off the line by {OffLine(rope)}");
    }

    [Fact]
    public void AnEndTeleportedLaysItAgain()
    {
        var rope = new Rope(20);
        Run(rope, 3, new Vector3(0, 100, 0), new Vector3(50, 0, 0), 150, Sea(60, 0));

        Vector3 from = new(5000, 100, 5000), to = new(5050, 0, 5000);
        rope.Step(Frame, from, to, 150, Sea(60, 0));

        Assert.All(rope.Nodes.ToArray(), p => Assert.True(Vector3.Distance(p, from) <= 150 + 1, $"node left behind at {p}"));
        Run(rope, 3, from, to, 150, Sea(60, 0));
        Assert.InRange(Measured(rope), 150 * 0.97f, 150 * 1.02f);
    }

    /// <summary>
    /// A chain come into view is laid anew: from its first frame it lies as it would have by then, with no piece pressed together to spring
    /// apart (the rope flew up over its hawse and about for seconds), whatever its slack and the bed's slope.
    /// </summary>
    [Theory]
    [InlineData(20, 0, false)]
    [InlineData(100, 0.3f, true)]
    [InlineData(280, 0, true)]
    public void LaidWithSlackItLiesStillFromTheStart(float reach, float slope, bool hull)
    {
        const float Length = 290, Hawse = 15;
        float Bed(float x, float z) => -60 + slope * (z - reach);
        var rope = new Rope(24) { Radius = 0.5f, Clear = 2 };
        Vector3 from = new(0, Hawse, 1), to = new(10, -60, reach);
        var sea = new RopeMedium(Gravity, (_, _) => 0, Bed)
        {
            Obstacles = hull ? [new RopeObstacle(new RopeBox(new Vector3(0, 10, -200), new Vector3(160, 50, 400)), Vector3.Zero, Quaternion.Identity)] : [],
        };

        rope.Step(Frame, from, to, Length, sea);

        for (float t = 0; t < 4; t += Frame)
        {
            var was = rope.Nodes.ToArray();
            rope.Step(Frame, from, to, Length, sea);
            float speed = rope.Nodes.ToArray().Zip(was).Max(p => Vector3.Distance(p.First, p.Second)) / Frame;
            float highest = rope.Nodes.ToArray().Max(p => p.Y);
            Assert.True(speed < 60, $"{speed:0} units/s at {t:0.00} s");
            Assert.True(highest <= MathF.Max(Hawse, Bed(0, from.Z)) + 1, $"up at {highest:0} at {t:0.00} s");
        }

        Assert.InRange(Measured(rope), Length * 0.97f, Length * 1.03f);
    }

    [Fact]
    public void PausedStaysPutHoweverManyFramesAndGoesOnAsItWas()
    {
        var rope = new Rope(20);
        var water = Sea(surface: 1000, floor: 0);
        Vector3 from = new(0, 100, 0), to = new(60, 100, 0);
        // Swinging hard as the game is paused: dropped from a straight line.
        Run(rope, 0.2f, from, to, 120, water);
        var was = rope.Nodes.ToArray();
        float length = rope.Length;

        for (int f = 0; f < 600; f++) rope.Step(0, from, to, 120, water);

        Assert.Equal(was, rope.Nodes.ToArray());
        Assert.Equal(length, rope.Length);

        // Resumed, it goes on with the speed it had: its next step is the one it would have taken.
        var unpaused = new Rope(20);
        Run(unpaused, 0.2f, from, to, 120, water);
        rope.Step(Frame, from, to, 120, water);
        unpaused.Step(Frame, from, to, 120, water);
        Assert.Equal(unpaused.Nodes.ToArray(), rope.Nodes.ToArray());
    }

    [Fact]
    public void AnEndMovedOnceAsTheGamePausesCarriesTheRopeOnceAndNoMore()
    {
        // At anchor on waves, the anchor on the bed; as the game pauses the engine shows the ticks it ran ahead at once, so the hawse is drawn
        // a little further on in that frame and then stays there while no time passes.
        var rope = new Rope(20);
        var sea = Sea(surface: 0, floor: -100);
        Vector3 anchor = new(0, -100, -40), from = new(0, 10, 0);
        for (float t = 0; t < 3; t += Frame) rope.Step(Frame, from + new Vector3(3 * MathF.Sin(2 * t), 0, 0), anchor, 140, sea);
        from += new Vector3(3 * MathF.Sin(6), 0, 0);
        var moved = from + new Vector3(1.5f, 0.3f, 0);
        var was = rope.Nodes.ToArray();

        rope.Step(0, moved, anchor, 140, sea);
        var paused = rope.Nodes.ToArray();
        Assert.Equal(moved, paused[0]);
        for (int i = 0; i < was.Length; i++)
            Assert.True(Vector3.Distance(paused[i], was[i]) <= Vector3.Distance(moved, from) + 1e-3f, $"node {i} moved {Vector3.Distance(paused[i], was[i]):0.00}");

        for (int f = 0; f < 120; f++)
        {
            rope.Step(0, moved, anchor, 140, sea);
            Assert.True(paused.AsSpan().SequenceEqual(rope.Nodes), $"the rope moved on in paused frame {f}");
        }
    }

    [Theory]
    [InlineData(1 / 30f)]
    [InlineData(0.2f)]
    public void AtAFasterGameItKeepsUpWithItsEnds(float frame)
    {
        // A frame's game seconds at a speed of 2 or 3: an end moving 150 units/s, the rope round nothing, its nodes within its reach.
        var rope = new Rope(24);
        var water = Sea(surface: 1000, floor: -500);
        for (float t = 0; t < 20; t += frame)
        {
            Vector3 from = new(0, 0, 150 * t), to = new(0, -100, 150 * t - 30);
            rope.Step(frame, from, to, 140, water);
            Assert.All(rope.Nodes.ToArray(), p => Assert.True(float.IsFinite(p.X + p.Y + p.Z)));
            Assert.All(rope.Nodes.ToArray(), p => Assert.True(Vector3.Distance(p, from) <= 141 && Vector3.Distance(p, to) <= 141, $"a node left behind at {p}"));
        }

        Assert.InRange(Measured(rope), 140 * 0.97f, 140 * 1.03f);
    }
}
