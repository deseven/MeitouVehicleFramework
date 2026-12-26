using System.Globalization;
using System.Numerics;
using System.Text;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A measurement log of fights round vehicles, one JSON object a line, written to the file the environment's <c>VEHICLE_COMBAT_TRACE</c>
/// names (unset: the system is not registered and every call site is skipped by <see cref="On"/>). It reads the simulation and writes nothing
/// back: its bookkeeping (the last blow on each character, the turret shots in flight, each vehicle's last state) only names what it logs.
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

    static readonly string? s_path = Environment.GetEnvironmentVariable("VEHICLE_COMBAT_TRACE");

    public static bool On => s_path is { Length: > 0 };

    /// <summary>
    /// Ticks between samples, the most ticks a blow may precede a knockout or death to be its immediate cause (later it is still blamed, as
    /// <c>late</c>: wounds bleeding on), the ticks blows and shots are kept (the most a blamed blow may precede it), and the most enemies listed
    /// a vehicle a sample.
    /// </summary>
    /// <summary>
    /// What the fights cost since the last sample (diagnostics only, timed by the wall clock): besiegers' path requests, and the stopwatch
    /// ticks of the sieges' and the combat AI's steps.
    /// </summary>
    public static long Walks, SiegeTime, AiTime;
    const int SampleTicks = 30, BlameTicks = 90, ForgetTicks = 900, EnemiesShown = 40, ErrorsShown = 20;
    /// <summary>
    /// World units a metre, how near a crewed vehicle's footprint a knockout or death is logged and the sample's hostile rings (metres), and
    /// how near its aim point a turret's target is looked for (units).
    /// </summary>
    const float Unit = 10, NearMetres = 150, CloseMetres = 10, MidMetres = 30, FarMetres = 100, AimNear = 30;

    static readonly Lock s_lock = new();
    [ThreadStatic] static StringBuilder? t_line;
    static StreamWriter? s_out;
    static bool s_dirty, s_failed;
    static int s_errors;

    readonly record struct Blow(long Tick, CharacterId By, string Via, int Vehicle);
    readonly record struct Shot(long Tick, int Vehicle, int Seat, bool Turret);
    record struct Seen(bool Broken, bool Destroyed, bool Fallen, bool Toppling, bool Rising, bool Goal, bool Steering, bool Engine, bool Dry,
        bool Down, int Retries, FlightPhase Phase);

    /// <summary>
    /// What is kept of one world: the last blow on each character, the bolts the vehicles' riders fired, each vehicle's state as last logged,
    /// the factions' names, the vehicles that have had a crew and whom each one's side was last judged by, the damage of the lasting causes not logged yet and the last bolt seen.
    /// </summary>
    sealed class Book
    {
        public readonly Dictionary<CharacterId, Blow> Blows = [];
        public readonly Dictionary<int, Shot> Shots = [];
        public readonly Dictionary<int, Seen> Seen = [];
        public readonly Dictionary<int, string> Factions = [];
        public readonly HashSet<int> Crewed = [];
        public readonly Dictionary<int, CharacterId> References = [];
        public readonly SortedDictionary<(int Vehicle, DamageCause Cause), float> Lasting = [];
        public int LastProjectile = -1;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, Book> s_books = [];

    #region Engine observers and the tick

    public void HitResolved(World world, in CombatHit hit)
    {
        if (!Ready(world)) return;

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
        if (!Ready(world)) return;

        try
        {
            var table = world.Characters;
            if (!table.TryResolveNext(change.Character, out int slot) || table.Cold(slot) is not { } cold) return;

            var at = table.Next[slot].Position;
            var blame = Blamed(Of(world), change.Character, world.Tick, out var blow);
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
        if (!Ready(world) || death.Victim.IsNone) return;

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
        if (!Ready(world)) return;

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
            if (world.Tick % SampleTicks == 0)
            {
                foreach (var v in vehicles.All)
                {
                    if (v.Destroyed || !Crewed(world, v)) continue;

                    Sample(world, vehicles, v);
                    if (combat is not null) Enemies(world, combat, v);
                }

                Lasted(world, vehicles);
                Forget(Of(world), world.Tick);
                Begin(world.Tick, "cost").I("walks", (int)Walks).N("siegems", SiegeTime * 1000.0f / System.Diagnostics.Stopwatch.Frequency / SampleTicks)
                    .N("aims", AiTime * 1000.0f / System.Diagnostics.Stopwatch.Frequency / SampleTicks).I("span", SampleTicks).End();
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
        if (!Ready(world)) return;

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
        if (!Ready(world)) return;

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
        if (!Ready(world)) return;

        Of(world).Blows[world.Characters.IdOf(slot)] = new Blow(world.Tick, CharacterId.None, Name(how), -1);
    }

    /// <summary>
    /// <paramref name="amount"/> of health taken from <paramref name="v"/> by <paramref name="cause"/>, by <paramref name="by"/> when somebody did it;
    /// a crash's other vehicle (<paramref name="other"/>, 0: none, it met something else).
    /// </summary>
    public static void Damage(World world, Vehicle v, float amount, DamageCause cause, CharacterId? by, int other = 0)
    {
        if (!Ready(world) || amount <= 0) return;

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
        if (!Ready(world)) return;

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
        if (!Ready(world)) return;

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
        if (!Ready(world)) return;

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
        if (!Ready(world)) return;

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

    static int Target(World world, CombatSystem combat, int slot)
    {
        var (t, generation) = combat.TargetOf(slot, world.Characters.Next[slot].Generation);
        return t >= 0 && t < world.Characters.HighWater && world.Characters.Next[t].Generation == generation ? t : -1;
    }

    /// <summary>
    /// Logs what changed in <paramref name="v"/>'s state since the last tick.
    /// </summary>
    static void States(World world, Vehicle v)
    {
        var now = new Seen(v.Broken, v.Destroyed, v.Walk is { Fallen: true }, v.Walk is { Toppling: true }, v.Walk is { Rise: > 0 },
            v.Route.Goal is not null, v.Route.Steering, v.EngineOn, v.Dry, v.Down, v.Route.Retries, v.Flight?.Phase ?? FlightPhase.Parked);
        var book = Of(world);
        if (!book.Seen.TryGetValue(v.Id.Value, out var was))
        {
            book.Seen[v.Id.Value] = now;
            if (Crewed(world, v)) StateLine(world, v, "seen").End();
            return;
        }

        if (now == was) return;

        book.Seen[v.Id.Value] = now;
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

    /// <summary>
    /// The riders of <paramref name="v"/> as the sample lists them (seat=id/up or down/fight/turret), and their counts.
    /// </summary>
    static (string List, int Aboard, int Down, int Gunners, int Fighting) Riders(World world, Vehicle v)
    {
        var table = world.Characters;
        var riders = new StringBuilder();
        int aboard = 0, down = 0, gunners = 0, fighting = 0;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (!table.TryResolveNext(v.Riders[s], out int slot) || table.Cold(slot) is not { } cold) continue;

            bool out_ = cold.Medical is { Incapacitated: true }, gun = v.Mans(s);
            aboard++;
            if (out_) down++;
            if (gun) gunners++;
            if (cold.InCombat) fighting++;
            riders.Append(riders.Length > 0 ? " " : "").Append(s.ToString(CultureInfo.InvariantCulture)).Append('=').Append(Id(v.Riders[s]))
                .Append(out_ ? "/down" : "/up").Append(cold.InCombat ? "/fight" : "").Append(gun ? "/turret" : "");
        }

        return (riders.ToString(), aboard, down, gunners, fighting);
    }

    /// <summary>
    /// A crewed vehicle once a second: where and how it goes, its riders, and the hostile characters round it.
    /// </summary>
    static void Sample(World world, VehicleSystem vehicles, Vehicle v)
    {
        var table = world.Characters;
        var (riders, aboard, down, gunners, fighting) = Riders(world, v);
        int reference = Reference(world, v, out var mine);
        int close = 0, mid = 0, far = 0, besieging = 0;
        float nearest = -1;
        for (int s = 0; s < table.HighWater && reference >= 0; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Medical.Incapacitated: false } cold || cold.Riding is not null || cold.Deck is not null) continue;

            float d = Gap(v, hot.Position);
            if (d > FarMetres || !Hostile(world, vehicles, reference, mine!, s, cold)) continue;

            far++;
            if (d <= MidMetres) mid++;
            if (d <= CloseMetres) close++;
            if (cold.Besieging == v.Id) besieging++;
            if (nearest < 0 || d < nearest) nearest = d;
        }

        var line = Begin(world.Tick, "sample").I("v", v.Id.Value).S("def", v.Definition.Id).X("x", v.Position.X).X("y", v.Position.Y).X("z", v.Position.Z)
            .N("speed", v.GroundSpeed / Unit).N("fwd", v.Speed / Unit).N("heading", v.Yaw * 180 / MathF.PI).N("hp", Health(v))
            .B("broken", v.Broken).B("destroyed", v.Destroyed).B("held", v.Held).B("steer", v.Route.Steering)
            .X("gx", v.Route.Goal?.X ?? float.NaN).X("gz", v.Route.Goal?.Z ?? float.NaN).N("stuck", v.Route.Stuck).I("retries", v.Route.Retries)
            .I("aboard", aboard).I("deck", v.Aboard.Count).I("ridersdown", down).I("gunners", gunners).I("fighting", fighting).S("riders", riders)
            .I("h10", close).I("h30", mid).I("h100", far).I("besiege", besieging).N("nearest", nearest)
            .I("convoy", v.Convoy).S("role", vehicles.Columns.Role(v)).S("col", vehicles.Columns.Describe(v)).B("touch", v.Touching).I("touchv", v.TouchingVehicle);
        if (v.Combat is { Engaged: true } fight)
            line.S("ai", CombatSetting.Name(fight.Mode)).S("intent", Name(fight.Intent)).I("threats", fight.Picture.Threats)
                .N("aiv", fight.Plan?.Speed / Unit ?? 0).B("aiback", fight.Plan?.Reverse == true)
                .N("aifree", fight.Free / Unit).N("airough", fight.Roughest);
        // An air vehicle's: the height asked, how far the picture's middle is, and its turrets' reach from that height (metres).
        if (v.Combat is { Engaged: true, Plan: { Height: > 0 } air } aloft)
            line.N("aih", air.Height / Unit).N("aicrowd", Vector2.Distance(aloft.Picture.Centre, new Vector2(v.Position.X, v.Position.Z)) / Unit)
                .N("aireach", AirTactics.Reach(world, v, air.Height) / Unit).X("aicx", aloft.Hold.X).X("aicz", aloft.Hold.Y)
                .X("aiax", aloft.Anchor.X).X("aiaz", aloft.Anchor.Y);
        if (v.Walk is not null && v.Combat is { Engaged: true } held)
        {
            var seen = held.Sight;
            line.B("onopen", held.OnOpen).N("openahead", held.OpenAhead / Unit).B("armed", seen.Armed).S("unarmed", seen.Why).I("inarc", seen.InArcs)
                .I("behind30", seen.Behind).I("ring40", seen.Ringed).N("ringopen", seen.Open * 180 / MathF.PI).N("chasegap", seen.ChaseGap / Unit)
                .N("chasev", seen.Closing / Unit).N("backroom", seen.BackRoom / Unit).I("watched", held.Picture.Watched).I("others", held.Picture.Others).I("pursuers", seen.Pursuers).N("pursuitgap", seen.PursuitGap / Unit).B("pursued", held.Pursued)
                .N("pace", held.Pace / Unit).N("closing", held.Closing / Unit).N("anchor", Vector2.Distance(new Vector2(v.Position.X, v.Position.Z), new Vector2(held.Home.X, held.Home.Z)) / Unit);
        }
        if (v.Walk is { } walk) line.N("balance", walk.Balance).S("walk", walk.Fallen ? "fallen" : walk.Toppling ? "toppling" : walk.Rise > 0 ? "rising" : "up");
        if (v.Flight is { } flight) line.S("phase", flight.Phase.ToString()).N("above", flight.Above / Unit);
        line.End();
    }

    /// <summary>
    /// The hostile characters whose fight target rides <paramref name="v"/> (or stands on its deck), nearest first, at most
    /// <see cref="EnemiesShown"/>: how they come at it.
    /// </summary>
    static void Enemies(World world, CombatSystem combat, Vehicle v)
    {
        var table = world.Characters;
        var found = new List<(float D, int Slot)>();
        int chasers = 0, besiegers = 0;
        float farthest = 0;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Medical.Incapacitated: false } attacker) continue;

            int t = Target(world, combat, s);
            if (t < 0 || VehicleOf(table.Cold(t)) != v.Id.Value) continue;

            float d = Gap(v, hot.Position);
            chasers++;
            if (attacker.Besieging == v.Id) besiegers++;
            farthest = MathF.Max(farthest, d);
            if (d <= NearMetres) found.Add((d, s));
        }

        // Everyone whose fight is with it, however far: whether pursuers drop off.
        if (chasers > 0) Begin(world.Tick, "chase").I("v", v.Id.Value).I("n", chasers).I("besiege", besiegers).N("far", farthest).End();

        found.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : a.Slot.CompareTo(b.Slot));
        for (int k = 0; k < found.Count && k < EnemiesShown; k++)
        {
            var (d, s) = found[k];
            var hot = table.Next[s];
            var cold = table.Cold(s)!;
            var line = Begin(world.Tick, "enemy").I("v", v.Id.Value);
            Who(world, line, "id", table.IdOf(s), cold).N("d", d).N("rise", Rise(v, hot.Position)).N("speed", new Vector2(hot.Velocity.X, hot.Velocity.Z).Length() / Unit)
                .I("mode", hot.Mode).I("runspeed", cold.RunSpeed).B("crun", cold.CombatRunning).B("paused", cold.PursuitPaused)
                .B("siege", cold.Besieging == v.Id).S("task", ((Meitou.Simulation.Movement.CharacterTask)hot.Task).ToString())
                .B("path", (hot.Flags & (ushort)Meitou.Simulation.Movement.MoveFlags.AnyPath) != 0).X("gx", hot.Goal.X).X("gz", hot.Goal.Y)
                .N("goald", Gap(v, new Vector3(hot.Goal.X, hot.Position.Y, hot.Goal.Y))).B("ranged", CombatSystem.RangedCombatMode(cold)).End();
        }
    }

    /// <summary>
    /// The damage of the lasting causes since the last sample, a line each vehicle and cause.
    /// </summary>
    static void Lasted(World world, VehicleSystem vehicles)
    {
        var lasting = Of(world).Lasting;
        foreach (var ((id, cause), amount) in lasting)
        {
            if (vehicles.Find(new VehicleId(id)) is not { } v) continue;

            Begin(world.Tick, "vdamage").I("v", id).S("cause", Name(cause)).N("amount", amount).N("hp", Health(v)).N("health", v.Definition.Health - v.Damage)
                .C("by", CharacterId.None).I("span", SampleTicks).End();
        }

        lasting.Clear();
    }

    static void Forget(Book book, long tick)
    {
        foreach (var id in book.Blows.Where(b => tick - b.Value.Tick > ForgetTicks).Select(b => b.Key).ToArray()) book.Blows.Remove(id);
        foreach (int id in book.Shots.Where(b => tick - b.Value.Tick > ForgetTicks).Select(b => b.Key).ToArray()) book.Shots.Remove(id);
    }

    #endregion

    #region Reading the world

    static bool Ready(World world) => On && !s_failed;

    /// <summary>
    /// What is kept of <paramref name="world"/>; a world seen first (a new game, a load) starts the log's part of it.
    /// </summary>
    static Book Of(World world)
    {
        if (s_books.TryGetValue(world, out var book)) return book;

        book = s_books.GetValue(world, _ => new Book());
        // Not through the thread's line: a world is first seen in the middle of one.
        Emit(new StringBuilder().Append(CultureInfo.InvariantCulture, $"{{\"tick\":{world.Tick},\"ev\":\"start\"}}\n"));
        return book;
    }

    static bool Blamed(Book book, CharacterId id, long tick, out Blow blow) => book.Blows.TryGetValue(id, out blow) && tick - blow.Tick <= ForgetTicks;

    static Vehicle? Find(World world, int id) => id > 0 ? world.SystemOf<VehicleSystem>()?.Find(new VehicleId(id)) : null;

    /// <summary>
    /// Whether <paramref name="v"/> has had a rider or a passenger on its deck since the log began: it is followed on after its crew left it
    /// (broken, a fight), with what happens round it.
    /// </summary>
    static bool Crewed(World world, Vehicle v)
    {
        var crewed = Of(world).Crewed;
        if (crewed.Contains(v.Id.Value)) return true;
        if (v.Aboard.Count == 0 && !Array.Exists(v.Riders, r => !r.IsNone)) return false;

        crewed.Add(v.Id.Value);
        return true;
    }

    /// <summary>
    /// The vehicle that has had a crew nearest <paramref name="at"/>, null none.
    /// </summary>
    static Vehicle? Nearest(World world, Vector3 at)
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
    static float Gap(Vehicle v, Vector3 at)
    {
        var local = Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        var away = new Vector2(local.X - Math.Clamp(local.X, -half.X, half.X), local.Z - Math.Clamp(local.Z, -half.Z, half.Z));
        return away.Length() / Unit;
    }

    /// <summary>
    /// How far <paramref name="at"/> lies over the bottom of <paramref name="v"/>'s body box, in metres (negative: under it).
    /// </summary>
    static float Rise(Vehicle v, Vector3 at) => (at.Y - (v.Position.Y - v.Definition.Size.Y / 2)) / Unit;

    static float Health(Vehicle v) => 1 - v.Damage / v.Definition.Health;

    static int VehicleOf(CharacterCold? cold) => cold?.Riding?.Vehicle.Value ?? cold?.Deck?.Vehicle.Value ?? -1;

    static int SeatOf(CharacterCold? cold) => cold?.Riding?.Seat ?? -1;

    /// <summary>
    /// The character the vehicle's side is judged by: its driver, else its first rider, else the first on its deck, else the last of these
    /// while it is in the world (a crew that got out); -1 none.
    /// </summary>
    static int Reference(World world, Vehicle v, out CharacterCold? cold)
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
    static string Side(World world, Vehicle v, int slot, CharacterCold cold)
    {
        if (VehicleOf(cold) == v.Id.Value) return "crew";
        int reference = Reference(world, v, out var mine);
        if (reference < 0) return "other";
        if (mine!.Faction == cold.Faction) return "squad";

        return world.SystemOf<VehicleSystem>() is { } vehicles && Hostile(world, vehicles, reference, mine, slot, cold) ? "enemy" : "other";
    }

    static bool Hostile(World world, VehicleSystem vehicles, int a, CharacterCold ac, int b, CharacterCold bc)
    {
        if (ac.Faction == bc.Faction) return false;

        var memory = world.SystemOf<CombatSystem>()?.Memory;
        return vehicles.Data?.Relations is { } relations
            ? CharacterFacts.RegardsEnemy(world, memory, relations, a, ac, b, bc) || CharacterFacts.RegardsEnemy(world, memory, relations, b, bc, a, ac)
            : CharacterFacts.SquadMemoryEnemy(world, memory, a, ac, b, bc) == true || CharacterFacts.SquadMemoryEnemy(world, memory, b, bc, a, ac) == true;
    }

    static Line Who(World world, Line line, string key, CharacterId id, CharacterCold? cold)
    {
        var factions = Of(world).Factions;
        if (cold is not null && !factions.ContainsKey(cold.Faction)) factions[cold.Faction] = EventLog.FactionName(world, cold.Faction);
        return line.C(key, id).S(key + "name", cold?.Name).S(key + "fac", cold is null ? null : factions[cold.Faction]);
    }

    /// <summary>
    /// An enum value as the log names it: lower case, words joined by hyphens (<c>SeatJob</c>: <c>seat-job</c>).
    /// </summary>
    static string Name<T>(T value) where T : struct, Enum
    {
        string text = value.ToString();
        var name = new StringBuilder(text.Length + 4);
        for (int k = 0; k < text.Length; k++)
        {
            if (char.IsUpper(text[k]) && k > 0) name.Append('-');
            name.Append(char.ToLowerInvariant(text[k]));
        }

        return name.ToString();
    }

    static string Id(CharacterId id) => string.Create(CultureInfo.InvariantCulture, $"c:{id.Slot}.{id.Generation}");

    #endregion

    #region Writing

    static Line Begin(long tick, string ev)
    {
        var line = t_line ??= new StringBuilder();
        line.Clear();
        line.Append("{\"tick\":").Append(tick.ToString(CultureInfo.InvariantCulture)).Append(",\"ev\":\"").Append(ev).Append('"');
        return new Line(line);
    }

    /// <summary>
    /// One line being written: the fields in order, then <see cref="End"/>.
    /// </summary>
    readonly struct Line(StringBuilder b)
    {
        public Line N(string key, float value)
        {
            Key(key);
            if (float.IsFinite(value)) b.Append((MathF.Round(value, 3) + 0f).ToString("0.###", CultureInfo.InvariantCulture));
            else b.Append("null");
            return this;
        }

        /// <summary>
        /// A coordinate in world units, to the unit.
        /// </summary>
        public Line X(string key, float value)
        {
            Key(key);
            if (float.IsFinite(value)) b.Append((MathF.Round(value) + 0f).ToString("0", CultureInfo.InvariantCulture));
            else b.Append("null");
            return this;
        }

        public Line I(string key, long value)
        {
            Key(key);
            b.Append(value.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        public Line B(string key, bool value)
        {
            Key(key);
            b.Append(value ? "true" : "false");
            return this;
        }

        public Line C(string key, CharacterId id) => id.IsNone ? S(key, null) : S(key, Id(id));

        public Line S(string key, string? value)
        {
            Key(key);
            if (value is null)
            {
                b.Append("null");
                return this;
            }

            b.Append('"');
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else b.Append(c);
            }

            b.Append('"');
            return this;
        }

        void Key(string key) => b.Append(",\"").Append(key).Append("\":");

        public void End()
        {
            b.Append("}\n");
            Emit(b);
        }
    }

    static void Emit(StringBuilder line)
    {
        lock (s_lock)
        {
            try
            {
                if (s_out is null)
                {
                    s_out = new StreamWriter(new FileStream(s_path!, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
                }

                s_out.Write(line);
                s_dirty = true;
            }
            catch (IOException e)
            {
                // A log that cannot be written is left off for the rest of the run.
                Console.Error.WriteLine($"vehicles  combat trace off: {e.Message}");
                s_failed = true;
            }
        }
    }

    static void Flush()
    {
        lock (s_lock)
        {
            if (!s_dirty || s_out is null) return;

            try
            {
                s_out.Flush();
            }
            catch (IOException)
            {
                s_failed = true;
            }

            s_dirty = false;
        }
    }

    static void Fault(World world, Exception e)
    {
        if (s_errors++ >= ErrorsShown) return;

        Console.Error.WriteLine($"vehicles  combat trace: {e}");
        try
        {
            Begin(world.Tick, "error").S("what", e.GetType().Name + ": " + e.Message).End();
        }
        catch (Exception)
        {
            // Nothing more to tell.
        }
    }

    #endregion
}
