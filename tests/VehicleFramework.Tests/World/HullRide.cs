using System.Globalization;
using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What the hull model's tests ride on and record: regular waves through the seam (<see cref="Waves"/>), a deep open sea, a hull's motion a
/// tick at a time (<see cref="Sample"/>), and its trace written for plotting when <c>HULL_TRACE_DIR</c> is set (<c>tools/hullplot.py --model</c>).
/// </summary>
static class HullRide
{
    /// <summary>
    /// Waves of one or more trains, each an amplitude (units), a length (units) and the way it runs (radians from +x toward +z), its period
    /// the deep water's for its length; a pure function of place and time. Between ticks they can be made <see cref="Scale"/> times as high, or
    /// <see cref="Gone"/>: nothing to read.
    /// </summary>
    public class Waves(params (float Amplitude, float Length, float Way)[] trains) : IHullWaves
    {
        public float Scale { get; set; } = 1;

        public bool Gone { get; set; }

        public float Height(float x, float z, double ticks)
        {
            double seconds = ticks / 30, sum = 0;
            foreach (var (a, length, way) in trains)
            {
                double period = Math.Sqrt(2 * Math.PI * length / VehiclePhysics.Gravity);
                sum += a * Math.Sin(2 * Math.PI * ((x * Math.Cos(way) + z * Math.Sin(way)) / length - seconds / period));
            }

            return WorldWater.Height + Scale * (float)sum;
        }

        public (float Height, float Rate)? At(VehicleId hull, float x, float z, double ticks) =>
            Gone ? null : (Height(x, z, ticks), Height(x, z, ticks + 0.5) - Height(x, z, ticks - 0.5));

        public bool Covers(VehicleId hull, double ticks) => !Gone;
    }

    /// <summary>
    /// Open sea everywhere, 30 m deep.
    /// </summary>
    public static float Deep(float x, float z) => WorldWater.Height - 300 - SimWorld.Ground;

    /// <summary>
    /// A world with <paramref name="hull"/> as the test boat on a sea of <paramref name="waves"/> (none: flat), deep unless its bed has a
    /// <paramref name="shape"/>; loaded from <paramref name="save"/> when given one.
    /// </summary>
    public static SimWorld Sea(VehicleDefinition hull, IHullWaves? waves = null, Func<float, float, float>? shape = null, byte[]? save = null)
    {
        var definitions = TestVehicles.All.ToDictionary();
        definitions[TestVehicles.Boat] = hull;
        return new SimWorld(definitions: definitions, shape: shape ?? Deep, waves: waves, save: save);
    }

    /// <summary>
    /// The same with <paramref name="hull"/> lying at the origin, facing +z, its captain (the player's) aboard.
    /// </summary>
    public static (SimWorld Sim, Vehicle Hull) Crewed(VehicleDefinition hull, Func<float, float, float>? shape = null, IHullWaves? waves = null)
    {
        var sim = Sea(hull, waves, shape);
        var id = sim.Spawn(TestVehicles.Boat);
        Assert.True(sim.Seat(id, sim.AddCharacter(0, 0, player: true)));
        sim.RunSeconds(3);
        return (sim, sim.Get(id));
    }

    /// <summary>
    /// One tick of a hull: its time (s), its body box's bottom's height over the water's level and the sea's under its middle (units), its pitch
    /// and roll (degrees, bow and +x side up), its speed along its length and its vertical speed (units/s), its jolt (g), its heading (degrees)
    /// and its driver's throttle and steering.
    /// </summary>
    public readonly record struct Sample(float Time, float Bottom, float Surface, float Pitch, float Roll, float Speed, float Rise, float Jolt,
        float Heading, float Throttle, float Steer);

    public static Sample Of(SimWorld sim, Vehicle v, IHullWaves? waves)
    {
        var forward = v.Forward;
        var right = Vector3.Transform(Vector3.UnitX, v.Rotation);
        float surface = waves?.At(v.Id, v.Position.X, v.Position.Z, sim.Tick) is { } w ? w.Height - WorldWater.Height : 0;
        return new Sample(sim.Tick * sim.World.TickSeconds, v.Position.Y - v.Definition.Size.Y / 2 - WorldWater.Height, surface,
            MathF.Asin(Math.Clamp(forward.Y, -1, 1)) * 180 / MathF.PI, MathF.Asin(Math.Clamp(right.Y, -1, 1)) * 180 / MathF.PI,
            v.Speed, v.Velocity.Y, v.Crash.Last, MathF.Atan2(forward.X, forward.Z) * 180 / MathF.PI, v.Input.Throttle, v.Input.Steer);
    }

    /// <summary>
    /// <paramref name="seconds"/> of <paramref name="v"/>, a sample a tick, <paramref name="each"/> done before each tick.
    /// </summary>
    public static List<Sample> Run(SimWorld sim, Vehicle v, float seconds, IHullWaves? waves = null, Action<int>? each = null)
    {
        var samples = new List<Sample>();
        for (int t = 0; t < seconds / sim.World.TickSeconds; t++)
        {
            each?.Invoke(t);
            sim.Run(1);
            samples.Add(Of(sim, v, waves));
        }

        return samples;
    }

    /// <summary>
    /// Writes <paramref name="samples"/> as <c>&lt;name&gt;.csv</c> into <c>HULL_TRACE_DIR</c>, when it is set.
    /// </summary>
    public static void Trace(string name, IEnumerable<Sample> samples)
    {
        if (Environment.GetEnvironmentVariable("HULL_TRACE_DIR") is not { Length: > 0 } dir) return;

        Directory.CreateDirectory(dir);
        using var file = new StreamWriter(Path.Combine(dir, name + ".csv"));
        file.WriteLine("time,bottom,surface,pitch,roll,speed,rise,jolt,heading,throttle,steer");
        foreach (var s in samples)
            file.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{s.Time:0.000},{s.Bottom:0.000},{s.Surface:0.000},{s.Pitch:0.000},{s.Roll:0.000},{s.Speed:0.000},{s.Rise:0.000},{s.Jolt:0.000},{s.Heading:0.00},{s.Throttle:0.000},{s.Steer:0.000}"));
    }

    /// <summary>
    /// The boat's driver steering at <paramref name="goal"/> in the next tick (as a held button gives orders); between ticks, running none.
    /// </summary>
    public static void Steer(Vehicle boat, Vector3 goal)
    {
        if (boat.Route.Goal != goal) boat.Route.Set(goal);
        (boat.Route.Steering, boat.Route.SinceOrder) = (true, 0);
    }
}
