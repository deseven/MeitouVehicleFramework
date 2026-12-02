namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's attachment changed (README.md "Attachments"): it takes its bare definition with the new one
/// (<see cref="VehicleDefinition.With"/>); the riders of seats it no longer has get out, and the items its inventory no longer holds are dropped
/// beside it (<see cref="VehicleInventories.Refit"/>). Serial phases.
/// </summary>
internal static class VehicleAttachments
{
    /// <summary>
    /// Fits <paramref name="attachment"/> (null or empty: none) to <paramref name="v"/>; nothing when it is fitted already or the definition has no
    /// such attachment.
    /// </summary>
    public static void Attach(World world, Vehicle v, string? attachment)
    {
        var bare = v.Definition.Bare;
        var picked = string.IsNullOrEmpty(attachment) ? null : bare.Attachments.FirstOrDefault(a => a.Id == attachment);
        if (picked is null && !string.IsNullOrEmpty(attachment)) return;
        if (picked?.Id == v.Definition.Attached?.Id) return;

        var next = v.Definition.With(picked);
        Unseat(world, v, next.Seats.Count);
        v.Redefine(next);
        VehicleInventories.Refit(world, v);
    }

    /// <summary>
    /// The riders of <paramref name="v"/>'s seats from <paramref name="kept"/> on get out.
    /// </summary>
    static void Unseat(World world, Vehicle v, int kept)
    {
        for (int seat = kept; seat < v.Riders.Length; seat++)
        {
            if (!world.Characters.TryResolveNext(v.Riders[seat], out int slot)) continue;

            VehicleRiders.Leave(world, v, seat, slot);
        }
    }
}
