namespace VehicleFramework.Vehicles;

/// <summary>
/// A character's place in a vehicle (the framework's state of the character, <see cref="CharacterCold.Mod{T}"/>): the vehicle and the seat's
/// index in its definition.
/// </summary>
public sealed record VehicleSeat(VehicleId Vehicle, int Seat);

/// <summary>
/// The vehicles as the snapshot has them (<see cref="WorldSnapshot.Extras"/>, published by <see cref="VehicleSystem"/>).
/// </summary>
/// <param name="All">Every vehicle, in the order they came.</param>
public sealed record VehicleViews(IReadOnlyList<VehicleSnapshot> All)
{
    /// <summary>
    /// A world without vehicles, cheats or a notice read.
    /// </summary>
    internal static readonly VehicleViews None = new([]);

    /// <summary>
    /// The cheats switched on (<see cref="VehicleCheat"/>).
    /// </summary>
    public IReadOnlySet<VehicleCheat> Cheats { get; init; } = new HashSet<VehicleCheat>();
    /// <summary>
    /// The number of the last notice the player has read in this game (0: none).
    /// </summary>
    public int NoticeRead { get; init; }
    /// <summary>
    /// Whether the vehicles go by their drivers' speed modes and not by their own limits (<see cref="SetSpeedControl"/>).
    /// </summary>
    public bool CharacterSpeeds { get; init; }
    /// <summary>
    /// The game's speed as the simulation was told it (<see cref="SetClockSpeed"/>).
    /// </summary>
    public float ClockSpeed { get; init; } = 1;
    /// <summary>
    /// The shells in flight, and those that burst within the last second (<see cref="VehicleShells"/>).
    /// </summary>
    public IReadOnlyList<ShellView> Shells { get; init; } = [];
    public IReadOnlyList<BurstView> Bursts { get; init; } = [];
}

/// <summary>
/// The vehicles' part of the engine's snapshots, in the framework's terms.
/// </summary>
public static class VehicleSnapshots
{
    extension(WorldSnapshot snapshot)
    {
        /// <summary>
        /// The vehicles in the snapshot (empty without any).
        /// </summary>
        public IReadOnlyList<VehicleSnapshot> Vehicles => snapshot.Extra<VehicleViews>()?.All ?? [];

        /// <summary>
        /// The shells in flight and the bursts of the last second in the snapshot (empty without any).
        /// </summary>
        public IReadOnlyList<ShellView> Shells => snapshot.Extra<VehicleViews>()?.Shells ?? [];
        public IReadOnlyList<BurstView> Bursts => snapshot.Extra<VehicleViews>()?.Bursts ?? [];

        /// <summary>
        /// The number of the framework's last notice read in this game (0: none).
        /// </summary>
        public int VehicleNoticeRead => snapshot.Extra<VehicleViews>()?.NoticeRead ?? 0;

        /// <summary>
        /// Whether the vehicles go by their drivers' speed modes and not by their own limits (<see cref="SetSpeedControl"/>).
        /// </summary>
        public bool VehicleCharacterSpeeds => snapshot.Extra<VehicleViews>()?.CharacterSpeeds ?? false;

        /// <summary>
        /// The game's speed as the vehicles were told it (<see cref="SetClockSpeed"/>).
        /// </summary>
        public float VehicleClockSpeed => snapshot.Extra<VehicleViews>()?.ClockSpeed ?? 1;

        /// <summary>
        /// Whether the snapshot is of a tick the world published with the vehicles in it: false for a world just made or loaded, whose
        /// snapshot does not tell what its save holds yet.
        /// </summary>
        public bool VehiclesPublished => snapshot.Extra<VehicleViews>() is not null;

        public bool VehicleCheatOn(VehicleCheat cheat) => snapshot.Extra<VehicleViews>()?.Cheats.Contains(cheat) ?? false;
    }

    extension(CharacterSnapshot character)
    {
        /// <summary>
        /// The vehicle the character sits in (none: on its feet).
        /// </summary>
        public VehicleId Riding => VehicleState.Vehicle(character.HeldBy) ?? VehicleId.None;
    }
}
