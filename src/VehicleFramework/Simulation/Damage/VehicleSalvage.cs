using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What of a destroyed vehicle's storage and ammo store survives its end: every unit of every stack on its own, by a chance that falls with the unit's weight
/// (<see cref="Chance"/>), thrown out to a spot of its own round the wreck within its blast's reach, where it lies as a ground item from the
/// tick of the blast; the rest is lost with the storage. A unit whose spots all lie in water sinks and is lost too. The installed components
/// are not storage: the wreck keeps them. Serial phases.
/// </summary>
internal sealed class VehicleSalvage(RngPurpose rolls)
{
    /// <summary>
    /// The chance of a unit that weighs nothing, and the weight (kg) from which none survives; between the two it falls evenly.
    /// </summary>
    internal const float MostChance = 0.6f, NoneFrom = 20;
    /// <summary>
    /// How far past the body's longer half side the nearest spot lies (units).
    /// </summary>
    const float Clear = 6;
    /// <summary>
    /// How many spots a unit tries before it is taken as sunk.
    /// </summary>
    const int Tries = 4;
    /// <summary>
    /// The rolls one unit takes: its chance, its yaw, then an angle and a distance a try.
    /// </summary>
    const ulong UnitRolls = 2 + 2 * Tries;
    /// <summary>
    /// Sets the salvage's rolls apart from the blasts' and the crashes' (they share a purpose).
    /// </summary>
    const ulong Salt = 0x5A17A_0000_0000UL;

    /// <summary>
    /// A unit's chance to survive by its weight (kg).
    /// </summary>
    internal static float Chance(float weight) => MostChance * Math.Clamp(1 - weight / NoneFrom, 0, 1);

    /// <summary>
    /// <paramref name="v"/> was destroyed: what of its storage and its ammo store survives lies round it on the ground; both are emptied. Returns how many
    /// units were thrown out and how many were lost.
    /// </summary>
    public (int Thrown, int Lost) Scatter(World world, Vehicle v)
    {
        var d = v.Definition;
        float reach = (d.Explosion ?? BlastDefinition.Default).Reach;
        float near = MathF.Max(d.Size.X, d.Size.Z) / 2 + Clear, far = near + reach;
        ulong key = (ulong)v.Id.Value ^ Salt, unit = 0;
        int thrown = 0, lost = 0;
        foreach (var inventory in v.AmmoStore is { } store ? [.. v.Inventories, store] : v.Inventories)
        {
            foreach (var item in inventory.Items)
            {
                int count = Math.Max(1, item.Quantity);
                float chance = Chance(item.Weight / count);
                for (int n = 0; n < count; n++, unit++)
                {
                    ulong first = unit * UnitRolls;
                    if (!(Roll(world, key, first) < chance) || Spot(world, v, key, first + 2, near, far) is not { } spot)
                    {
                        lost++;
                        continue;
                    }

                    // A single item goes whole (a bag with what is in it); a stack's units each as one of their own.
                    world.GroundItems.Drop(count == 1 ? item : item.WithQuantity(1), spot, Roll(world, key, first + 1) * MathF.Tau);
                    thrown++;
                }
            }

            inventory.Items.Clear();
        }

        return (thrown, lost);
    }

    /// <summary>
    /// A spot on dry ground between <paramref name="near"/> and <paramref name="far"/> from the vehicle's middle, spread evenly over that ring,
    /// from the rolls at <paramref name="first"/>; null when every try falls in water.
    /// </summary>
    Vector3? Spot(World world, Vehicle v, ulong key, ulong first, float near, float far)
    {
        for (ulong k = 0; k < Tries; k++)
        {
            float angle = Roll(world, key, first + 2 * k) * MathF.Tau;
            float distance = MathF.Sqrt(near * near + (far * far - near * near) * Roll(world, key, first + 2 * k + 1));
            var at = v.Position + new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * distance;
            float ground = world.Walkability.GroundHeight(at.X, at.Z, v.Position.Y);
            if (ground > WorldWater.Height) return at with { Y = ground };
        }

        return null;
    }

    /// <summary>
    /// The salvage's roll <paramref name="which"/> for <paramref name="key"/> this tick, 0 to 1.
    /// </summary>
    float Roll(World world, ulong key, ulong which) => Rng.Float(Rng.Hash(world.Seed, key, rolls, ((ulong)world.Tick << 32) + which));
}
