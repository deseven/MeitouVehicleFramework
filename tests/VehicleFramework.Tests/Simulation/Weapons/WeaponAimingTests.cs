using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A carriage's aiming as properties (<see cref="WeaponAiming"/>): it stays within its limits and bears on nothing outside them, never turns
/// more than a step, turns all round the short way and a limited one never through its dead zone, and comes to rest; whether it can bear on
/// an aim is where it settles, its weapons then pointing along the aim; a lofted aim bears on
/// the target's bearing at its elevation.
/// </summary>
public class WeaponAimingTests
{
    const float Step = 0.05f, Distance = 500, Slack = 1e-4f;

    /// <summary>
    /// A carriage that turns 0.6 to the left and 0.9 to the right, tilts 0.2 down and 0.5 up, its pivot and elbow off the station's point.
    /// </summary>
    static readonly CarriageDefinition Limited = new()
    {
        Left = 0.6f, Right = 0.9f, Down = 0.2f, Up = 0.5f, Pivot = new Vector3(1, 2, -1), Elbow = new Vector3(0, 3, 2),
    };

    static readonly CarriageDefinition AllRound = new() { Down = 0.3f, Up = 1 };

    /// <summary>
    /// A point <see cref="Distance"/> from the pivot at <paramref name="yaw"/> and <paramref name="pitch"/>.
    /// </summary>
    static Vector3 Aim(CarriageDefinition carriage, float yaw, float pitch) =>
        carriage.Pivot + Distance * new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));

    /// <summary>
    /// Turns toward <paramref name="aim"/> until it no longer moves; how far off it points then (degrees). Every step stays within the limits
    /// and is no larger than <see cref="Step"/>.
    /// </summary>
    static float Settle(CarriageDefinition carriage, Vector3 aim, ref float yaw, ref float pitch)
    {
        float off = 180;
        for (int i = 0; i < 400; i++)
        {
            var (y0, p0) = (yaw, pitch);
            off = WeaponAiming.Turn(carriage, aim, ref yaw, ref pitch, Step);
            Assert.True(MathF.Abs(MathF.IEEERemainder(yaw - y0, MathF.Tau)) <= Step + Slack, $"turned {yaw - y0}");
            Assert.True(MathF.Abs(pitch - p0) <= Step + Slack, $"tilted {pitch - p0}");
            Assert.InRange(pitch, -carriage.Down - Slack, carriage.Up + Slack);
            if (carriage.Left < MathF.PI || carriage.Right < MathF.PI) Assert.InRange(yaw, -carriage.Left - Slack, carriage.Right + Slack);
        }

        Assert.Equal(off <= 1, WeaponAiming.Bears(carriage, aim, 1));
        return off;
    }

    [Fact]
    public void AWeaponOnABorneCarriagePointsAlongTheAim()
    {
        var weapon = GunWeapon.Of(new GunDefinition());
        var place = new WeaponPlace(new Vector3(1.5f, 0.5f, 4)) { Weapon = weapon };
        var definition = new WeaponStationDefinition("arm", new Vector3(10, 4, 0), 0.3f) { Carriage = Limited, Places = [place] };
        var station = new WeaponStation("arm", definition, -1, [new MountedWeapon(weapon, place, 0)]);
        float yaw = 0, pitch = 0;
        Settle(Limited, Aim(Limited, 0.5f, -0.1f), ref yaw, ref pitch);

        var frame = WeaponAiming.Weapon(station, 0, [yaw, pitch], WeaponAiming.Station(definition));

        var way = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, WeaponAiming.Riding(Limited, yaw, pitch) * WeaponAiming.Station(definition)));
        Assert.Equal(1, Vector3.Dot(Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, frame)), way), 5);
        Assert.Equal(Vector3.Transform(place.Position, WeaponAiming.Riding(Limited, yaw, pitch) * WeaponAiming.Station(definition)), frame.Translation);
    }

    [Theory]
    [InlineData(-0.5f, 0.4f)]
    [InlineData(0.8f, -0.15f)]
    public void AnAimWithinTheLimitsIsReachedAndBorne(float yaw, float pitch)
    {
        float y = 0, p = 0;

        float off = Settle(Limited, Aim(Limited, yaw, pitch), ref y, ref p);

        Assert.True(off < 0.05f, $"off by {off} degrees");
    }

    [Theory]
    [InlineData(-0.8f, 0)]
    [InlineData(0, 0.8f)]
    [InlineData(0.2f, -0.5f)]
    [InlineData(3, 0)]
    public void AnAimOutsideTheLimitsIsNeverBorne(float yaw, float pitch)
    {
        float y = 0, p = 0;

        float off = Settle(Limited, Aim(Limited, yaw, pitch), ref y, ref p);

        Assert.True(off > 5, $"only {off} degrees off an aim in its dead zone");
    }

    [Fact]
    public void AnAllRoundCarriageTurnsTheShortWayAcrossBehind()
    {
        float yaw = 3, pitch = 0;

        WeaponAiming.Turn(AllRound, Aim(AllRound, -3, 0), ref yaw, ref pitch, Step);

        Assert.Equal(Step, MathF.IEEERemainder(yaw - 3, MathF.Tau), 4);
        Assert.True(Settle(AllRound, Aim(AllRound, -3, 0), ref yaw, ref pitch) < 0.05f);
    }

    [Fact]
    public void ALimitedCarriageGoesRoundTheLongWayRatherThanThroughItsDeadZone()
    {
        var wide = new CarriageDefinition { Left = 3, Right = 3 };
        float yaw = 2.9f, pitch = 0;

        WeaponAiming.Turn(wide, Aim(wide, -2.9f, 0), ref yaw, ref pitch, Step);

        Assert.Equal(2.9f - Step, yaw, 4);
    }

    [Fact]
    public void ACarriageWithNoTargetComesBackToItsRestStepByStep()
    {
        foreach (var carriage in new[] { Limited, AllRound })
        {
            float yaw = carriage == AllRound ? -3.1f : 0.85f, pitch = 0.45f;
            for (int i = 0; i < 200; i++)
            {
                var (y0, p0) = (yaw, pitch);
                WeaponAiming.Rest(carriage, ref yaw, ref pitch, Step);
                Assert.True(MathF.Abs(MathF.IEEERemainder(yaw - y0, MathF.Tau)) <= Step + Slack);
                Assert.True(MathF.Abs(pitch - p0) <= Step + Slack);
            }

            Assert.Equal((0f, 0f), (yaw, pitch));
        }
    }

    [Theory]
    [InlineData(0.5f, 0.4f)]
    [InlineData(-0.4f, 0.8f)]
    public void ALoftedAimBearsOnTheTargetsBearingAtItsElevationWhereverTheTargetStands(float bearing, float elevation)
    {
        var lofted = AllRound with { Pivot = new Vector3(1, 2, -1), Elbow = new Vector3(0, 3, 2) };
        foreach (float height in new[] { -50f, 0, 80 })
            foreach (float distance in new[] { 30f, 300, 3000 })
            {
                var target = lofted.Pivot + new Vector3(MathF.Sin(bearing) * distance, height, MathF.Cos(bearing) * distance);
                var aim = WeaponAiming.Lofted(lofted, target, elevation);
                var (yaw, pitch) = WeaponAiming.Want(lofted, aim);

                Assert.Equal(bearing, yaw, 3);
                Assert.Equal(elevation, pitch, 3);
                Assert.True(WeaponAiming.Bears(lofted, aim, 0.5f));
            }
    }
}
