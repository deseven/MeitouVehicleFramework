using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The categories the dev tools list vehicles by, in the order shown: one for each way the framework moves a vehicle.
/// </summary>
enum VehicleCategory
{
    Wheeled,
    TwoWheeled,
    Tracked,
    Trailers,
    Walkers,
    Boats,
    Helicopters,
    Airships,
}

/// <summary>
/// Which category a vehicle is in: read off what its definition moves by, never named by its mod. A new way of moving gets its category here.
/// </summary>
static class VehicleCategories
{
    /// <summary>
    /// The category of <paramref name="d"/> with its stock components, which are what may give it its tracks or its legs.
    /// </summary>
    internal static VehicleCategory Of(VehicleDefinition d)
    {
        var stocked = d.Stocked;
        return stocked.Medium switch
        {
            VehicleMedium.Water => VehicleCategory.Boats,
            VehicleMedium.Air => stocked.Flight?.Gas is null ? VehicleCategory.Helicopters : VehicleCategory.Airships,
            _ when stocked.Walker is not null => VehicleCategory.Walkers,
            _ when stocked.Power.Source == PowerSource.None => VehicleCategory.Trailers,
            _ when stocked.Balance is not null => VehicleCategory.TwoWheeled,
            _ when stocked.Wheels.Any(w => w.Track is not null) => VehicleCategory.Tracked,
            _ => VehicleCategory.Wheeled,
        };
    }

    internal static string Caption(VehicleCategory category) => category == VehicleCategory.TwoWheeled ? "Two-wheeled" : category.ToString();
}
