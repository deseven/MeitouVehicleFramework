using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The combat AI's state of one vehicle (<see cref="VehicleCombat"/>). Not saved: like a driver's route, it is found again after a load (the
/// picture at the next look, the mode chosen afresh); what shows of it (fighting, its mode and intent) is hashed while it fights. It lies here
/// by how long it lasts, and each part is let go in one place: a fight's memory as the AI takes the vehicle (<see cref="Begin"/>), a mode's as
/// another is chosen (<see cref="Switch"/>), a phase's as the next begins (<see cref="Enter"/>).
/// </summary>
internal sealed class CombatState
{
    #region Over its fights

    /// <summary>
    /// What its last look saw of the hostiles round it.
    /// </summary>
    public readonly CombatPicture Picture = new();
    /// <summary>
    /// The console's setting (auto by default: the vehicle's stance decides, <see cref="CombatSetting.Of(Vehicle)"/>).
    /// </summary>
    public CombatSetting Setting = CombatSetting.Auto;
    /// <summary>
    /// Whether the AI has the vehicle (it is in a fight).
    /// </summary>
    public bool Engaged;
    /// <summary>
    /// Whether the vehicle is in a fight, the AI driving it or not (it yielded to the player, nobody can drive): its riders stay aboard.
    /// </summary>
    public bool Fighting;
    /// <summary>
    /// The tick a threat was last seen (a hostile whose fight is with the vehicle, or a blow on it), and the last attacker's blow on the vehicle.
    /// </summary>
    public long ThreatTick = long.MinValue, HurtTick = long.MinValue;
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
    /// The group it fights with (<see cref="CombatGroup"/>: its convoy as it went into the fight; 0 alone).
    /// </summary>
    public int Group;
    /// <summary>
    /// Whether its driver gave up among the hostiles (<see cref="VehicleCombat"/>'s pinned rule): the AI leaves it and its riders may get out to
    /// fight until the fight is over.
    /// </summary>
    public bool GaveUp;
    /// <summary>
    /// Where the vehicle belongs (world): its own place of the player's last move order, else where it stood as the AI first took it (whether
    /// it has one). Its group's anchor is its members' mean (<see cref="CombatGroup.Anchor"/>): the soft leash pulls toward it
    /// (<see cref="CombatLeash.Pull"/>), and the fight over, it drives back there (<see cref="Homing"/>).
    /// </summary>
    public Vector3 Home;
    public bool HasHome;
    /// <summary>
    /// Whether its route is the drive back to <see cref="Home"/> after a calm release (the AI's, not the player's: a new threat takes it over).
    /// </summary>
    public bool Homing;

    #endregion

    #region A fight's memory

    public CombatMode Mode;
    /// <summary>
    /// The tick its mode was chosen.
    /// </summary>
    public long ModeTick;
    /// <summary>
    /// What it does now, for the trace and the hash.
    /// </summary>
    public CombatIntent Intent;
    /// <summary>
    /// The plan being driven (null: none, the vehicle is left as it is).
    /// </summary>
    public CombatPlan? Plan;
    /// <summary>
    /// Where it was last counted from and since when it got no farther with hostiles at its body (<see cref="GaveUp"/>).
    /// </summary>
    public Vector2 PinAt;
    public long PinTick = long.MinValue;
    /// <summary>
    /// Seconds it has been farther than <see cref="CombatLeash.Soft"/> from its anchor, and whether it is on its way back after
    /// <see cref="CombatLeash.Seconds"/> of that.
    /// </summary>
    public float Far;
    public bool Returning;
    /// <summary>
    /// Whether an avoiding vehicle is moving on from hostiles near it (<see cref="GroundAvoid"/>), not standing at its point.
    /// </summary>
    public bool Avoiding;
    /// <summary>
    /// The ground an air mode keeps to: its group's anchor, else its own place, else where the vehicle was as the mode began
    /// (<see cref="AirTactics.Follow"/>).
    /// </summary>
    public Vector2 Anchor;
    /// <summary>
    /// The side it goes round its enemies on (1 right, -1 left).
    /// </summary>
    public float Side = 1;
    /// <summary>
    /// Getting unstuck (<see cref="GroundFeel"/>): seconds it has pushed without getting anywhere, the tick its backing out ends, the point it
    /// backs to, and the heading it got stuck going (radians) with the tick until that way is avoided.
    /// </summary>
    public float Stalled;
    public long UnstickUntil = long.MinValue;
    public Vector2 UnstickTo;
    public float BlockedHeading;
    public long BlockedUntil = long.MinValue;

    #region On wheels

    /// <summary>
    /// Whether the route is the AI's near search (<see cref="CombatPlan.Seek"/>), not its steer.
    /// </summary>
    public bool Seeking;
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

    #endregion

    #region On legs

    /// <summary>
    /// A walker's footing (<see cref="WalkerGround"/>): the open spot it regains and until when that is kept.
    /// </summary>
    public Vector2? RegainTo;
    public long RegainUntil = long.MinValue;
    /// <summary>
    /// The middle of the open area its fight is laid in (<see cref="CombatArena"/>; null: none), whether it was looked for, and whether it is on
    /// its way back there.
    /// </summary>
    public Vector2? Arena;
    public bool ArenaAsked, Gathering;
    /// <summary>
    /// Whether a walker is getting its balance back (<see cref="WalkerPlan.Steady"/>).
    /// </summary>
    public bool Steadying;
    /// <summary>
    /// The side a walker turns to for a heading behind it (1: toward +x of its nose, -1 the other, 0: none held; <see cref="WalkerPlan.Turn"/>).
    /// </summary>
    public int TurnSide;
    /// <summary>
    /// A walker's seconds without a weapon it can fight with (<see cref="CombatChoice.UnarmedSeconds"/>).
    /// </summary>
    public float Unarmed;
    /// <summary>
    /// Whether an armed walker is pursued, and the tick it last saw a pursuer (<see cref="MechFight"/>).
    /// </summary>
    public bool Pursued;
    public long QuietTick;
    /// <summary>
    /// An armed walker's pursuers' closing speed, smoothed (units a second; <see cref="MechFight.BackPace"/>), and the tick it was last measured.
    /// </summary>
    public float Closing;
    public long ClosingTick = long.MinValue;

    #endregion

    #endregion

    #region A mode's memory

    /// <summary>
    /// What a mode holds to between looks (a heading, <see cref="TacticContext.Hold"/>; a pass's or a break-out's end; an air mode's circle's
    /// middle), and the tick it holds to it until (<see cref="long.MinValue"/>: nothing is held, so that what <see cref="Hold"/> was is never read).
    /// </summary>
    public Vector2 Hold;
    public long HoldUntil = long.MinValue;
    /// <summary>
    /// A mode's phase (<see cref="GroundAssault"/>: drawing out, coming round, a pass, breaking out; <see cref="MechFight"/>'s), the tick it
    /// began, whether an assault's way out backs, and the seconds an assault has been slowed among the hostiles.
    /// </summary>
    public CombatIntent Phase;
    public long PhaseTick;
    public bool Reverse;
    public float Slow;
    /// <summary>
    /// The roughest ground on the line it holds to (<see cref="GroundFeel.Probe"/>; 1 open flat ground).
    /// </summary>
    public float Rough = 1;

    #endregion

    /// <summary>
    /// What its looks found, for the trace alone.
    /// </summary>
    public readonly CombatNotes Notes = new();

    /// <summary>
    /// Whether its mode takes the fight to the hostiles: its mates keep out of its way and draw their pursuers onto it.
    /// </summary>
    public bool Assaults => Mode is CombatMode.GroundAssault or CombatMode.MechArmed;

    /// <summary>
    /// The AI takes the vehicle into a fight: nothing of the last one's manoeuvres is known any more, and no mode is chosen yet
    /// (<see cref="Switch"/> does for a mode's memory).
    /// </summary>
    public void Begin()
    {
        (Engaged, Homing) = (true, false);
        (Mode, Intent, Plan, PlayerDrives) = (CombatMode.None, CombatIntent.None, null, false);
        (Far, Returning, Avoiding) = (0, false, false);
        (HoldUntil, UnstickUntil, BlockedUntil, Stalled, PinTick) = (long.MinValue, long.MinValue, long.MinValue, 0, long.MinValue);
        (TrailCount, SmashTick) = (0, long.MinValue);
        (Arena, ArenaAsked, Gathering, RegainTo, RegainUntil) = (null, false, false, null, long.MinValue);
        (Unarmed, Pursued, ClosingTick) = (0, false, long.MinValue);
    }

    /// <summary>
    /// The AI lets go of the vehicle.
    /// </summary>
    public void End()
    {
        (Engaged, AheadCount) = (false, 0);
        (Mode, Intent, Plan, PlayerDrives) = (CombatMode.None, CombatIntent.None, null, false);
    }

    /// <summary>
    /// Another mode from <paramref name="tick"/> on, with nothing held and in no phase.
    /// </summary>
    public void Switch(long tick, CombatMode mode)
    {
        (Mode, ModeTick, Slow) = (mode, tick, 0);
        Afresh();
    }

    /// <summary>
    /// Its mode starts again: in no phase, with nothing held.
    /// </summary>
    public void Afresh() => (Phase, HoldUntil) = (CombatIntent.None, long.MinValue);

    /// <summary>
    /// The mode goes into <paramref name="phase"/>, which holds nothing of the last one's; false: it is in it already.
    /// </summary>
    public bool Enter(long tick, CombatIntent phase)
    {
        if (Phase == phase) return false;

        (Phase, PhaseTick, HoldUntil) = (phase, tick, long.MinValue);
        return true;
    }

    /// <summary>
    /// Its driver is somebody else's from here on, the player's or a mod's: the route is theirs and no search or drive home of the AI's, and its
    /// place is where that leads. Out of a fight, the group it last fought with is over too.
    /// </summary>
    public void Leave()
    {
        (HasHome, Homing, Seeking) = (false, false, false);
        if (!Engaged) Group = 0;
    }
}

/// <summary>
/// What a vehicle's looks found on their way to a plan, read by the trace alone (<see cref="CombatSamples"/>). It is found with the trace off too:
/// looking at ground works out blocks of the vehicle's map, and a log must not change what the next look sees.
/// </summary>
internal sealed class CombatNotes
{
    /// <summary>
    /// How many of an assault's lines its last look refused, by why.
    /// </summary>
    public readonly int[] Refused = new int[(int)GroundAssault.Refusal.Count];
    /// <summary>
    /// What a walker's last look saw (<see cref="MechSight.Look"/>).
    /// </summary>
    public MechSight.Seen Sight;
    /// <summary>
    /// Whether the ground under a walker's feet was open at the last look, and how far it was open along its nose (units).
    /// </summary>
    public bool OnOpen = true;
    public float OpenAhead;
    /// <summary>
    /// The open way and roughest ground the last speed was capped by (<see cref="GroundFeel.Safe"/>).
    /// </summary>
    public float Free, Roughest;
    /// <summary>
    /// An armed walker's pursuers' pace at its last look (units a second).
    /// </summary>
    public float Pace;
}
