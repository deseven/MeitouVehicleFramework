using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The framework's part of the mod sidecar file (<see cref="VehicleSystem"/> is its <c>IModSaveData</c>): a JSON object with the number of the
/// last notice read and the list of the vehicles (a save from before the notices' number is that list alone), each with its id, definition, pose, riders (by lasting id, seated again at the first step once they are in
/// the world), ramps (the first's down or not, and all of them only for a vehicle with several), damage, the chassis' own tanks' litres and the tanks' switches, a steam engine's boiler, components (each slot's component id, and their items as one container in the engine's format, each in its slot's section; a tank's litres are its item's charges), how it stood or moved (wheel compressions, velocity, parked), its inventory's items (the engine's container format; a storage of several grids
/// the first's there and the others' in <c>MoreItems</c>, absent with one) and its ammo store's (<c>Ammo</c>, the same format; absent when empty). Those on its deck are not kept, and its cargo (the buildings there) only by id, for when
/// its definition is gone: both are taken aboard again where they stand. Neither is a driver's route nor a mod's claim (<see cref="VehicleClaim"/>): a vehicle under way coasts to a stop after a load.
/// </summary>
static class VehicleSave
{
    sealed record Entry(string Definition, float[] Pose, string[] Riders, bool RampDown, float Damage, string? Items)
    {
        /// <summary>
        /// Its <see cref="VehicleId"/> (absent: a save from before they were kept).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int Id { get; init; }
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
        /// <summary>
        /// Its ammo store's items, as <see cref="Items"/> is written (absent: none, or a save from before the stores).
        /// </summary>
        public string? Ammo { get; init; }
        public bool LightsOff { get; init; }
        /// <summary>
        /// Whether each of its ramps is down, in the definition's order (absent with one ramp or none: <see cref="RampDown"/> is the first's).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public bool[]? RampsDown { get; init; }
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
        /// The player's settings of it (<see cref="SpeedLimit"/>'s and <see cref="CombatStance"/>'s numbers, an air vehicle's height in units),
        /// each absent as it comes (also in a save from before them).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int SpeedLimit { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int CombatStance { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public float? CruiseHeight { get; init; }
        /// <summary>
        /// The id of the vehicle that tows it (absent: none), and where a drawbar that steers points (radians; absent: straight ahead, or none).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int TowedBy { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public float? DrawbarTurn { get; init; }
        /// <summary>
        /// Who holds each seat as a job, by seat, as <see cref="Riders"/> are written (null: nobody).
        /// </summary>
        public string[]? SeatJobs { get; init; }
        /// <summary>
        /// The ids of the buildings on its deck (<see cref="Vehicle.Cargo"/>; absent: none, or a save from before this).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string[]? Cargo { get; init; }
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
        /// <summary>
        /// The ticks a hull has lain tilted past the recovery tilt (<see cref="Vehicle.TiltedTicks"/>; absent: none).
        /// </summary>
        public int? Tilted { get; init; }
        /// <summary>
        /// A hull's screw as it turns (<see cref="Vehicle.ScrewShare"/>; absent: idle).
        /// </summary>
        public float? Screw { get; init; }
        /// <summary>
        /// A hull's further screws as they turn (<see cref="Vehicle.MoreScrewShares"/>; absent: all idle).
        /// </summary>
        public float[]? Screws { get; init; }
        /// <summary>
        /// The ticks each open seat's rider has been under the water (<see cref="Vehicle.Covered"/>; absent: none).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int[]? Covered { get; init; }
        /// <summary>
        /// A hull's anchors, each as <see cref="VehicleAnchors.Saved"/> writes it, always written when it has them (absent: none, or a save from
        /// before them).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public float[][]? Anchors { get; init; }
        /// <summary>
        /// The litres in the chassis' own regular and transport tanks (absent: full, and empty); a fuel slot's tank's are its item's charges.
        /// </summary>
        public float? OwnFuel { get; init; }
        public float? OwnCargo { get; init; }
        /// <summary>
        /// The litres burnt but not yet taken from its tanks (<see cref="Vehicle.FuelOwed"/>; absent: none).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public float? FuelOwed { get; init; }
        /// <summary>
        /// The same of its engine's further feeds, from the second on (<see cref="Vehicle.Feeds"/>; absent: none owed).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public float[]? MoreOwed { get; init; }
        /// <summary>
        /// A steam engine's boiler (<see cref="BoilerState"/>): its temperature (absent: cold, or none) and whether its fire is kept.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public float? Boiler { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool KeepSteam { get; init; }
        /// <summary>
        /// Whether it is plugged in (<see cref="Vehicle.Plug"/>; absent: no).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool Plugged { get; init; }
        /// <summary>
        /// The litres in each of its built-in tanks, always written when it has them (absent: none, or a save from before them).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public float[]? BuiltIn { get; init; }
        /// <summary>
        /// Its fuel slots whose tank the engine uses, gives fuel and takes fuel (<see cref="FuelTap"/>; absent: as their components say).
        /// </summary>
        public string[]? Uses { get; init; }
        public string[]? Gives { get; init; }
        public string[]? Takes { get; init; }
        /// <summary>
        /// Its weapon stations by id, each as <see cref="VehicleWeapons.Saved"/> writes it (absent: none, or a save from before them).
        /// </summary>
        public Dictionary<string, float[]>? Weapons { get; init; }
        /// <summary>
        /// Its weapon stations' targets by id: the lasting ids of what each aims at and of what it was ordered onto (absent: none).
        /// </summary>
        public Dictionary<string, ulong[]>? WeaponTargets { get; init; }
    }

    /// <summary>
    /// How far from 1 a saved rotation's squared length may be to count as a turn.
    /// </summary>
    const float UnitSlack = 1e-5f;

    /// <summary>
    /// The file as written: the last notice read and the vehicles.
    /// </summary>
    sealed record File(int Notice, List<Entry> Vehicles)
    {
        /// <summary>
        /// The id the last vehicle put in the world got, there still or not (absent: as with <see cref="Entry.Id"/>).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int LastId { get; init; }
        /// <summary>
        /// Whether the vehicles go by their drivers' speed modes (<see cref="SetSpeedControl"/>; absent: by their own limits).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool CharacterSpeeds { get; init; }
        /// <summary>
        /// The shells in flight (absent: none) and the number the last one launched got.
        /// </summary>
        public List<ShellEntry>? Shells { get; init; }
        public int NextShell { get; init; }
        /// <summary>
        /// The deck buildings of dropped vehicles still to be cleared (absent: none; only a save made right after such a load has any).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string[]? Strays { get; init; }
    }

    /// <summary>
    /// A shell in flight: its number, its definition's id, where it is and its velocity (six numbers), the seconds it has flown and its
    /// shooter's lasting id (as <see cref="Entry.Riders"/> are written).
    /// </summary>
    sealed record ShellEntry(int Id, string Definition, float[] Motion, float Age, string Shooter);

    /// <summary>
    /// What a save holds: the number of the last notice read (0: none), the vehicles, each with its inventory's items as written (null: none), and
    /// whether the vehicles go by their drivers' speed modes.
    /// </summary>
    public sealed record Saved(int NoticeRead, IReadOnlyList<(SavedVehicle Vehicle, string? Items)> Vehicles)
    {
        /// <summary>
        /// The id the last vehicle got (0: a save from before they were kept).
        /// </summary>
        public int LastId { get; init; }
        public bool CharacterSpeeds { get; init; }
        /// <summary>
        /// The shells in flight (a malformed one left out) and the number the last one launched got.
        /// </summary>
        public IReadOnlyList<SavedShell> Shells { get; init; } = [];
        public int NextShell { get; init; }
        public IReadOnlyList<string> Strays { get; init; } = [];
    }

    public static void Write(Stream stream, IEnumerable<SavedVehicle> vehicles, int noticeRead = 0, IReadOnlyList<SavedShell>? shells = null, int nextShell = 0, bool characterSpeeds = false,
        IReadOnlyCollection<string>? strays = null, int lastId = 0)
    {
        var entries = vehicles.Select(v => new Entry(v.Definition,
            [v.Position.X, v.Position.Y, v.Position.Z, v.Rotation.X, v.Rotation.Y, v.Rotation.Z, v.Rotation.W],
            [.. v.Riders.Select(r => r.ToString())], v.RampDown, v.Damage,
            v.Inventories is [var first, ..] ? Locks.ContainerSave.Write(first) : null)
        {
            Id = v.Id,
            MoreItems = v.Inventories.Skip(1).Any(g => g.Items.Count > 0) ? [.. v.Inventories.Skip(1).Select(g => Locks.ContainerSave.Write(g))] : null,
            Components = v.Components is { } components ? [with(components)] : null,
            ComponentItems = v.ComponentItems,
            Ammo = v.Ammo,
            LightsOff = v.LightsOff,
            RampsDown = v.RampsDown,
            Engine = v.Engine,
            FlightMode = (int)v.FlightMode,
            Flying = v.Flying,
            SpeedLimit = (int)v.SpeedLimit,
            CombatStance = (int)v.CombatStance,
            CruiseHeight = v.CruiseHeight,
            TowedBy = v.TowedBy,
            DrawbarTurn = v.DrawbarTurn,
            Cargo = v.Cargo,
            SeatJobs = v.SeatJobs is { } jobs && jobs.Any(j => !j.IsNone) ? [.. jobs.Select(j => j.ToString())] : null,
            Wheels = v.Wheels,
            Motion = v.Motion,
            Still = v.Still,
            Held = v.Held,
            Down = v.Down,
            Walk = v.Walk,
            Tilted = v.Tilted,
            Screw = v.Screw,
            Screws = v.Screws,
            Anchors = v.Anchors,
            Covered = v.Covered,
            OwnFuel = v.OwnFuel,
            OwnCargo = v.OwnCargo,
            FuelOwed = v.FuelOwed,
            MoreOwed = v.MoreOwed,
            Boiler = v.Boiler,
            KeepSteam = v.KeepSteam,
            Plugged = v.Plugged,
            BuiltIn = v.BuiltIn,
            Uses = v.Uses,
            Gives = v.Gives,
            Takes = v.Takes,
            Weapons = v.Weapons,
            WeaponTargets = v.WeaponTargets,
        }).ToList();
        var flying = shells is { Count: > 0 }
            ? shells.Select(s => new ShellEntry(s.Id, s.Definition, [s.Position.X, s.Position.Y, s.Position.Z, s.Velocity.X, s.Velocity.Y, s.Velocity.Z],
                s.Age, s.Shooter.ToString())).ToList()
            : null;
        JsonSerializer.Serialize(stream, new File(noticeRead, entries) { CharacterSpeeds = characterSpeeds, Shells = flying, NextShell = nextShell,
            Strays = strays is { Count: > 0 } ? [.. strays] : null, LastId = lastId });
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
        return new Saved(file?.Notice ?? 0, [.. Vehicles(file?.Vehicles ?? [])])
        {
            CharacterSpeeds = file?.CharacterSpeeds ?? false,
            Shells = [.. Shells(file?.Shells ?? [])],
            NextShell = file?.NextShell ?? 0,
            Strays = file?.Strays ?? [],
            LastId = file?.LastId ?? 0,
        };
    }

    static IEnumerable<SavedShell> Shells(List<ShellEntry> entries)
    {
        foreach (var e in entries)
            if (e?.Definition is not null && e.Motion is { Length: 6 } m && e.Shooter is not null)
                yield return new SavedShell(e.Id, e.Definition, new Vector3(m[0], m[1], m[2]), new Vector3(m[3], m[4], m[5]), Rider(e.Shooter), e.Age);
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
                Id = e.Id,
                Components = e.Components,
                ComponentItems = e.ComponentItems,
                MoreItems = e.MoreItems,
                Ammo = e.Ammo,
                LightsOff = e.LightsOff,
                RampsDown = e.RampsDown,
                Engine = e.Engine,
                FlightMode = e.FlightMode == (int)FlightMode.Hover ? FlightMode.Hover : FlightMode.Land,
                Flying = e.Flying,
                SpeedLimit = Known((SpeedLimit)Math.Clamp(e.SpeedLimit, byte.MinValue, byte.MaxValue)),
                CombatStance = Known((CombatStance)Math.Clamp(e.CombatStance, byte.MinValue, byte.MaxValue)),
                CruiseHeight = e.CruiseHeight,
                TowedBy = e.TowedBy,
                DrawbarTurn = e.DrawbarTurn,
                SeatJobs = e.SeatJobs?.Select(Rider).ToArray(),
                Cargo = e.Cargo,
                Wheels = e.Wheels,
                Motion = e.Motion,
                Still = e.Still,
                Held = e.Held,
                Down = e.Down,
                Walk = e.Walk,
                Tilted = e.Tilted,
                Screw = e.Screw,
                Screws = e.Screws is { } screws && screws.All(float.IsFinite) ? screws : null,
                Anchors = e.Anchors,
                Covered = e.Covered,
                OwnFuel = e.OwnFuel,
                OwnCargo = e.OwnCargo,
                FuelOwed = e.FuelOwed,
                MoreOwed = e.MoreOwed,
                Boiler = e.Boiler,
                KeepSteam = e.KeepSteam,
                Plugged = e.Plugged,
                BuiltIn = e.BuiltIn,
                Uses = e.Uses,
                Gives = e.Gives,
                Takes = e.Takes,
                Weapons = e.Weapons,
                WeaponTargets = e.WeaponTargets,
            }, e.Items);
        }
    }

    /// <summary>
    /// A saved setting, the default for a value this version does not know.
    /// </summary>
    static T Known<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? value : default;

    /// <summary>
    /// A rider's lasting id as written (hexadecimal; none for an empty seat).
    /// </summary>
    static LastingId Rider(string text) =>
        ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value) ? new LastingId(value) : LastingId.None;
}
