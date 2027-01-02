using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// An anchor chain beside its ship (<see cref="RopeLoft"/>): never drawn in the hull as that swings round on it or hauls it up along its plating.
/// </summary>
public class RopeObstacleTests
{
    const float Gravity = 98.1f, Frame = 1 / 60f, Radius = 0.5f, Hole = 1;

    /// <summary>
    /// A ship with a fine, raked bow, a V bottom, a narrower transom and a forecastle.
    /// </summary>
    static readonly VehicleDefinition Ship = Simulation.TestVehicles.BoatDefinition with
    {
        Size = new Vector3(80, 50, 400), Mass = 400_000, Health = 5000, Power = VehiclePower.Engine(4_000_000),
        Hull = new WaterHull
        {
            Draft = 15,
            Form = new HullForm { Deadrise = 0.2f, Entrance = 0.5f, BowRise = 0.1f, Transom = 0.6f, Sheer = [new(-200, 25), new(140, 25), new(200, 45)] },
        },
    };

    static RopeLoft Hull()
    {
        var shape = HullShape.Of(Ship);
        return RopeLoft.Of([.. shape.Vertices.Select(v => v with { Z = v.Z - shape.Shift })], shape.Triangles);
    }

    static Rope Chain() => new(24) { Radius = Radius, Clear = Hole };

    /// <summary>
    /// A hawse in the hull's plating: <paramref name="inside"/> moved out to its surface.
    /// </summary>
    static Vector3 Hawse(RopeShape hull, Vector3 inside)
    {
        hull.Out(ref inside, 0);
        return inside;
    }

    static RopeMedium Sea(params RopeObstacle[] obstacles) => new(Gravity, (_, _) => 1000, (_, _) => -200) { Obstacles = obstacles };

    /// <summary>
    /// Whether <paramref name="point"/> lies inside <paramref name="obstacle"/> or nearer to it than <paramref name="margin"/>.
    /// </summary>
    static bool Within(RopeObstacle obstacle, Vector3 point, float margin) => obstacle.Out(ref point, margin);

    /// <summary>
    /// The points of the rope that lie in the obstacle deeper than a tenth of its radius, nodes and the pieces between them (ten points each),
    /// but on its first piece (out through the hole of its hawse).
    /// </summary>
    static List<Vector3> Inside(Rope rope, RopeObstacle obstacle)
    {
        var nodes = rope.Nodes.ToArray();
        var found = new List<Vector3>();
        for (int i = 1; i + 1 < nodes.Length; i++)
            for (int k = 0; k < 10; k++)
            {
                var p = Vector3.Lerp(nodes[i], nodes[i + 1], k / 10f);
                if (Within(obstacle, p, -Radius / 10)) found.Add(p);
            }

        return found;
    }

    [Fact]
    public void LoftHoldsTheHullsShape()
    {
        var shape = HullShape.Of(Ship);
        var hull = new RopeObstacle(Hull(), Vector3.Zero, Quaternion.Identity);
        int faces = 0, held = 0;
        var missed = new List<string>();
        for (int t = 0; t < shape.Triangles.Length; t += 3)
        {
            var (a, b, c) = (shape.Vertices[shape.Triangles[t]], shape.Vertices[shape.Triangles[t + 1]], shape.Vertices[shape.Triangles[t + 2]]);
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() < 1e-6f) continue;

            // Just inside each face's middle, and well outside it.
            var middle = (a + b + c) / 3 - new Vector3(0, 0, shape.Shift);
            normal = Vector3.Normalize(normal);
            faces++;
            if (Within(hull, middle - normal * 0.5f, 0)) held++;
            else missed.Add($"{middle} n{normal}");
            Assert.False(Within(hull, middle + normal * 6, 0), $"a point 6 out of a face at {middle} is taken for the hull");
        }

        Assert.True(held >= faces * 0.99f, $"only {held} of {faces} points inside the faces are held: " + string.Join("; ", missed.Take(30)));
    }

    [Fact]
    public void StaysOutAsTheHullSwingsOverItAndAfterATeleport()
    {
        var shape = Hull();
        var rope = Chain();
        var hawseLocal = Hawse(shape, new Vector3(10, 15, 150));
        var anchor = new Vector3(60, -150, 260);
        RopeObstacle hull = default;

        // The hull swings half round on its anchor in 8 s, its bow carried over the chain to the other side.
        for (float t = 0; t < 10; t += Frame)
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * MathF.Min(1, t / 8));
            hull = new RopeObstacle(shape, Vector3.Zero, turn);
            var hawse = Vector3.Transform(hawseLocal, turn);
            rope.Step(Frame, hawse, anchor, 240, Sea(hull));
            var nodes = rope.Nodes.ToArray();
            for (int n = 1; n + 1 < nodes.Length; n++)
            {
                var p = nodes[n];
                Assert.False(Within(hull, nodes[n], -Radius / 10), $"node {n} inside the hull at {t:0.00} s: {p}, {Vector3.Distance(p, nodes[0]):0.00} from the hawse, out to {(hull.Out(ref p, 0) ? p : default)}");
            }
        }

        Assert.Empty(Inside(rope, hull));

        // Put somewhere else at once (laid again straight through the hull), then a moment to settle.
        var moved = new RopeObstacle(shape, new Vector3(5000, 0, 0), Quaternion.Identity);
        for (float t = 0; t < 1; t += Frame)
            rope.Step(Frame, moved.Position + hawseLocal, moved.Position + new Vector3(-90, -150, 120), 260, Sea(moved));

        Assert.Empty(Inside(rope, moved));
    }

    /// <summary>
    /// A long box of a hull with a flat, upright bow.
    /// </summary>
    static readonly Lazy<RopeLoft> s_barge = new(() =>
    {
        var shape = HullShape.Of(Ship with
        {
            Size = new Vector3(200, 80, 900),
            Hull = Ship.Hull! with { Draft = 32, Form = new HullForm { Deadrise = 0, Entrance = 0, BowRise = 0, Transom = 1, Sheer = [new(-450, 40), new(450, 52)] } },
        });
        return RopeLoft.Of([.. shape.Vertices.Select(v => v with { Z = v.Z - shape.Shift })], shape.Triangles);
    });

    /// <summary>
    /// Weighed from a hawse in a flat bow: broken out from a little to one side, ahead of the bow or under it, then hauled up right under the
    /// hawse, on the plating's very face, which the swell carries a few hundredths of a unit over the anchor and back. The chain keeps outside
    /// the plating all the way, about as long as asked, and never leaps from one frame to the next (its snapping taut is within the bound).
    /// </summary>
    [Theory]
    [InlineData(60, -2.5f)]
    [InlineData(20, 2.5f)]
    public void HauledUpAlongThePlatingItStaysOutsideAndStill(float fps, float ahead)
    {
        const float pitch = 2.1f, haul = 12;
        var rope = new Rope(24) { Radius = 0.45f * pitch, Clear = pitch };
        var random = new Random(1);
        var hawseLocal = Hawse(s_barge.Value, new Vector3(-62, 29, 440));
        var bed = new Vector3(-74, -56, hawseLocal.Z + ahead);
        List<Vector3> line = [], before = [];
        float t = 0, slack = 100, worstIn = 0, worstLong = 0, worstLeap = 0;
        string at = "";
        while (true)
        {
            // Frames of uneven length, as a game's are.
            float frame = (0.7f + 0.6f * random.NextSingle()) / fps;
            t += frame;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.0004f * MathF.Sin(9 * t));
            var hull = new RopeObstacle(s_barge.Value, Vector3.Zero, turn);
            var hawse = Vector3.Transform(hawseLocal, turn);
            float whole = Vector3.Distance(hawse, bed);
            slack -= haul * frame;
            float hung = MathF.Min(whole, slack);
            if (hung < 3 * pitch) break;

            // Broken out, it swings in under the hawse within half a second and hangs there.
            var anchor = slack > whole ? bed : Vector3.Lerp(bed, hawse with { Y = hawse.Y - hung }, MathF.Min(1, (whole - slack) / haul * 2));
            float asked = MathF.Max(slack, Vector3.Distance(hawse, anchor));
            rope.Step(frame, hawse, anchor, asked, new RopeMedium(Gravity, (_, _) => 0, (_, _) => bed.Y) { Obstacles = [hull] });
            rope.Smooth(4, line);
            if (t < 1) continue;

            // But for the hole at the hawse and the last link, at the anchor's own shackle.
            foreach (var point in line.Where(p => Vector3.Distance(p, hawse) > 1.5f * pitch && Vector3.Distance(p, anchor) > 1.5f * pitch))
            {
                var p = point;
                if (!hull.Out(ref p, 0.4f * pitch)) continue;

                float deep = Vector3.Distance(p, point);
                if (deep > worstIn) (worstIn, at) = (deep, $"{t:0.00} s, {asked:0.0} out");
            }

            worstLong = MathF.Max(worstLong, rope.Length - asked);
            if (before.Count == line.Count)
                for (int i = 0; i < line.Count; i++) worstLeap = MathF.Max(worstLeap, Vector3.Distance(line[i], before[i]) - 2 * haul * frame);
            before = [.. line];
        }

        Assert.True(worstIn < 0.2f, $"in the plating by {worstIn:0.00} at {at}");
        Assert.True(worstLong < 2, $"{worstLong:0.0} longer than asked");
        Assert.True(worstLeap < 3, $"leapt {worstLeap:0.0} in a frame");
    }
}
