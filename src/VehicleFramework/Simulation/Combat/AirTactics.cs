using System.Numerics;
using Meitou.Simulation.Combat;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What the combat AI asks of a pilot besides its point and speed (<see cref="VehicleRoute.Tactic"/>): the height its skids keep over the
/// ground (units). Set with the steer every tick while the AI flies it (<see cref="FlightPilot"/>'s tactical flight); not saved, as the steer.
/// </summary>
internal readonly record struct FlightTactic(float Height);

/// <summary>
/// The air vehicle's combat mode (<see cref="CombatChoice"/>): one that can attack assaults while armoured and over
/// <see cref="CombatChoice.AssaultHealth"/> of its health (held to <see cref="CombatChoice.AssaultHold"/>), keeps its range under that, and
/// keeps out of reach (<see cref="CombatMode.AirAvoid"/>) once its health comes within <see cref="LeaveMargin"/> of its break: broken in the
/// air it loses power and comes down among its enemies, which loses the crew, so it stops fighting before that. One that cannot attack avoids
/// them too. It never leaves its group: pulling out is the player's order.
/// </summary>
internal static class AirChoice
{
    /// <summary>
    /// How far over the share of health it breaks under (<see cref="VehicleDefinition.BrokenAt"/>) it leaves the fight (a share of its health).
    /// </summary>
    public const float LeaveMargin = 0.05f;

    public static (CombatMode Mode, string Why) Choose(Vehicle v, CombatMode current)
    {
        if (!CombatChoice.CanAttack(v)) return (CombatMode.AirAvoid, "no turret worked");

        float health = CombatChoice.Health(v), breaks = 1 - v.Definition.BrokenAt;
        if (health <= breaks + LeaveMargin) return (CombatMode.AirAvoid, "health near its break");

        bool armoured = v.Definition.Armoured;
        float line = current == CombatMode.AirAssault ? CombatChoice.AssaultHold : CombatChoice.AssaultHealth;
        if (armoured && health > line) return (CombatMode.AirAssault, "armoured and healthy");

        return (CombatMode.AirRange, !armoured ? "no armour" : "health low");
    }
}

/// <summary>
/// The air modes' planners (<see cref="CombatMode.AirAssault"/>, <see cref="CombatMode.AirRange"/>, <see cref="CombatMode.AirAvoid"/>) and
/// what they share: the orbit (<see cref="Orbit"/>, round a point with the side its worked guns face toward the middle) and the reach of the
/// hostiles that shoot (<see cref="Danger"/>: a crossbow's or a manned turret's bolt by its height factor). Melee can't reach a vehicle in
/// the air: only what shoots hurts it, so the modes go by that. Every plan moves: a vehicle hanging still over a crossbow is its easiest mark.
/// A plan's height is over the ground (<see cref="FlightTactic"/>); figures of speed and room come from the definition (its top speed, lean,
/// turn rate and sweep), so a helicopter and an airship each fly them as they can.
/// </summary>
internal static class AirTactics
{
    public static CombatPlan? Plan(in TacticContext c) => c.State.Mode switch
    {
        CombatMode.AirAssault => AirAssault.Plan(c),
        CombatMode.AirRange => AirRange.Plan(c),
        CombatMode.AirAvoid => AirAvoid.Plan(c),
        _ => null,
    };

    /// <summary>
    /// How far ahead of the vehicle the steered point lies (units: the pilot brakes for a point nearer than its stopping way).
    /// </summary>
    const float PointAhead = 600;
    /// <summary>
    /// The orbit: the share of its lean (or of its turn rate, for an airship) the turn round it takes at most, how hard it closes onto the circle
    /// (per share of the radius off it) and the most it turns in toward it (as a share of the tangent; out, at most <see cref="MostOut"/>), and how
    /// far ahead on the circle (seconds of its speed, at least <see cref="LeastLead"/> units) a shy orbit looks for danger.
    /// </summary>
    const float TurnShare = 0.6f, RadialGain = 1.5f, MostIn = 4, MostOut = 1, LeadSeconds = 3, LeastLead = 100;
    /// <summary>
    /// The seconds a shy orbit keeps its way round after turning back, and how much farther out (a share of the radius each step, at most
    /// <see cref="PushSteps"/> steps) it goes when both ways round lead into danger.
    /// </summary>
    const float ReverseSeconds = 4, PushShare = 0.25f;
    const int PushSteps = 6;
    /// <summary>
    /// The room kept past a bolt's reach (units), and the height a shooter's bolt leaves from over its feet (units).
    /// </summary>
    const float DangerMargin = 60, ShooterBarrel = 15;
    /// <summary>
    /// How far ahead a plan looks for what stands taller than it flies (units).
    /// </summary>
    const float TallLook = 400;
    /// <summary>
    /// How fast the middle of an orbit follows the hostiles (units per second).
    /// </summary>
    public const float CentreSpeed = 50;
    /// <summary>
    /// The soft leash of the middle it circles (units from its anchor, <see cref="TacticContext.Anchor"/>: its group's, else its order's place):
    /// free within <see cref="LeashSoft"/>, past it drawn back, never past <see cref="LeashFirm"/>. A 30 m tether to an order's place 15 m
    /// from a gate held the orbit over the wall all fight.
    /// </summary>
    public const float LeashSoft = 1000, LeashFirm = 1500;
    /// <summary>
    /// What stands raised (a wall, a roof: units over the ground) and how far its circle keeps off it (units past its radius): its middle stops
    /// short of it on its way out from the anchor and is pushed off it, <see cref="ClearStep"/> at a time, at most <see cref="ClearSteps"/>
    /// times. Circling over a wall it climbed over it and back down every turn, level with the crossbowmen on the wall walk.
    /// </summary>
    const float Raised = 60, StandOff = 100, ClearStep = 100;
    const int ClearSteps = 8, ClearRays = 12;
    /// <summary>
    /// The most hostiles that shoot that are kept in mind.
    /// </summary>
    const int MostShooters = 32;

    [ThreadStatic] static Shooter[]? t_shooters;

    /// <summary>
    /// A hostile that shoots: where its bolt leaves from (world) and its weapon's range (units, before the height factor).
    /// </summary>
    readonly record struct Shooter(Vector3 From, float Range);

    /// <summary>
    /// The hostiles of the picture that shoot (a crossbow in hand, or manning a turret), into a scratch buffer of this thread.
    /// </summary>
    static ReadOnlySpan<Shooter> Shooters(in TacticContext c)
    {
        var buffer = t_shooters ??= new Shooter[MostShooters];
        var table = c.World.Characters;
        var combat = c.World.SystemOf<CombatSystem>();
        int n = 0;
        for (int i = 0; i < c.Picture.Count && n < buffer.Length; i++)
        {
            ref readonly var h = ref c.Picture.Hostiles[i];
            if (!h.Ranged || table.Cold(h.Slot) is not { } cold) continue;

            var at = table.Next[h.Slot].Position;
            if (cold.Gunning is { } key && combat?.TurretOf(key) is { } turret && combat.TurretGuns?.Get(turret.BuildingId) is { } gun)
                buffer[n++] = new Shooter(turret.Position, gun.Gun.Range);
            else if (cold.Fighter?.Crossbow is { } crossbow)
                buffer[n++] = new Shooter(at + new Vector3(0, ShooterBarrel, 0), crossbow.Stats.Range);
        }

        return buffer.AsSpan(0, n);
    }

    /// <summary>
    /// How many of <paramref name="shooters"/> reach (world x, z) <paramref name="p"/> at <paramref name="height"/> over the ground there: their
    /// bolt's range by its height factor (a bolt shot upward falls short), and <see cref="DangerMargin"/>.
    /// </summary>
    static int Danger(World world, ReadOnlySpan<Shooter> shooters, Vector2 p, float height)
    {
        float y = Ground(world, p) + height;
        int n = 0;
        foreach (var s in shooters)
        {
            float reach = s.Range * RangedFormulas.HeightFactor(s.From.Y, y) + DangerMargin;
            if (Vector3.DistanceSquared(s.From, new Vector3(p.X, y, p.Y)) < reach * reach) n++;
        }

        return n;
    }

    /// <summary>
    /// Whether something stands on the way from <paramref name="from"/> along <paramref name="dir"/> (<see cref="TallLook"/> ahead, a survey
    /// cell apart) taller than <paramref name="height"/> less half its clearance: its pilot would climb over it, out of the fight (a spire went
    /// 200 m up), so the plan turns away instead. What the survey does not know yet counts as open.
    /// </summary>
    static bool Tall(World world, Vehicle v, Vector2 from, Vector2 dir, float height)
    {
        if (world.SystemOf<VehicleSystem>()?.SurveyFor(v) is not { } survey) return false;

        float most = height - v.Definition.Flight!.Clearance / 2;
        for (float s = FlightSurvey.Cell; s <= TallLook; s += FlightSurvey.Cell)
        {
            var p = from + dir * s;
            if (survey.Top(p.X, p.Y, world.Tick) is { } top && top - Ground(world, p) > most) return true;
        }

        return false;
    }

    public static float Ground(World world, Vector2 p) => MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), Meitou.Data.World.WorldWater.Height);

    /// <summary>
    /// The fastest it goes round a circle of <paramref name="radius"/> (units per second): what its lean holds there, or for an airship (which
    /// turns its nose to turn) its turn rate, each by <see cref="TurnShare"/>.
    /// </summary>
    static float RoundSpeed(Vehicle v, float radius)
    {
        var flight = v.Definition.Flight!;
        return flight.Gas is not null
            ? TurnShare * flight.TurnRate * radius
            : MathF.Sqrt(TurnShare * VehiclePhysics.Gravity * MathF.Tan(flight.MaxTilt) * radius);
    }

    /// <summary>
    /// The least radius it circles at: its sweep twice over (an airship's bag needs its room).
    /// </summary>
    public static float LeastRadius(Vehicle v) => 2 * v.Definition.Flight!.Sweep;

    /// <summary>
    /// A heading as an angle (radians; 0 along +z, as the vehicles' yaw).
    /// </summary>
    static float Angle(Vector2 d) => MathF.Atan2(d.X, d.Y);

    /// <summary>
    /// The way round <paramref name="radial"/> (from the middle out to the vehicle) whose worked turrets face the middle best: 1 turning one way,
    /// -1 the other; <paramref name="kept"/> on a tie (both sides armed alike).
    /// </summary>
    static float GunSide(Vehicle v, Vector2 radial, float kept)
    {
        float toMiddle = Angle(-radial), best = 0, side = kept;
        float[] sides = [kept, -kept];
        foreach (float s in sides)
        {
            float heading = Angle(s * Perp(radial)), score = 0;
            for (int i = 0; i < v.Stations.Length; i++)
                if (VehicleWeapons.Works(v, i)) score += MathF.Max(0, MathF.Cos(heading + v.Definition.Stations[i].Definition.Yaw - toMiddle));
            if (score > best + 1e-3f) (best, side) = (score, s);
        }

        return side;
    }

    /// <summary>
    /// <paramref name="d"/> turned a quarter round (the tangent of a circle whose radial it is).
    /// </summary>
    static Vector2 Perp(Vector2 d) => new(d.Y, -d.X);

    /// <summary>
    /// Whether this is a mode's first look (<see cref="VehicleCombat"/> lets the hold go as it switches): its circle is then laid afresh. From
    /// here on the hold is the tick until the circle may not turn round again (<see cref="Orbit"/>).
    /// </summary>
    public static bool Began(in TacticContext c)
    {
        if (c.State.HoldUntil != long.MinValue) return false;

        c.State.HoldUntil = c.World.Tick;
        return true;
    }

    /// <summary>
    /// The middle an orbit of <paramref name="radius"/> goes round now: the one it had, moved toward <paramref name="want"/> at
    /// <see cref="CentreSpeed"/> at most, held by the soft leash to its anchor (its group's, else its order's place, kept in
    /// <see cref="CombatState.Anchor"/>; where the mode began without one) and on open ground (<see cref="Clear"/>): it lets the enemy come out
    /// to it rather than chase them into their town, where it flew high over the roofs and its bolts met walls. A mode's first look takes it as
    /// it is. Kept in <see cref="CombatState.Hold"/>.
    /// </summary>
    public static Vector2 Follow(in TacticContext c, Vector2 want, float radius, bool fresh)
    {
        var state = c.State;
        if (c.Anchored) state.Anchor = c.Anchor;
        else if (fresh) state.Anchor = c.At;
        var off = want - state.Anchor;
        float far = off.Length();
        if (far > LeashSoft)
            want = state.Anchor + off / far * (LeashSoft + (LeashFirm - LeashSoft) * (far - LeashSoft) / (far - LeashSoft + LeashFirm - LeashSoft));
        want = Clear(c, state.Anchor, want, radius);
        if (fresh) return state.Hold = want;

        var to = want - state.Hold;
        float most = CentreSpeed * VehicleCombat.LookTicks * c.World.TickSeconds;
        state.Hold += to.Length() > most ? Vector2.Normalize(to) * most : to;
        return state.Hold;
    }

    /// <summary>
    /// <paramref name="want"/> on open ground for a circle of <paramref name="radius"/>: no farther out from <paramref name="anchor"/> than the
    /// first raised cell on the way past the anchor's own (less the circle and <see cref="StandOff"/>), then pushed off the raised cells its
    /// circle and the stand-off take in, away from where they lie round it (its own cell counted for none: raised all round, it cancelled out
    /// and the middle stayed over a gate). What the survey does not know yet counts as open.
    /// </summary>
    static Vector2 Clear(in TacticContext c, Vector2 anchor, Vector2 want, float radius)
    {
        if (c.World.SystemOf<VehicleSystem>()?.SurveyFor(c.Vehicle) is not { } survey) return want;

        var world = c.World;
        float keep = radius + StandOff;
        var off = want - anchor;
        float far = off.Length();
        if (far > 1)
        {
            var dir = off / far;
            for (float s = FlightSurvey.Cell; s <= far + keep; s += FlightSurvey.Cell)
                if (RaisedAt(world, survey, anchor + dir * s))
                {
                    want = anchor + dir * MathF.Max(0, MathF.Min(far, s - keep));
                    break;
                }
        }

        for (int step = 0; step < ClearSteps; step++)
        {
            var push = Vector2.Zero;
            for (int k = 0; k < ClearRays; k++)
            {
                float heading = k * MathF.Tau / ClearRays;
                var ray = new Vector2(MathF.Sin(heading), MathF.Cos(heading));
                for (float s = FlightSurvey.Cell / 2; s <= keep; s += FlightSurvey.Cell / 2)
                    if (RaisedAt(world, survey, want + ray * s))
                    {
                        push -= ray * (1 - s / (keep + FlightSurvey.Cell));
                        break;
                    }
            }

            if (push.LengthSquared() < 1e-6f) break;
            want += Vector2.Normalize(push) * ClearStep;
        }

        return want;
    }

    static bool RaisedAt(World world, FlightSurvey survey, Vector2 p) =>
        survey.Top(p.X, p.Y, world.Tick) is { } top && top - Ground(world, p) > Raised;

    /// <summary>
    /// Round <paramref name="centre"/> at <paramref name="radius"/> and <paramref name="height"/>, at <paramref name="speed"/> at most (what its
    /// turn there allows; faster on its way in from far), the side its worked guns face toward the middle (<see cref="GunSide"/>, chosen as the
    /// mode starts and kept, <see cref="CombatState.Side"/>). A <paramref name="shy"/> one turns back where its way round runs into a shooter's
    /// reach, and goes farther out where both ways do (to <paramref name="widest"/> at most: farther, its guns reached nobody and the fight
    /// ended with nothing done).
    /// </summary>
    public static CombatPlan Orbit(in TacticContext c, Vector2 centre, float radius, float height, float speed, float approach, CombatIntent intent,
        bool shy, bool fresh, float widest = float.MaxValue)
    {
        var state = c.State;
        var v = c.Vehicle;
        var at = c.At;
        var rel = at - centre;
        float d = rel.Length();
        var radial = d > 1 ? rel / d : Perp(c.Forward);
        if (fresh) state.Side = GunSide(v, radial, state.Side);

        if (shy)
        {
            var shooters = Shooters(c);
            if (shooters.Length > 0)
            {
                float lead = MathF.Max(LeastLead, LeadSeconds * speed);
                var world = c.World;
                int push = 0;
                while (push < PushSteps && radius * (1 + (push + 1) * PushShare) <= widest && Bad(world, shooters, centre, radial, radius * (1 + push * PushShare), state.Side, lead, height)
                       && Bad(world, shooters, centre, radial, radius * (1 + push * PushShare), -state.Side, lead, height)) push++;
                radius *= 1 + push * PushShare;
                if (Bad(world, shooters, centre, radial, radius, state.Side, lead, height) && !Bad(world, shooters, centre, radial, radius, -state.Side, lead, height)
                    && c.World.Tick >= state.HoldUntil)
                    (state.Side, state.HoldUntil) = (-state.Side, c.World.Tick + c.Ticks(ReverseSeconds));
            }
        }

        var dir = Round(radial, state.Side, d, radius);
        // Its way round runs into something taller than it flies: round the other way, if that way is clear.
        if (c.World.Tick >= state.HoldUntil && Tall(c.World, v, at, dir, height) && !Tall(c.World, v, at, Round(radial, -state.Side, d, radius), height))
        {
            (state.Side, state.HoldUntil) = (-state.Side, c.World.Tick + c.Ticks(ReverseSeconds));
            dir = Round(radial, state.Side, d, radius);
        }

        float round = MathF.Min(speed, RoundSpeed(v, radius));
        // From far it heads in at its approach speed, coming down to the speed round as it reaches the circle.
        float pace = d > 2 * radius ? approach : round + (approach - round) * Math.Clamp((d - radius) / radius, 0, 1);
        return new CombatPlan(at + dir * PointAhead, MathF.Max(round, pace), false, intent, height);
    }

    /// <summary>
    /// The way to fly to go round <paramref name="side"/> on a circle of <paramref name="radius"/> from <paramref name="d"/> off its middle
    /// (<paramref name="radial"/> out to the vehicle): along it, turned in or out toward it by how far off it is.
    /// </summary>
    static Vector2 Round(Vector2 radial, float side, float d, float radius)
    {
        float off = Math.Clamp(RadialGain * (d - radius) / radius, -MostOut, MostIn);
        return Vector2.Normalize(side * Perp(radial) - radial * off);
    }

    /// <summary>
    /// Whether going round <paramref name="centre"/> at <paramref name="r"/> the <paramref name="side"/> way leads into a shooter's reach: the
    /// circle's point by the vehicle, or the one <paramref name="lead"/> on.
    /// </summary>
    static bool Bad(World world, ReadOnlySpan<Shooter> shooters, Vector2 centre, Vector2 radial, float r, float side, float lead, float height) =>
        Danger(world, shooters, centre + GroundHeadings.Rotate(radial, side * lead / r) * r, height) > 0 || Danger(world, shooters, centre + radial * r, height) > 0;

    /// <summary>
    /// The middle of the hostiles whose fight is with the vehicle (its riders their target, or besieging it), each counted alike; the picture's
    /// middle without any. The picture's own middle weighs the nearest most: circled, it drew the vehicle on toward whoever stood ahead of it,
    /// into the town behind them.
    /// </summary>
    public static Vector2 Threats(in TacticContext c)
    {
        var p = c.Picture;
        Vector2 sum = Vector2.Zero;
        int n = 0;
        for (int i = 0; i < p.Count; i++)
            if (p.Hostiles[i].Threatens) (sum, n) = (sum + p.Hostiles[i].At, n + 1);

        return n > 0 ? sum / n : p.Centre;
    }

    /// <summary>
    /// The least reach of the turrets worked now as their height factor gives it from <paramref name="height"/> over hostiles on the ground
    /// (units; a bolt shot downward flies farther, <see cref="RangedFormulas.InRange"/>).
    /// </summary>
    public static float Reach(World world, Vehicle v, float height) =>
        GroundTactics.TurretReach(world, v) * MathF.Sqrt(RangedFormulas.HeightFactor(height + ShooterBarrel, 1e-3f));

}
