namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's attachment at one of its points changed: it takes its bare definition with the new one
/// (<see cref="VehicleDefinition.WithAttachment"/>), its body with it (<see cref="VehicleOptions.Refit"/>); the riders of seats it no longer has get out, and the items its inventory no longer holds are dropped
/// beside it (<see cref="VehicleInventories.Refit"/>). Serial phases.
/// </summary>
internal static class VehicleAttachments
{
    /// <summary>
    /// Fits <paramref name="attachment"/> (null or empty: none) to <paramref name="v"/> at <paramref name="point"/> (null: the point that has
    /// such an attachment, the first one for none); nothing when it is fitted already or the definition has no such point or attachment.
    /// The riders of the point's seats the new one no longer has get out; when its seat count changes, so do the riders of the later points'
    /// seats (their seats' numbers move).
    /// </summary>
    public static void Attach(World world, VehiclePhysics physics, Vehicle v, string? attachment, string? point = null)
    {
        var points = v.Definition.Bare.AttachmentPoints;
        bool none = string.IsNullOrEmpty(attachment);
        var at = point is not null ? points.FirstOrDefault(p => p.Id == point)
            : none ? points.Count > 0 ? points[0] : null
            : points.FirstOrDefault(p => p.Attachments.Any(a => a.Id == attachment));
        if (at is null) return;

        var picked = none ? null : at.Attachments.FirstOrDefault(a => a.Id == attachment);
        if (picked is null && !none) return;
        if (picked?.Id == v.Definition.Fitted.GetValueOrDefault(at.Id)?.Id) return;

        var (first, had) = v.Definition.SeatsOf(at.Id);
        int has = picked?.Seats.Count ?? 0;
        var next = v.Definition.WithAttachment(at.Id, picked);
        Unseat(world, v, has == had ? next.Seats.Count : first + Math.Min(had, has));
        VehicleOptions.Refit(physics, v, next);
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
