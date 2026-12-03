using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Those who left an air vehicle in the air (README.md "Flight", getting out): each is hurt when its fall ends, by the speed it lands
/// at. The engine's ragdolls take no damage from a fall, so the framework counts it: the time and the speed of a free fall from where it
/// left to the ground under it. Not saved. Serial phases.
/// </summary>
internal sealed class FlightFalls
{
    /// <summary>
    /// Gravity (m/s²), the landing speed that does no harm (m/s, a jump down from about 1.3 m), the blunt damage per m/s past it and the
    /// body parts it is shared over.
    /// </summary>
    const float G = 9.81f, Harmless = 5, BluntPerSpeed = 12;
    const int Parts = 3;

    /// <summary>
    /// One falling: who, the tick it lands and the damage then.
    /// </summary>
    readonly record struct Fall(CharacterId Character, long Lands, float Blunt);

    readonly List<Fall> _falls = [];

    /// <summary>
    /// How many are falling (for the state hash).
    /// </summary>
    public int Count => _falls.Count;

    /// <summary>
    /// <paramref name="character"/> left its seat at <paramref name="at"/>, rising at <paramref name="rise"/> (units per second).
    /// </summary>
    public void Add(World world, CharacterId character, Vector3 at, float rise)
    {
        float height = MathF.Max(0, at.Y - world.Walkability.GroundHeight(at.X, at.Z, at.Y)) / 10, up = rise / 10;
        float landing = MathF.Sqrt(up * up + 2 * G * height);
        float seconds = (up + landing) / G;
        float blunt = BluntPerSpeed * MathF.Max(0, landing - Harmless);
        if (blunt > 0) _falls.Add(new Fall(character, world.Tick + (long)(seconds / world.TickSeconds), blunt));
    }

    /// <summary>
    /// Each one whose fall has ended is hurt.
    /// </summary>
    public void Step(World world, PopulationData? data)
    {
        for (int k = _falls.Count - 1; k >= 0; k--)
        {
            var fall = _falls[k];
            if (world.Tick < fall.Lands) continue;

            _falls.RemoveAt(k);
            if (world.Characters.TryResolveNext(fall.Character, out int slot) && world.Characters.Cold(slot) is { } cold)
                VehicleInjuries.Hurt(world, data, slot, cold, new HitDamage(0, fall.Blunt, 0), Parts, 0);
        }
    }
}
