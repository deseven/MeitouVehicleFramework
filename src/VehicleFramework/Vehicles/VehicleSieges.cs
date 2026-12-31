using System.Numerics;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Attackers swinging at a vehicle to get at those it carries, as a gate's are (Task_BashDoor): a melee attacker
/// whose target stands on a closed deck it is not on (it cannot swing up through the deck, <see cref="CombatSystem.OtherFloor"/>) or sits
/// in a seat (not a walking one) runs to the body's side and swings: at the vehicle when the seat is held (<see cref="SeatDefinition.Secured"/>: a
/// cabin protects its rider), each blow the door's damage off the vehicle's health, and at the rider itself over the side when the seat is open
/// and within its reach from there (<see cref="Strike"/>; one too deep in the body or too high on it is behind the vehicle too; the body is in the navmesh, so the game's own chase ends beside it, out of a swing's reach of the seat, and gives the
/// target up), until
/// the vehicle breaks (its ramp falls and the deck opens, its riders get out), the deck opens, its target leaves the vehicle or it stops
/// attacking. <see cref="CharacterCold.Besieging"/> names the vehicle; its pursuit waits meanwhile. A hit that still lands on a rider (a
/// bolt, a blow in reach) costs the vehicle too (<see cref="Collateral"/>). What keeps blows from a held seat's rider keeps its own in: it
/// shoots out of its seat but strikes nobody from it (<see cref="VehicleRiders.MayFight"/>, <see cref="Shut"/>). Serial phases.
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
    /// The share of a hit on a rider the vehicle takes as well (of the door's damage for what the hit carried, armour's share included,
    /// without the door's least), and the most one hit costs it.
    /// </summary>
    const float CollateralShare = 0.5f, CollateralMost = 60;
    /// <summary>
    /// How far over a body's side an attacker's blow reaches without its weapon (units).
    /// </summary>
    const float ArmReach = 14;
    /// <summary>
    /// How much a blunt and a cut part weigh in the damage a hit on a rider costs the vehicle (a pierce part weighs 1), and the blunt damage
    /// of a blow with no weapon's packet.
    /// </summary>
    const float BluntWeight = 2, CutWeight = 0.5f, BareBlow = 20;
    /// <summary>
    /// The gap under which an attacker counts as under the body, the nudge that gives it a direction out, and the squared distance under which it
    /// has no side to face.
    /// </summary>
    const float UnderBodyGap = 1e-3f, OutNudge = 1e-3f, MinFaceSquared = 1e-4f;

    /// <summary>
    /// The collateral damage noted since the last step, in the order the hits landed.
    /// </summary>
    readonly List<(VehicleId Vehicle, float Damage, CharacterId By, Vector3 At)> _collateral = [];

    /// <summary>
    /// A landed hit (<see cref="ICombatHitObserver"/>): when its victim sits in a vehicle's seat (not a walking one), the vehicle takes
    /// <see cref="CollateralShare"/> of it at the next step.
    /// </summary>
    public void Collateral(World world, in CombatHit hit)
    {
        if (hit.Source == CombatHitSource.Execution || !world.Characters.TryResolveNext(hit.Victim, out int slot)) return;
        if (world.Characters.Cold(slot)?.Riding is not { } seat || vehicles.Find(seat.Vehicle) is not { } v) return;
        if (v.Definition.Seats[seat.Seat].Walks) return;

        float blunt = hit.Damage.Blunt + hit.Absorbed.Blunt, cut = hit.Damage.Cut + hit.Absorbed.Cut, pierce = hit.Damage.Pierce + hit.Absorbed.Pierce;
        float damage = CollateralShare * MathF.Min(BluntWeight * blunt + CutWeight * cut + pierce, CollateralMost);
        if (damage > 0) _collateral.Add((v.Id, damage, hit.Attacker, VehicleDecks.Local(v, world.Characters.Next[slot].Position)));
    }

    /// <summary>
    /// A blow about to land (<see cref="ICombatHitFilter"/>): a melee one struck from or onto a held seat (<see cref="VehicleRiders.ShutIn"/>)
    /// does not, a cabin keeps blows out both ways (the besieger's bash on the body goes on); a bolt and an open seat's blow go on. Such a rider takes up no melee fight while it
    /// cannot get out (<see cref="VehicleRiders.MayFight"/>); this is for the swing it still makes (a shooter whose enemy came beside it).
    /// </summary>
    public static void Shut(World world, ref PendingHit hit)
    {
        if (hit.Source != CombatHitSource.Melee) return;

        var table = world.Characters;
        bool striker = table.TryResolveNext(hit.Attacker, out int a) && table.Cold(a) is { } cold && VehicleRiders.ShutIn(world, cold);
        // Nor onto one: a besieger standing at the body swings at a gunner it targets whenever the gap allows, through the cabin.
        bool struck = table.TryResolveNext(hit.Victim, out int d) && table.Cold(d) is { } victim && VehicleRiders.ShutIn(world, victim);
        if (striker || struck) hit.Cancelled = true;
    }

    /// <summary>
    /// Each tick: the new besiegers found (every tick: before one, its fight's chase would walk under the deck, find no swing up through it and give
    /// the target up as unreachable), then each one's walk or swing.
    /// </summary>
    public void Step(World world)
    {
        if (world.SystemOf<CombatSystem>() is not { } combat || world.SystemOf<LockSystem>() is not { } locks) return;

        foreach (var (id, damage, by, at) in _collateral)
            if (vehicles.Find(id) is { } hit) vehicles.Hurt(world, hit, damage, DamageCause.Collateral, by, at: at);
        _collateral.Clear();

        var table = world.Characters;
        Find(world, combat);
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { Besieging: { } id } c) Besiege(world, combat, locks, s, c, id);
    }

    /// <summary>
    /// Every melee attacker, not on a deck nor seated nor busy at a door, whose target a vehicle keeps from it (<see cref="Sieged"/>),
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
            if (Sieged(world, combat, s, out var target) is not { } v) continue;

            c.SetMod(new VehicleSiege(v.Id));
            c.PursuitPaused = true;
            c.BashTime = 0;
            c.Ignored?.RemoveAll(f => f.Key == IgnoreKey.Of(target));
        }
    }

    /// <summary>
    /// The vehicle the attacker in <paramref name="s"/> has to break to get at its target (<paramref name="target"/>), or null: the one
    /// on whose closed deck the target stands (unless it is in the air), or in whose seat (not a walking one) it sits, unless that one is in
    /// the air or afloat.
    /// Not a broken one.
    /// </summary>
    Vehicle? Sieged(World world, CombatSystem combat, int s, out CharacterId target)
    {
        var table = world.Characters;
        var st = combat.StateOf(table.IdOf(s));
        int t = st.TargetSlot;
        target = CharacterId.None;
        if (t < 0 || t >= table.HighWater || !table.Next[t].Alive || table.Next[t].Generation != st.TargetGeneration) return null;

        target = table.IdOf(t);
        var cold = table.Cold(t);
        if (cold?.Deck is { } place) return vehicles.Find(place.Vehicle) is { Broken: false, Aloft: false } carrier && !Open(carrier) ? carrier : null;
        if (cold?.Riding is not { } seat || vehicles.Find(seat.Vehicle) is not { Broken: false, Aloft: false } v) return null;
        var sits = v.Definition.Seats[seat.Seat];
        if (sits.Walks || v.Definition.Medium == VehicleMedium.Water && !v.Aground) return null;

        return v;
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s deck is open (its ramp fully down): it is walked onto, not besieged.
    /// </summary>
    static bool Open(Vehicle v) => v.DeckOpen;

    /// <summary>
    /// One besieger's update: it stops when the vehicle is gone, broken or open, it is down or no longer attacking, or its target left the vehicle;
    /// else it runs to the body's side and, in reach, faces it and swings.
    /// </summary>
    void Besiege(World world, CombatSystem combat, LockSystem locks, int s, CharacterCold c, VehicleId id)
    {
        var table = world.Characters;
        ref var n = ref table.Next[s];
        var v = vehicles.Find(id);
        if (v is null || c.Medical is { Incapacitated: true } || n.Task != (byte)CharacterTask.Attack || Sieged(world, combat, s, out var target) != v)
        {
            Stop(table, s, c);
            return;
        }

        var (side, stand, gap) = Side(v, n.Position);
        if (gap > Reach)
        {
            // It runs at the body as a chaser runs at its target, out of its fight's footwork (whose shuffle would cap it), until in reach.
            c.CombatRunning = true;
            Walk(world, ref n, c, stand);
            return;
        }

        c.CombatRunning = false;
        Swing(world, combat, locks, v, s, ref n, c, side, target);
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
        if (gap < UnderBodyGap)
        {
            // Under the body: out by the nearer side.
            bool across = half.X - MathF.Abs(local.X) < half.Z - MathF.Abs(local.Z);
            away = across ? new Vector2(MathF.Sign(local.X) + OutNudge, 0) : new Vector2(0, MathF.Sign(local.Z) + OutNudge);
            edge = across ? new Vector2(MathF.CopySign(half.X, away.X), local.Z) : new Vector2(local.X, MathF.CopySign(half.Z, away.Y));
            gap = 0;
        }

        var outward = Vector2.Normalize(away);
        var side = v.Position + Vector3.Transform(new Vector3(edge.X, 0, edge.Y), v.Rotation) with { Y = at.Y };
        var stand = v.Position + Vector3.Transform(new Vector3(edge.X + outward.X * StandOff, 0, edge.Y + outward.Y * StandOff), v.Rotation);
        return (side, stand with { Y = at.Y }, gap);
    }

    /// <summary>
    /// Sends the besieger running to <paramref name="stand"/> when it walks nowhere or its walk's goal is <see cref="Rewalk"/> off it (the vehicle moved),
    /// the next look being a check later when a walk ended short.
    /// </summary>
    static void Walk(World world, ref CharacterHot n, CharacterCold c, Vector3 stand)
    {
        var goal = new Vector2(stand.X, stand.Z);
        bool walking = (n.Flags & (ushort)MoveFlags.AnyPath) != 0;
        if (walking && Vector2.Distance(n.Goal, goal) < Rewalk) return;
        if (!walking && c.BashTime < 0 && world.Tick % CheckTicks != 0) return;

        n.Goal = goal;
        n.Mode = SpeedMode.Free;   // a chase's run (the engine's pursuit asks the same), not the character's own walk
        n.Flags |= (ushort)MoveFlags.NeedPath;
        c.BashTime = -1;
        if (CombatTrace.On) CombatTrace.Walks++;
    }

    /// <summary>
    /// In reach: the walk ends, the besieger faces the body's side and swings (the bash clip); a landing blow takes the door's damage of its
    /// packet off the vehicle (<see cref="LockSystem.BlowDamage"/>), shown as a building's hit, and may break it.
    /// </summary>
    void Swing(World world, CombatSystem combat, LockSystem locks, Vehicle v, int s, ref CharacterHot n, CharacterCold c, Vector3 side, CharacterId target)
    {
        if ((n.Flags & (ushort)MoveFlags.AnyPath) != 0)
        {
            n.Flags = (ushort)(n.Flags & ~(ushort)MoveFlags.AnyPath);
            n.PathCursor = 0;
            c.PathRequest = 0;
        }

        var face = new Vector2(side.X - n.Position.X, side.Z - n.Position.Z);
        if (face.LengthSquared() > MinFaceSquared) n.Yaw = MathF.Atan2(face.X, face.Y);
        if (c.BashTime < 0) c.BashTime = 0;
        if (!locks.BashBlowLands(c, world.Tick, world.TickSeconds)) return;

        var packet = locks.Packet(c);
        if (Exposed(world, v, target, side, c) is { } rider)
        {
            Strike(world, combat, v, s, rider, packet, side);
            return;
        }

        float damage = packet is var (cut, blunt, animal) ? LockSystem.BlowDamage(cut, blunt, animal) : BareBlow;
        world.Floaters?.Enqueue(Floater.BuildingHit(side, (int)damage));
        vehicles.Hurt(world, v, damage, DamageCause.Bash, world.Characters.IdOf(s), at: VehicleDecks.Local(v, side));
    }

    /// <summary>
    /// The slot of <paramref name="target"/> when it sits in an open seat of <paramref name="v"/> within the attacker's reach over the
    /// side: no farther from <paramref name="side"/> (the body's side at the attacker's feet) than <see cref="ArmReach"/> and half its
    /// weapon's length (the game's reach: an attack distance and half the length), up or down counted too. Null in a held seat, on the
    /// deck, or too deep in the body or too high on it: the blow is the vehicle's then.
    /// </summary>
    static int? Exposed(World world, Vehicle v, CharacterId target, Vector3 side, CharacterCold attacker)
    {
        if (!world.Characters.TryResolveNext(target, out int slot) || world.Characters.Cold(slot)?.Riding is not { } seat) return null;
        if (seat.Vehicle != v.Id || v.Definition.Seats[seat.Seat].Secured) return null;

        float reach = ArmReach + (attacker.Fighter?.WeaponLength ?? 0) / 2;
        return Vector3.Distance(world.Characters.Next[slot].Position, side) <= reach ? slot : null;
    }

    /// <summary>
    /// A blow over the side lands on the rider of an open seat: the attacker's packet on one body part (nothing stops it: one who sits
    /// neither blocks nor dodges, and armour is not counted, as for the vehicles' own hits), the game's rules of a landed blow
    /// (<see cref="CombatSystem.ModBlow"/>), and the vehicle's share of it (<see cref="CollateralShare"/>), struck at its <paramref name="side"/>.
    /// </summary>
    void Strike(World world, CombatSystem combat, Vehicle v, int attacker, int rider, (float Cut, float Blunt, bool Animal)? packet, Vector3 side)
    {
        var (cut, blunt, _) = packet ?? (0, BareBlow, false);
        if (world.Characters.Cold(rider) is not { } cold) return;

        bool death = VehicleInjuries.Hurt(world, vehicles.Data, rider, cold, new Meitou.Simulation.Bodies.HitDamage(cut, blunt, 0), 1, 0);
        combat.ModBlow(world, attacker, rider, death);
        if (CombatTrace.On) CombatTrace.Strike(world, v, attacker, rider, cut + blunt, death);
        vehicles.Hurt(world, v, CollateralShare * MathF.Min(BluntWeight * blunt + CutWeight * cut, CollateralMost), DamageCause.Strike, world.Characters.IdOf(attacker),
            at: VehicleDecks.Local(v, side));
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
