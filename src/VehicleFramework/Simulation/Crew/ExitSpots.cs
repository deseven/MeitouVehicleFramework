using System.Numerics;
using static VehicleFramework.Vehicles.BodySpace;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a rider gets out of a vehicle (<see cref="VehicleRiders.Leave"/>): on the ground beside it, on the deck it is carried on, or swimming.
/// Serial phases.
/// </summary>
internal static class ExitSpots
{
    /// <summary>
    /// How far beside the body a character gets out (units past the body's side).
    /// </summary>
    const float OutGap = 6;

    /// <summary>
    /// Where the rider of <paramref name="seat"/> of <paramref name="v"/> gets out (<see cref="Beside"/>); out of a vehicle sunk under the water (a
    /// wreck), or beside it in the sea, at the surface, not on the bed under it.
    /// </summary>
    public static Vector3 Of(World world, Vehicle v, int seat)
    {
        var at = Beside(world, v, seat);
        return !v.Airborne && v.Carrier is null && at.Y <= WaterLevel + Bodies.Speed.WaterSlack && Deep(world, at) ? at with { Y = WaterLevel } : at;
    }

    const float WaterLevel = Meitou.Data.World.WorldWater.Height;

    /// <summary>
    /// Whether the water at <paramref name="at"/> is deeper than anyone stands in (<see cref="Bodies.Speed.DeepWaterDepth"/>): one there swims.
    /// </summary>
    static bool Deep(World world, Vector3 at) => WaterLevel - world.Walkability.WaterBed(at.X, at.Z, WaterLevel) >= Bodies.Speed.DeepWaterDepth;

    /// <summary>
    /// Where a rider gets out: at its seat's exit when it has one (on a deck it stands on as the vehicle is turned), else beside the body on its
    /// seat's side, else the other side, the front or the back, at the first spot it can stand on; the ground beside its side when none.
    /// </summary>
    static Vector3 Beside(World world, Vehicle v, int seat)
    {
        var definition = v.Definition;
        var place = definition.Seats[seat];
        var carrier = v.Carrier is { } mount ? world.SystemOf<VehicleSystem>()?.Find(mount.Vehicle) : null;
        if (carrier is not null && !VehicleDecks.Carries(carrier)) carrier = null;
        if (place.Exit is { } exit) return OnDeck(world, carrier, InWorld(v, exit));

        float side = definition.Size.X / 2 + OutGap, end = definition.Size.Z / 2 + OutGap;
        // A walker's feet may stand out past its body: out past them, or the next step lands on whoever got out.
        if (v.Walk is { } stance && definition.Walker is { } walker && stance.Legs.Length == walker.Legs.Count)
        {
            for (int i = 0; i < stance.Legs.Length; i++)
            {
                var foot = Local(v, stance.Legs[i].Foot);
                float sole = MathF.Max(walker.Legs[i].Sole.X, walker.Legs[i].Sole.Y) / 2 + OutGap;
                side = MathF.Max(side, MathF.Abs(foot.X) + sole);
                end = MathF.Max(end, MathF.Abs(foot.Z) + sole);
            }
        }

        Span<Vector3> tries =
        [
            new(place.Side * side, 0, place.Position.Z), new(-place.Side * side, 0, place.Position.Z), new(0, 0, end), new(0, 0, -end),
        ];

        // Parked on a closed deck (no part of the navmesh): beside it on that deck.
        if (carrier is not null)
        {
            foreach (var local in tries)
            {
                var at = InWorld(v, local);
                if (DeckWalks.Stands(world, carrier, at)) return OnDeck(world, carrier, at);
            }

            return OnDeck(world, carrier, InWorld(v, tries[0]));
        }

        // By its origin's height, else by what it stands on: on a roof the floor under a tall one's wheels is too far under its
        // origin to step down to, and its riders were put on the ground under the building.
        var walk = world.Walkability;
        foreach (float height in (ReadOnlySpan<float>)[v.Position.Y, v.Position.Y + FlightSpots.Bottom(definition)])
        {
            foreach (var local in tries)
            {
                var at = InWorld(v, local);
                if (walk.TryStand(at.X, at.Z, height, out float y)) return at with { Y = y };
            }
        }

        var beside = InWorld(v, tries[0]);
        return beside with { Y = walk.GroundHeight(beside.X, beside.Z, v.Position.Y) };
    }

    /// <summary>
    /// <paramref name="at"/> as it is, or with a <paramref name="carrier"/> the place on its deck nearest it where one may stand (a rider who
    /// gets out of a vehicle parked on a closed deck stands on that deck and is taken aboard it).
    /// </summary>
    static Vector3 OnDeck(World world, Vehicle? carrier, Vector3 at) =>
        carrier is null ? at : InWorld(carrier, DeckWalks.Spot(world, carrier, at, OutGap));
}
