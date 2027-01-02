using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using static VehicleFramework.Vehicles.CombatBook;
using static VehicleFramework.Vehicles.CombatLog;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A measurement log of fights round vehicles, one JSON object a line, written to the file the environment's <c>VEHICLE_COMBAT_TRACE</c>
/// names (unset: the system is not registered and every call site is skipped by <see cref="On"/>). Here are the lines that an event makes: the
/// engine's observers, the calls from the vehicles' code and what a tick changed. Those that come once a second are <see cref="CombatSamples"/>'.
/// It reads the simulation and writes nothing back: its bookkeeping (<see cref="CombatBook"/>) only names what it logs.
/// Distances and speeds are in metres and metres a second, positions in world units. Every entry catches its own faults: a fault here
/// must not stop the vehicles or the engine's observers.
/// </summary>
internal sealed class CombatTrace : ITickSystem, ICombatHitObserver, IKnockoutObserver, ICharacterDeathObserver
{
    /// <summary>
    /// What of a vehicle met a character (<see cref="Impact"/>).
    /// </summary>
    public enum Part : byte { Body, Leg, Sole, Kick }

    /// <summary>
    /// How the vehicles hurt a character other than by meeting it (<see cref="Harmed"/>).
    /// </summary>
    public enum Harm : byte { Crash, Fall, Blast, Thrown }

    /// <summary>
    /// Whether the log is on: every call site asks this first.
    /// </summary>
    public static bool On => CombatLog.On;

    /// <summary>
    /// What the fights cost since the last sample (diagnostics only, timed by the wall clock): besiegers' path requests, and the stopwatch
    /// ticks of the sieges' and the combat AI's steps.
    /// </summary>
    public static long Walks, SiegeTime, AiTime;

    /// <summary>
    /// The most ticks a blow may precede a knockout or death to be its immediate cause: later it is still blamed, as <c>late</c> (wounds bleeding on).
    /// </summary>
    const int BlameTicks = 90;

    /// <summary>
    /// How near its aim point a turret's target is looked for, in units.
    /// </summary>
    const float AimNear = 30;

    #region Engine observers and the tick

    public void HitResolved(World world, in CombatHit hit)
    {
        if (!Ready) return;

        try
        {
            var table = world.Characters;
            var ac = table.TryResolveNext(hit.Attacker, out int a) ? table.Cold(a) : null;
            var dc = table.TryResolveNext(hit.Victim, out int d) ? table.Cold(d) : null;
            var fired = default(Shot);
            var book = Of(world);
            bool shot = hit.Source == CombatHitSource.Projectile && book.Shots.TryGetValue(hit.Sequence, out fired);
            bool turret = shot ? fired.Turret : hit.Source == CombatHitSource.Projectile && Gunner(ac);
            int mine = shot ? fired.Vehicle : VehicleOf(ac), theirs = VehicleOf(dc);
            string via = hit.Source switch
            {
                CombatHitSource.Projectile => turret ? "turret" : "hand-ranged",
                CombatHitSource.Melee => "melee",
                _ => "execution",
            };
            book.Blows[hit.Victim] = new Blow(world.Tick, hit.Attacker, via, mine);
            if (mine < 0 && theirs < 0) return;

            var line = Begin(world.Tick, "hit").I("v", mine >= 0 ? mine : theirs).I("av", mine).I("dv", theirs);
            Who(world, line, "att", hit.Attacker, ac).I("aseat", shot ? fired.Seat : SeatOf(ac)).B("adeck", ac?.Deck is not null);
            Who(world, line, "vic", hit.Victim, dc).I("vseat", SeatOf(dc)).B("vdeck", dc?.Deck is not null);
            line.S("source", hit.Source switch { CombatHitSource.Projectile => "projectile", CombatHitSource.Melee => "melee", _ => "execution" })
                .S("via", turret ? "turret" : "hand").I("proj", hit.Source == CombatHitSource.Projectile ? hit.Sequence : -1)
                .N("dmg", hit.Damage.Cut + hit.Damage.Blunt + hit.Damage.Pierce).N("cut", hit.Damage.Cut).N("blunt", hit.Damage.Blunt)
                .N("pierce", hit.Damage.Pierce).I("part", hit.Part).B("intended", hit.Intended)
                .B("ko", !hit.VictimWasIncapacitated && dc?.Medical is { Incapacitated: true })
                .B("dead", hit.VictimWasAlive && dc?.Medical is { Dead: true })
                .B("wasdown", hit.VictimWasIncapacitated).End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    public void KnockoutChanged(World world, in KnockoutChange change)
    {
        if (!Ready) return;

        try
        {
            var table = world.Characters;
            if (!table.TryResolveNext(change.Character, out int slot) || table.Cold(slot) is not { } cold) return;

            var at = table.Next[slot].Position;
            var blame = Of(world).Blamed(change.Character, world.Tick, out var blow);
            var near = (blame && Find(world, blow.Vehicle) is { } by ? by : null) ?? Nearest(world, at);
            if (near is null || Gap(near, at) > NearMetres) return;

            var line = Begin(world.Tick, change.Unconscious ? "down" : "wake").I("v", near.Id.Value);
            Who(world, line, "vic", change.Character, cold).S("side", Side(world, near, slot, cold)).I("vseat", SeatOf(cold))
                .N("d", Gap(near, at)).X("x", at.X).X("z", at.Z);
            if (change.Unconscious)
            {
                line.C("by", blame ? blow.By : CharacterId.None).S("via", blame ? blow.Via : "unknown").I("byv", blame ? blow.Vehicle : -1)
                    .B("crew", blame && blow.Vehicle >= 0).I("age", blame ? world.Tick - blow.Tick : -1).B("late", blame && world.Tick - blow.Tick > BlameTicks).N("kotimer", change.KoTimer).B("coma", change.Coma);
            }

            line.End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    public void Died(World world, in CharacterDeath death)
    {
        if (!Ready || death.Victim.IsNone) return;

        try
        {
            var table = world.Characters;
            if (!table.TryResolveNext(death.Victim, out int slot) || table.Cold(slot) is not { } cold) return;

            var at = table.Next[slot].Position;
            bool last = Of(world).Blows.TryGetValue(death.Victim, out var blow);
            bool kept = last && world.Tick - blow.Tick <= ForgetTicks;
            // A killing blow names its attacker; the last blow on record says how (a turret's bolt or a hand crossbow's) when it was that attacker's.
            (CharacterId By, string Via, int Vehicle) cause = death.Blow
                ? (death.Killer, last && blow.By == death.Killer ? blow.Via : death.Site switch
                {
                    DeathSite.Melee => "melee",
                    DeathSite.Bolt => "hand-ranged",
                    _ => "execution",
                }, last && blow.By == death.Killer ? blow.Vehicle : VehicleOf(table.TryResolveNext(death.Killer, out int k) ? table.Cold(k) : null))
                : kept ? (blow.By, blow.Via, blow.Vehicle) : (death.Killer, "unknown", -1);
            var near = Find(world, cause.Vehicle) ?? Nearest(world, at);
            if (near is null || Gap(near, at) > NearMetres) return;

            var line = Begin(world.Tick, "death").I("v", near.Id.Value);
            Who(world, line, "vic", death.Victim, cold).S("side", Side(world, near, slot, cold)).I("vseat", SeatOf(cold))
                .N("d", Gap(near, at)).X("x", at.X).X("z", at.Z)
                .C("by", cause.By).S("via", cause.Via).I("byv", cause.Vehicle).B("crew", cause.Vehicle >= 0)
                .B("late", !death.Blow && kept && world.Tick - blow.Tick > BlameTicks)
                .S("site", death.Site.ToString()).S("cause", death.Cause.ToString()).C("killer", death.Killer)
                .C("lastby", last ? blow.By : CharacterId.None).S("lastvia", last ? blow.Via : null).I("lastv", last ? blow.Vehicle : -1)
                .I("lastage", last ? world.Tick - blow.Tick : -1).End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    public void SlowWorld(World world)
    {
        if (!Ready) return;

        try
        {
            if (world.SystemOf<VehicleSystem>() is not { } vehicles) return;

            var combat = world.SystemOf<CombatSystem>();
            if (combat is not null) Shots(world, combat);
            foreach (var v in vehicles.All)
            {
                States(world, v);
                Balance(world, v);
            }
            if (world.Tick % CombatSamples.Ticks == 0)
            {
                foreach (var v in vehicles.All)
                {
                    if (v.Destroyed || !Crewed(world, v)) continue;

                    CombatSamples.Sample(world, vehicles, v);
                    if (combat is not null) CombatSamples.Enemies(world, combat, v);
                }

                CombatSamples.Lasted(world, vehicles);
                Of(world).Forget(world.Tick);
                Begin(world.Tick, "cost").I("walks", (int)Walks).N("siegems", SiegeTime * 1000.0f / System.Diagnostics.Stopwatch.Frequency / CombatSamples.Ticks)
                    .N("aims", AiTime * 1000.0f / System.Diagnostics.Stopwatch.Frequency / CombatSamples.Ticks).I("span", CombatSamples.Ticks).End();
                (Walks, SiegeTime, AiTime) = (0, 0, 0);
            }
        }
        catch (Exception e)
        {
            Fault(world, e);
        }

        Flush();
    }

    #endregion

    #region Call sites in the vehicles' code

    /// <summary>
    /// A vehicle's body or a walker's leg (<paramref name="by"/>: body, leg, sole) hit the character in <paramref name="slot"/>, driving into it
    /// at <paramref name="push"/> (units a second) and losing <paramref name="lost"/> of its speed along the contact (units a second); its speed
    /// after (units a second).
    /// </summary>
    public static void Impact(World world, Vehicle v, int slot, Part by, float push, float lost, float damage, bool death, float after)
    {
        if (!Ready) return;

        try
        {
            var table = world.Characters;
            var id = table.IdOf(slot);
            var cold = table.Cold(slot);
            Of(world).Blows[id] = new Blow(world.Tick, v.Driver, by switch { Part.Body => "vehicle-body", Part.Kick => "vehicle-kick", _ => "vehicle-leg" }, v.Id.Value);
            var line = Begin(world.Tick, "impact").I("v", v.Id.Value).S("by", Name(by)).C("driver", v.Driver);
            Who(world, line, "vic", id, cold).S("side", cold is null ? "other" : Side(world, v, slot, cold))
                .N("push", push / Unit).N("dmg", damage).B("ko", cold?.Medical is { Incapacitated: true }).B("dead", death)
                .N("vbefore", (after + lost) / Unit).N("vafter", after / Unit).N("lost", lost / Unit).End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    /// <summary>
    /// A besieger's blow over the side (<see cref="VehicleSieges"/>) landed on the rider in <paramref name="rider"/>: no engine hit, so it is logged
    /// here as one, source <c>siege</c>.
    /// </summary>
    public static void Strike(World world, Vehicle v, int attacker, int rider, float damage, bool death)
    {
        if (!Ready) return;

        try
        {
            var table = world.Characters;
            CharacterId a = table.IdOf(attacker), d = table.IdOf(rider);
            var dc = table.Cold(rider);
            Of(world).Blows[d] = new Blow(world.Tick, a, "siege", -1);
            var line = Begin(world.Tick, "hit").I("v", v.Id.Value).I("av", -1).I("dv", v.Id.Value);
            Who(world, line, "att", a, table.Cold(attacker)).I("aseat", -1).B("adeck", false);
            Who(world, line, "vic", d, dc).I("vseat", SeatOf(dc)).B("vdeck", false)
                .S("source", "siege").S("via", "hand").I("proj", -1).N("dmg", damage).I("part", -1).B("intended", true)
                .B("ko", dc?.Medical is { Incapacitated: true }).B("dead", death).End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    /// <summary>
    /// The vehicles hurt the character in <paramref name="slot"/> some other way: remembered for blaming a knockout or death, not logged.
    /// </summary>
    public static void Harmed(World world, int slot, Harm how)
    {
        if (!Ready) return;

        Of(world).Blows[world.Characters.IdOf(slot)] = new Blow(world.Tick, CharacterId.None, Name(how), -1);
    }

    /// <summary>
    /// <paramref name="amount"/> of health taken from <paramref name="v"/> by <paramref name="cause"/>, by <paramref name="by"/> when somebody did it;
    /// a crash's other vehicle (<paramref name="other"/>, 0: none, it met something else).
    /// </summary>
    public static void Damage(World world, Vehicle v, float amount, DamageCause cause, CharacterId? by, int other = 0)
    {
        if (!Ready || amount <= 0) return;

        try
        {
            // What takes a little every tick is summed and logged once a sample (Lasting).
            if (cause is DamageCause.Burn or DamageCause.Flood or DamageCause.Press)
            {
                var lasting = Of(world).Lasting;
                lasting[(v.Id.Value, cause)] = lasting.GetValueOrDefault((v.Id.Value, cause)) + amount;
                return;
            }

            var line = Begin(world.Tick, "vdamage").I("v", v.Id.Value).S("cause", Name(cause)).N("amount", amount).N("hp", Health(v))
                .N("health", v.Definition.Health - v.Damage).C("by", by ?? CharacterId.None);
            if (cause == DamageCause.Crash) line.I("other", other);
            if (by is { } who && world.Characters.TryResolveNext(who, out int slot))
            {
                var at = world.Characters.Next[slot].Position;
                line.X("bx", at.X).X("bz", at.Z).N("bgap", Gap(v, at)).N("brise", Rise(v, at));
            }

            line.End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    /// <summary>
    /// <paramref name="rider"/> (in <paramref name="slot"/>, -1 gone) took <paramref name="seat"/> of <paramref name="v"/> (<paramref name="left"/>
    /// null), or leaves it for <paramref name="left"/>; called before it is put out.
    /// </summary>
    public static void Seat(World world, Vehicle v, int seat, CharacterId rider, int slot, LeaveReason? left)
    {
        if (!Ready) return;

        try
        {
            var cold = slot >= 0 ? world.Characters.Cold(slot) : null;
            var line = Begin(world.Tick, "seat").I("v", v.Id.Value).I("seat", seat);
            Who(world, line, "who", rider, cold).S("left", left is { } why ? Name(why) : null).B("boarded", left is null).B("aloft", v.Aloft).N("speed", v.GroundSpeed / Unit).N("hp", Health(v))
                .B("broken", v.Broken).B("combat", cold?.InCombat == true).B("down", cold?.Medical is { Incapacitated: true })
                .B("dead", cold?.Medical is { Dead: true }).B("gunner", v.Mans(seat)).End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    /// <summary>
    /// A vehicle's transition its polled state does not show (<see cref="States"/>), such as an order given up.
    /// </summary>
    public static void State(World world, Vehicle v, string what, string? detail)
    {
        if (!Ready) return;

        try
        {
            StateLine(world, v, what).S("detail", detail).End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    /// <summary>
    /// A walker's plan at one of the AI's looks: its intent, its nose's heading, the plan's point's heading and speed, and its driver's steer.
    /// </summary>
    public static void Look(World world, Vehicle v, CombatPlan plan)
    {
        if (!Ready) return;

        try
        {
            var to = plan.Point - new System.Numerics.Vector2(v.Position.X, v.Position.Z);
            Begin(world.Tick, "look").I("v", v.Id.Value).S("intent", Name(plan.Intent))
                .N("nose", MathF.Atan2(v.Forward.X, v.Forward.Z) * 180 / MathF.PI).N("to", MathF.Atan2(to.X, to.Y) * 180 / MathF.PI)
                .N("ask", plan.Speed / Unit).B("rev", plan.Reverse).N("steer", v.Input.Steer).N("speed", v.Speed / Unit).End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    /// <summary>
    /// The combat AI changed its mode (<see cref="VehicleCombat"/>): from, to and why.
    /// </summary>
    public static void Mode(World world, Vehicle v, string from, string to, string why)
    {
        if (!Ready) return;

        try
        {
            StateLine(world, v, "ai-mode").S("from", from).S("to", to).S("detail", why).End();
        }
        catch (Exception e)
        {
            Fault(world, e);
        }
    }

    #endregion

    #region Polled each tick and each second

    /// <summary>
    /// Bolts fired since the last tick by a rider or a deck's passenger, from the engine's list of bolts (ids only grow).
    /// </summary>
    static void Shots(World world, CombatSystem combat)
    {
        var table = world.Characters;
        var book = Of(world);
        int seen = book.LastProjectile;
        foreach (var p in combat.PublishProjectiles())
        {
            if (p.Id <= seen) continue;

            book.LastProjectile = Math.Max(book.LastProjectile, p.Id);
            if (!table.TryResolveNext(p.Shooter, out int g) || table.Cold(g) is not { } cold) continue;

            int v = VehicleOf(cold);
            if (v < 0) continue;

            bool turret = Gunner(cold);
            int seat = SeatOf(cold);
            book.Shots[p.Id] = new Shot(world.Tick, v, seat, turret);
            var target = cold.CarriedTurret is { } carried ? AimedAt(world, combat, carried.Key, g) : Target(world, combat, g);
            var from = table.Next[g].Position;
            var line = Begin(world.Tick, "shot").I("v", v).I("seat", seat).S("via", turret ? "turret" : "hand").I("proj", p.Id);
            Who(world, line, "gunner", p.Shooter, cold).C("target", target >= 0 ? table.IdOf(target) : CharacterId.None)
                .N("d", target >= 0 ? Vector3.Distance(from, table.Next[target].Position) / Unit : -1).End();
        }
    }

    /// <summary>
    /// Whether <paramref name="cold"/> shoots a gun, not a hand weapon: a weapon station's (a mod's gun) or a turret it carries.
    /// </summary>
    static bool Gunner(CharacterCold? cold) => cold is not null && (cold.ModGun is not null || cold.CarriedTurret is not null);

    /// <summary>
    /// The character nearest the aim point of turret <paramref name="key"/> (its target as the gun leads it), -1 none.
    /// </summary>
    static int AimedAt(World world, CombatSystem combat, string key, int gunner)
    {
        if (combat.TurretOf(key)?.Aim is not { } aim) return Target(world, combat, gunner);

        var table = world.Characters;
        int best = -1;
        float nearest = AimNear * AimNear;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (s == gunner || !table.Next[s].Alive) continue;

            float d = Vector3.DistanceSquared(table.Next[s].Position + new Vector3(0, aim.Y - table.Next[s].Position.Y, 0), aim);
            if (d < nearest) (best, nearest) = (s, d);
        }

        return best;
    }

    /// <summary>
    /// Logs what changed in <paramref name="v"/>'s state since the last tick.
    /// </summary>
    static void States(World world, Vehicle v)
    {
        var now = new Seen(v.Broken, v.Destroyed, v.Walk is { Fallen: true }, v.Walk is { Toppling: true }, v.Walk is { Rise: > 0 },
            v.Route.Goal is not null, v.Route.Steering, v.EngineOn, v.Dry, v.Down, v.Route.Retries, v.Flight?.Phase ?? FlightPhase.Parked);
        var book = Of(world);
        if (!book.States.TryGetValue(v.Id.Value, out var was))
        {
            book.States[v.Id.Value] = now;
            if (Crewed(world, v)) StateLine(world, v, "seen").End();
            return;
        }

        if (now == was) return;

        book.States[v.Id.Value] = now;
        void Changed(bool before, bool after, string on, string? off)
        {
            if (before == after || (after ? on : off) is not { } what) return;

            var line = StateLine(world, v, what);
            if (what == "goal-set" && v.Route.Goal is { } goal) line.X("gx", goal.X).X("gz", goal.Z);
            line.End();
        }

        Changed(was.Broken, now.Broken, "broke", "repaired");
        Changed(was.Destroyed, now.Destroyed, "destroyed", null);
        Changed(was.Toppling, now.Toppling, "toppling", null);
        Changed(was.Fallen, now.Fallen, "fallen", "got-up");
        Changed(was.Rising, now.Rising, "rising", null);
        Changed(was.Goal, now.Goal, "goal-set", "goal-cleared");
        Changed(was.Steering, now.Steering, "steer-on", "steer-off");
        Changed(was.Engine, now.Engine, "engine-on", "engine-off");
        Changed(was.Dry, now.Dry, "dry", "fuelled");
        Changed(was.Down, now.Down, "down", "up");
        if (now.Retries > was.Retries) StateLine(world, v, "stuck").I("retries", now.Retries).End();
        if (now.Phase != was.Phase) StateLine(world, v, "phase").S("from", was.Phase.ToString()).S("to", now.Phase.ToString()).End();
    }

    /// <summary>
    /// A walker in a fight, every tick it loses balance or has some lost: the meter and what cost it this tick (<see cref="WalkerDynamics.Drain"/>).
    /// It empties <see cref="WalkState.Drained"/>, which nothing but this log reads.
    /// </summary>
    static void Balance(World world, Vehicle v)
    {
        if (v.Walk is not { } walk) return;

        var drained = walk.Drained;
        float lost = 0;
        foreach (float d in drained) lost += d;
        if (v.Combat is { Fighting: true } fight && (lost > 0 || walk.Balance > 0.01f))
        {
            Begin(world.Tick, "balance").I("v", v.Id.Value).N("bal", walk.Balance).N("speed", v.GroundSpeed / Unit).N("turn", walk.Turn)
                .N("knock", drained[(int)WalkerDynamics.Drain.Knock]).N("spin", drained[(int)WalkerDynamics.Drain.Spin])
                .N("torn", drained[(int)WalkerDynamics.Drain.Torn])
                .N("footing", drained[(int)WalkerDynamics.Drain.Trip] + drained[(int)WalkerDynamics.Drain.Miss] + drained[(int)WalkerDynamics.Drain.Rough] + drained[(int)WalkerDynamics.Drain.Slide])
                .N("tip", drained[(int)WalkerDynamics.Drain.Tip]).S("intent", Name(fight.Intent)).I("near", fight.Picture.Near).B("toppling", walk.Toppling).End();
        }

        Array.Clear(drained);
    }

    static Line StateLine(World world, Vehicle v, string what) =>
        Begin(world.Tick, "vstate").I("v", v.Id.Value).S("what", what).S("def", v.Definition.Id).X("x", v.Position.X).X("z", v.Position.Z)
            .N("speed", v.GroundSpeed / Unit).N("hp", Health(v));

    #endregion
}
