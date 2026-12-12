using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A wheel's tyre at its last step, for the <c>vehicle wheels</c> diagnostics (world units: forces in kg units/s², speeds in units/s): the load
/// on it, the most its grip holds, the drive its engine share asked, the push it gave along and across the wheel, and the ground's speed under it
/// along and across.
/// </summary>
public readonly record struct WheelForces(float Load, float Limit, float Drive, float Along, float Across, float Forward, float Sideways);

/// <summary>
/// A wheel as drawn: its steering turn (radians, positive toward the vehicle's +x), its roll about its axle (radians) and how far its centre sits
/// below its mount (units).
/// </summary>
public readonly record struct WheelView(float Steer, float Spin, float Drop)
{
    public bool Grounded { get; init; }
    /// <summary>
    /// Whether its drive asks for more than its grip holds (it spins: the host kicks dust under it).
    /// </summary>
    public bool Spinning { get; init; }
    /// <summary>
    /// The ground type it stands on (a vehicle's deck is Metal; meaningless while it is not <see cref="Grounded"/>).
    /// </summary>
    public GroundType Ground { get; init; }
    /// <summary>
    /// Its tyre's forces at its last step (diagnostics; default while it hangs free).
    /// </summary>
    public WheelForces Forces { get; init; }
}

/// <summary>
/// A walker's foot as drawn: its sole's middle (world), its heading, its sole's up and whether it stands on the ground.
/// </summary>
public readonly record struct LegView(Vector3 Foot, float Yaw, Vector3 Normal, bool Planted, Vector3 Bend = default, GroundType Ground = default);

/// <summary>
/// A vehicle as a tick publishes it: its definition, where its origin is and how it is turned, its wheels in the
/// definition's order and who sits in each seat (none for a free seat).
/// </summary>
public sealed record VehicleSnapshot(VehicleId Id, VehicleDefinition Definition, Vector3 Position, Quaternion Rotation, WheelView[] Wheels,
    CharacterId[] Riders)
{
    /// <summary>
    /// A walker's legs, in the definition's order (none for any other).
    /// </summary>
    public LegView[] Legs { get; init; } = [];
    /// <summary>
    /// The seats whose rider does nothing from them (an animal, one who is down), by seat; empty: none.
    /// </summary>
    public bool[] Passive { get; init; } = [];
    /// <summary>
    /// The speed along its length (units per second, negative backwards).
    /// </summary>
    public float Speed { get; init; }
    /// <summary>
    /// Where its driver takes it (null: nowhere).
    /// </summary>
    public Vector3? Goal { get; init; }
    /// <summary>
    /// The points of its path still ahead (0 while it is asked for or without a goal).
    /// </summary>
    public int PathLeft { get; init; }
    /// <summary>
    /// Its part in a convoy on its way (the dev console's list): <c>lead</c>, <c>trail</c>, <c>rejoin</c>, <c>parted</c>; null in none.
    /// </summary>
    public string? Column { get; init; }
    /// <summary>
    /// The cap on its driver's speed (units per second; the dev console's list).
    /// </summary>
    public float SpeedCap { get; init; }
    /// <summary>
    /// The drive's power now, in watts (an engine's; a manual one's the work of who drives, pushes and pulls it, 0 with nobody).
    /// </summary>
    public float Watts { get; init; }
    /// <summary>
    /// Its planned path still to go (the dev console's far view).
    /// </summary>
    public IReadOnlyList<Vector3> FarAhead { get; init; } = [];
    /// <summary>
    /// The points of its path still ahead (the dev console's ground view).
    /// </summary>
    public IReadOnlyList<Vector3> PathAhead { get; init; } = [];
    /// <summary>
    /// What is left of its column's route when it sails in a column of hulls (the world map's line: its path is only the piece of that
    /// it steers by); empty otherwise.
    /// </summary>
    public IReadOnlyList<Vector3> RouteAhead { get; init; } = [];
    /// <summary>
    /// Whether its body is held still: parked, its driver asleep, or its ground not there yet.
    /// </summary>
    public bool Held { get; init; }
    /// <summary>
    /// How far its ramp is lowered (0 raised, 1 lowered).
    /// </summary>
    public float RampLowered { get; init; }
    /// <summary>
    /// Whether its ramp is going down or down.
    /// </summary>
    public bool RampDown { get; init; }
    /// <summary>
    /// Its ramp's fit to the ground: a plate that only tilts, how many times its definition's length it is when lowered; a sliding one, its
    /// lowered angle (radians).
    /// </summary>
    public float RampFit { get; init; } = 1;
    /// <summary>
    /// Its slots in the definition's order, each with what is installed in it: what a window of slots shows (each slot's kind,
    /// size and places on <see cref="VehicleDefinition.Picture"/> are the slot's own).
    /// </summary>
    public IReadOnlyList<SlotView> Slots => [.. Definition.AllSlots.Select(s => new SlotView(s, Definition.Installed.GetValueOrDefault(s.Id)))];
    /// <summary>
    /// Whether it works (<see cref="VehicleDefinition.Operable"/>), and the required slots that are empty.
    /// </summary>
    public bool Operable => Definition.Operable;
    public IReadOnlyList<SlotDefinition> Missing => Definition.Missing;
    /// <summary>
    /// The container key of its components inventory (<see cref="VehicleComponents.Key"/>): its sections are the slots, by id.
    /// </summary>
    public string ComponentsKey => VehicleComponents.Key(Id);
    /// <summary>
    /// Its lights are switched off (false: on auto).
    /// </summary>
    public bool LightsOff { get; init; }
    /// <summary>
    /// Its lights may shine: it has some, they are on auto, its driver sits in it and it is not broken (the night is the renderer's rule).
    /// </summary>
    public bool LightsLit => Definition.Lights.Count > 0 && !LightsOff && !Broken && HasDriver && !LampsDead;
    /// <summary>
    /// Whether somebody drives it from a seat that does (<see cref="VehicleDefinition.Drives"/>: its driver's, or any of a walking team's; not one
    /// who is <see cref="Passive"/> there).
    /// </summary>
    public bool HasDriver
    {
        get
        {
            for (int s = 0; s < Riders.Length; s++)
                if (!Riders[s].IsNone && Definition.Drives(s) && !(s < Passive.Length && Passive[s])) return true;

            return false;
        }
    }
    /// <summary>
    /// Whether it is night by the game's rule for its night lamps (the daylight factor at most <c>WorldLights.NightDaylightLimit</c>).
    /// </summary>
    public bool Night { get; init; }
    /// <summary>
    /// Its lamps shine now: <see cref="LightsLit"/> at night (their glass glows).
    /// </summary>
    public bool LightsShine => LightsLit && Night;
    /// <summary>
    /// The characters it carries on its closed deck.
    /// </summary>
    public CharacterId[] Aboard { get; init; } = [];
    /// <summary>
    /// Its health left, 0 to 1.
    /// </summary>
    public float Health { get; init; } = 1;
    /// <summary>
    /// Whether it is broken (it needs repair before it drives).
    /// </summary>
    public bool Broken { get; init; }
    /// <summary>
    /// Whether its engine runs or is starting, and the seconds of game time since its
    /// last start began (under <see cref="VehicleEngines.StartSeconds"/>: it is starting and does not drive yet).
    /// </summary>
    public bool EngineOn { get; init; }
    public float EngineAge { get; init; }
    /// <summary>
    /// The electricity asked for aboard and what its generator makes of that now (units, <see cref="VehicleElectrics"/>), whether
    /// its lamps ask and get none, the seats whose turret does and how many of its deck's buildings do.
    /// </summary>
    public int DeckDead { get; init; }
    public float ElectricAsked { get; init; }
    public float ElectricLoad { get; init; }
    public float EngineLoad { get; init; }
    public float DeckMakes { get; init; }
    public float DeckFlow { get; init; }
    public bool LampsDead { get; init; }
    public bool[] Dead { get; init; } = [];
    /// <summary>
    /// Whether it is a hull lying on the ground, standing: its menu offers Recover.
    /// </summary>
    public bool Stranded { get; init; }
    /// <summary>
    /// Whether it is destroyed: a wreck that cannot be repaired.
    /// </summary>
    public bool Destroyed { get; init; }
    /// <summary>
    /// Whether its wreck burns: broken, or destroyed not long ago.
    /// </summary>
    public bool Burning { get; init; }
    /// <summary>
    /// What its driver asks of the throttle this tick (-1 full reverse .. 1 full ahead; 0 without a driver or held).
    /// </summary>
    public float Throttle { get; init; }
    /// <summary>
    /// Its driver's brake (0..1) this tick (diagnostics).
    /// </summary>
    public float Brake { get; init; }
    /// <summary>
    /// Its driver's steering (-1 left .. 1 right) this tick (diagnostics).
    /// </summary>
    public float Steer { get; init; }
    /// <summary>
    /// How many items its inventories hold, all grids together (0 without one).
    /// </summary>
    public int Items { get; init; }
    /// <summary>
    /// What it carries on top of its definition's mass, in kilograms.
    /// </summary>
    public float Load { get; init; }

    /// <summary>
    /// The tick its driver last sounded the horn (negative: never).
    /// </summary>
    public long HornTick { get; init; } = -1;
    /// <summary>
    /// The ticks it last broke and blew up at (-1: not since the load), and where it blew up: what the sounds and the blast's effects start on.
    /// </summary>
    public long BrokeTick { get; init; } = -1;
    public long BlastTick { get; init; } = -1;
    /// <summary>
    /// The tick of its first blast (-1: not since the load): a big vehicle has several.
    /// </summary>
    public long WreckedTick { get; init; } = -1;
    public Vector3 BlastPoint { get; init; }
    /// <summary>
    /// The ground round its first blast (null: none since the load) and the deck buildings destroyed with it, as they stood: what
    /// the debris falls on and what flies off the deck.
    /// </summary>
    public BlastFloor? BlastFloor { get; init; }
    public IReadOnlyList<BlownSite> Blown { get; init; } = [];

    /// <summary>
    /// An air vehicle's flight (null for the others).
    /// </summary>
    public FlightView? Flight { get; init; }

    /// <summary>
    /// Whether its seats can be used: not broken and not overturned.
    /// </summary>
    public bool Usable => !Broken && (Definition.Balance is not null || Rises || Vector3.Transform(Vector3.UnitY, Rotation).Y >= VehicleRecovery.UprightLeast);

    /// <summary>
    /// Whether it is a fallen walker that could get up from how it lies: it is boarded as it lies.
    /// </summary>
    public bool Rises { get; init; }

    /// <summary>
    /// Whether its menu offers Recover (<see cref="VehicleSystem.Recoverable"/>).
    /// </summary>
    public bool Recoverable { get; init; }
    /// <summary>
    /// Whether a balanced vehicle lies fallen (<see cref="BalanceDefinition"/>): taking a seat stands it up.
    /// </summary>
    public bool Down { get; init; }

    public Vector3 World(Vector3 local) => Position + Vector3.Transform(local, Rotation);
}

/// <summary>
/// An air vehicle's flight as published: its mode, its phase, its rotor's speed (0 to 1), the share of its most lift it gives and
/// its height over what lies under it (units).
/// </summary>
public sealed record FlightView(FlightMode Mode, FlightPhase Phase, float Rotor, float Lift, float Above)
{
    /// <summary>
    /// An airship's propellers, each -1 to 1 of its most: the push along its nose (negative: back) and the turn of its nose.
    /// </summary>
    public float Thrust { get; init; }
    public float Turn { get; init; }
}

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
        /// The number of the framework's last notice read in this game (0: none).
        /// </summary>
        public int VehicleNoticeRead => snapshot.Extra<VehicleViews>()?.NoticeRead ?? 0;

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

/// <summary>
/// One of a vehicle's slots with the component installed in it (null: empty).
/// </summary>
public readonly record struct SlotView(SlotDefinition Slot, ComponentDefinition? Component);

/// <summary>
/// A vehicle as a save keeps it (<see cref="Saving.VehicleSave"/>): its definition's id, pose, each seat's rider by lasting id, whether its ramp is
/// down, the damage it has taken, its components and its inventory.
/// </summary>
internal readonly record struct SavedVehicle(string Definition, Vector3 Position, Quaternion Rotation, LastingId[] Riders, bool RampDown, float Damage)
{
    /// <summary>
    /// The component in each slot, by slot id: its id (its item's record). Null in a save from before the components: it gets its
    /// stock ones.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Components { get; init; }
    /// <summary>
    /// Its components inventory as the engine's container save writes it, each item in its slot's section (a slot whose item
    /// it lacks: the item is made anew from <see cref="Components"/>).
    /// </summary>
    public string? ComponentItems { get; init; }
    /// <summary>
    /// Its inventories, one a grid (none: no storage); written.
    /// </summary>
    public IReadOnlyList<Items.Inventory> Inventories { get; init; } = [];
    /// <summary>
    /// The items of its inventory's further grids as the save has them (null: one grid or none); read, the first grid's beside it.
    /// </summary>
    public string?[]? MoreItems { get; init; }
    /// <summary>
    /// Who holds each seat as a job, by seat (null: nobody).
    /// </summary>
    public LastingId[]? SeatJobs { get; init; }
    /// <summary>
    /// How it stood or moved when it was saved, so it goes on from there instead of settling anew: each wheel's spring compression
    /// (null in an older save: at rest length), its body's linear and angular velocity (six numbers; null: at rest), how long it had
    /// stood still (ticks) and whether it was held.
    /// </summary>
    public float[]? Wheels { get; init; }
    public float[]? Motion { get; init; }
    public int Still { get; init; }
    public bool Held { get; init; }
    /// <summary>
    /// Whether a balanced vehicle lay fallen (<see cref="Vehicle.Down"/>).
    /// </summary>
    public bool Down { get; init; }
    /// <summary>
    /// A walker's legs and gait (<see cref="WalkerSave"/>; null: none, or one from an older save: it stands on its feet where it is).
    /// </summary>
    public float[]? Walk { get; init; }
    /// <summary>
    /// Its engine (null: off and not idling, or an older save): whether it ran, the ticks since its last start began, the ticks it
    /// had idled and whether it had a driver (<see cref="VehicleEngines"/>).
    /// </summary>
    public int[]? Engine { get; init; }
    /// <summary>
    /// Its lights are switched off.
    /// </summary>
    public bool LightsOff { get; init; }
    /// <summary>
    /// An air vehicle's mode, and whether it was flying.
    /// </summary>
    public FlightMode FlightMode { get; init; }
    public bool Flying { get; init; }
}

/// <summary>
/// A deck building destroyed with its vehicle: its BUILDING record and where it stood.
/// </summary>
public readonly record struct BlownSite(string Record, Vector3 Position, Quaternion Rotation);

/// <summary>
/// The terrain's heights round a blast (the bed under water), sampled once on a square grid: the display has no ground to ask, and
/// the debris must land on it.
/// </summary>
public sealed class BlastFloor
{
    /// <summary>
    /// The grid's cell (units) and its cells each way from the middle: 384 units, further than any piece flies.
    /// </summary>
    const float Cell = 32;
    const int Half = 12, Side = 2 * Half + 1;

    readonly float _x, _z;
    readonly float[] _heights = new float[Side * Side];

    /// <summary>
    /// The heights round (<paramref name="x"/>, <paramref name="z"/>) as <paramref name="height"/> gives them.
    /// </summary>
    public BlastFloor(float x, float z, Func<float, float, float> height)
    {
        (_x, _z) = (x - Half * Cell, z - Half * Cell);
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++) _heights[j * Side + i] = height(_x + i * Cell, _z + j * Cell);
    }

    /// <summary>
    /// The ground's height at a point (the grid's edge beyond it).
    /// </summary>
    public float At(float x, float z)
    {
        float u = Math.Clamp((x - _x) / Cell, 0, Side - 1.001f), w = Math.Clamp((z - _z) / Cell, 0, Side - 1.001f);
        int i = (int)u, j = (int)w;
        float a = u - i, b = w - j;
        float near = float.Lerp(_heights[j * Side + i], _heights[j * Side + i + 1], a);
        float far = float.Lerp(_heights[(j + 1) * Side + i], _heights[(j + 1) * Side + i + 1], a);
        return float.Lerp(near, far, b);
    }
}
