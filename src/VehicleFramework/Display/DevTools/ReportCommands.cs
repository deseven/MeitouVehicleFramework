using System.Globalization;
using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The <c>vehicle</c> commands that print what a vehicle is, does and plans.
/// </summary>
static class ReportCommands
{
    const int DefaultGroundCells = 60, DefaultFarCells = 60, DefaultSeaCells = 40;

    internal static readonly VehicleCommand[] All =
    [
        new("settings", "<vehicle>", "", w => w.Count == 2 ? Settings(w) : null),
        new("slots", "<vehicle>", "", w => w.Count == 2 ? Slots(w.Vehicle) : null),
        new("weapons", "<vehicle>", "", w => w.Count == 2 ? Weapons(w.Vehicle) : null),
        new("wheels", "<vehicle>", "tyre forces", w => w.Count == 2 ? Wheels(w.Vehicle) : null),
        new("ground", "<vehicle> [cells]", "map of path costs", w => w.Count is 2 or 3 ? PathMaps.Ground(w.Vehicle, Cells(w, DefaultGroundCells)) : null),
        new("far", "<vehicle> [cells]", "the same, coarser", w => w.Count is 2 or 3 ? PathMaps.Far(w.Vehicle, Cells(w, DefaultFarCells)) : null),
        new("sea", "<vehicle> [cells]", "the same on water", w => w.Count is 2 or 3 ? PathMaps.Sea(w.Vehicle, Cells(w, DefaultSeaCells)) : null),
    ];

    static int Cells(CommandWords w, int usual) => (int)(w.Number(2) ?? usual);

    /// <summary>
    /// <c>settings</c>: every setting of the player's as it is, "speed max height 30 mode land stance auto ordered 0 claimed 0 ammo 0.50 speeds vehicles"
    /// (height and mode an air vehicle's only, and steam, whether it is kept up, a steam one's; ammo -: no weapon fitted needs any).
    /// </summary>
    static string Settings(CommandWords w)
    {
        var v = w.Vehicle;
        return $"speed {CommandWords.Of(v.SpeedLimit)}"
            + (v.Flight is { } flight ? $" height {VehicleListing.Metres(flight.CruiseHeight)} mode {CommandWords.Of(flight.Mode)}" : "")
            + (v.Boiler is { } boiler ? $" steam {(boiler.Keep ? "on" : "off")}" : "")
            + $" stance {CommandWords.Of(v.CombatStance)} ordered {(v.Ordered ? 1 : 0)} claimed {(v.Claimed ? 1 : 0)} ammo {v.AmmoFill?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-"}"
            + $" speeds {(w.Context.Snapshot.VehicleCharacterSpeeds ? "characters" : "vehicles")}";
    }

    /// <summary>
    /// <c>slots</c>: a line per slot (id, kind, size, required or not, its component's id or empty), then whether the vehicle works.
    /// </summary>
    static string Slots(VehicleSnapshot v)
    {
        var lines = v.Slots.Select(s =>
            $"{s.Slot.Id} {s.Slot.Kind} {s.Slot.Width}x{s.Slot.Height}{(s.Slot.Required ? " required" : s.Slot.OneOf is { } several ? $" one of {several} required" : "")}: {s.Component?.Id ?? "empty"}").ToList();
        lines.Add(v.Slots.Count == 0 ? "no slots" : v.Destroyed ? "a wreck" : !v.Operable ? "inoperable, missing: " + string.Join(", ", v.Missing.Select(s => s.Id))
            : v.Definition.Powerless ? "powerless: no top speed as fitted" : "operable");
        return string.Join('\n', lines);
    }

    /// <summary>
    /// <c>weapons</c>: a line per weapon station, "gun op=c:3.1 worked=1 unpowered=0 target=c:5.1 ordered=- bears=1 angles=0.120,-0.030
    /// shots=3,0 armed=1,0 at-will=1,1 status=ready,disarmed stored=40,40 carried=12,12" (- for nobody and none; from shots on, a figure for each
    /// weapon), then its ammo store's line (<see cref="VehicleListing.Ammo"/>, or "no ammo store"); without stations that line, or "no weapon stations".
    /// </summary>
    static string Weapons(VehicleSnapshot v)
    {
        var stations = v.Definition.Stations;
        if (stations.Count == 0 || v.Stations.Length != stations.Count) return VehicleListing.Ammo(v) ?? "no weapon stations";

        static string Who(CharacterId id) => id.IsNone ? "-" : $"c:{id.Slot}.{id.Generation}";
        static int Flag(bool on) => on ? 1 : 0;
        return string.Join('\n', stations.Select((station, i) =>
        {
            var s = v.Stations[i];
            string angles = s.Angles.Length == 0 ? "-" : string.Join(',', s.Angles.Select(x => x.ToString("0.000", CultureInfo.InvariantCulture)));
            string Each(Func<WeaponView, object> of) => s.Weapons.Length == 0 ? "-" : string.Join(',', s.Weapons.Select(of));
            static object Shots(int count) => count < 0 ? "-" : count;
            string shots = s.Shots.Length == 0 ? "-" : string.Join(',', s.Shots);
            return $"{station.Id} op={Who(s.Operator)} worked={Flag(s.Worked)} unpowered={Flag(s.Unpowered)} target={Who(s.Target)} ordered={Who(s.Ordered)} "
                + $"bears={Flag(s.Bears)} angles={angles} shots={shots} armed={Each(w => Flag(w.Armed))} at-will={Each(w => Flag(w.AtWill))} "
                + $"status={Each(w => StatusWord(w.Status))} stored={Each(w => Shots(w.Stored))} carried={Each(w => Shots(w.Carried))}";
        }).Append(VehicleListing.Ammo(v) ?? "no ammo store"));
    }

    static string StatusWord(WeaponStatus status) => status switch
    {
        WeaponStatus.Reloading => "reloading",
        WeaponStatus.Disarmed => "disarmed",
        WeaponStatus.NoOperator => "no-operator",
        WeaponStatus.OperatorDown => "operator-down",
        WeaponStatus.NoPower => "no-power",
        WeaponStatus.NoAmmo => "no-ammo",
        _ => "ready",
    };

    /// <summary>
    /// <c>wheels</c>: the vehicle's speed, its nose's and its roof's tilt, its driver's input, then a line per wheel: grounded, ground, load, grip
    /// limit, drive asked, the push along and across (and their share of the limit) and the ground's speed under it along and across.
    /// </summary>
    static string Wheels(VehicleSnapshot v)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, v.Rotation);
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        float pitch = MathF.Asin(Math.Clamp(forward.Y, -1, 1)) * 180 / MathF.PI;
        float tilt = MathF.Acos(Math.Clamp(up.Y, -1, 1)) * 180 / MathF.PI;
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture,
                $"{v.Id.Value} speed {v.Speed:0.0} pitch {pitch:0.0} tilt {tilt:0.0} throttle {v.Throttle:0.00} brake {v.Brake:0.00} steer {v.Steer:0.00}"),
        };
        for (int w = 0; w < v.Wheels.Length; w++)
        {
            var view = v.Wheels[w];
            var f = view.Forces;
            float used = f.Limit > 0 ? MathF.Sqrt(f.Along * f.Along + f.Across * f.Across) / f.Limit : 0;
            string ground = view.Grounded ? view.Ground.ToString() : "air";
            string push = string.Create(CultureInfo.InvariantCulture, $"along {f.Along:0} across {f.Across:0} used {used:0.00}");
            string speeds = string.Create(CultureInfo.InvariantCulture, $"fwd {f.Forward:0.0} side {f.Sideways:0.0}{(view.Spinning ? " spin" : "")}");
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"  w{w} {ground} load {f.Load:0} limit {f.Limit:0} drive {f.Drive:0} {push} {speeds}"));
        }

        return string.Join('\n', lines);
    }
}
