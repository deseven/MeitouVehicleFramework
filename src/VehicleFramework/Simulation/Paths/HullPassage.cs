using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a hull needs of the water on its way, and what of it others lie in: what its searches (<see cref="WaterPaths"/>) are asked with.
/// </summary>
internal static class HullPassage
{
    /// <summary>
    /// The water a hull keeps under it past its draft (units, and a share of the draft), and the room round its middle line past its half
    /// width (a share of the width, and units).
    /// </summary>
    const float HullMargin = 1, DraftShare = 0.15f, BeamShare = 0.25f, BeamMargin = 2;

    /// <summary>
    /// What a hull of <paramref name="d"/> needs of the water: its draft and a unit more under it, <paramref name="clearance"/> round it,
    /// its body's height above the water.
    /// </summary>
    public static WaterPaths.Hold HoldOf(VehicleDefinition d, float clearance)
    {
        float draft = (d.Hull ?? new WaterHull()).Draft;
        return new WaterPaths.Hold(draft + HullMargin, clearance, d.Size.Y - draft);
    }

    /// <summary>
    /// How deep <paramref name="v"/> floats as it is loaded (units): its draft by its mass over its design mass, no
    /// deeper than its body is high.
    /// </summary>
    public static float Draught(Vehicle v)
    {
        var d = v.Definition;
        return MathF.Min((d.Hull ?? new WaterHull()).Draft * v.Mass / MathF.Max(d.DesignMass, 1), d.Size.Y);
    }

    /// <summary>
    /// How much wider than its tightest turn a hull's bends are laid: its helm is not hard over all the way through one.
    /// </summary>
    const float EasyTurn = 1.8f;

    /// <summary>
    /// What <paramref name="v"/> needs of the water on its way, as it is loaded: its depth under the water and
    /// <see cref="HullMargin"/> + <see cref="DraftShare"/> of it more, its half width and <see cref="BeamShare"/> of its width +
    /// <see cref="BeamMargin"/> round its middle line, its body's height above the water, the radius it turns on.
    /// </summary>
    public static WaterPaths.Hold HoldOf(Vehicle v)
    {
        var d = v.Definition;
        float draught = Draught(v);
        // The radius it turns on at its own speed: its way through the water over the turn it holds there (HullDynamics.SteadyTurn).
        float speed = v.Attainable > 0 ? v.Attainable : d.TopSpeed;
        float rate = HullDynamics.SteadyTurn(d, v.Mass, speed);
        return new WaterPaths.Hold(draught * (1 + DraftShare) + HullMargin, d.Size.X * (0.5f + BeamShare) + BeamMargin, d.Size.Y - draught, EasyTurn * speed / MathF.Max(rate, 0.01f));
    }

    /// <summary>
    /// What <paramref name="v"/>'s way needs of the water for all of its convoy: as much as its deepest and its widest member.
    /// </summary>
    public static WaterPaths.Hold HoldOf(Vehicle v, IReadOnlyList<Vehicle> vehicles)
    {
        var hold = HoldOf(v);
        foreach (var other in vehicles)
        {
            if (other == v || v.Convoy == 0 || other.Convoy != v.Convoy || other.Definition.Medium != VehicleMedium.Water) continue;

            var theirs = HoldOf(other);
            hold = new WaterPaths.Hold(MathF.Max(hold.Depth, theirs.Depth), MathF.Max(hold.Clearance, theirs.Clearance), MathF.Max(hold.Top, theirs.Top), MathF.Max(hold.Turn, theirs.Turn));
        }

        return hold;
    }

    /// <summary>
    /// The water closed for <paramref name="v"/>'s search: the hulls that lie still with nowhere to go, or until their turn in a column
    /// comes or their steam is up (those under way are kept clear of as they come, <see cref="HullEvasion"/>), and its own convoy's that
    /// have not set off yet: they leave one at a time, and the convoy's route is laid before any of them waits.
    /// </summary>
    public static List<WaterPaths.Block> Blocks(Vehicle v, IReadOnlyList<Vehicle> vehicles)
    {
        var blocks = new List<WaterPaths.Block>();
        foreach (var other in vehicles)
        {
            if (other == v || other.Definition.Medium != VehicleMedium.Water || other.Carrier is not null) continue;
            bool fellow = v.Convoy != 0 && other.Convoy == v.Convoy;
            if (other.Route.Goal is not null && !other.Route.Lying && !other.Awaits && !fellow || other.GroundSpeed >= VehiclePaths.ParkedSpeed) continue;

            foreach (var at in BodyDiscs(other)) blocks.Add(new WaterPaths.Block(at, other.Definition.Size.X / 2));
        }

        return blocks;
    }
}
