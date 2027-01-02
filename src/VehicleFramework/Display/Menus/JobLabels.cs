using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The seat a seat job's row names in the jobs list ("Vehicle seat: Mule, Driver"): the part after the type's name, given to the engine with
/// the job type (<see cref="Meitou.Modding.ModContext.AddJobType(Meitou.Data.Gameplay.Ai.TaskType, string, Func{Production.PermaJob, string?}?)"/>).
/// Host thread, display only.
/// </summary>
static class JobLabels
{
    /// <summary>
    /// The vehicle and seat of seat job <paramref name="job"/>, while that vehicle is in <paramref name="shown"/> (the snapshot on screen); null:
    /// the row reads "Vehicle seat".
    /// </summary>
    internal static string? Seat(Production.PermaJob job, WorldSnapshot? shown)
    {
        if (job.Type != VehicleSeatJobs.Type || VehicleSeatJobs.Parse(job.Site) is not { } post) return null;
        if (shown?.Vehicles.FirstOrDefault(v => v.Id == post.Vehicle) is not { } vehicle || post.Seat >= vehicle.Riders.Length) return null;

        return Texts.Tr("{1}, {2}", vehicle.Definition.Text(vehicle.Definition.Name), vehicle.Definition.SeatName(post.Seat));
    }
}
