using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The framework's part of the mod sidecar file (<see cref="VehicleSystem"/> is its <c>IModSaveData</c>): a JSON object with the number of the
/// last notice read and the list of the vehicles (a save from before the notices' number is that list alone), each with its definition, pose, riders (by lasting id, seated again at the first step once they are in
/// the world), ramp (and whether it hung short of the ground), damage, attachment, option choices, how it stood or moved (wheel compressions, velocity, parked) and its inventory's items (the engine's container format). Those on its deck and its cargo are not kept:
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
        public bool Down { get; init; }
        /// <summary>
        /// Whether its lowered ramp hung short of the ground (absent in a save from before it: false, and fitted again at the first step).
        /// </summary>
        public bool RampShort { get; init; }
    }

    /// <summary>
    /// The file as written: the last notice read and the vehicles.
    /// </summary>
    sealed record File(int Notice, List<Entry> Vehicles);

    /// <summary>
    /// What a save holds: the number of the last notice read (0: none) and the vehicles, each with its inventory's items as written (null: none).
    /// </summary>
    public sealed record Saved(int NoticeRead, IReadOnlyList<(SavedVehicle Vehicle, string? Items)> Vehicles);

    public static void Write(Stream stream, IEnumerable<SavedVehicle> vehicles, int noticeRead = 0)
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
            Down = v.Down,
            RampShort = v.RampShort,
        }).ToList();
        JsonSerializer.Serialize(stream, new File(noticeRead, entries));
    }

    /// <summary>
    /// What <paramref name="stream"/> holds; a malformed vehicle is left out.
    /// </summary>
    public static Saved Read(Stream stream)
    {
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Array) return new Saved(0, [.. Vehicles(root.Deserialize<List<Entry>>() ?? [])]);

        var file = root.Deserialize<File>();
        return new Saved(file?.Notice ?? 0, [.. Vehicles(file?.Vehicles ?? [])]);
    }

    static IEnumerable<(SavedVehicle Vehicle, string? Items)> Vehicles(List<Entry> entries)
    {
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
                Down = e.Down,
                RampShort = e.RampShort,
            }, e.Items);
        }
    }

    /// <summary>
    /// A rider's lasting id as written (hexadecimal; none for an empty seat).
    /// </summary>
    static LastingId Rider(string text) =>
        ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value) ? new LastingId(value) : LastingId.None;
}
