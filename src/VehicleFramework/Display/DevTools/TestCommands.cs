using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The <c>vehicle</c> commands that do to a vehicle what the game wouldn't, to test it; they run only with the developer tools on
/// (<see cref="VehicleDebug"/>).
/// </summary>
static class TestCommands
{
    const float DefaultTipDegrees = 180, DefaultLaunchSeconds = 1.5f;

    /// <summary>
    /// How far over the vehicle <c>tip</c> puts it (units).
    /// </summary>
    const float TipLift = 10;

    internal static readonly VehicleCommand[] All =
    [
        Test("fuel", "<vehicle> <amount> [transport|water|carbon|battery|<slot>]", "l, kg, kWh",
            w => w.Count is 3 or 4 && w.Found is { } v && w.Number(2) is >= 0 and var amount && Store(v, w.Count == 4 ? w[3] : null) is var (pool, slot)
                ? w.Issue(new SetVehicleFuel(v.Id, amount) { Pool = pool, Slot = slot, Tick = w.Tick }, "fuel issued") : null),
        Test("fill", "<vehicle>", "all it runs on", w => w.Count == 2 && w.Id is { } v ? w.Issue(new FillVehicle(v) { Tick = w.Tick }, "fill issued") : null),
        Test("boiler", "<vehicle> <degrees>", "", w => w.Count == 3 && w.Id is { } v && w.Number(2) is { } hot ? w.Issue(new SetBoiler(v, hot) { Tick = w.Tick }, "boiler issued") : null),
        Test("stow", "<vehicle> <item record> [count]", "put items in", w => w.Count is 3 or 4 && w.Id is { } v && (w.Count == 3 ? 1 : w.Number(3)) is >= 1 and var count
            ? w.Issue(new StowVehicleItems(v, w[2], (int)count) { Tick = w.Tick }, "stow issued") : null),
        Test("damage", "<vehicle> <amount>", "", w => w.Count == 3 && w.Id is { } v && w.Number(2) is > 0 and var amount
            ? w.Issue(new DamageVehicle(v, amount) { Tick = w.Tick }, "damage issued") : null),
        Test("break", "<vehicle>", "", w => w.Count == 2 && w.Found is { } v && TestKeys.Hit(v, destroy: false, w.Tick) is { } hit ? w.Issue(hit, "break issued") : null),
        Test("tip", "<vehicle> [degrees]", "roll it over", w => w.Count is 2 or 3 && w.Found is { } v
            ? w.Issue(Tip(v, w.Number(2) ?? DefaultTipDegrees, w.Tick), "tip issued") : null),
        Test("launch", "<vehicle> <degrees> <m/s> [seconds] [--yaw <degrees>]", "throw it, pitched", w => Launch(w) is { } tilt ? w.Issue(tilt, "launch issued") : null),
        Test("shove", "<vehicle> <m/s> [degrees]", "", w => w.Count is 3 or 4 && w.Found is { } v && w.Number(2) is { } speed && (w.Count == 3 ? 0 : w.Number(3)) is { } degrees
            ? w.Issue(Shove(v, speed, degrees, w.Tick), "shove issued") : null),
        Test("combat", "<vehicle> auto|off|ground_assault|ground_range|ground_avoid|mech_armed|mech_avoid|air_assault|air_range|air_avoid", "",
            w => w.Count == 3 && w.Id is { } v && CombatSetting.Parse(w[2]) is not null ? w.Issue(new SetVehicleCombat(v, w[2]) { Tick = w.Tick }, "combat " + w[2] + " issued") : null),
    ];

    static VehicleCommand Test(string name, string takes, string does, Func<CommandWords, string?> run) =>
        new(name, takes, does, w => VehicleDebug.Allowed() ? run(w) : null);

    /// <summary>
    /// The stores of <paramref name="v"/> that <c>fuel</c> sets: all of the kind <paramref name="named"/>, filled in their order, or the one in that
    /// slot. A kind's word counts before a slot's id. Without one its tanks, or the only kind it has; with none such it throws and says which there are.
    /// </summary>
    internal static (FuelPool Pool, string? Slot) Store(VehicleSnapshot v, string? named)
    {
        static string Kind(FuelPool pool) => pool switch { FuelPool.Tanks => "fuel", FuelPool.Cargo => "transport", _ => CommandWords.Of(pool) };
        FuelPool[] kinds = [.. v.Tanks.Select(t => t.Pool).Distinct()];
        if (kinds.Length == 0) throw new ArgumentException("it has no stores");
        if (named is null && kinds.Contains(FuelPool.Tanks)) return (FuelPool.Tanks, null);
        if (named is null && kinds.Length == 1) return (kinds[0], null);

        foreach (var pool in kinds)
            if (named == Kind(pool)) return (pool, null);
        string[] slots = [.. v.Tanks.Select(t => TankSlots.Key(v.Definition, t.Slot)).OfType<string>()];
        return named is not null && slots.Contains(named) ? (default, named)
            : throw new ArgumentException((named is null ? "which store: " : $"no store '{named}': ") + string.Join(", ", kinds.Select(Kind).Concat(slots).Distinct()));
    }

    /// <summary>
    /// <c>tip</c>'s placing: the vehicle rolled about its length by <paramref name="degrees"/> a metre over where it is.
    /// </summary>
    static PlaceVehicle Tip(VehicleSnapshot v, float degrees, long tick)
    {
        var over = Quaternion.Normalize(v.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * MathF.PI / 180));
        return new PlaceVehicle(v.Id, v.Position + new Vector3(0, TipLift, 0), over) { Tick = tick };
    }

    /// <summary>
    /// <c>shove</c>'s blow: <paramref name="speed"/> metres per second, <paramref name="degrees"/> to the right of the vehicle's heading.
    /// </summary>
    static ShoveVehicle Shove(VehicleSnapshot v, float speed, float degrees, long tick)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, v.Rotation) with { Y = 0 };
        forward = forward.LengthSquared() > 1e-6f ? Vector3.Normalize(forward) : Vector3.UnitZ;
        var way = Vector3.Transform(forward, Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180));
        return new ShoveVehicle(v.Id, way * (speed * VehicleListing.UnitsPerMetre)) { Tick = tick };
    }

    /// <summary>
    /// <c>launch &lt;vehicle&gt; &lt;degrees&gt; &lt;m/s&gt; [seconds] [--yaw &lt;degrees&gt;]</c>'s tilt test (<see cref="TiltVehicle"/>); null for
    /// bad words or no such vehicle.
    /// </summary>
    static TiltVehicle? Launch(CommandWords w)
    {
        var words = w.Context.Arguments.ToList();
        float? yaw = null;
        int at = words.IndexOf("--yaw");
        if (at >= 0)
        {
            if (at + 1 >= words.Count || CommandWords.Number(words[at + 1]) is not { } deg) return null;

            yaw = deg * MathF.PI / 180;
            words.RemoveRange(at, 2);
        }

        if (words.Count is not (4 or 5) || w.Find(words[1]) is not { } v || CommandWords.Number(words[2]) is not { } pitch || CommandWords.Number(words[3]) is not { } speed) return null;

        float seconds = words.Count == 5 && CommandWords.Number(words[4]) is { } over ? over : DefaultLaunchSeconds;
        return new TiltVehicle(v.Id, pitch, seconds, speed) { Yaw = yaw, Tick = w.Tick };
    }
}
