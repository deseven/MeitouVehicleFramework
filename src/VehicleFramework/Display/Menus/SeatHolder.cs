using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// One of the player's characters who has seat <paramref name="Seat"/> of <paramref name="Vehicle"/> as a job (<see cref="VehicleSeatJobs"/>).
/// </summary>
readonly record struct SeatHolder(VehicleId Vehicle, int Seat, CharacterSnapshot Who)
{
    /// <summary>
    /// All of <paramref name="shown"/>, in the characters' order. Host thread.
    /// </summary>
    internal static IEnumerable<SeatHolder> Of(WorldSnapshot shown)
    {
        foreach (var c in shown.Characters)
        {
            if (!c.IsPlayer) continue;

            foreach (var job in c.Jobs)
                if (job.Type == VehicleSeatJobs.Type && VehicleSeatJobs.Parse(job.Site) is { } post) yield return new(post.Vehicle, post.Seat, c);
        }
    }
}
