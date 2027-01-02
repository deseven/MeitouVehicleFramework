using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The combat AI of vehicles (serial, in the vehicles' step before the columns and the drivers): a vehicle whose riders a hostile fights, that
/// is besieged or struck by an attacker, is driven by it until no hostile has fought it for <see cref="CalmSeconds"/>, then stopped and handed
/// back (its goal cleared). It looks round (<see cref="CombatPicture"/>) every <see cref="LookTicks"/>, chooses a mode
/// (<see cref="CombatChoice"/>) and lets the mode plan where to go (<see cref="GroundTactics"/>, <see cref="AirTactics"/>); every tick it drives
/// the plan as the AI's steer (<see cref="VehicleRoute.Tactic"/>), watching for getting stuck (<see cref="GroundFeel"/>; an air vehicle's height
/// goes to its pilot, <see cref="FlightTactic"/>). While it has the vehicle its riders stay aboard (<see cref="Holds"/>). Only a vehicle with
/// somebody at its controls, working, fuelled and able to move; the player's own driving order and a mod's claim (<see cref="VehicleClaim"/>)
/// win (<see cref="Yields"/>), and so does the vehicle's stance (<see cref="CombatStance"/>). One that tows or is towed it leaves alone (user): its
/// ways know nothing of what hangs behind, so while that stands its riders fight as round any parked vehicle. Stock behaviour of a vehicle never in a fight is
/// untouched. Here is who has the vehicle and when it fights; how its plan is driven, its mates' ways and its crew are in files of their own.
/// </summary>
internal sealed partial class VehicleCombat(VehicleSystem vehicles)
{
    /// <summary>
    /// Ticks between looks round (a vehicle's own offset spreads them), seconds without a threat before the fight ends, and seconds an
    /// attacker's blow on the body counts as a threat.
    /// </summary>
    public const int LookTicks = 8;
    const float CalmSeconds = 10, HurtSeconds = 3;
    /// <summary>
    /// How far an armed walker keeps watch for hostiles (units): it stays in its fight while any stands within it, whether its fight is with it
    /// or not. It outruns them backing; released as soon as none in the picture fought it, it walked home into the crowd.
    /// </summary>
    public const float WalkerWatch = 1500;
    /// <summary>
    /// How long a driving order the player gives in a fight keeps the AI off at least (seconds; it stays off while the order still drives), and
    /// any keeps off a mod that asks by itself (<see cref="Told"/>).
    /// </summary>
    public const float YieldSeconds = 10;

    /// <summary>
    /// Whether <paramref name="v"/> is in a fight now (<see cref="CombatState.Fighting"/>): its riders stay aboard, nobody gets out to fight nor
    /// for a job.
    /// </summary>
    public static bool Holds(Vehicle v) => v.Combat is { Fighting: true };

    /// <summary>
    /// Whether the AI drives <paramref name="v"/>: its route is the AI's steer (not a mod's, <see cref="VehicleClaim"/>), its near search or the
    /// drive back to its place after a fight.
    /// </summary>
    public static bool Drives(Vehicle v) =>
        v.Claim is null && (v.Route.Tactic is not null || v.Combat is { } state && (state.Homing || state.Seeking && v.Route.Chase is not null));

    /// <summary>
    /// Whether <paramref name="v"/>'s stance, or that of the one that tows it, keeps its riders in their seats in a fight, moving or not: told to keep
    /// out of it, nobody gets out to fight but by the player's order.
    /// </summary>
    public static bool Kept(Vehicle v) => v.Head.CombatStance != CombatStance.Auto;

    /// <summary>
    /// The player gave <paramref name="v"/>'s driver a move or stop order.
    /// </summary>
    public void Ordered(World world, Vehicle v)
    {
        var state = v.Combat ??= new CombatState();
        state.OrderTick = world.Tick;
        state.PlayerDrives = state.Engaged;
        // A new order moves its place (read from its route while it drives, Decide).
        state.Leave();
    }

    /// <summary>
    /// The player gave <paramref name="v"/>'s driver a move order, which may still wait (<see cref="PlayerMoves"/>): the AI's route ends at once,
    /// one the player gave goes on until then.
    /// </summary>
    public void Sent(World world, Vehicle v)
    {
        if (Drives(v)) v.Route.Set(null);
        Ordered(world, v);
    }

    /// <summary>
    /// A mod claimed <paramref name="v"/> (<see cref="VehicleClaim"/>): the AI's search and its place are over, and it keeps off while the claim
    /// holds (<see cref="Yields"/>). No order of the player's: that keeps the AI off for a while more.
    /// </summary>
    public static void Claimed(Vehicle v) => v.Combat?.Leave();

    /// <summary>
    /// Whether the player has <paramref name="v"/>, or had it until just now: an order stands (<see cref="Ordered(Vehicle)"/>), or the last was
    /// given less than <see cref="YieldSeconds"/> ago. A mod asking for the vehicle by itself would else take it back in the tick after a stop.
    /// </summary>
    public static bool Told(World world, Vehicle v) => Ordered(v) || v.Combat is { } state && Recent(world, state);

    static bool Recent(World world, CombatState state) =>
        state.OrderTick != long.MinValue && world.Tick - state.OrderTick < YieldSeconds / world.TickSeconds;

    /// <summary>
    /// The player set <paramref name="v"/>'s flight mode: in a fight, a driving order that drops the AI's steer, and a landing it then makes where
    /// it is (its pilot lands only from a hover without a goal).
    /// </summary>
    public void Ordered(World world, Vehicle v, FlightMode mode)
    {
        bool fought = v.Combat is { Engaged: true };
        Ordered(world, v);
        if (!fought || v.Route.Tactic is null) return;

        Let(v, v.Combat!);
        if (mode == FlightMode.Land) v.Flight!.LandAsked = true;
    }

    /// <summary>
    /// An attacker's blow cost <paramref name="v"/> health (a bash, a strike over the side, a hit on a rider).
    /// </summary>
    public static void Hurt(World world, Vehicle v) => (v.Combat ??= new CombatState()).HurtTick = world.Tick;

    /// <summary>
    /// The console's setting for <paramref name="v"/>.
    /// </summary>
    public void Set(World world, Vehicle v, CombatSetting setting)
    {
        (v.Combat ??= new CombatState()).Setting = setting;
        Follow(world, v);
    }

    /// <summary>
    /// The player's stance for <paramref name="v"/>.
    /// </summary>
    public void Set(World world, Vehicle v, CombatStance stance)
    {
        v.CombatStance = stance;
        Follow(world, v);
    }

    /// <summary>
    /// A changed setting (<see cref="CombatSetting.Of(Vehicle)"/>) taken up in the middle of a fight: one turned off lets the vehicle go at once,
    /// where it stands; a forced mode is switched to.
    /// </summary>
    static void Follow(World world, Vehicle v)
    {
        if (v.Combat is not { } state) return;

        var setting = CombatSetting.Of(v);
        if (Kept(v)) state.GaveUp = false;
        if (setting.Off)
        {
            if (state.Engaged) Release(world, v, state, "turned off");
            if (state.Homing) v.Route.Set(null);
            state.Homing = false;
        }
        else if (state.Engaged && setting.Forced != CombatMode.None) Switch(world, v, state, setting.Forced, "forced");
    }

    /// <summary>
    /// One tick of the AI for every vehicle: run after the sieges and before the riders are checked. Every vehicle looks round first, then the
    /// threats of each group (<see cref="CombatState.Group"/>) are pooled, then each decides and drives: a group's members are in a fight and
    /// out of it together, in one tick.
    /// </summary>
    public void Step(World world, IReadOnlyList<Vehicle> list, Func<Vehicle, GroundMap?> maps)
    {
        foreach (var g in _groups.Values) g.Clear();
        _watched.Clear();
        foreach (var v in list)
            if (Look(world, v) is { } look) _watched.Add((v, look));

        foreach (var (v, _) in _watched)
            if (GroupOf(v) is var key and > 0) (_groups.TryGetValue(key, out var g) ? g : _groups[key] = new CombatGroup()).Add(v);

        foreach (var (key, g) in _groups)
            if (g.Members.Count == 0) _groups.Remove(key);
        foreach (var v in list)
            if (v.Carrier is null && !v.Aloft && GroupOf(v) is var key and > 0 && _groups.TryGetValue(key, out var g)) g.Bodies.Add(v);
        foreach (var g in _groups.Values) g.Settle();
        foreach (var (v, look) in _watched) Decide(world, v, look, maps);
    }

    readonly List<(Vehicle Vehicle, bool Look)> _watched = [];
    readonly Dictionary<int, CombatGroup> _groups = [];

    /// <summary>
    /// The group <paramref name="v"/> fights with (0: none): the one it took into the fight, else its convoy's (the vehicles one order sent),
    /// else the one it last fought with since the player's last order: a fight that died down and flared up again found it alone. A towed one's is that
    /// of the one that pulls it.
    /// </summary>
    static int GroupOf(Vehicle v)
    {
        v = v.Head;
        return v.Combat is { Engaged: true } state ? state.Group : v.Convoy > 0 ? v.Convoy : v.Combat?.Group ?? 0;
    }

    /// <summary>
    /// Whether two vehicles fight together: one order's convoy, or the group one of them took into its fight.
    /// </summary>
    public static bool Together(Vehicle a, Vehicle b) => GroupOf(a) is var g and > 0 && g == GroupOf(b);

    /// <summary>
    /// The group of <paramref name="v"/> this tick (null: alone).
    /// </summary>
    CombatGroup? Mates(Vehicle v) => GroupOf(v) is var key and > 0 && _groups.TryGetValue(key, out var g) && g.Members.Count > 1 ? g : null;

    /// <summary>
    /// The group whose vehicles <paramref name="v"/> keeps its ways off (<see cref="CombatGroup.Bodies"/>; null: no other), the last fighting
    /// one's too.
    /// </summary>
    CombatGroup? Kin(Vehicle v) => GroupOf(v) is var key and > 0 && _groups.TryGetValue(key, out var g) && g.Bodies.Count > 1 ? g : null;

    /// <summary>
    /// The first part of a vehicle's tick: whether it is watched at all, and its look round when one is due (whether it looked; null: not
    /// watched this tick).
    /// </summary>
    bool? Look(World world, Vehicle v)
    {
        var state = v.Combat;
        if (Down(v) && state is { Engaged: true })
        {
            // A fallen walker is left to get up: no plan, no stuck watch, and no release that drops its fight while it lies.
            (state.Plan, state.Stalled, state.UnstickUntil) = (null, 0, long.MinValue);
            Let(v, state);
            return null;
        }

        if (!Watched(v))
        {
            if (state is { Engaged: true }) Release(world, v, state, "unable");
            if (state is not null) state.Fighting = false;
            return null;
        }

        // A vehicle with no state yet (just loaded: the state is not saved) looks at once, before its riders are checked this tick: left to
        // its turn, a rider in a fight got out on the first tick after a load.
        bool look = state is null || (world.Tick + v.Id.Value) % LookTicks == 0;
        state ??= v.Combat = new CombatState();
        if (state.Setting.Off)
        {
            state.Fighting = false;
            return null;
        }

        if (look) Sense(world, v, state, Reference(world, v));
        return look;
    }

    /// <summary>
    /// One vehicle's decision after the looks: whether it fights (its group's threats with its own), who drives, and the manoeuvre driven.
    /// </summary>
    void Decide(World world, Vehicle v, bool look, Func<Vehicle, GroundMap?> maps)
    {
        float dt = world.TickSeconds;
        var state = v.Combat!;
        state.AheadCount = 0;
        if (state.Homing && v.Route.Goal is null) state.Homing = false;
        // Where the order leads is its place; the point a mod steers at is none.
        if (Ordered(v) && v.Route.Tactic is null && (v.Route.Final ?? v.Route.Goal) is { } place) (state.Home, state.HasHome) = (place, true);
        else if (state.Engaged && !state.HasHome && !Ordered(v)) (state.Home, state.HasHome) = (v.Position, true);
        var group = Mates(v);
        long threat = group is null ? state.ThreatTick : Math.Max(state.ThreatTick, group.ThreatTick);
        bool threatened = threat != long.MinValue && world.Tick - threat <= CalmSeconds / dt;
        // Its gunners firing at guards who never come for it keep the riders aboard; driving into a fight on that alone kept it by the town
        // and brought in hostiles who would not have joined (more downs, less health, a loss: A/B of stage 5).
        state.Fighting = threatened || state.AimTick != long.MinValue && world.Tick - state.AimTick <= CalmSeconds / dt;
        if (!threatened)
        {
            state.GaveUp = false;
            if (state.Engaged)
            {
                Release(world, v, state, "calm");
                // One that goes by an order given in the fight, or that a mod has, goes on with that.
                if (!Ordered(v)) Home(world, vehicles, v, state);
            }

            return;
        }

        // Told to do nothing, it stays as it is; its mates fight with its threats as with their own.
        if (CombatSetting.Of(v).Off) return;

        // Its driver gave up among them (Pinned): the riders are free to fight on foot until the fight is over.
        if (state.GaveUp)
        {
            state.Fighting = false;
            return;
        }

        // A player's order stands until it is done or given up: the AI takes the wheel only then (its gunners fight meanwhile).
        if (!state.Engaged && Ordered(v)) return;

        // Parked on a carrier's deck it stays parked: the AI's ways know nothing of decks and ramps (its gunners fight meanwhile).
        if (VehicleDeckRoutes.Aboard(vehicles, v))
        {
            if (state.Engaged) Release(world, v, state, "aboard");
            return;
        }

        if (!Eligible(v) && (!look || !TakeOver(world, v) || !Eligible(v)))
        {
            if (state.Engaged) Release(world, v, state, "unable");
            return;
        }

        if (!state.Engaged)
        {
            // At once, not at its next look: the tick its order ends is the one its riders would otherwise be free to get out in.
            Engage(world, v, state);
            look = true;
        }

        if (Yields(world, v, state))
        {
            state.Plan = null;
            return;
        }

        if (vehicles.Exits.Waiting(world, v.Id))
        {
            // The player ordered a rider out: it stops for it (the order waits however long, and a fight never stops on its own).
            state.Plan = null;
            Let(v, state);
            return;
        }

        if (look)
        {
            // Giving up only lets the riders out to fight.
            if (!Kept(v) && Pinned(world, v, state))
            {
                Release(world, v, state, "gave up");
                state.GaveUp = true;
                state.Fighting = false;
                return;
            }

            Plan(world, v, state, maps(v), group, Kin(v));
        }

        Drive(world, v, state, maps(v), Kin(v), dt);
        Announce(v, state);
        Trail(v, state);
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s driver is after a player's order (not the AI's own route) or a mod's: a mod having it
    /// (<see cref="VehicleClaim"/>), a goal or a staged one, steering by hand, one just given that waits, an air vehicle landing.
    /// </summary>
    internal static bool Ordered(Vehicle v) =>
        !Drives(v)
        && (v.Claim is not null || Driven(v) || v.PlayerMove is not null);

    /// <summary>
    /// Whether <paramref name="v"/>'s route leads anywhere, whoever gave it: a goal or a staged one, a steer, an air vehicle landing.
    /// </summary>
    static bool Driven(Vehicle v) =>
        v.Route.Goal is not null || v.Route.Final is not null || v.Route.Steering || v.Flight is { Landing: true } or { LandAsked: true };

    /// <summary>
    /// Looks round: the picture, the threat's time when there is a threat, a rider's own fight or a recent hurt, and the gunners' aim's time.
    /// </summary>
    void Sense(World world, Vehicle v, CombatState state, int reference)
    {
        bool armedWalker = v.Walk is not null && state.Mode == CombatMode.MechArmed;
        state.Picture.Sense(world, vehicles, v, reference, armedWalker ? WalkerWatch : 0);
        bool hurt = state.HurtTick != long.MinValue && world.Tick - state.HurtTick <= HurtSeconds / world.TickSeconds;
        if (state.Picture.Threats > 0 || state.Picture.Answered > 0 || hurt || armedWalker && state.Picture.Count + state.Picture.Watched + state.Picture.Others > 0)
            state.ThreatTick = world.Tick;
        if (state.Picture.Aiming > 0) state.AimTick = world.Tick;
    }

    /// <summary>
    /// Chooses the mode (unless forced) and plans the next manoeuvre.
    /// </summary>
    static void Plan(World world, Vehicle v, CombatState state, GroundMap? map, CombatGroup? group, CombatGroup? kin)
    {
        float inMode = (world.Tick - state.ModeTick) * world.TickSeconds;
        string? unarmed = v.Definition.Walker is null ? null : MechSight.Unarmed(world, v);
        state.Unarmed = unarmed is null ? 0 : state.Unarmed + LookTicks * world.TickSeconds;
        var (mode, why) = CombatSetting.Of(v).Forced is not CombatMode.None and var forced ? (forced, "forced")
            : CombatChoice.Choose(v, state.Mode, inMode, state.Unarmed, unarmed);
        if (mode != state.Mode) Switch(world, v, state, mode, why);

        var context = new TacticContext(world, v, state, state.Picture, map, group, kin);
        state.Plan = v.Flight is not null ? AirTactics.Plan(context) : GroundTactics.Plan(context);
        state.Intent = state.Plan?.Intent ?? CombatIntent.None;
        if (CombatTrace.On && v.Walk is not null && state.Plan is { } plan) CombatTrace.Look(world, v, plan);
    }

    /// <summary>
    /// Whether the AI leaves <paramref name="v"/> to the player now: for <see cref="YieldSeconds"/> after a driving order, and on while an order
    /// given in the fight still drives (its goal stands, the player steers, or an air vehicle lands); or to a mod, as long as that has it. An
    /// order given before the fight keeps the AI from taking the vehicle at all until it is done (<see cref="Decide"/>).
    /// </summary>
    static bool Yields(World world, Vehicle v, CombatState state)
    {
        bool recent = Recent(world, state);
        bool driving = state.PlayerDrives && v.Route.Tactic is null && (Driven(v) || v.Flight is { DirectLeft: > 0 });
        if (!recent && !driving) state.PlayerDrives = false;
        return v.Claim is not null || state.PlayerDrives && (recent || driving);
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s fights are watched: a vehicle the AI fights (<see cref="CombatChoice.Fights"/>), usable, on no carrier and in no
    /// train, with somebody aboard; an air vehicle only while it flies (not parked, taking off or falling: on the ground its riders fight as ever).
    /// </summary>
    static bool Watched(Vehicle v)
    {
        if (!CombatChoice.Fights(v) || v.Destroyed || v.Carrier is not null || v.InTrain || !VehicleRiders.Usable(v)) return false;
        if (v.Flight is { Phase: not (FlightPhase.Climb or FlightPhase.Cruise or FlightPhase.Hover or FlightPhase.Descend) }) return false;

        foreach (var rider in v.Riders)
            if (!rider.IsNone) return true;

        return false;
    }

    /// <summary>
    /// Whether <paramref name="v"/> is a walker falling, fallen or getting up.
    /// </summary>
    static bool Down(Vehicle v) => v.Walk is { } walk && (walk.Fallen || walk.Toppling || walk.Rise > 0);

    /// <summary>
    /// Whether the AI may drive <paramref name="v"/>: a watched one (<see cref="Watched"/>) with somebody at its controls, operable, able to move,
    /// fuelled, its steam up and neither at anchor nor plugged in (<see cref="Vehicle.Tied"/>: its gunners fight meanwhile).
    /// </summary>
    static bool Eligible(Vehicle v) => !v.Driver.IsNone && v.Definition.Operable && !v.Definition.Powerless && !v.Dry && v.Boiler is not { Ready: false }
        && !v.Tied;

    void Engage(World world, Vehicle v, CombatState state)
    {
        if (!state.HasHome) (state.Home, state.HasHome) = (v.Position, true);
        // It keeps its group through the fight: the convoy's columns and caps are over for it, its mates are not.
        state.Group = GroupOf(v);
        state.Begin();
        // Its convoy (or its wedge in the air) goes on without it.
        vehicles.Columns.Forget(v);
        vehicles.Wedges.Forget(v);
        v.Convoy = 0;
        if (CombatTrace.On)
            CombatTrace.State(world, v, "ai-on", string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{Why(state.Picture)} group={state.Group} mass={v.Mass:0} tip={MathF.Min(Stability.Tip(v.Definition), 99):0.00}"));
    }

    /// <summary>
    /// How far from its place a vehicle released after its fight is left where it stands (units).
    /// </summary>
    const float HomeSlack = 150;

    /// <summary>
    /// A ground vehicle released after its group's fight drives back to its place (<see cref="CombatState.Home"/>) and parks there, its riders
    /// aboard on the way (<see cref="VehicleExits.Committed"/>): left where the fight ended, its crew got out for their jobs there, 100-200 m
    /// from the others.
    /// </summary>
    static void Home(World world, VehicleSystem vehicles, Vehicle v, CombatState state)
    {
        if (!state.HasHome || v.Flight is not null || v.Definition.Medium != VehicleMedium.Ground || v.Driver.IsNone) return;

        var at = new Vector2(v.Position.X, v.Position.Z);
        if (Vector2.Distance(at, new Vector2(state.Home.X, state.Home.Z)) <= HomeSlack) return;

        // A place on a carrier's deck (or a way off one) is driven to as an order there is.
        if (VehicleDeckRoutes.Aboard(vehicles, v) || VehicleDeckRoutes.Onto(vehicles, v, state.Home)) VehicleDeckRoutes.Start(world, vehicles, v, state.Home);
        else v.Route.Set(state.Home);
        (v.Route.Placed, state.Homing) = (true, true);
        if (CombatTrace.On) CombatTrace.State(world, v, "ai-home", null);
    }

    static void Release(World world, Vehicle v, CombatState state, string why)
    {
        state.End();
        Let(v, state);
        if (CombatTrace.On) CombatTrace.State(world, v, "ai-off", why);
    }

    static void Switch(World world, Vehicle v, CombatState state, CombatMode mode, string why)
    {
        if (CombatTrace.On) CombatTrace.Mode(world, v, CombatSetting.Name(state.Mode), CombatSetting.Name(mode), why);
        state.Switch(world.Tick, mode);
    }

    static string Why(CombatPicture p) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"threats={p.Threats} besiegers={p.Besiegers} near={p.Near}");

    /// <summary>
    /// What shows of a vehicle's fight, only while it fights: a world without one keeps its hash.
    /// </summary>
    public static void Hash(ref StateHasher hasher, Vehicle v)
    {
        if (v.Combat is not { Fighting: true } state) return;

        hasher.Add(state.Engaged ? 1 : 0);
        hasher.Add((int)state.Mode);
        hasher.Add((int)state.Intent);
        hasher.Add(state.Anchor.X);
        hasher.Add(state.Anchor.Y);
        if (!state.Engaged) return;

        hasher.Add(state.Home.X);
        hasher.Add(state.Home.Z);
    }
}
