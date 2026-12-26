using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The movement marker of a driven vehicle: when it is what, its colour, and the arrow's and the stop sign's form and turn
/// (<see cref="VehicleMarker"/>, <see cref="CourseArrow"/>, <see cref="StopSign"/>).
/// </summary>
public class VehicleMarkerTests
{
    [Fact]
    public void ItShowsTheCourseWhileSteeredAndUntilItHasFadedButNotWhereItIsPutDownAnew()
    {
        var look = MarkerLook.Stock;
        float before = 0;
        MarkerLook Frame(bool driven, bool steered, float strength)
        {
            (look, before) = (VehicleMarker.Next(look, driven, steered, strength, before), strength);
            return look;
        }

        // The button down, not yet held; then held; then up: direct control lasts a little, the marker fades longer, whoever is selected then.
        Assert.Equal(MarkerLook.Order, Frame(true, false, 0.98f));
        Assert.Equal(MarkerLook.Order, Frame(true, false, 0.98f));
        Assert.Equal(MarkerLook.Steered, Frame(true, true, 0.98f));
        Assert.Equal(MarkerLook.Steered, Frame(true, true, 0.6f));
        Assert.Equal(MarkerLook.Steered, Frame(true, false, 0.5f));
        Assert.Equal(MarkerLook.Steered, Frame(false, false, 0.2f));

        // A click before it is gone, and one for somebody on foot.
        Assert.Equal(MarkerLook.Order, Frame(true, false, 0.98f));
        Assert.Equal(MarkerLook.Order, Frame(true, false, 0.5f));
        Assert.Equal(MarkerLook.Stock, Frame(false, false, 0.98f));
    }

    [Fact]
    public void ItIsAsBrightAndAsClearAsThePassItIsDrawnIn()
    {
        var open = VehicleMarker.Tint(new Vector4(0.612f, 0.694f, 0.529f, 1));
        var hidden = VehicleMarker.Tint(new Vector4(0.306f, 0.347f, 0.2645f, 0.3f));
        Assert.True(open.Z > 0.9f && open.Z > 1.5f * open.X && open.Z > 1.5f * open.Y, $"{open}");
        Assert.Equal(open.Z / 2, hidden.Z, 0.01f);
        Assert.Equal((1f, 0.3f), (open.W, hidden.W));
    }

    static Vector2 Way(float degrees) => new(MathF.Sin(degrees * MathF.PI / 180), MathF.Cos(degrees * MathF.PI / 180));

    /// <summary>
    /// The corners of the head's seven triangles.
    /// </summary>
    const int HeadCorners = 21;

    /// <summary>
    /// The arrow as it lies in the world: which way its tail and its head point.
    /// </summary>
    static (Vector2 Tail, Vector2 Head) Lying(int bend, float turn)
    {
        var data = CourseArrow.Make(bend * CourseArrow.Step);
        var points = Enumerable.Range(0, data.Length / 6).Select(i => new Vector3(data[i * 6], data[i * 6 + 1], data[i * 6 + 2])).ToList();
        // The tail's end comes first, its first two corners across it. The head comes last, the first two of its corners its base; the tip is at the origin.
        var across = points[0] - points[1];
        var head = -(points[^HeadCorners] + points[^(HeadCorners - 1)]) / 2;
        return (Flat(new Vector3(-across.Z, 0, across.X)), Flat(head));

        Vector2 Flat(Vector3 way)
        {
            var turned = Vector3.TransformNormal(way, Matrix4x4.CreateRotationY(turn));
            return Vector2.Normalize(new Vector2(turned.X, turned.Z));
        }
    }

    [Theory]
    [InlineData(0, 0)]       // ahead
    [InlineData(180, 180)]   // straight back
    [InlineData(90, 90)]     // sideways
    [InlineData(0, 62)]
    [InlineData(200, 160)]
    [InlineData(-30, 100)]
    [InlineData(10, 188)]
    public void ItsTailPointsTheWayItSetsOffAndItsHeadTheWayItEndsUp(float from, float to)
    {
        var (bend, turn) = VehicleMarker.Arrow(new SteeredCourse(Way(from), Way(to)));
        Assert.InRange(bend, -CourseArrow.Bends, CourseArrow.Bends);
        Assert.Equal(from == to, bend == 0);
        var (tail, head) = Lying(bend, turn);
        Assert.True(Vector2.Dot(head, Way(to)) > 0.9999f, $"head {head} for {Way(to)}");
        Assert.True(Vector2.Dot(tail, Way(from)) > 0.998f, $"tail {tail} for {Way(from)}");
    }

    [Theory]
    [InlineData(0, -50, 100)]
    [InlineData(80, -80, -20)]
    [InlineData(-300, -10, 40)]
    [InlineData(0, -100, 0)]
    [InlineData(60, 20, 0)]
    public void ItIsNeverLookedAtFromTheSide(float x, float y, float z)
    {
        var at = new Vector3(x, y, z);
        var up = Vector3.TransformNormal(Vector3.UnitY, VehicleMarker.Tilt(at));
        Assert.True(Vector3.Dot(up, -Vector3.Normalize(at)) > 0.64f, $"up {up}");
        // Tilted only as far as it takes, straight toward the eye.
        Assert.Equal(-Vector3.Normalize(at).Y > 0.65f, up == Vector3.UnitY);
        Assert.Equal(0, Vector3.Dot(up, Vector3.Cross(Vector3.UnitY, at)) / at.Length(), 0.001f);
    }

    [Fact]
    public void EveryBendsFacesLookUpAndItsTipIsAtItsPoint()
    {
        for (int bend = -CourseArrow.Bends; bend <= CourseArrow.Bends; bend++)
        {
            var corners = Corners(CourseArrow.Make(bend * CourseArrow.Step));
            Assert.All(corners, p => Assert.InRange(p.Length(), 0, 1.1f));
            Assert.Contains(Vector3.Zero, corners);
        }
    }

    /// <summary>
    /// The lit part is the head and the share of the shaft next to it that the power is, the rest one dark piece from the tail's end on.
    /// </summary>
    [Theory]
    [InlineData(0.01f)]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(0.9f)]
    [InlineData(1)]
    public void AsMuchOfItsTailIsLitAsItIsDrivenHard(float power)
    {
        // To a piece of it and the slope of its end.
        const float Piece = 0.03f;
        int dark = CourseArrow.Unlit(power);
        var straight = Corners(CourseArrow.Make(0));
        Assert.Equal(0, dark % 3);
        Assert.True(dark <= straight.Count - HeadCorners);
        // A straight one lies along z, its tail's end at -1.
        float tail = straight.Min(p => p.Z), head = straight[^HeadCorners].Z, cut = float.Lerp(head, tail, power);
        Assert.All(straight[..dark], p => Assert.True(p.Z < cut + Piece, $"dark at {p.Z}, lit from {cut}"));
        Assert.All(straight[dark..], p => Assert.True(p.Z > cut - Piece, $"lit at {p.Z}, dark to {cut}"));
        Assert.Equal(power == 1, dark == 0);

        // A bent one is cut across its shaft too: the two parts meet in one line.
        var bent = Corners(CourseArrow.Make(CourseArrow.Bends * CourseArrow.Step));
        if (dark > 0) Assert.InRange(bent[..dark].Intersect(bent[dark..]).Count(), 4, 6);
    }

    [Fact]
    public void TheStopSignsFacesLookUpAndItStandsRoundItsPointWithASideAcrossTheView()
    {
        var corners = Corners(StopSign.Make());
        var middle = corners.Aggregate(Vector3.Zero, (sum, p) => sum + p) / corners.Count;
        Assert.True(new Vector2(middle.X, middle.Z).Length() < 0.001f, $"{middle}");
        Assert.Equal(StopSign.Outer, corners.Max(p => p.Z), 0.001f);
        Assert.Equal(StopSign.Outer, corners.Max(p => p.X), 0.001f);

        var at = new Vector3(30, -50, -80);
        var side = Vector3.TransformNormal(Vector3.UnitZ, Matrix4x4.CreateRotationY(VehicleMarker.Facing(at)));
        Assert.True(Vector3.Dot(side, Vector3.Normalize(at with { Y = 0 })) > 0.9999f, $"{side}");
    }

    /// <summary>
    /// The corners of a mesh's triangles, each of which looks up and has the normal of its face.
    /// </summary>
    static List<Vector3> Corners(float[] data)
    {
        Assert.Equal(0, data.Length % 18);
        var corners = new List<Vector3>();
        for (int t = 0; t < data.Length; t += 18)
        {
            Vector3 At(int k) => new(data[t + k * 6], data[t + k * 6 + 1], data[t + k * 6 + 2]);
            Vector3 Normal(int k) => new(data[t + k * 6 + 3], data[t + k * 6 + 4], data[t + k * 6 + 5]);
            var face = Vector3.Normalize(Vector3.Cross(At(1) - At(0), At(2) - At(0)));
            for (int k = 0; k < 3; k++)
            {
                Assert.True(Vector3.Dot(face, Normal(k)) > 0.99f && face.Y > 0, $"triangle {t / 18}: {face} against {Normal(k)}");
                corners.Add(At(k));
            }
        }

        return corners;
    }
}
