using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles in a save: the framework's part of the mod sidecar file (<see cref="VehicleSystem"/> is its
/// <c>IModSaveData</c>), a JSON list with each vehicle's definition, pose, riders (by lasting id, seated again at the first step once they are in
/// the world), ramp, damage, attachment, option choices, how it stood or moved (wheel compressions, velocity, parked) and its inventory's items (the engine's container format). Those on its deck and its cargo are not kept:
/// they are taken aboard again where they stand.
/// </summary>
static class VehicleSave
{
    sealed record Entry(string Definition, float[] Pose, string[] Riders, bool RampDown, float Damage, string? Attachment, string? Items)
    {
        /// <summary>
        /// Its choice in each option slot, by slot id (null in a save from before them: the first ones).
        /// </summary>
        public Dictionary<string, string>? Options { get; init; }
        public bool LightsOff { get; init; }
        /// <summary>
        /// Its attachment at each point, by point id (null in a save from before the points: <see cref="Attachment"/>
        /// is the first point's, which is still written for it).
        /// </summary>
        public Dictionary<string, string>? Attachments { get; init; }
        /// <summary>
        /// An air vehicle's mode (<see cref="FlightMode"/>'s number) and whether it was in the air.
        /// </summary>
        public int FlightMode { get; init; }
        public bool Flying { get; init; }
        /// <summary>
        /// Who holds each seat as a job, by seat, as <see cref="Riders"/> are written (null: nobody).
        /// </summary>
        public string[]? SeatJobs { get; init; }
        /// <summary>
        /// Its wheels' compressions, its body's velocity (linear, then angular), the ticks it had stood still and whether it was held
        /// (absent in a save from before them: it settles anew).
        /// </summary>
        public float[]? Wheels { get; init; }
        public float[]? Motion { get; init; }
        public int Still { get; init; }
        public bool Held { get; init; }
    }

    public static void Write(Stream stream, IEnumerable<SavedVehicle> vehicles)
    {
        var entries = vehicles.Select(v => new Entry(v.Definition,
            [v.Position.X, v.Position.Y, v.Position.Z, v.Rotation.X, v.Rotation.Y, v.Rotation.Z, v.Rotation.W],
            [.. v.Riders.Select(r => r.ToString())], v.RampDown, v.Damage, v.Attachment,
            v.Inventory is { } inventory ? Locks.ContainerSave.Write(inventory) : null)
        {
            Options = v.Options is { Count: > 0 } options ? [with(options)] : null,
            LightsOff = v.LightsOff,
            Attachments = v.Attachments is { Count: > 0 } fitted ? [with(fitted)] : null,
            FlightMode = (int)v.FlightMode,
            Flying = v.Flying,
            SeatJobs = v.SeatJobs is { } jobs && jobs.Any(j => !j.IsNone) ? [.. jobs.Select(j => j.ToString())] : null,
            Wheels = v.Wheels,
            Motion = v.Motion,
            Still = v.Still,
            Held = v.Held,
        }).ToList();
        JsonSerializer.Serialize(stream, entries);
    }

    /// <summary>
    /// The vehicles <paramref name="stream"/> holds, each with its inventory's items as written (null: none); a malformed entry is left out.
    /// </summary>
    public static IEnumerable<(SavedVehicle Vehicle, string? Items)> Read(Stream stream)
    {
        var entries = JsonSerializer.Deserialize<List<Entry>>(stream) ?? [];
        foreach (var e in entries)
        {
            if (e.Pose is not { Length: 7 } p || e.Definition is null || e.Riders is null) continue;

            var rotation = Quaternion.Normalize(new Quaternion(p[3], p[4], p[5], p[6]));
            var riders = e.Riders.Select(Rider).ToArray();
            yield return (new SavedVehicle(e.Definition, new Vector3(p[0], p[1], p[2]), rotation, riders, e.RampDown, e.Damage)
            {
                Attachment = e.Attachment,
                Attachments = e.Attachments,
                Options = e.Options,
                LightsOff = e.LightsOff,
                FlightMode = e.FlightMode == (int)FlightMode.Hover ? FlightMode.Hover : FlightMode.Land,
                Flying = e.Flying,
                SeatJobs = e.SeatJobs?.Select(Rider).ToArray(),
                Wheels = e.Wheels,
                Motion = e.Motion,
                Still = e.Still,
                Held = e.Held,
            }, e.Items);
        }
    }

    /// <summary>
    /// A rider's lasting id as written (hexadecimal; none for an empty seat).
    /// </summary>
    static LastingId Rider(string text) =>
        ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value) ? new LastingId(value) : LastingId.None;
}
