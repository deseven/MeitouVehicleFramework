using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What the casualty counter shows (<see cref="CasualtyWatch.Latest"/>): the fight's number (unique in the process, 0 none yet), whether it is
/// on, and its casualties. <see cref="Cleared"/> (fight 0) hides the counter at once.
/// </summary>
internal sealed record CasualtyReport(int Fight, bool Fighting, int Count)
{
    public static readonly CasualtyReport Cleared = new(0, false, 0);
}

/// <summary>
/// The casualty counter's eyes in the world, registered only when the environment sets <c>MEITOU_VF_CASUALTIES_REPORT=1</c>. A fight is on
/// while any of the player's vehicles (one with a player's character aboard) is in a fight (<see cref="CombatState.Fighting"/> or
/// <see cref="CombatState.Engaged"/>); a down or death counts when the character is not the player's, is hostile to a player's character aboard
/// such a vehicle (either regarding the other as an enemy) and is within <see cref="RangeMetres"/> of it, whoever caused it
/// (<see cref="CasualtyTally"/> keeps the count). It reads the world and writes nothing back, is neither saved nor hashed, and catches its own
/// faults (a throwing observer would be disabled and its fault hashed). The count is handed to the display through <see cref="Latest"/>.
/// </summary>
internal sealed class CasualtyWatch : ITickSystem, IKnockoutObserver, ICharacterDeathObserver, IWorldReady
{
    public static bool On { get; } = Enabled(Environment.GetEnvironmentVariable("MEITOU_VF_CASUALTIES_REPORT"));

    /// <summary>
    /// Whether the environment variable's value turns the counter on: exactly <c>1</c>.
    /// </summary>
    internal static bool Enabled(string? value) => value == "1";

    /// <summary>
    /// How far from a fighting vehicle's middle a casualty counts (metres), and world units a metre.
    /// </summary>
    const float RangeMetres = 150, Unit = 10;

    const int ErrorsShown = 5;

    static int s_fights, s_errors;
    static CasualtyReport? s_latest;

    /// <summary>
    /// The newest report of any world (null: none yet), read by the display on the host thread.
    /// </summary>
    public static CasualtyReport? Latest => Volatile.Read(ref s_latest);

    readonly CasualtyTally _tally = new();

    /// <summary>
    /// This world's count (the tests read it: <see cref="Latest"/> is the process's).
    /// </summary>
    internal CasualtyTally Tally => _tally;
    /// <summary>
    /// The player's vehicles in the fight as of the last slow world, each with a player's character aboard to judge sides by.
    /// </summary>
    readonly List<(Vehicle Vehicle, CharacterId Player)> _fighting = [];
    int _fight, _shownFight;

    /// <summary>
    /// A loaded save or a new game is the running world now: the last world's fight is gone with it, so the counter goes at once (no hold or fade).
    /// </summary>
    public void Ready(World world, bool fromSave) => Volatile.Write(ref s_latest, CasualtyReport.Cleared);

    public void SlowWorld(World world)
    {
        try
        {
            _fighting.Clear();
            foreach (var v in world.SystemOf<VehicleSystem>()?.All ?? [])
            {
                if (v.Destroyed || v.Combat is not ({ Fighting: true } or { Engaged: true }) || PlayerAboard(world, v) is not { IsNone: false } player)
                    continue;

                _fighting.Add((v, player));
            }

            _tally.Fights(_fighting.Count > 0);
            Publish();
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    public void KnockoutChanged(World world, in KnockoutChange change)
    {
        try
        {
            if (!change.Unconscious)
            {
                _tally.WokeUp(change.Character);
                return;
            }

            // A killing blow tells the death first; the knockout that may follow it is not a casualty of its own.
            if (Resolve(world, change.Character, out int slot) is not { } cold || cold.Medical is { Dead: true }) return;

            _tally.KnockedOut(change.Character, Counted(world, slot, cold));
            Publish();
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    public void Died(World world, in CharacterDeath death)
    {
        if (death.Victim.IsNone) return;

        try
        {
            var cold = Resolve(world, death.Victim, out int slot);
            _tally.Died(death.Victim, cold is not null && Counted(world, slot, cold));
            Publish();
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    /// <summary>
    /// Whether the character in <paramref name="slot"/> is a casualty the fight counts: a hostile within range of one of the fighting vehicles.
    /// </summary>
    bool Counted(World world, int slot, CharacterCold cold)
    {
        if (!_tally.Fighting || cold.IsPlayer) return false;

        var table = world.Characters;
        var at = table.Next[slot].Position;
        var relations = world.SystemOf<VehicleSystem>()?.Data?.Relations;
        var memory = world.SystemOf<CombatSystem>()?.Memory;
        foreach (var (v, player) in _fighting)
        {
            if (v.Destroyed || Vector2.Distance(new(v.Position.X, v.Position.Z), new(at.X, at.Z)) > RangeMetres * Unit) continue;
            if (!table.TryResolveNext(player, out int p) || table.Cold(p) is not { } pc) continue;

            if (CharacterFacts.RegardsEnemy(world, memory, relations, p, pc, slot, cold) || CharacterFacts.RegardsEnemy(world, memory, relations, slot, cold, p, pc))
                return true;
        }

        return false;
    }

    /// <summary>
    /// A player's character riding or on the deck of <paramref name="v"/> (none: not the player's vehicle).
    /// </summary>
    static CharacterId PlayerAboard(World world, Vehicle v)
    {
        foreach (var id in v.Riders.Concat(v.Aboard))
            if (Resolve(world, id, out _) is { IsPlayer: true }) return id;

        return CharacterId.None;
    }

    static CharacterCold? Resolve(World world, CharacterId id, out int slot)
    {
        slot = -1;
        return !id.IsNone && world.Characters.TryResolveNext(id, out slot) ? world.Characters.Cold(slot) : null;
    }

    /// <summary>
    /// Hands the tally to the display when it changed; a new fight gets a number unique in the process, so a world loaded later is told apart.
    /// </summary>
    void Publish()
    {
        if (_tally.Fight == 0) return;
        if (_tally.Fight != _shownFight) (_shownFight, _fight) = (_tally.Fight, Interlocked.Increment(ref s_fights));
        if (Latest is { } last && last.Fight == _fight && last.Fighting == _tally.Fighting && last.Count == _tally.Count) return;

        Volatile.Write(ref s_latest, new CasualtyReport(_fight, _tally.Fighting, _tally.Count));
    }

    static void Fault(Exception e)
    {
        if (Interlocked.Increment(ref s_errors) <= ErrorsShown) Console.Error.WriteLine($"vehicles  casualty counter: {e}");
    }
}
