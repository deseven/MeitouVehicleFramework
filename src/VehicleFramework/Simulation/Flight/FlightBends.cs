using System.Numerics;
using Meitou.Data.World;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Bending round something as high as it flies that an air vehicle can't climb over in time, instead of slowing down for the climb.
/// </summary>
internal static class FlightBends
{
    /// <summary>
    /// Bends: the bends it tries, nearest its way first (radians), the share of the speed it wants that
    /// its way must allow to need none and that a bend must allow to be taken, and how far apart along a bend the ground and what
    /// it has in mind are counted (units).
    /// </summary>
    static readonly float[] Bends = [0.25f, 0.5f, 0.75f];
    internal const float BendNeeds = 0.8f;
    const float BendGives = 0.9f, BendStep = 100;
    /// <summary>
    /// What held the last bend tried down, for the trace: the ground (g), trees (t), something in mind ahead (s) or beside and
    /// behind (b), nothing (-). The simulation's thread only.
    /// </summary>
    static char s_blocked;
    /// <summary>
    /// How many things bent round lately make a forest (it goes up instead), and the units flown that forget one.
    /// </summary>
    internal const float DodgeMost = 2, DodgeForget = 15000;

    /// <summary>
    /// The way it bends to this tick, or null to keep <paramref name="way"/>: none while its own way allows most of
    /// <paramref name="wanted"/> (not <paramref name="pressed"/>, by the look along it); else the smallest bend, on the side it bends
    /// already or else either, along which the ground, the trees and what it has in mind let it fly (<see cref="Free"/>). None
    /// lets it by: it slows down and climbs as before.
    /// </summary>
    public static Vector2? Bend(World world, Vehicle v, FlightState f, Vector2 way, float climb, float wanted, bool pressed)
    {
        if (!pressed || f.Dodges > DodgeMost)
        {
            f.Dodge = 0;
            return null;
        }

        string tried = "";
        foreach (float bend in Bends)
        {
            foreach (float side in (ReadOnlySpan<float>)[1, -1])
            {
                if (f.Dodge != 0 && MathF.Sign(f.Dodge) != side) continue;

                (float sin, float cos) = MathF.SinCos(bend * side);
                var bent = new Vector2(way.X * cos - way.Y * sin, way.X * sin + way.Y * cos);
                float free = Free(world, v, f, bent, climb);
                if (RouteTrace.On) tried += string.Create(System.Globalization.CultureInfo.InvariantCulture, $" {bend * side:0.00}:{MathF.Min(free, 999):0}{s_blocked}");
                if (free < BendGives * wanted) continue;

                if (f.Dodge == 0) f.Dodges++;
                f.Dodge = bend * side;
                return bent;
            }
        }

        if (RouteTrace.On && world.Tick % FlightPilot.TraceTicks == 0)
        {
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"flight-bend {v.Definition.Id}#{v.Id.Value} tick {world.Tick} wants={wanted:0} none free:{tried}"));
        }

        f.Dodge = 0;
        return null;
    }

    /// <summary>
    /// The fastest it may fly along <paramref name="way"/> by what it knows without looking: the ground, the trees and what it
    /// has in mind, each as <see cref="FlightSight.Level"/> counts it (a look along that way follows once it is taken).
    /// </summary>
    static float Free(World world, Vehicle v, FlightState f, Vector2 way, float climb)
    {
        s_blocked = '-';
        var flight = v.Definition.Flight!;
        float clearance = flight.Clearance, bottom = FlightSpots.Bottom(v.Definition), radius = flight.Sweep;
        float far = MathF.Max(2 * radius + v.GroundSpeed * FlightSight.LookSeconds, FlightSight.SightFor(v, v.GroundSpeed) + radius), fastest = float.MaxValue;
        var at = Flat(v.Position);
        var across = new Vector2(way.Y, -way.X);

        // A wedge's leader bends for all it leads: as wide as they fly. Not from as far back as they fly: what stands beside the
        // ones behind it (the wall they took off by) barred every bend.
        float half = radius + f.FlockHalf;

        void Count(float s, float least, char what)
        {
            float lacking = least - bottom - v.Position.Y;
            if (lacking <= 0) return;

            float allowed = MathF.Max(FlightSight.LeastSpeed, MathF.Max(s - radius, 1) * climb / lacking);
            if (allowed < fastest) (fastest, s_blocked) = (allowed, what);
        }

        for (float s = radius; s <= far; s += BendStep)
        {
            for (int k = -2; k <= 2; k++)
            {
                var p = at + way * s + across * (half * k / 2);
                Count(s, MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height) + MathF.Min(v.CruiseHeight, clearance), 'g');
            }

            var middle = at + way * s;
            if (FoliagePosts.Over(v.Definition, middle.X, middle.Y) is { } trees) Count(s, trees.Tallest + clearance / 2, 't');
        }

        foreach (var one in f.Flock is { } flock ? flock.Append(v) : [v])
        {
            foreach (var (seen, _) in one.Flight!.Seen)
            {
                var off = Flat(seen) - at;
                float s = Vector2.Dot(off, way);
                if (s >= -radius && s <= far && MathF.Abs(Vector2.Dot(off, across)) <= half + FlightSight.SeenSide) Count(s, seen.Y + clearance / 2, s < radius ? 'b' : 's');
            }
        }

        return fastest;
    }
}
