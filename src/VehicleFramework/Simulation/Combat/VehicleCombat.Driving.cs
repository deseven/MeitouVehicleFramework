using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The plan as it is driven, every tick (<see cref="Drive"/>): an air vehicle's through its pilot, a leg by near searches, anything else steered
/// at straight; and what it does when that gets it nowhere: a leg dropped (<see cref="Dropped"/>), a driver who gives up (<see cref="Pinned"/>).
/// </summary>
internal sealed partial class VehicleCombat
{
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
                (v.Route.Roughness, v.Route.RoughFloor) = GroundFeel.Fight(state.Picture.Nearest < GroundHeadings.PressedGap);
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
    /// its line is open (<see cref="GroundHeadings.Onward"/>): standing among them, a light vehicle was struck and pinned.
    /// </summary>
    static bool Dropped(World world, Vehicle v, CombatState state, CombatPlan plan, GroundMap? map, CombatGroup? kin, float dt)
    {
        if (state.Seeking && v.Route.Chase is null)
        {
            var at = new Vector2(v.Position.X, v.Position.Z);
            GroundFeel.Block(world, state, state.Leg - at);
            (state.Seeking, state.DroppedLeg, state.DroppedUntil) = (false, state.Leg, world.Tick + (long)(DroppedSeconds / dt));
            if (CombatTrace.On) CombatTrace.State(world, v, "ai-drop", $"leg {state.Leg.X:0} {state.Leg.Y:0}");
        }

        if (world.Tick >= state.DroppedUntil || Vector2.Distance(plan.Point, state.DroppedLeg) > LegMove) return false;

        if (state.Picture.Nearest < GroundHeadings.PressedGap && GroundHeadings.Onward(new TacticContext(world, v, state, state.Picture, map, null, kin)) is { } onward)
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
}
