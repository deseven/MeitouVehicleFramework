using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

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
    public void The_zones_lie_the_same_round_hulls_of_every_size(Vector3 size)
    {
        void Is(Helm helm, Vector2 point, bool? strafes = null)
        {
            foreach (bool s in (bool[])[true, false])
                if (strafes is null || strafes == s) Assert.Equal(helm, HelmZones.Of(point, size, s));
        }

        foreach (float side in (float[])[1, -1])
        foreach (float reaches in (float[])[0.05f, 0.5f, 0.97f])
        foreach (float along in (float[])[-0.45f, 0, 0.45f])
        {
            Is(Helm.Strafe, Out(size, reaches, along, side), strafes: true);
            Is(Helm.Navigate, Out(size, reaches, along, side), strafes: false);
        }

        foreach (float depths in (float[])[0.05f, 0.5f, 0.95f]) Is(Helm.Astern, Astern(size, depths));
        foreach (var far in (Vector2[])[Ahead(size, 0.05f), Ahead(size, 3), Astern(size, 1, 0.05f), Astern(size, 3), Out(size, 1.03f), Out(size, 1.03f, side: -1)])
            Is(Helm.Navigate, far);
        foreach (var on in (Vector2[])[Vector2.Zero, Beside(size, -0.1f, 0.4f), Beside(size, -0.9f, -0.49f), new(0, size.Z / 2)])
            Is(Helm.Aboard, on);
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

        // Just past the astern zone's end.
        var far = Astern(size, 1, 0.1f);
        Assert.Equal(Helm.Navigate, HelmZones.Of(far, size, true));
        Assert.Equal(Helm.Astern, HelmZones.Of(far, size, true, Helm.Astern));

        // Well past them it lets go.
        Assert.Equal(Helm.Navigate, HelmZones.Of(Out(size, 1, beams: 0.6f), size, true, Helm.Strafe));
        Assert.Equal(Helm.Navigate, HelmZones.Of(new Vector2(0, -size.Z / 2 - HelmZones.Depth(size, held: true) - 1), size, true, Helm.Astern));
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
