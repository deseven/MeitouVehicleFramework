using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The framework's part of the mod sidecar file (<see cref="VehicleSystem"/> is its <c>IModSaveData</c>): a JSON object with the number of the
/// last notice read and the list of the vehicles (a save from before the notices' number is that list alone), each with its definition, pose, riders (by lasting id, seated again at the first step once they are in
/// the world), ramp, damage, components (each slot's component id, and their items as one container in the engine's format, each in its slot's section), how it stood or moved (wheel compressions, velocity, parked) and its inventory's items (the engine's container format; a storage of several grids
/// the first's there and the others' in <c>MoreItems</c>, absent with one). Those on its deck and its cargo are not kept:
/// they are taken aboard again where they stand.
/// </summary>
static class VehicleSave
{
    sealed record Entry(string Definition, float[] Pose, string[] Riders, bool RampDown, float Damage, string? Items)
    {
        /// <summary>
        /// Its component in each slot, by slot id (null in a save from before the components), and its components inventory as
        /// the engine's container save writes it.
        /// </summary>
        public Dictionary<string, string>? Components { get; init; }
        public string? ComponentItems { get; init; }
        /// <summary>
        /// The items of its further inventory grids, each as <see cref="Items"/> is written (null: one grid, or none holds anything).
        /// </summary>
        public string?[]? MoreItems { get; init; }
        public bool LightsOff { get; init; }
        /// <summary>
        /// Its engine (null: off and not idling): whether it ran, the ticks since its last start began, the ticks it had idled and
        /// whether it had a driver.
        /// </summary>
        public int[]? Engine { get; init; }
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
        public float[]? Walk { get; init; }
    }

    /// <summary>
    /// How far from 1 a saved rotation's squared length may be to count as a turn.
    /// </summary>
    const float UnitSlack = 1e-5f;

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
            [.. v.Riders.Select(r => r.ToString())], v.RampDown, v.Damage,
            v.Inventories is [var first, ..] ? Locks.ContainerSave.Write(first) : null)
        {
            MoreItems = v.Inventories.Skip(1).Any(g => g.Items.Count > 0) ? [.. v.Inventories.Skip(1).Select(g => Locks.ContainerSave.Write(g))] : null,
            Components = v.Components is { } components ? [with(components)] : null,
            ComponentItems = v.ComponentItems,
            LightsOff = v.LightsOff,
            Engine = v.Engine,
            FlightMode = (int)v.FlightMode,
            Flying = v.Flying,
            SeatJobs = v.SeatJobs is { } jobs && jobs.Any(j => !j.IsNone) ? [.. jobs.Select(j => j.ToString())] : null,
            Wheels = v.Wheels,
            Motion = v.Motion,
            Still = v.Still,
            Held = v.Held,
            Down = v.Down,
            Walk = v.Walk,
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

            // One that is a turn already is taken as written: made unit again it could differ in its last bit from the body it was saved from.
            var written = new Quaternion(p[3], p[4], p[5], p[6]);
            var rotation = MathF.Abs(written.LengthSquared() - 1) < UnitSlack ? written : Quaternion.Normalize(written);
            var riders = e.Riders.Select(Rider).ToArray();
            yield return (new SavedVehicle(e.Definition, new Vector3(p[0], p[1], p[2]), rotation, riders, e.RampDown, e.Damage)
            {
                Components = e.Components,
                ComponentItems = e.ComponentItems,
                MoreItems = e.MoreItems,
                LightsOff = e.LightsOff,
                Engine = e.Engine,
                FlightMode = e.FlightMode == (int)FlightMode.Hover ? FlightMode.Hover : FlightMode.Land,
                Flying = e.Flying,
                SeatJobs = e.SeatJobs?.Select(Rider).ToArray(),
                Wheels = e.Wheels,
                Motion = e.Motion,
                Still = e.Still,
                Held = e.Held,
                Down = e.Down,
                Walk = e.Walk,
            }, e.Items);
        }
    }

    /// <summary>
    /// A rider's lasting id as written (hexadecimal; none for an empty seat).
    /// </summary>
    static LastingId Rider(string text) =>
        ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value) ? new LastingId(value) : LastingId.None;
}
