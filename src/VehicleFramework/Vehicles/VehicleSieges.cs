using System.Numerics;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Attackers swinging at a vehicle to reach those on its closed deck (README.md "Health"), as a gate's are (Task_BashDoor): a melee attacker
/// whose target stands on a closed deck it is not on (it cannot swing up through the deck, <see cref="CombatSystem.OtherFloor"/>) walks to the
/// body's side and swings at it, each blow the door's damage off the vehicle's health, until the vehicle breaks (its ramp falls and the deck
/// opens), the deck opens, its target leaves the deck or it stops attacking. <see cref="CharacterCold.Besieging"/> names the vehicle; its pursuit
/// waits meanwhile. Serial phases.
/// </summary>
internal sealed class VehicleSieges(VehicleSystem vehicles)
{
    /// <summary>
    /// Ticks between a besieger's walks asked again when one ended short (as the bashers' looks, <see cref="LockSystem.BashCheckTicks"/>).
    /// </summary>
    const int CheckTicks = LockSystem.BashCheckTicks;
    /// <summary>
    /// How near the body's footprint a besieger swings (units), where it walks to (that far out from the side), and how far that spot may move (a
    /// vehicle driving off) before it walks again.
    /// </summary>
    const float Reach = 14, StandOff = 8, Rewalk = 20;

    /// <summary>
    /// Each tick: the new besiegers found (every tick: before one, its fight's chase would walk under the deck, find no swing up through it and give
    /// the target up as unreachable), then each one's walk or swing.
    /// </summary>
    public void Step(World world)
    {
        if (world.SystemOf<CombatSystem>() is not { } combat || world.SystemOf<LockSystem>() is not { } locks) return;

        var table = world.Characters;
        Find(world, combat);
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { Besieging: { } id } c) Besiege(world, combat, locks, s, c, id);
    }

    /// <summary>
    /// Every melee attacker, not on a deck nor seated nor busy at a door, whose target stands on a closed deck of a vehicle that is not broken,
    /// starts on that vehicle; a give-up its chase made on that target is forgotten (the vehicle is the way to it).
    /// </summary>
    void Find(World world, CombatSystem combat)
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Next[s].Task != (byte)CharacterTask.Attack) continue;
            if (table.Cold(s) is not { Bashing: null, Besieging: null, Deck: null, Riding: null, Fighter: not null } c) continue;
            if (c.Medical is { Incapacitated: true } || CombatSystem.RangedCombatMode(c)) continue;
            if (TargetDeck(world, combat, s, out var target) is not { } v || v.Broken || Open(v)) continue;

            c.SetMod(new VehicleSiege(v.Id));
            c.PursuitPaused = true;
            c.BashTime = 0;
            c.Ignored?.RemoveAll(f => f.Key == IgnoreKey.Of(target));
        }
    }

    /// <summary>
    /// The vehicle on whose closed deck the attacker in <paramref name="s"/>'s target (<paramref name="target"/>) stands, or null.
    /// </summary>
    Vehicle? TargetDeck(World world, CombatSystem combat, int s, out CharacterId target)
    {
        var table = world.Characters;
        var st = combat.StateOf(table.IdOf(s));
        int t = st.TargetSlot;
        target = CharacterId.None;
        if (t < 0 || t >= table.HighWater || !table.Next[t].Alive || table.Next[t].Generation != st.TargetGeneration) return null;

        target = table.IdOf(t);
        return table.Cold(t)?.Deck is { } place ? vehicles.Find(place.Vehicle) : null;
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s deck is open (its ramp fully down): it is walked onto, not besieged.
    /// </summary>
    static bool Open(Vehicle v) => v.RampDown && v.RampLowered >= 1;

    /// <summary>
    /// One besieger's update: it stops when the vehicle is gone, broken or open, it is down or no longer attacking, or its target left that deck;
    /// else it walks to the body's side and, in reach, faces it and swings.
    /// </summary>
    void Besiege(World world, CombatSystem combat, LockSystem locks, int s, CharacterCold c, VehicleId id)
    {
        var table = world.Characters;
        ref var n = ref table.Next[s];
        var v = vehicles.Find(id);
        if (v is null || v.Broken || Open(v) || c.Medical is { Incapacitated: true } || n.Task != (byte)CharacterTask.Attack
            || TargetDeck(world, combat, s, out _) != v)
        {
            Stop(table, s, c);
            return;
        }

        var (side, stand, gap) = Side(v, n.Position);
        if (gap > Reach)
        {
            Walk(world, ref n, c, stand);
            return;
        }

        Swing(world, locks, v, ref n, c, side);
    }

    /// <summary>
    /// The nearest point of the body's footprint to <paramref name="at"/> (at its height), the spot <see cref="StandOff"/> out from it, and how far
    /// <paramref name="at"/> lies outside the footprint (0 within it: it stands under the body, the nearest side is taken).
    /// </summary>
    static (Vector3 Side, Vector3 Stand, float Gap) Side(Vehicle v, Vector3 at)
    {
        var local = Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        var edge = new Vector2(Math.Clamp(local.X, -half.X, half.X), Math.Clamp(local.Z, -half.Z, half.Z));
        var away = new Vector2(local.X, local.Z) - edge;
        float gap = away.Length();
        if (gap < 1e-3f)
        {
            // Under the body: out by the nearer side.
            bool across = half.X - MathF.Abs(local.X) < half.Z - MathF.Abs(local.Z);
            away = across ? new Vector2(MathF.Sign(local.X) + 1e-3f, 0) : new Vector2(0, MathF.Sign(local.Z) + 1e-3f);
            edge = across ? new Vector2(MathF.CopySign(half.X, away.X), local.Z) : new Vector2(local.X, MathF.CopySign(half.Z, away.Y));
            gap = 0;
        }

        var outward = Vector2.Normalize(away);
        var side = v.Position + Vector3.Transform(new Vector3(edge.X, 0, edge.Y), v.Rotation) with { Y = at.Y };
        var stand = v.Position + Vector3.Transform(new Vector3(edge.X + outward.X * StandOff, 0, edge.Y + outward.Y * StandOff), v.Rotation);
        return (side, stand with { Y = at.Y }, gap);
    }

    /// <summary>
    /// Sends the besieger to <paramref name="stand"/> when it walks nowhere or its walk's goal is <see cref="Rewalk"/> off it (the vehicle moved),
    /// the next look being a check later when a walk ended short.
    /// </summary>
    static void Walk(World world, ref CharacterHot n, CharacterCold c, Vector3 stand)
    {
        var goal = new Vector2(stand.X, stand.Z);
        bool walking = (n.Flags & (ushort)MoveFlags.AnyPath) != 0;
        if (walking && Vector2.Distance(n.Goal, goal) < Rewalk) return;
        if (!walking && c.BashTime < 0 && world.Tick % CheckTicks != 0) return;

        n.Goal = goal;
        n.Mode = c.RunSpeed;
        n.Flags |= (ushort)MoveFlags.NeedPath;
        c.BashTime = -1;
    }

    /// <summary>
    /// In reach: the walk ends, the besieger faces the body's side and swings (the bash clip); a landing blow takes the door's damage of its
    /// packet off the vehicle (<see cref="LockSystem.BlowDamage"/>), shown as a building's hit, and may break it.
    /// </summary>
    void Swing(World world, LockSystem locks, Vehicle v, ref CharacterHot n, CharacterCold c, Vector3 side)
    {
        if ((n.Flags & (ushort)MoveFlags.AnyPath) != 0)
        {
            n.Flags = (ushort)(n.Flags & ~(ushort)MoveFlags.AnyPath);
            n.PathCursor = 0;
            c.PathRequest = 0;
        }

        var face = new Vector2(side.X - n.Position.X, side.Z - n.Position.Z);
        if (face.LengthSquared() > 1e-4f) n.Yaw = MathF.Atan2(face.X, face.Y);
        if (c.BashTime < 0) c.BashTime = 0;
        if (!locks.BashBlowLands(c, world.Tick, world.TickSeconds)) return;

        float damage = locks.Packet(c) is var (cut, blunt, animal) ? LockSystem.BlowDamage(cut, blunt, animal) : 20;
        world.Floaters?.Enqueue(Floater.BuildingHit(side, (int)damage));
        vehicles.Hurt(world, v, damage);
    }

    /// <summary>
    /// Ends a besieger's siege: its walk dropped, its pursuit asks for a path to its target at once.
    /// </summary>
    static void Stop(CharacterTable table, int s, CharacterCold c)
    {
        c.SetMod<VehicleSiege>(null);
        c.PursuitPaused = false;
        c.BashTime = 0;
        ref var n = ref table.Next[s];
        n.Flags = (ushort)(n.Flags & ~(ushort)MoveFlags.AnyPath);
        n.PathCursor = 0;
        c.PathRequest = 0;
        n.TaskTime = 0;
    }
}
