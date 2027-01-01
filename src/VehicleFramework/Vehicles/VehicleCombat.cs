using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The combat AI's state of one vehicle (<see cref="VehicleCombat"/>). Not saved: like a driver's route, it is found again after a load (the
/// picture at the next look, the mode chosen afresh); what shows of it (fighting, its mode and intent) is hashed while it fights.
/// </summary>
internal sealed class CombatState
{
    public readonly CombatPicture Picture = new();
    /// <summary>
    /// The console's setting (auto by default: the vehicle's stance decides, <see cref="CombatSetting.Of(Vehicle)"/>).
    /// </summary>
    public CombatSetting Setting = CombatSetting.Auto;
    /// <summary>
    /// Whether the AI has the vehicle (it is in a fight), the mode and the tick it was chosen, what it does now and why the mode was chosen.
    /// </summary>
    public bool Engaged;
    /// <summary>
    /// Whether the vehicle is in a fight, the AI driving it or not (it yielded to the player, nobody can drive): its riders stay aboard.
    /// </summary>
    public bool Fighting;
    public CombatMode Mode;
    public long ModeTick;
    public CombatIntent Intent;
    /// <summary>
    /// The tick a threat was last seen (a hostile whose fight is with the vehicle, or a blow on it), and the last attacker's blow on the vehicle.
    /// </summary>
    public long ThreatTick = long.MinValue, HurtTick = long.MinValue;
    /// <summary>
    /// The group it fights with (<see cref="CombatGroup"/>: its convoy as it went into the fight; 0 alone).
    /// </summary>
    public int Group;
    /// <summary>
    /// Whether its driver gave up among the hostiles (<see cref="VehicleCombat"/>'s pinned rule): the AI leaves it and its riders may get out to
    /// fight until the fight is over. Where it was last counted from and since when it got no farther with hostiles at its body.
    /// </summary>
    public bool GaveUp;
    public Vector2 PinAt;
    public long PinTick = long.MinValue;
    /// <summary>
    /// The tick a gunner last aimed at a hostile in sight: its riders' fight, which keeps them aboard but does not by itself make the AI drive.
    /// </summary>
    public long AimTick = long.MinValue;
    /// <summary>
    /// The tick of the player's last driving order (move or stop) and whether it was given in the fight (the AI leaves it to the player then).
    /// </summary>
    public long OrderTick = long.MinValue;
    public bool PlayerDrives;
    /// <summary>
    /// The plan being driven (null: none, the vehicle is left as it is).
    /// </summary>
    public CombatPlan? Plan;
    /// <summary>
    /// A mode's memory between looks: a point it holds to (a pass's far end, a leg's end), the tick it holds to it until, and the side it keeps
    /// to (1 right, -1 left).
    /// </summary>
    public Vector2 Hold;
    public long HoldUntil = long.MinValue;
    public float Side = 1;
    /// <summary>
    /// The ground an air mode keeps to: its group's anchor, else its own place, else where the vehicle was as the mode began
    /// (<see cref="AirTactics.Follow"/>).
    /// </summary>
    public Vector2 Anchor;
    /// <summary>
    /// Where the vehicle belongs (world): its own place of the player's last move order, else where it stood as the AI first took it (whether
    /// it has one). Its group's anchor is its members' mean (<see cref="CombatGroup.Anchor"/>): the soft leash pulls toward it
    /// (<see cref="GroundTactics.Leash"/>), and the fight over, it drives back there (<see cref="Homing"/>).
    /// </summary>
    public Vector3 Home;
    public bool HasHome;
    /// <summary>
    /// Whether its route is the drive back to <see cref="Home"/> after a calm release (the AI's, not the player's: a new threat takes it over).
    /// </summary>
    public bool Homing;
    /// <summary>
    /// Seconds it has been farther than <see cref="GroundTactics.LeashSoft"/> from its anchor, and whether it is on its way back after
    /// <see cref="GroundTactics.LeashSeconds"/> of that.
    /// </summary>
    public float Far;
    public bool Returning;
    /// <summary>
    /// Whether an avoiding vehicle is moving on from hostiles near it (<see cref="GroundAvoid"/>), not standing at its point.
    /// </summary>
    public bool Avoiding;
    /// <summary>
    /// An assault's phase (<see cref="GroundAssault"/>: drawing out, coming round, a pass, breaking out), the tick it began, whether its way out
    /// backs, and the seconds it has been slowed among the hostiles.
    /// </summary>
    public CombatIntent Phase;
    public long PhaseTick;
    public bool Reverse;
    public float Slow;
    /// <summary>
    /// Whether a walker is getting its balance back (<see cref="GroundTactics.Plan"/>).
    /// </summary>
    public bool Steadying;
    /// <summary>
    /// Why an assault's last look refused its lines (none on it, shut, a crowd at its end, too many on it, a mate on it, its end too far from
    /// its anchor): for the trace.
    /// </summary>
    public readonly int[] Refused = new int[6];
    /// <summary>
    /// A walker's footing (<see cref="WalkerGround"/>): the open spot it regains and until when that is kept, the middle of the open area its
    /// fight is laid in and whether it is on its way back there, and whether the route is the AI's near search (<see cref="CombatPlan.Seek"/>).
    /// </summary>
    public System.Numerics.Vector2? RegainTo, Arena;
    public long RegainUntil = long.MinValue;
    public bool Gathering, Seeking, ArenaAsked;
    /// <summary>
    /// For the trace: whether the ground under its feet was open at the last look, and how far it was open along its nose (units).
    /// </summary>
    public bool OnOpen = true;
    public float OpenAhead;
    /// <summary>
    /// The roughest ground on the line it holds to (<see cref="GroundFeel.Probe"/>; 1 open flat ground).
    /// </summary>
    public float Rough = 1;
    /// <summary>
    /// The open way and roughest ground the last speed was capped by (<see cref="GroundFeel.Safe"/>), for the trace.
    /// </summary>
    public float Free, Roughest;
    /// <summary>
    /// Getting unstuck (<see cref="GroundFeel"/>): seconds it has pushed without getting anywhere, the tick its backing out ends, the point it
    /// backs to, and the heading it got stuck going (radians) with the tick until that way is avoided.
    /// </summary>
    public float Stalled;
    public long UnstickUntil = long.MinValue;
    public Vector2 UnstickTo;
    public float BlockedHeading;
    public long BlockedUntil = long.MinValue;
    /// <summary>
    /// A wheeled vehicle's leg (<see cref="CombatPlan.Seek"/>): its point, and the last one dropped with the tick until it is not asked again.
    /// </summary>
    public Vector2 Leg, DroppedLeg;
    public long DroppedUntil = long.MinValue;
    /// <summary>
    /// The way a wheeled vehicle is about to drive (world x, z, from where it is), as far as it goes in
    /// <see cref="VehicleCombat.AnnounceSeconds"/>: along its leg's path, or straight at a pass's or a break-out's point; none while it stands
    /// (<see cref="VehicleCombat.Announce"/>). What its mates' headings and searches keep off.
    /// </summary>
    public readonly Vector2[] Ahead = new Vector2[VehicleCombat.AheadPoints];
    public int AheadCount;
    /// <summary>
    /// Where a wheeled vehicle drove lately going ahead (world x, z; a ring, newest at <see cref="TrailHead"/>, a point every
    /// <see cref="VehicleCombat.TrailGap"/>): ground known to be driveable, which a reverse smash backs over (<see cref="GroundAssault"/>).
    /// Cleared when it backs or turns in points, or the fight starts.
    /// </summary>
    public readonly Vector2[] Trail = new Vector2[VehicleCombat.TrailPoints];
    public int TrailCount, TrailHead;
    /// <summary>
    /// The tick its last reverse smash began.
    /// </summary>
    public long SmashTick = long.MinValue;
    /// <summary>
    /// A walker's seconds without a weapon it can fight with (<see cref="CombatChoice.UnarmedSeconds"/>), and what its last look saw
    /// (<see cref="MechSight.Look"/>).
    /// </summary>
    public float Unarmed;
    public MechSight.Seen Sight;
    /// <summary>
    /// An armed walker's pursuers' pace at its last look (units a second), for the trace; whether it is pursued and since when it has seen no
    /// pursuer (<see cref="MechFight"/>).
    /// </summary>
    public float Pace;
    public bool Pursued;
    /// <summary>
    /// An armed walker's pursuers' closing speed, smoothed (units a second; <see cref="MechFight.BackPace"/>), and the tick it was last measured.
    /// </summary>
    public float Closing;
    public long ClosingTick = long.MinValue;
    /// <summary>
    /// The side a walker turns to for a heading behind it (1: toward +x of its nose, -1 the other, 0: none held; <see cref="GroundTactics"/>).
    /// </summary>
    public int TurnSide;
    public long QuietTick;
}

/// <summary>
/// The combat AI of vehicles (serial, in the vehicles' step before the columns and the drivers): a vehicle whose riders a hostile fights, that
/// is besieged or struck by an attacker, is driven by it until no hostile has fought it for <see cref="CalmSeconds"/>, then stopped and handed
/// back (its goal cleared). It looks round (<see cref="CombatPicture"/>) every <see cref="LookTicks"/>, chooses a mode
/// (<see cref="CombatChoice"/>) and lets the mode plan where to go (<see cref="GroundTactics"/>, <see cref="AirTactics"/>); every tick it drives
/// the plan as the AI's steer (<see cref="VehicleRoute.Tactic"/>), watching for getting stuck (<see cref="GroundFeel"/>; an air vehicle's height
/// goes to its pilot, <see cref="FlightTactic"/>). While it has the vehicle its riders stay aboard (<see cref="Holds"/>). Only a vehicle with somebody at its controls, working, fuelled and able to move; the player's own driving
/// order and a mod's claim (<see cref="VehicleClaim"/>) win (<see cref="Yields"/>), and so does the vehicle's stance (<see cref="CombatStance"/>). Stock behaviour of a vehicle never in a fight is untouched.
/// </summary>
internal sealed class VehicleCombat(VehicleSystem vehicles)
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
    /// Whether <paramref name="v"/>'s stance keeps its riders in their seats in a fight, moving or not: told to keep out of it, nobody gets out
    /// to fight but by the player's order.
    /// </summary>
    public static bool Kept(Vehicle v) => v.CombatStance != CombatStance.Auto;

    /// <summary>
    /// The player gave <paramref name="v"/>'s driver a move or stop order.
    /// </summary>
    public void Ordered(World world, Vehicle v)
    {
        var state = v.Combat ??= new CombatState();
        state.OrderTick = world.Tick;
        state.PlayerDrives = state.Engaged;
        // A new order moves its place (read from its route while it drives, Step); given out of a fight, its group is the order's too.
        // The route is the order's from here on, no search of the AI's.
        (state.HasHome, state.Homing, state.Seeking) = (false, false, false);
        if (!state.Engaged) state.Group = 0;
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
    public static void Claimed(Vehicle v)
    {
        if (v.Combat is not { } state) return;

        (state.HasHome, state.Homing, state.Seeking) = (false, false, false);
        if (!state.Engaged) state.Group = 0;
    }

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
        foreach (var (v, look) in _watched) Step(world, v, look, maps);
    }

    readonly List<(Vehicle Vehicle, bool Look)> _watched = [];
    readonly Dictionary<int, CombatGroup> _groups = [];

    /// <summary>
    /// The group <paramref name="v"/> fights with (0: none): the one it took into the fight, else its convoy's (the vehicles one order sent),
    /// else the one it last fought with since the player's last order: a fight that died down and flared up again found it alone.
    /// </summary>
    static int GroupOf(Vehicle v) =>
        v.Combat is { Engaged: true } state ? state.Group : v.Convoy > 0 ? v.Convoy : v.Combat?.Group ?? 0;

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
    void Step(World world, Vehicle v, bool look, Func<Vehicle, GroundMap?> maps)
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
    /// The trail's spacing (units) and length in points (<see cref="CombatState.Trail"/>).
    /// </summary>
    public const float TrailGap = 20;
    public const int TrailPoints = 24;

    /// <summary>
    /// Keeps a wheeled vehicle's trail: a point each <see cref="TrailGap"/> it goes ahead; backing or turning in points starts it again.
    /// </summary>
    static void Trail(Vehicle v, CombatState state)
    {
        if (v.Walk is not null || v.Flight is not null) return;

        var at = new Vector2(v.Position.X, v.Position.Z);
        if (v.Speed < 0 || v.Route.Backing || v.Route.Reversing > 0 || v.Route.Swing > 0)
        {
            state.TrailCount = 0;
            return;
        }

        if (state.TrailCount > 0 && Vector2.Distance(state.Trail[state.TrailHead], at) < TrailGap) return;

        state.TrailHead = (state.TrailHead + 1) % TrailPoints;
        state.Trail[state.TrailHead] = at;
        state.TrailCount = Math.Min(state.TrailCount + 1, TrailPoints);
    }

    /// <summary>
    /// How far ahead a wheeled vehicle's way is announced to its mates (seconds at the speed it goes, its leg's at least), in how many points
    /// (the first where it is).
    /// </summary>
    public const float AnnounceSeconds = 3;
    public const int AheadPoints = 7;

    /// <summary>
    /// Announces the way <paramref name="v"/> is about to drive (<see cref="CombatState.Ahead"/>): two legs searched each round the other's
    /// body as it stood met where both went next, a kite and a draw-out converging on its group, a draw-out turning out of a pass.
    /// </summary>
    internal static void Announce(Vehicle v, CombatState state)
    {
        state.AheadCount = 0;
        if (v.Walk is not null || v.Flight is not null || !state.Engaged || state.Plan is not { Speed: > 0 } plan) return;

        var route = v.Route;
        var at = new Vector2(v.Position.X, v.Position.Z);
        float reach = MathF.Max(MathF.Abs(v.Speed), MathF.Min(plan.Speed, v.Definition.TopSpeed)) * AnnounceSeconds;
        Vector2? line = route.Tactic is not null && route.Goal is { } goal && new Vector2(goal.X, goal.Z) - at is var to && to.LengthSquared() > 1
            ? Vector2.Normalize(to) * MathF.Min(reach, to.Length()) : null;
        if (line is null && (route.Tactic is not null || route.Path.Count == 0 || route.Next >= route.Path.Count)) return;

        for (int k = 0; k < AheadPoints; k++)
        {
            float d = reach * k / (AheadPoints - 1);
            state.Ahead[k] = line is { } l ? at + l * (k / (float)(AheadPoints - 1)) : VehicleDriver.Aim(route.Path, route.Next, at, d);
        }

        state.AheadCount = AheadPoints;
    }

    /// <summary>
    /// Whether <paramref name="a"/> goes first of two mates in a fight, by fixed rules: one that assaults (an armed walker counts) before one that does not, then the
    /// heavier as built, then the lower id. The other keeps its searches off the first's announced way and gives way to it.
    /// </summary>
    public static bool Outranks(Vehicle a, Vehicle b)
    {
        bool sa = a.Combat is { Mode: CombatMode.GroundAssault or CombatMode.MechArmed }, sb = b.Combat is { Mode: CombatMode.GroundAssault or CombatMode.MechArmed };
        if (sa != sb) return sa;
        if (a.Definition.Mass != b.Definition.Mass) return a.Definition.Mass > b.Definition.Mass;

        return a.Id.Value < b.Id.Value;
    }

    /// <summary>
    /// What one announced way of a mate costs a search of <paramref name="v"/> (times its ground; <see cref="GroundPaths.Block.Cost"/>), and the
    /// room kept from it past both half widths (units).
    /// </summary>
    const float AnnouncedCost = 8, AnnouncedRoom = 30;

    /// <summary>
    /// The ways its group's mates that go first (<see cref="Outranks"/>) are about to drive, as dear patches for the near search of
    /// <paramref name="v"/>'s leg; not round its own body, which it must be able to leave.
    /// </summary>
    internal static void Announced(Vehicle v, IReadOnlyList<Vehicle> vehicles, List<GroundPaths.Block> blocks)
    {
        if (v.Combat is not { Engaged: true, Seeking: true }) return;

        var at = new Vector2(v.Position.X, v.Position.Z);
        foreach (var o in vehicles)
        {
            if (o == v || o.Combat is not { Engaged: true, AheadCount: > 1 } mate || !Together(v, o) || !Outranks(o, v)) continue;

            float radius = o.Definition.HalfWidth + v.Definition.HalfWidth + AnnouncedRoom, keep = v.Definition.Radius + o.Definition.Radius;
            for (int k = 1; k < mate.AheadCount; k++)
            {
                var a = mate.Ahead[k - 1];
                var b = mate.Ahead[k];
                int n = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / radius));
                for (int i = k == 1 ? 0 : 1; i <= n; i++)
                {
                    var p = Vector2.Lerp(a, b, i / (float)n);
                    if (Vector2.Distance(p, at) > keep) blocks.Add(new GroundPaths.Block(p, radius, AnnouncedCost));
                }
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s driver is after a player's order (not the AI's own route) or a mod's: a mod having it
    /// (<see cref="VehicleClaim"/>), a goal or a staged one, steering by hand, one just given that waits, an air vehicle landing.
    /// </summary>
    internal static bool Ordered(Vehicle v) =>
        !Drives(v)
        && (v.Claim is not null || v.Route.Goal is not null || v.Route.Final is not null || v.Route.Steering || v.PlayerMove is not null
            || v.Flight is { Landing: true } or { LandAsked: true });

    /// <summary>
    /// How long a ground vehicle the AI drives may get no farther than <see cref="PinnedMove"/> (units, or its length) with hostiles at its body
    /// before its driver gives up (seconds): its own ways out (unsticking, breaking out) come first and take a few seconds each.
    /// </summary>
    const float PinnedSeconds = 15, PinnedMove = 50;

    /// <summary>
    /// Whether the driver of <paramref name="v"/> gives up: pinned among hostiles, it got nowhere for <see cref="PinnedSeconds"/> however it
    /// tried. A walker minds its own footing (<see cref="WalkerGround"/>), an air vehicle is never pinned.
    /// </summary>
    static bool Pinned(World world, Vehicle v, CombatState state)
    {
        var at = new Vector2(v.Position.X, v.Position.Z);
        bool pressed = v.Definition.Medium == VehicleMedium.Ground && v.Walk is null && state.Picture.Nearest < GroundAssault.CloseGap;
        if (!pressed || state.PinTick == long.MinValue || Vector2.Distance(at, state.PinAt) > MathF.Max(PinnedMove, v.Definition.Size.Z))
        {
            (state.PinAt, state.PinTick) = (at, pressed ? world.Tick : long.MinValue);
            return false;
        }

        if ((world.Tick - state.PinTick) * world.TickSeconds < PinnedSeconds) return false;

        if (CombatTrace.On) CombatTrace.State(world, v, "give-up", $"pinned near={state.Picture.Near}");
        return true;
    }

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
    /// The plan driven this tick: getting unstuck first when it stopped against something (<see cref="GroundFeel.Watch"/>).
    /// </summary>
    static void Drive(World world, Vehicle v, CombatState state, GroundMap? map, CombatGroup? kin, float dt)
    {
        if (state.Plan is not { } plan)
        {
            Let(v, state);
            return;
        }

        // An air vehicle's pilot flies the point at the plan's height (FlightPilot): no ground to get stuck on.
        if (v.Flight is { } flight)
        {
            flight.Tactic = new FlightTactic(plan.Height);
            v.Route.Steer(new Vector3(plan.Point.X, plan.Height, plan.Point.Y), new TacticalSteer(plan.Speed, false));
            return;
        }

        if (plan.Seek)
        {
            if (v.Walk is null && Dropped(world, v, state, plan, map, kin, dt)) return;

            var target = new Vector3(plan.Point.X, v.Position.Y, plan.Point.Y);
            if (!state.Seeking || v.Route.Chase is null) v.Route.Set(null);
            v.Route.Seek(target, v.Walk is null ? LegMove : WalkerGround.SeekMove);
            state.Seeking = true;
            if (v.Walk is null)
            {
                (v.Route.Pace, state.Leg) = (plan.Speed, plan.Point);
                (v.Route.Roughness, v.Route.RoughFloor) = GroundFeel.Fight(state.Picture.Nearest < GroundTactics.PressedGap);
            }

            return;
        }

        // A walker's plans are already kept on open ground (WalkerGround): backing out blind would undo that.
        if (v.Walk is null && GroundFeel.Watch(world, v, state, plan, map, dt) is { } unstick) plan = unstick;
        state.Seeking = false;
        var point = new Vector3(plan.Point.X, v.Position.Y, plan.Point.Y);
        v.Route.Steer(point, new TacticalSteer(plan.Speed, plan.Reverse));
    }

    /// <summary>
    /// How far a wheeled vehicle's leg point moves before its near search is asked again for it (units); it is asked again every
    /// <see cref="VehiclePaths"/> replan anyway.
    /// </summary>
    const float LegMove = 60;
    /// <summary>
    /// How long a wheeled vehicle stands after its leg was dropped before it asks the same leg again (seconds): the next look chooses another
    /// way, its heading avoided (<see cref="GroundFeel.Blocked"/>).
    /// </summary>
    const float DroppedSeconds = 1;

    /// <summary>
    /// Whether a wheeled vehicle's leg was dropped (its near searches found no way, or it got nowhere on it): the leg's heading is avoided
    /// as a stuck one is, and it stands until the next look gives another leg; pressed by hostiles it goes on straight ahead meanwhile where
    /// its line is open (<see cref="GroundTactics.Onward"/>): standing among them, a light vehicle was struck and pinned.
    /// </summary>
    static bool Dropped(World world, Vehicle v, CombatState state, CombatPlan plan, GroundMap? map, CombatGroup? kin, float dt)
    {
        if (state.Seeking && v.Route.Chase is null)
        {
            var at = new Vector2(v.Position.X, v.Position.Z);
            (state.BlockedHeading, state.BlockedUntil) = (MathF.Atan2(state.Leg.X - at.X, state.Leg.Y - at.Y), world.Tick + (long)(GroundFeel.BlockedSeconds / dt));
            (state.Seeking, state.DroppedLeg, state.DroppedUntil) = (false, state.Leg, world.Tick + (long)(DroppedSeconds / dt));
            if (CombatTrace.On) CombatTrace.State(world, v, "ai-drop", $"leg {state.Leg.X:0} {state.Leg.Y:0}");
        }

        if (world.Tick >= state.DroppedUntil || Vector2.Distance(plan.Point, state.DroppedLeg) > LegMove) return false;

        if (state.Picture.Nearest < GroundTactics.PressedGap && GroundTactics.Onward(new TacticContext(world, v, state, state.Picture, map, null, kin)) is { } onward)
        {
            state.Seeking = false;
            v.Route.Steer(new Vector3(onward.Point.X, v.Position.Y, onward.Point.Y), new TacticalSteer(onward.Speed, false));
            return true;
        }

        Let(v, state);
        return true;
    }

    /// <summary>
    /// Drops the AI's route (its steer or its near search's) from <paramref name="v"/>; a route the player or a mod gave is left.
    /// </summary>
    static void Let(Vehicle v, CombatState state)
    {
        if (v.Claim is null && (v.Route.Tactic is not null || state.Seeking && v.Route.Chase is not null)) v.Route.Set(null);
        state.Seeking = false;
    }

    /// <summary>
    /// Whether the AI leaves <paramref name="v"/> to the player now: for <see cref="YieldSeconds"/> after a driving order, and on while an order
    /// given in the fight still drives (its goal stands, the player steers, or an air vehicle lands); or to a mod, as long as that has it. An
    /// order given before the fight keeps the AI from taking the vehicle at all until it is done (<c>Step</c>).
    /// </summary>
    static bool Yields(World world, Vehicle v, CombatState state)
    {
        bool recent = Recent(world, state);
        bool driving = state.PlayerDrives && v.Route.Tactic is null
            && (v.Route.Goal is not null || v.Route.Final is not null || v.Route.Steering || v.Flight is { Landing: true } or { LandAsked: true } or { DirectLeft: > 0 });
        if (!recent && !driving) state.PlayerDrives = false;
        return v.Claim is not null || state.PlayerDrives && (recent || driving);
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s fights are watched: a vehicle the AI fights (<see cref="CombatChoice.Fights"/>), usable, on no carrier,
    /// with somebody aboard; an air vehicle only while it flies (not parked, taking off or falling: on the ground its riders fight as ever).
    /// </summary>
    static bool Watched(Vehicle v)
    {
        if (!CombatChoice.Fights(v) || v.Destroyed || v.Carrier is not null || !VehicleRiders.Usable(v)) return false;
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

    /// <summary>
    /// Whose enemies are the vehicle's: its driver's, else the first rider's who acts.
    /// </summary>
    static int Reference(World world, Vehicle v)
    {
        if (world.Characters.TryResolveNext(v.Driver, out int slot)) return slot;

        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Passive[s] && world.Characters.TryResolveNext(v.Riders[s], out slot)) return slot;

        return -1;
    }

    /// <summary>
    /// The furthest the stations worked from <paramref name="seat"/> reach now (0: none).
    /// </summary>
    static float Reach(Vehicle v, int seat)
    {
        float most = 0;
        for (int i = 0; i < v.Stations.Length; i++)
            if (VehicleWeapons.Works(v, i) && VehicleWeapons.Seat(v, i) == seat) most = MathF.Max(most, v.Stations[i].Range);

        return most;
    }

    /// <summary>
    /// With nobody able at the controls in a fight, an able rider takes them: the driver's seat swaps riders with it (one down there goes to its
    /// seat), or it moves there when the seat is empty. One who mans no turret is taken first, else the gunner whose turret reaches least; the
    /// lowest seat on a tie. Not for a walking driver's seat (a team's puller). Whether one took over.
    /// </summary>
    static bool TakeOver(World world, Vehicle v)
    {
        int seat = v.Definition.DriverSeat;
        if (seat < 0 || v.Definition.Seats[seat].Walks || !v.Driver.IsNone) return false;

        var table = world.Characters;
        int best = -1;
        float bestCost = float.MaxValue;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (s == seat || v.Riders[s].IsNone || v.Passive[s] || v.Definition.Seats[s].Walks || !table.TryResolveNext(v.Riders[s], out int slot)
                || table.Cold(slot) is not { } cold || !VehicleRiders.Takes(v, seat, cold))
            {
                continue;
            }

            // A gunner costs what its turret reaches.
            float cost = !v.Mans(s) ? 0 : MathF.Max(1, Reach(v, s));
            if (cost < bestCost) (best, bestCost) = (s, cost);
        }

        if (best < 0) return false;
        if (!v.Riders[seat].IsNone && table.TryResolveNext(v.Riders[seat], out int there) && table.Cold(there) is { } down && !VehicleRiders.Takes(v, best, down))
            return false;

        if (CombatTrace.On) CombatTrace.State(world, v, "ai-takeover", $"seat {best}");
        if (v.Riders[seat].IsNone && table.TryResolveNext(v.Riders[best], out int taker)) VehicleRiders.Switch(world, v, seat, taker);
        else VehicleRiders.Exchange(world, v, seat, best);
        return true;
    }

    void Engage(World world, Vehicle v, CombatState state)
    {
        if (!state.HasHome) (state.Home, state.HasHome) = (v.Position, true);
        (state.Far, state.Returning, state.Homing, state.Avoiding) = (0, false, false, false);
        // It keeps its group through the fight: the convoy's columns and caps are over for it, its mates are not.
        state.Group = GroupOf(v);
        state.Engaged = true;
        (state.Mode, state.Intent, state.Plan, state.PlayerDrives) = (CombatMode.None, CombatIntent.None, null, false);
        (state.HoldUntil, state.UnstickUntil, state.BlockedUntil, state.Stalled) = (long.MinValue, long.MinValue, long.MinValue, 0);
        (state.Arena, state.ArenaAsked, state.Gathering, state.RegainTo, state.RegainUntil) = (null, false, false, null, long.MinValue);
        (state.TrailCount, state.SmashTick, state.Unarmed, state.Pursued, state.ClosingTick) = (0, long.MinValue, 0, false, long.MinValue);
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
        (state.Engaged, state.AheadCount) = (false, 0);
        (state.Mode, state.Intent, state.Plan, state.PlayerDrives) = (CombatMode.None, CombatIntent.None, null, false);
        Let(v, state);
        if (CombatTrace.On) CombatTrace.State(world, v, "ai-off", why);
    }

    static void Switch(World world, Vehicle v, CombatState state, CombatMode mode, string why)
    {
        if (CombatTrace.On) CombatTrace.Mode(world, v, CombatSetting.Name(state.Mode), CombatSetting.Name(mode), why);
        (state.Mode, state.ModeTick, state.HoldUntil, state.Phase, state.Slow) = (mode, world.Tick, long.MinValue, CombatIntent.None, 0);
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
