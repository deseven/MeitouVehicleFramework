using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The hulls with anchors and the sea of the anchors' tests.
/// </summary>
static class AnchorSea
{
    /// <summary>
    /// A 40 m, 400 t ship with two anchors at its bow (no ramp).
    /// </summary>
    public static readonly VehicleDefinition Ship = TestHulls.Ship with
    {
        Hull = TestHulls.Ship.Hull! with
        {
            Anchors = new AnchorGear { Places = [new AnchorPlace(new Vector3(-20, 15, 190)), new AnchorPlace(new Vector3(20, 15, 190))], Size = 20, ChainLength = 800 },
        },
    };

    /// <summary>
    /// The test boat with a ramp at its bow and an anchor beside it, as a landing craft has.
    /// </summary>
    public static readonly VehicleDefinition Lander = TestVehicles.BoatDefinition with
    {
        Ramp = new RampDefinition(new Vector3(0, 1, 18), 8, 6) { AtFront = true, Seconds = 1 },
        Hull = new WaterHull { Draft = TestVehicles.BoatDraft, Anchors = new AnchorGear { Places = [new AnchorPlace(new Vector3(4, 2, 16))], Size = 3, ChainLength = 500 } },
    };

    public static VehicleDefinition Anchored(this VehicleDefinition d, Func<AnchorGear, AnchorGear> gear) =>
        d with { Hull = d.Hull! with { Anchors = gear(d.Hull.Anchors!) } };

    /// <summary>
    /// A sea 30 m deep, or over a bed at <paramref name="bed"/>'s height, read each time.
    /// </summary>
    public static SimWorld Sea(VehicleDefinition hull, IHullWaves? waves = null, Func<float>? bed = null, byte[]? save = null) =>
        HullRide.Sea(hull, waves, bed is null ? null : (_, _) => bed() - SimWorld.Ground, save);

    public static void Order(SimWorld sim, Vehicle v, bool drop, float seconds = 0.1f)
    {
        sim.Send(tick => new AnchorOrder(v.Id, drop) { Tick = tick });
        sim.RunSeconds(seconds);
    }

    /// <summary>
    /// Runs until every anchor of <paramref name="v"/> is down, at most <paramref name="seconds"/>.
    /// </summary>
    public static void UntilDown(SimWorld sim, Vehicle v, float seconds = 40)
    {
        for (float t = 0; t < seconds && !VehicleAnchors.Anchored(v); t += sim.World.TickSeconds) sim.Run(1);
        Assert.True(VehicleAnchors.Anchored(v), "the anchors never got down");
    }

    /// <summary>
    /// A hull spawned on the deep sea, its anchors down.
    /// </summary>
    public static (SimWorld Sim, Vehicle Hull) Moored(VehicleDefinition d)
    {
        var sim = Sea(d);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(3);
        Order(sim, v, drop: true);
        UntilDown(sim, v);
        return (sim, v);
    }

    public static float Leash(Vehicle v) => VehicleAnchors.LeashOf(v.Definition, v.Definition.Hull!.Anchors!);

    /// <summary>
    /// How far each hawse of <paramref name="v"/> lies across the water from over its anchor, the farthest (units).
    /// </summary>
    public static float Stray(Vehicle v)
    {
        float most = 0;
        for (int i = 0; i < v.Anchors.Length; i++)
        {
            var off = VehicleAnchors.View(v, i).Hawse - v.Anchors[i].Position;
            most = MathF.Max(most, new Vector2(off.X, off.Z).Length());
        }

        return most;
    }

    public static Vector3 Flat(Vector3 v) => Vector3.Normalize(v with { Y = 0 });

    public static float Up(Vehicle v) => Vector3.Transform(Vector3.UnitY, v.Rotation).Y;

    /// <summary>
    /// <paramref name="v"/>'s order along a fixed way straight to <paramref name="goal"/>: the test sea has no chart to search.
    /// </summary>
    public static void Way(Vehicle v, Vector3 goal)
    {
        v.Route.Set(goal);
        (v.Route.Path, v.Route.Trailing) = ([goal], true);
    }
}
