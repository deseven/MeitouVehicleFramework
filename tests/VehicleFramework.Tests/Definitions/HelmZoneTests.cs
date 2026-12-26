using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// The helmsman's zones round a hull (<see cref="HelmZones"/>): points given in the hull's own measures (beams out from its side, lengths
/// astern of its stern) fall in the same zone for a kayak, a boat, a ship and a 90 m barge; without thrusters there is no strafe zone; a zone
/// taken holds a point a little past its border and lets go of it further out.
/// </summary>
public class HelmZoneTests
{
    /// <summary>
    /// Body boxes (beam, height, length; units) from a kayak to a 90 m barge.
    /// </summary>
    public static TheoryData<Vector3> Hulls => [new Vector3(8, 4, 45), new Vector3(25, 15, 80), new Vector3(60, 40, 220), new Vector3(280, 55, 906)];

    /// <summary>
    /// A point beside the hull: <paramref name="beams"/> out from its side (negative: inside it), <paramref name="along"/> lengths from its
    /// middle (+ toward the bow), on the starboard or port side.
    /// </summary>
    static Vector2 Beside(Vector3 size, float beams, float along, float side = 1) =>
        new(side * (size.X / 2 + beams * size.X), along * size.Z);

    /// <summary>
    /// The same a share <paramref name="reaches"/> of the strafe zone's reach out from the side, and <paramref name="beams"/> further.
    /// </summary>
    static Vector2 Out(Vector3 size, float reaches, float along = 0, float side = 1, float beams = 0) =>
        Beside(size, reaches * HelmZones.Reach(size) / size.X + beams, along, side);

    /// <summary>
    /// A point a share <paramref name="depths"/> of the astern zone's depth astern of the stern, and <paramref name="beams"/> further.
    /// </summary>
    static Vector2 Astern(Vector3 size, float depths, float beams = 0) => new(0, -size.Z / 2 - depths * HelmZones.Depth(size) - beams * size.X);

    static Vector2 Ahead(Vector3 size, float lengths) => new(0, size.Z / 2 + lengths * size.Z);

    [Theory]
    [MemberData(nameof(Hulls))]
    public void Abeam_is_strafed_to_with_thrusters_and_navigated_to_without(Vector3 size)
    {
        foreach (float side in (float[])[1, -1])
        foreach (float reaches in (float[])[0.05f, 0.5f, 0.97f])
        foreach (float along in (float[])[-0.45f, 0, 0.45f])
        {
            Assert.Equal(Helm.Strafe, HelmZones.Of(Out(size, reaches, along, side), size, strafes: true));
            Assert.Equal(Helm.Navigate, HelmZones.Of(Out(size, reaches, along, side), size, strafes: false));
        }
    }

    [Theory]
    [MemberData(nameof(Hulls))]
    public void Close_astern_is_backed_to_with_thrusters_or_without(Vector3 size)
    {
        foreach (float depths in (float[])[0.05f, 0.5f, 0.95f])
        foreach (bool strafes in (bool[])[true, false])
            Assert.Equal(Helm.Astern, HelmZones.Of(Astern(size, depths), size, strafes));
    }

    [Theory]
    [MemberData(nameof(Hulls))]
    public void Ahead_far_astern_and_far_abeam_are_navigated_to(Vector3 size)
    {
        foreach (bool strafes in (bool[])[true, false])
        {
            Assert.Equal(Helm.Navigate, HelmZones.Of(Ahead(size, 0.05f), size, strafes));
            Assert.Equal(Helm.Navigate, HelmZones.Of(Ahead(size, 3), size, strafes));
            Assert.Equal(Helm.Navigate, HelmZones.Of(Astern(size, 1, 0.05f), size, strafes));
            Assert.Equal(Helm.Navigate, HelmZones.Of(Astern(size, 3), size, strafes));
            Assert.Equal(Helm.Navigate, HelmZones.Of(Out(size, 1.03f), size, strafes));
            Assert.Equal(Helm.Navigate, HelmZones.Of(Out(size, 1.03f, side: -1), size, strafes));
        }
    }

    [Theory]
    [MemberData(nameof(Hulls))]
    public void A_point_on_the_hull_is_aboard(Vector3 size)
    {
        foreach (bool strafes in (bool[])[true, false])
        foreach (var point in (Vector2[])[Vector2.Zero, Beside(size, -0.1f, 0.4f), Beside(size, -0.9f, -0.49f), new(0, size.Z / 2)])
            Assert.Equal(Helm.Aboard, HelmZones.Of(point, size, strafes));
    }

    [Theory]
    [MemberData(nameof(Hulls))]
    public void The_side_zones_are_bounded_by_lines_at_45_degrees_from_the_corners(Vector3 size)
    {
        float l = size.Z / 2, b = size.X;
        // A beam out from the side the zone reaches a beam past the bow and the stern.
        var x = size.X / 2 + b;
        Assert.Equal(Helm.Strafe, HelmZones.Of(new Vector2(x, l + 0.95f * b), size, true));
        Assert.Equal(Helm.Navigate, HelmZones.Of(new Vector2(x, l + 1.05f * b), size, true));
        Assert.Equal(Helm.Strafe, HelmZones.Of(new Vector2(-x, -l - 0.95f * b), size, true));
        // Past that line astern the point is the astern zone's, with thrusters or not.
        Assert.Equal(Helm.Astern, HelmZones.Of(new Vector2(-x, -l - 1.05f * b), size, true));
        Assert.Equal(Helm.Astern, HelmZones.Of(new Vector2(x, -l - 1.05f * b), size, false));
    }

    [Theory]
    [MemberData(nameof(Hulls))]
    public void The_astern_zone_ends_as_wide_as_the_hull_and_both_side_zones(Vector3 size)
    {
        float depth = 0.95f * HelmZones.Depth(size), reach = HelmZones.Reach(size);
        Assert.True(depth > reach, "too short and wide: the wedge does not open that far");
        Assert.Equal(Helm.Astern, HelmZones.Of(new Vector2(size.X / 2 + 0.97f * reach, -size.Z / 2 - depth), size, true));
        Assert.Equal(Helm.Navigate, HelmZones.Of(new Vector2(size.X / 2 + 1.03f * reach, -size.Z / 2 - depth), size, true));
    }

    [Theory]
    [MemberData(nameof(Hulls))]
    public void A_zone_taken_holds_a_point_just_past_its_border(Vector3 size)
    {
        // Just past the side zone's outer edge, and just ahead of its fore line.
        foreach (var point in (Vector2[])[Out(size, 1, beams: 0.1f), new(size.X / 2 + size.X, size.Z / 2 + 1.15f * size.X)])
        {
            Assert.Equal(Helm.Navigate, HelmZones.Of(point, size, true));
            Assert.Equal(Helm.Strafe, HelmZones.Of(point, size, true, Helm.Strafe));
            Assert.Equal(Helm.Navigate, HelmZones.Of(point, size, false, Helm.Strafe));
        }

        // Just past the astern zone's end, and just over its border with a side zone.
        var far = Astern(size, 1, 0.1f);
        Assert.Equal(Helm.Navigate, HelmZones.Of(far, size, true));
        Assert.Equal(Helm.Astern, HelmZones.Of(far, size, true, Helm.Astern));
        var corner = new Vector2(size.X / 2 + 0.5f * size.X, -size.Z / 2 - 0.4f * size.X);
        Assert.Equal(Helm.Strafe, HelmZones.Of(corner, size, true));
        Assert.Equal(Helm.Astern, HelmZones.Of(corner, size, true, Helm.Astern));
        Assert.Equal(Helm.Strafe, HelmZones.Of(new Vector2(size.X / 2 + 0.5f * size.X, -size.Z / 2 - 0.6f * size.X), size, true, Helm.Strafe));

        // Well past them it lets go.
        Assert.Equal(Helm.Navigate, HelmZones.Of(Out(size, 1, beams: 0.6f), size, true, Helm.Strafe));
        Assert.Equal(Helm.Navigate, HelmZones.Of(new Vector2(0, -size.Z / 2 - HelmZones.Depth(size, held: true) - 1), size, true, Helm.Astern));
        Assert.Equal(Helm.Astern, HelmZones.Of(new Vector2(size.X / 2 + 0.5f * size.X, -size.Z / 2 - 1.2f * size.X), size, true, Helm.Strafe));
    }

    [Fact]
    public void The_zones_are_one_and_a_half_beams_and_lengths_and_no_less_than_five_and_ten_metres()
    {
        Vector3 kayak = new(8, 4, 45), ship = new(60, 40, 220), barge = new(280, 55, 906);
        Assert.Equal((420, 90, 50), (HelmZones.Reach(barge), HelmZones.Reach(ship), HelmZones.Reach(kayak)));
        Assert.Equal((1359, 330, 100), (HelmZones.Depth(barge), HelmZones.Depth(ship), HelmZones.Depth(kayak)));
        // One backing already goes on for 2 m more at least: at 10 m the point asks for full power just there.
        Assert.Equal((1429, 350, 120), (HelmZones.Depth(barge, held: true), HelmZones.Depth(ship, held: true), HelmZones.Depth(kayak, held: true)));
    }

    [Fact]
    public void The_zones_follow_the_hull_round()
    {
        var size = new Vector3(60, 40, 220);
        var position = new Vector3(1000, 5, -400);
        // Turned to face the world's +x: its starboard (+x of its own) is then the world's -z.
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var across = Vector3.Transform(Vector3.UnitX, rotation);
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        Assert.Equal(Helm.Strafe, HelmZones.Of(position + across * 90, position, rotation, size, true));
        Assert.Equal(Helm.Astern, HelmZones.Of(position - forward * 200, position, rotation, size, true));
        Assert.Equal(Helm.Navigate, HelmZones.Of(position + forward * 200, position, rotation, size, true));
    }
}
