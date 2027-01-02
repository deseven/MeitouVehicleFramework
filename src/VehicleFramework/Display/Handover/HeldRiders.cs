using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Keeps the engine's swimmer bobbing off the vehicles' riders. The host draws a character more than waist-deep under the water level lifted by
/// the drawn waves on a lagging spring, unless its holder has a carrier motion this frame; a seat of a hull riding the waves dips that deep in a
/// trough, and its rider was drawn sunk under the hull and rose back over seconds. Every vehicle with riders is given the motion that moves
/// nothing, so they are drawn exactly where the simulation seats them. Display only, host thread.
/// </summary>
internal static class HeldRiders
{
    public static void Update(ModContext mod, ModFrame frame)
    {
        foreach (var v in frame.Snapshot.Vehicles)
        {
            if (v.Riders.Any(r => !r.IsNone)) mod.SetCarrierMotion(v.Id.Carrier, v.Position, Vector3.Zero, Quaternion.Identity);
        }
    }
}
