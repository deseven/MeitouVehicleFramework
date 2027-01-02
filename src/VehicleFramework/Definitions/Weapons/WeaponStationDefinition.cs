using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Who works a weapon station (<see cref="WeaponStationDefinition.Operator"/>): the rider of one of its definer's seats, or whoever drives.
/// A weapon always fires in a character's name (its skill, its XP, its crimes): a station nobody works does nothing.
/// </summary>
public readonly record struct WeaponOperator
{
    /// <summary>
    /// The seat, counted among the seats of whatever defines the station (the vehicle's own, or the component's); -1: the driver.
    /// </summary>
    public int SeatIndex { get; private init; }

    /// <summary>
    /// Whoever drives the vehicle now (<see cref="Vehicle.Driver"/>).
    /// </summary>
    public static readonly WeaponOperator Driver = new() { SeatIndex = -1 };

    /// <summary>
    /// The rider of seat <paramref name="index"/> of the station's definer.
    /// </summary>
    public static WeaponOperator Seat(int index) => new() { SeatIndex = index };

    public bool IsDriver => SeatIndex < 0;
}

/// <summary>
/// Something that aims, on a vehicle or on a component (<see cref="VehicleDefinition.Stations"/>, <see cref="ComponentDefinition.Weapons"/>):
/// one operator, one target, one aim. With a <see cref="Carriage"/> of its own it carries its weapons rigidly and aims them together (an
/// arm); without, it is a plain mount for one weapon, which stands on its own carriage (a turret's pedestal). The framework finds its
/// operator, its power and its target (<see cref="Targeting"/>), turns it and asks each weapon whether it fires; what a weapon is and does
/// is the weapon's (<see cref="WeaponDefinition"/>).
/// </summary>
/// <param name="Id">Its id among its definer's stations: a save names it.</param>
/// <param name="Position">Where it stands, in the definer's space (a component's: its mount's).</param>
/// <param name="Yaw">The way it faces at rest (radians from forward toward +x).</param>
public sealed record WeaponStationDefinition(string Id, Vector3 Position, float Yaw)
{
    /// <summary>
    /// The name the interface shows (English, translated through <see cref="VehicleDefinition.Translate"/>; empty: its operator's seat's).
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// Who works it.
    /// </summary>
    public WeaponOperator Operator { get; init; } = WeaponOperator.Driver;
    /// <summary>
    /// The carriage its weapons ride (null: a mount for one weapon on that weapon's own carriage).
    /// </summary>
    public CarriageDefinition? Carriage { get; init; }
    /// <summary>
    /// Where its weapons go. Without a <see cref="Carriage"/>: one.
    /// </summary>
    public IReadOnlyList<WeaponPlace> Places { get; init; } = [];
    /// <summary>
    /// The mod's own choice of target (null: the game's turret's, <see cref="WeaponTargeting.Game"/>), asked while one of its weapons fires at
    /// will (<see cref="WeaponSwitch.AtWill"/>).
    /// </summary>
    public IWeaponTargeting? Targeting { get; init; }

    /// <summary>
    /// A mount at <paramref name="position"/> facing <paramref name="yaw"/> for the weapon installed in <paramref name="slot"/>, worked by
    /// <paramref name="operator"/>.
    /// </summary>
    public static WeaponStationDefinition Mount(string id, string slot, Vector3 position, float yaw, WeaponOperator @operator) =>
        new(id, position, yaw) { Operator = @operator, Places = [new WeaponPlace(Vector3.Zero) { Slot = slot }] };

    /// <summary>
    /// What is wrong with <paramref name="stations"/> of a definer with <paramref name="seats"/> and <paramref name="slots"/>, or null.
    /// </summary>
    internal static string? Problem(IReadOnlyList<WeaponStationDefinition> stations, IReadOnlyList<SeatDefinition> seats, IReadOnlyList<SlotDefinition> slots)
    {
        if (stations.DistinctBy(s => s.Id).Count() != stations.Count) return "Every weapon station needs an id of its own.";

        foreach (var station in stations)
        {
            if (station.Problem() is { } problem) return problem;
            if (station.Operator is { IsDriver: false, SeatIndex: var seat } && (seat >= seats.Count || seats[seat].Walks))
                return "A weapon station's operator sits in one of its definer's seats, and not a walking one.";
            if (station.Places.Any(p => p.Slot is { } slot && slots.All(own => own.Id != slot))) return "A weapon's place names one of its definer's own slots.";
        }

        return null;
    }

    internal string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Contains('/')) return "A weapon station needs an id, without a '/'.";
        if (!float.IsFinite(Position.LengthSquared() + Yaw)) return "A weapon station needs a finite place.";
        if (Places.Count == 0) return "A weapon station needs a place for a weapon.";
        if (Carriage is null && Places.Count != 1) return "A weapon station without a carriage of its own is a mount for one weapon.";
        if (Places.Any(p => p.Slot is null == p.Weapon is null)) return "A weapon's place names a slot or has a weapon built in, not both.";
        if (Places.Select(p => p.Weapon?.Problem()).FirstOrDefault(p => p is not null) is { } weapon) return weapon;

        return Carriage?.Problem();
    }
}

/// <summary>
/// A weapon's place on a station: in the frame of the station's carriage (its tilting frame's origin the elbow, +z the way it points), or
/// in the station's space when the station has none (the weapon's own carriage stands there). It holds the weapon installed in
/// <see cref="Slot"/>, or a fixed one (<see cref="Weapon"/>).
/// </summary>
public sealed record WeaponPlace(Vector3 Position)
{
    /// <summary>
    /// The slot whose installed weapon stands here: one of the definer's own (a component's <see cref="ComponentDefinition.Slots"/>, a
    /// vehicle's <see cref="VehicleDefinition.Slots"/>). Empty, nothing stands here.
    /// </summary>
    public string? Slot { get; init; }
    /// <summary>
    /// The weapon built in here (null: <see cref="Slot"/>'s).
    /// </summary>
    public WeaponDefinition? Weapon { get; init; }
    /// <summary>
    /// How the weapon is turned in its place (its roll about the barrel: a gun hung on an arm's side).
    /// </summary>
    public Quaternion Rotation { get; init; } = Quaternion.Identity;
}
