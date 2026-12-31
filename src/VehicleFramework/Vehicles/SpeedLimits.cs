namespace VehicleFramework.Vehicles;

/// <summary>
/// The player's limit on how fast a vehicle is taken by its orders (<see cref="Vehicle.SpeedLimit"/>, <see cref="SetSpeedLimit"/>): a share of
/// what it makes now.
/// </summary>
public enum SpeedLimit : byte
{
    /// <summary>
    /// None: all it makes.
    /// </summary>
    Max,
    Half,
    Quarter,
}

/// <summary>
/// The vehicles' speed limits (<see cref="SpeedLimit"/>) as this tick's drivers keep them: each vehicle's own ceiling
/// (<see cref="Vehicle.Ceiling"/>), which its convoy's pace, its column's and its wedge's are made of. They hold for the player's move orders
/// and where a mod drives (<see cref="VehicleClaim"/>); direct control and the combat AI's driving know none.
/// </summary>
static class SpeedLimits
{
    /// <summary>
    /// The least a limit leaves of what a vehicle makes (units per second): under about that a driver no longer counts as moving, and a slow
    /// one's share of its speed left it standing.
    /// </summary>
    const float Least = 5;

    /// <summary>
    /// The share of what a vehicle makes that <paramref name="limit"/> leaves it.
    /// </summary>
    public static float Share(SpeedLimit limit) => limit switch { SpeedLimit.Half => 0.5f, SpeedLimit.Quarter => 0.25f, _ => 1 };

    /// <summary>
    /// Each tick before the convoys: the share each vehicle keeps to (<see cref="Vehicle.LimitShare"/>; all of it where its limit does not
    /// hold, and for every vehicle while <paramref name="characters"/> set the speeds), and the slowest limited ceiling among those one order
    /// sent (<see cref="Vehicle.Slowed"/>).
    /// </summary>
    public static void Step(IReadOnlyList<Vehicle> vehicles, bool characters)
    {
        var slowed = new Dictionary<int, float>();
        foreach (var v in vehicles)
        {
            bool steered = v.Route.Steering || v.Flight is { DirectLeft: > 0 };
            v.LimitShare = characters || v.SpeedLimit == SpeedLimit.Max || steered || VehicleCombat.Drives(v) ? 1
                : MathF.Min(1, MathF.Max(Share(v.SpeedLimit), Least / v.Makes));
            v.Slowed = v.LimitShare < 1 ? v.Ceiling : float.MaxValue;
            if (v.Convoy != 0 && v.LimitShare < 1 && VehicleConvoys.UnderWay(v)) slowed[v.Convoy] = MathF.Min(v.Ceiling, slowed.GetValueOrDefault(v.Convoy, float.MaxValue));
        }

        foreach (var v in vehicles)
            if (v.Convoy != 0 && slowed.TryGetValue(v.Convoy, out float slowest)) v.Slowed = MathF.Min(v.Slowed, slowest);
    }
}
