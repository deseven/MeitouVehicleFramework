using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Meitou.Simulation.Combat;
using static VehicleFramework.Vehicles.CombatLog;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What <see cref="CombatTrace"/> keeps of one world, and what it asks of a world to name who did what to whom: the last blow on each character,
/// the bolts the vehicles' riders fired, each vehicle's state as last logged, the factions' names, the vehicles that have had a crew and whom each
/// one's side was last judged by, the damage of the lasting causes not logged yet and the last bolt seen. Distances are in metres.
/// </summary>
internal sealed class CombatBook
{
    /// <summary>
    /// Ticks blows and shots are kept: the most a blamed blow may precede a knockout or a death.
    /// </summary>
    public const int ForgetTicks = 900;

    /// <summary>
    /// World units a metre.
    /// </summary>
    public const float Unit = 10;

    /// <summary>
    /// How near a crewed vehicle's footprint a knockout, a death or an enemy is logged, in metres.
    /// </summary>
    public const float NearMetres = 150;

    public readonly record struct Blow(long Tick, CharacterId By, string Via, int Vehicle);
    public readonly record struct Shot(long Tick, int Vehicle, int Seat, bool Turret);
    public record struct Seen(bool Broken, bool Destroyed, bool Fallen, bool Toppling, bool Rising, bool Goal, bool Steering, bool Engine, bool Dry,
        bool Down, int Retries, FlightPhase Phase);

    public readonly Dictionary<CharacterId, Blow> Blows = [];
    public readonly Dictionary<int, Shot> Shots = [];
    public readonly Dictionary<int, Seen> States = [];
    public readonly Dictionary<int, string> Factions = [];
    public readonly HashSet<int> HadCrew = [];
    public readonly Dictionary<int, CharacterId> References = [];
    public readonly SortedDictionary<(int Vehicle, DamageCause Cause), float> Lasting = [];
    public int LastProjectile = -1;

    static readonly ConditionalWeakTable<World, CombatBook> s_books = [];

    /// <summary>
    /// What is kept of <paramref name="world"/>; a world seen first (a new game, a load) starts the log's part of it.
    /// </summary>
    public static CombatBook Of(World world)
    {
        if (s_books.TryGetValue(world, out var book)) return book;

        book = s_books.GetValue(world, _ => new CombatBook());
        // Not through the thread's line: a world is first seen in the middle of one.
        Emit(new StringBuilder().Append(CultureInfo.InvariantCulture, $"{{\"tick\":{world.Tick},\"ev\":\"start\"}}\n"));
        return book;
    }

    /// <summary>
    /// Drops the blows and shots too old to be blamed for anything.
    /// </summary>
    public void Forget(long tick)
    {
        foreach (var id in Blows.Where(b => tick - b.Value.Tick > ForgetTicks).Select(b => b.Key).ToArray()) Blows.Remove(id);
        foreach (int id in Shots.Where(b => tick - b.Value.Tick > ForgetTicks).Select(b => b.Key).ToArray()) Shots.Remove(id);
    }

    public bool Blamed(CharacterId id, long tick, out Blow blow) => Blows.TryGetValue(id, out blow) && tick - blow.Tick <= ForgetTicks;

    public static Vehicle? Find(World world, int id) => id > 0 ? world.SystemOf<VehicleSystem>()?.Find(new VehicleId(id)) : null;

    /// <summary>
    /// Whether <paramref name="v"/> has had a rider or a passenger on its deck since the log began: it is followed on after its crew left it
    /// (broken, a fight), with what happens round it.
    /// </summary>
    public static bool Crewed(World world, Vehicle v)
    {
        var crewed = Of(world).HadCrew;
        if (crewed.Contains(v.Id.Value)) return true;
        if (v.Aboard.Count == 0 && !Array.Exists(v.Riders, r => !r.IsNone)) return false;

        crewed.Add(v.Id.Value);
        return true;
    }

    /// <summary>
    /// The vehicle that has had a crew nearest <paramref name="at"/>, null none.
    /// </summary>
    public static Vehicle? Nearest(World world, Vector3 at)
    {
        Vehicle? best = null;
        float nearest = float.MaxValue;
        foreach (var v in world.SystemOf<VehicleSystem>()?.All ?? [])
        {
            if (v.Destroyed || !Crewed(world, v) || Gap(v, at) is var d && d >= nearest) continue;

            (best, nearest) = (v, d);
        }

        return best;
    }

    /// <summary>
    /// How far <paramref name="at"/> lies outside <paramref name="v"/>'s footprint, in metres (0 under it).
    /// </summary>
    public static float Gap(Vehicle v, Vector3 at) => CombatPicture.Gap(v, at) / Unit;

    /// <summary>
    /// How far <paramref name="at"/> lies over the bottom of <paramref name="v"/>'s body box, in metres (negative: under it).
    /// </summary>
    public static float Rise(Vehicle v, Vector3 at) => (at.Y - (v.Position.Y - v.Definition.Size.Y / 2)) / Unit;

    public static float Health(Vehicle v) => 1 - v.Damage / v.Definition.Health;

    public static int VehicleOf(CharacterCold? cold) => cold?.Riding?.Vehicle.Value ?? cold?.Deck?.Vehicle.Value ?? -1;

    public static int SeatOf(CharacterCold? cold) => cold?.Riding?.Seat ?? -1;

    /// <summary>
    /// Whom the character in <paramref name="slot"/> fights, -1 nobody that is still there.
    /// </summary>
    public static int Target(World world, CombatSystem combat, int slot)
    {
        var (t, generation) = combat.TargetOf(slot, world.Characters.Next[slot].Generation);
        return t >= 0 && t < world.Characters.HighWater && world.Characters.Next[t].Generation == generation ? t : -1;
    }

    /// <summary>
    /// The character the vehicle's side is judged by: its driver, else its first rider, else the first on its deck, else the last of these
    /// while it is in the world (a crew that got out); -1 none.
    /// </summary>
    public static int Reference(World world, Vehicle v, out CharacterCold? cold)
    {
        var table = world.Characters;
        var last = Of(world).References;
        var ids = v.Driver.IsNone ? v.Riders.Concat(v.Aboard) : v.Riders.Prepend(v.Driver).Concat(v.Aboard);
        foreach (var id in last.TryGetValue(v.Id.Value, out var kept) ? ids.Append(kept) : ids)
        {
            if (!id.IsNone && table.TryResolveNext(id, out int slot) && table.Cold(slot) is { } c)
            {
                last[v.Id.Value] = id;
                cold = c;
                return slot;
            }
        }

        cold = null;
        return -1;
    }

    /// <summary>
    /// Whose side the character in <paramref name="slot"/> is on as <paramref name="v"/>'s crew sees it: <c>crew</c> (aboard it), <c>squad</c>
    /// (its crew's faction), <c>enemy</c> (either regards the other as an enemy) or <c>other</c>.
    /// </summary>
    public static string Side(World world, Vehicle v, int slot, CharacterCold cold)
    {
        if (VehicleOf(cold) == v.Id.Value) return "crew";
        int reference = Reference(world, v, out var mine);
        if (reference < 0) return "other";
        if (mine!.Faction == cold.Faction) return "squad";

        return world.SystemOf<VehicleSystem>() is { } vehicles && CombatPicture.Enemies(world, vehicles, reference, mine, slot, cold) ? "enemy" : "other";
    }

    /// <summary>
    /// Adds who a character is: <paramref name="key"/> with its id, its name and its faction's.
    /// </summary>
    public static Line Who(World world, Line line, string key, CharacterId id, CharacterCold? cold)
    {
        var factions = Of(world).Factions;
        if (cold is not null && !factions.ContainsKey(cold.Faction)) factions[cold.Faction] = EventLog.FactionName(world, cold.Faction);
        return line.C(key, id).S(key + "name", cold?.Name).S(key + "fac", cold is null ? null : factions[cold.Faction]);
    }
}
