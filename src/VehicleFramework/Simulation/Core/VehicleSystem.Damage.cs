using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a vehicle's damage does to it: hurt, broken, mended, burning, destroyed; and the water it stands in.
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// <paramref name="damage"/> taken by <paramref name="v"/>, or what the listeners leave of it (<see cref="IVehicleListener.Damaging"/>): from
    /// <see cref="VehicleDefinition.BrokenAt"/> of its health it is broken (<see cref="Break"/>), at all of it destroyed (<see cref="Destroy"/>), at
    /// once when one hit takes it there; from <paramref name="cause"/>, by <paramref name="by"/> when somebody did it, with vehicle
    /// <paramref name="other"/> (its id's value; 0: none), at <paramref name="at"/> of its own space (null: nowhere in particular). Everything that
    /// damages a vehicle goes through here. Serial phases.
    /// </summary>
    internal void Hurt(World world, Vehicle v, float damage, DamageCause cause = DamageCause.Other, CharacterId? by = null, int other = 0, Vector3? at = null)
    {
        if (_cheats.Contains(VehicleCheat.NoDamage) || v.Destroyed) return;

        float health = v.Definition.Health, before = v.Damage;
        float taken = Listeners.Damaging(world, v.Id,
            new PendingDamage { Cause = cause, By = by ?? CharacterId.None, Other = new VehicleId(other), At = at, Amount = damage });
        v.Damage = MathF.Min(v.Damage + taken, health);
        if (CombatTrace.On) CombatTrace.Damage(world, v, v.Damage - before, cause, by, other);
        if (v.Damage > before) Listeners.Damaged(world, v.Id, v.Damage - before);
        // An attack that a listener took all of is one still.
        if ((v.Damage > before || taken < damage) && by is { IsNone: false } attacker && cause is DamageCause.Bash or DamageCause.Strike or DamageCause.Collateral
            && Array.IndexOf(v.Riders, attacker) < 0) VehicleCombat.Hurt(world, v);
        if (v.Destroyed) return;   // by a listener's own blow

        bool destroyed = v.Damage >= health;
        if (!v.Broken && v.Damage >= v.Definition.BrokenAt * health) Break(world, v, tell: !destroyed);
        if (destroyed && !v.Destroyed) Destroy(world, v);
    }

    /// <summary>
    /// <paramref name="v"/> breaks: its goal dropped (its convoy stops by <see cref="VehicleConvoys.Check"/>), it stops hard
    /// (<see cref="BrokenStop"/>), its ramp falls and the player is told (not of one destroyed with it).
    /// </summary>
    void Break(World world, Vehicle v, bool tell)
    {
        v.Broken = true;
        v.Route.Set(null);
        VehicleRamps.Fall(world, v);
        if (tell)
        {
            v.BrokeTick = world.Tick;
            world.Post(Texts.Tr("{1} is broken and needs repair.", v.Definition.Text(v.Definition.Name)));
        }

        Listeners.Broke(world, v.Id);
    }

    /// <summary>
    /// A broken <paramref name="v"/> works again (repaired past <see cref="VehicleDefinition.BrokenAt"/>).
    /// </summary>
    internal static void Mend(World world, Vehicle v)
    {
        v.Broken = false;
        world.SystemOf<VehicleSystem>()?.Listeners.Repaired(world, v.Id);
    }

    /// <summary>
    /// A broken vehicle that burns loses <see cref="Vehicle.BurnShare"/> of its health a second, until it is repaired or destroyed.
    /// </summary>
    void Burn(World world, Vehicle v)
    {
        if (v.Broken && !v.Destroyed && v.Definition.Explosion is not null)
            Hurt(world, v, Vehicle.BurnShare * v.Definition.Health * world.TickSeconds, DamageCause.Burn);
    }

    /// <summary>
    /// How long a destroyed vehicle burns (seconds of game time; engine choice).
    /// </summary>
    const float BurnSeconds = 180;

    /// <summary>
    /// <paramref name="v"/> is destroyed: it blows up (<see cref="VehicleBlasts"/>), a wreck for good that burns for
    /// <see cref="BurnSeconds"/>, the buildings on its deck lost with it and of its storage only what survives the blast thrown out round it
    /// (<see cref="VehicleSalvage"/>), the fuel in its tanks burnt (its tanks' items stay with the wreck, empty); nobody repairs it, and the
    /// player is told.
    /// </summary>
    void Destroy(World world, Vehicle v)
    {
        v.Destroyed = true;
        Couplings.Leave(world, v);
        v.BurnUntil = world.Tick + (long)(BurnSeconds / world.TickSeconds);
        _salvage.Scatter(world, v);
        (v.Inventories, v.AmmoStore) = ([], null);
        FuelTanks.Spill(v, world.Tick);
        v.Blown = VehicleCargo.Clear(world, v);
        Repairs.Forget(v.Id);
        world.Post(Texts.Tr("{1} is destroyed and can't be repaired.", v.Definition.Text(v.Definition.Name)));
        Listeners.Destroyed(world, v.Id);
        _blasts.Blast(world, this, _physics!, v);
    }

    public void HitResolved(World world, in Combat.CombatHit hit) => Sieges.Collateral(world, hit);
}
