using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Docking at a wall (<see cref="DockOrder"/>): the vehicle goes to where its ramp, hung high on it (<see cref="DockPlan.RampOf"/>), comes to lie
/// on the wall's top, and lowers it there. In stages (<see cref="DockTrip.Stage"/>): once the scene round the wall is built the place is looked for
/// (<see cref="DockPlan.Find"/>); it drives as usual to an approach point straight out from it, far enough to come onto its line (the last of the
/// way straight at it where its turning circle keeps it off, <see cref="Arrange"/>), and is turned about there in points until it faces its way;
/// then along the line, slower and slower, to the place (backing off along it to come again while it is not straight on it,
/// <see cref="MaxPasses"/>); standing there the ramp is tried as the vehicle really stands and lowered. Where the ground leans it otherwise than
/// planned and the ramp would miss, it feels its way on and back along its line until the ramp lies on the wall (<see cref="Feel"/>), and then
/// comes again to another place, as when it can't keep to its line (<see cref="Elsewhere"/>, <see cref="MaxTries"/>). A raised ramp is needed to
/// drive: one that is down goes up first. A vehicle with braces (<see cref="VehicleBraces"/>) is planned and tried as they will stand it upright, and
/// once the ramp would lie on the wall so they are extended, and the ramp lowered when they stand; to drive they are drawn in first. Any other order,
/// a stop, a lost driver or a breakdown ends it (<see cref="VehicleRoute.Set"/> drops it). Not saved, as no move order is.
/// Serial phases.
/// </summary>
internal static class VehicleDocking
{
    /// <summary>
    /// How far round the ordered point the scene is built before the place is looked for (units, and the run-in past it), and the seconds waited
    /// for it at most.
    /// </summary>
    const float Scene = 200, SceneSeconds = 20;
    /// <summary>
    /// The way it comes straight at the wall (body lengths; a vehicle turning on the spot needs less), and the share of it left at least where the
    /// ground takes no more.
    /// </summary>
    const float RunIn = 2.5f, SkidRunIn = 2, LeastRunIn = 0.5f;
    /// <summary>
    /// The lean of the ground (radians) at which the run-in ends short: turned about on it, a vehicle slides off its line.
    /// </summary>
    const float RunInLean = 0.33f;
    /// <summary>
    /// How far off its line (a share of the way it has left) and off its way (radians, about 20 degrees) a vehicle anywhere on the run-in may stand
    /// to go straight on.
    /// </summary>
    const float OnLine = 0.25f, OnWay = 0.35f;
    /// <summary>
    /// How near the approach point (body lengths) a vehicle it does not lie ahead of goes on from where it is, as one does whose turning circle
    /// (this much wider than the wheels' lock gives) the point lies in: it drove round and round it.
    /// </summary>
    const float NearBy = 1.5f, Wide = 1.15f;
    /// <summary>
    /// How many times it is turned to the approach point and driven straight to it when it is too far off its line to come onto it, at most.
    /// </summary>
    const int MaxShifts = 4;
    /// <summary>
    /// How far off its way a vehicle that steers by its wheels is turned about in points at the approach point (radians), to how near, how long a
    /// leg of the turn is (body lengths), how far off its nose or tail it aims (radians: full lock), and how many legs it takes at most.
    /// </summary>
    const float TurnFrom = 0.6f, TurnTo = 0.2f, TurnLeg = 0.8f, AheadLock = 1.7f, AsternLock = 0.8f;
    const int MaxLegs = 16;
    /// <summary>
    /// How near its place (body lengths) it must be straight on the line, within how far off it (units) and turned (radians, about 6 degrees), else
    /// it backs off to come again; how many times at most.
    /// </summary>
    const float Straight = 0.7f, StraightOff = 6, StraightTurn = 0.1f;
    /// <summary>
    /// How far a vehicle that turns on the spot may be turned off the line there (radians): on a slope across the line it keeps on it only aslant,
    /// and is squared up at its place. Its front corners still clear the wall.
    /// </summary>
    const float SkidStraightTurn = 0.2f;
    /// <summary>
    /// How much farther off it (a share of the way it has left) it may still be there: it comes onto it on the way.
    /// </summary>
    const float StraightOn = 0.12f;
    const int MaxPasses = 6;
    /// <summary>
    /// The passes of one that turns on the spot: it comes at each as at the one before, so where the ground draws it off the line, it always does.
    /// </summary>
    const int SkidPasses = 2;
    /// <summary>
    /// How near along the wall to a place where the ramp did not come to lie, and to one whose line it could not keep to, no other is tried (units).
    /// </summary>
    const float Anew = 5, AnewLine = 25;
    /// <summary>
    /// The speed on the line at most and the last of it (units per second), and how hard it slows for the place (units per second squared).
    /// </summary>
    const float LinePace = 25, Creep = 4, Slowing = 5;
    /// <summary>
    /// The speed asked for while turning on the spot: as good as none (units per second; asked for none at all a driver holds still).
    /// </summary>
    const float PivotPace = 0.1f;
    /// <summary>
    /// How near its place along the line it counts as there (units).
    /// </summary>
    const float There = 1;
    /// <summary>
    /// How far on from its place and then back from it (units) a vehicle feels along the line, at a creep, for where the ramp comes to lie on the
    /// wall as it really stands, and how often on the way it looks (units).
    /// </summary>
    const float FeelOn = 12, FeelBack = 24, FeelStep = 2;
    /// <summary>
    /// How much more than back onto the line it aims for (a share of how far off it is): a slope across it draws a vehicle off it all the way.
    /// </summary>
    const float Keen = 1;
    /// <summary>
    /// The seconds without getting nearer by a unit after which a leg ends (one of a turn about: sooner), and the times it stands at the wall at
    /// most.
    /// </summary>
    const float StuckSeconds = 8, TurnStuckSeconds = 3;
    const int MaxTries = 3;
    /// <summary>
    /// The step at which places to the side are tried that a vehicle's braces can push it to (units; <see cref="BracesDefinition.Shift"/>).
    /// </summary>
    const float ShiftStep = 1;
    /// <summary>
    /// The cell heights are kept for while a place is looked for (units).
    /// </summary>
    const float Cell = 2;

    /// <summary>
    /// The order: dropped with the reason told when the vehicle can't dock at all; its ramps go up first.
    /// </summary>
    public static void Order(World world, VehicleSystem system, Vehicle v, Vector3 point)
    {
        if (v.Destroyed || v.Driver.IsNone || !float.IsFinite(point.X + point.Y + point.Z)) return;

        int index = DockPlan.RampOf(v.Definition);
        if (index < 0) return;

        if (v.Carrier is not null)
        {
            world.Post(Texts.Tr("{1} can't dock at a wall from here.", VehicleSystem.Who(world, v)));
            return;
        }

        system.Combat.Ordered(world, v);
        system.Orders.Moves.Withdraw(v);
        v.Route.Set(null);
        if (v.Ramps.Any(r => r.Down))
        {
            // Told why by the ramps when they may not.
            VehicleRamps.Order(world, v, lower: false, RampOrder.All);
            if (v.Ramps.Any(r => r.Down)) return;
        }

        v.Route.Dock = new DockTrip { Point = point, Ramp = index };
    }

    /// <summary>
    /// One tick of <paramref name="v"/>'s docking, before its driver drives.
    /// </summary>
    public static void Step(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v)
    {
        if (v.Route.Dock is not { } dock) return;

        if (v.Driver.IsNone || v.Broken || v.Destroyed || v.Carrier is not null || dock.Ramp >= v.Definition.Ramps.Count)
        {
            v.Route.Set(null);
            return;
        }

        if (!VehicleRamps.Up(v)) return;
        // Looking for its place or standing at it, it may stand on its braces; any other stage drives.
        if (dock.Stage is not (DockStage.Survey or DockStage.Stand) && !VehicleBraces.Up(v))
        {
            VehicleBraces.Retract(v);
            return;
        }

        dock.Clock += world.TickSeconds;
        switch (dock.Stage)
        {
            case DockStage.Survey: Survey(world, system, physics, v, dock); break;
            case DockStage.Approach when v.Route.Goal is null || Passed(v, dock): Arrange(v, dock); break;
            case DockStage.Turn: Turn(world, v, dock); break;
            case DockStage.Shift: Shift(v, dock); break;
            case DockStage.Line: Follow(world, physics, v, dock, dock.Spot.At, back: false); break;
            case DockStage.Back: Follow(world, physics, v, dock, dock.From, back: true); break;
            case DockStage.Feel: Feel(world, physics, v, dock); break;
            case DockStage.Stand: Stand(world, system, physics, v, dock); break;
        }
    }

    #region Stages

    /// <summary>
    /// Builds more of the scene round the wall and its run-in; whether it is all there (or has been waited for long enough).
    /// </summary>
    static bool Built(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, DockTrip dock)
    {
        float reach = Scene + v.Definition.Size.Z * (v.Definition.Turning is null ? RunIn : SkidRunIn);
        system.Cover(world, dock.Point, reach);
        return physics.Tiles.Covered(dock.Point, reach) || dock.Clock >= SceneSeconds;
    }

    /// <summary>
    /// The scene built round the wall, then the place looked for: lowered at once when the vehicle stands well already, else driven to.
    /// </summary>
    static void Survey(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, DockTrip dock)
    {
        if (!Built(world, system, physics, v, dock)) return;

        var d = v.Definition;
        var ramp = d.Ramps[dock.Ramp];
        var ground = Ground(world, physics, v, dock.Point.Y);
        if (!VehicleExits.Moving(v) && Lies(v, ramp, ground, null, out var stance, out var edge) && Vector2.Distance(Flat(edge), Flat(dock.Point)) <= ramp.Width)
        {
            Land(world, v, dock, ground, stance);
            return;
        }

        // As high as it stands at rest: measured here, where it may straddle a hollow, it was planned too low or too high there, and refused at times.
        if (DockPlan.Find(d, ramp, VehicleFitting.Stance(d), Flat(v.Position), Flat(dock.Point), ground, out var why) is not { } spot)
        {
            End(world, v, why switch
            {
                DockRefusal.NoWall => Texts.Tr("There is no wall there to dock at."),
                DockRefusal.TooHigh => Texts.Tr("The wall there is too high for the ramp."),
                _ => Texts.Tr("There is no place at that wall where the ramp comes to lie on its top."),
            });
            return;
        }

        dock.Spot = spot;
        dock.From = From(v, spot, ground);
        var (along, off) = OnSpot(v, dock);
        float length = Vector2.Distance(dock.From, spot.At);
        if (along >= 0 && along <= length + d.Size.Z && MathF.Abs(off) <= along * OnLine && MathF.Abs(Turned(v, spot.Yaw)) <= OnWay)
        {
            Enter(v, dock, DockStage.Line);
            return;
        }

        Enter(v, dock, DockStage.Approach);
        var from = new Vector3(dock.From.X, 0, dock.From.Y);
        from.Y = world.Walkability.TerrainHeight(from.X, from.Z);
        // Kept as it is: moved off for room it lay off the line.
        (v.Route.Goal, v.Route.Placed) = (from, true);
    }

    /// <summary>
    /// Near the approach point: turned to face its way when it can come onto its line from here, else to face the point (or away from it,
    /// whichever is nearer), to drive straight there.
    /// </summary>
    static void Arrange(Vehicle v, DockTrip dock)
    {
        var (along, off) = OnSpot(v, dock);
        // Two arcs of the turning circle, one each way, are all that brings it sideways without turning it.
        float room = along - v.Definition.Size.Z * Straight, circle = VehicleDriver.TurningCircle(v.Definition) * Wide;
        float sideways = room <= 0 ? 0 : MathF.Min(along * OnLine, circle > 0 ? room * room / (4 * circle) : float.MaxValue);
        dock.Shifting = MathF.Abs(off) > MathF.Max(StraightOff, sideways) && dock.Shifts++ < MaxShifts;
        if (dock.Shifting)
        {
            var to = dock.From - Flat(v.Position);
            dock.Heading = MathF.Atan2(to.X, to.Y);
            dock.ShiftAstern = v.Definition.Turning is null && MathF.Abs(Turned(v, dock.Heading)) > MathF.PI / 2;
            if (dock.ShiftAstern) dock.Heading += MathF.PI;
        }
        else
        {
            dock.Heading = dock.Spot.Yaw;
        }

        dock.Legs = 0;
        Enter(v, dock, DockStage.Turn);
    }

    /// <summary>
    /// Straight to the approach point, then on from there.
    /// </summary>
    static void Shift(Vehicle v, DockTrip dock)
    {
        var way = Nose(dock.Heading) * (dock.ShiftAstern ? -1 : 1);
        if (Along(v, dock, dock.From, way, dock.ShiftAstern) is null) Arrange(v, dock);
    }

    /// <summary>
    /// A vehicle that steers by its wheels is turned about, ahead and astern at full lock by turns (the first leg away from the wall), until it
    /// faces <see cref="DockTrip.Heading"/>; one that turns on the spot does so where it stands (<see cref="Pivot"/>).
    /// </summary>
    static void Turn(World world, Vehicle v, DockTrip dock)
    {
        float turned = Turned(v, dock.Heading);
        bool done = v.Definition.Turning is not null ? Pivot(v, dock, MathF.Abs(turned)) : MathF.Abs(turned) <= (dock.Legs == 0 ? TurnFrom : TurnTo);
        if (done)
        {
            Enter(v, dock, dock.Shifting ? DockStage.Shift : DockStage.Line);
            return;
        }

        if (v.Definition.Turning is not null) return;

        float yaw = MathF.Atan2(v.Forward.X, v.Forward.Z);
        var at = Flat(v.Position);
        if (dock.Legs == 0)
        {
            // The side is kept: facing nearly away, it would change its mind on the way.
            dock.Side = -MathF.Sign(turned);
            dock.Astern = Vector2.Dot(Nose(yaw), dock.Spot.At - dock.From) > 0;
            (dock.Legs, dock.LegFrom) = (1, at);
        }
        else if (Vector2.Distance(at, dock.LegFrom) >= v.Definition.Size.Z * TurnLeg || dock.Clock > TurnStuckSeconds && v.GroundSpeed < Creep)
        {
            if (++dock.Legs > MaxLegs)
            {
                End(world, v, Unaligned(world, v));
                return;
            }

            (dock.Astern, dock.LegFrom, dock.Clock) = (!dock.Astern, at, 0);
        }

        float way = yaw + (dock.Astern ? MathF.PI + dock.Side * AsternLock : dock.Side * AheadLock);
        var aim = at + Nose(way) * v.Definition.Size.Z;
        Steer(v, dock, new Vector3(aim.X, v.Position.Y, aim.Y), new TacticalSteer(LinePace / 2, dock.Astern));
    }

    /// <summary>
    /// Turns the vehicle on the spot toward <see cref="DockTrip.Heading"/>, which it is <paramref name="turned"/> off; whether it faces it, or
    /// turns no further. Turned as it set off, it came onto a short line still askew and was sent back at once, again and again.
    /// </summary>
    static bool Pivot(Vehicle v, DockTrip dock, float turned)
    {
        if (turned < dock.Facing - StraightTurn / 2) (dock.Facing, dock.Clock) = (turned, 0);
        if (turned <= StraightTurn / 2 || dock.Clock > TurnStuckSeconds) return true;

        var aim = Flat(v.Position) + Nose(dock.Heading) * v.Definition.Size.Z;
        Steer(v, dock, new Vector3(aim.X, v.Position.Y, aim.Y), new TacticalSteer(PivotPace, Reverse: false));
        return false;
    }

    static string Unaligned(World world, Vehicle v) => Texts.Tr("{1} could not line up with the wall.", VehicleSystem.Who(world, v));

    /// <summary>
    /// Along the line to <paramref name="to"/> on it, facing the place's way (backing off it with <paramref name="back"/>).
    /// </summary>
    static void Follow(World world, VehiclePhysics physics, Vehicle v, DockTrip dock, Vector2 to, bool back)
    {
        var nose = Nose(dock.Spot.Yaw);
        // The way it goes: a ramp at the back is docked with backing.
        bool astern = v.Definition.Ramps[dock.Ramp].Out < 0 != back;
        var way = astern ? -nose : nose;
        if (Along(v, dock, to, way, astern) is not { } left)
        {
            if (back) Arrange(v, dock);
            else Enter(v, dock, DockStage.Stand);
            return;
        }

        if (back || left >= v.Definition.Size.Z * Straight || IsStraight(v, dock)) return;

        if (++dock.Passes <= (v.Definition.Turning is null ? MaxPasses : SkidPasses)) Enter(v, dock, DockStage.Back);
        else Elsewhere(world, v, dock, Ground(world, physics, v, dock.Point.Y), AnewLine);
    }

    /// <summary>
    /// Steers the vehicle along the line through <paramref name="to"/> that goes <paramref name="way"/>, at a point of it a body length on, slowing
    /// down to stand at the end; the way left, or null once it is there or gets no nearer.
    /// </summary>
    static float? Along(Vehicle v, DockTrip dock, Vector2 to, Vector2 way, bool astern)
    {
        float left = Vector2.Dot(to - Flat(v.Position), way);
        // Turning toward its way on the spot, it gets on as well.
        float turned = MathF.Abs(Turned(v, MathF.Atan2(way.X, way.Y) + (astern ? MathF.PI : 0)));
        if (left < dock.Nearest - 1) (dock.Nearest, dock.Clock) = (left, 0);
        if (turned < dock.Facing - TurnTo / 2) (dock.Facing, dock.Clock) = (turned, 0);

        if (left <= There || dock.Clock > StuckSeconds) return null;

        var on = to - way * left;
        var aim = on + way * v.Definition.Size.Z + (on - Flat(v.Position)) * Keen;
        float most = MathF.Min(dock.Stage == DockStage.Feel ? Creep : LinePace, v.Definition.TopSpeed);
        float pace = Math.Clamp(MathF.Sqrt(2 * Slowing * left), Creep, MathF.Max(Creep, most));
        Steer(v, dock, new Vector3(aim.X, v.Position.Y, aim.Y), new TacticalSteer(pace, astern));
        return left;
    }

    /// <summary>
    /// At the place: once it stands still the ramp is lowered when it comes to lie on the wall as the vehicle really stands, else the vehicle backs
    /// off for another try, with the place looked for again from how it stood.
    /// </summary>
    static void Stand(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, DockTrip dock)
    {
        if (v.Route.Goal is not null)
        {
            var kept = v.Route.Dock;
            v.Route.Set(null);
            v.Route.Dock = kept;
        }

        if (!Built(world, system, physics, v, dock) || VehicleExits.Moving(v) || VehicleBraces.Moving(v) || dock.Clock < 1) return;

        // Braces turn it square as they raise it.
        float square = v.Definition.Braces is null ? StraightTurn / 2 : StraightTurn;
        if (VehicleBraces.Up(v) && v.Definition.Turning is not null && !dock.Squared && MathF.Abs(Turned(v, dock.Spot.Yaw)) > square)
        {
            (dock.Squared, dock.Shifting, dock.Heading) = (true, false, dock.Spot.Yaw);
            Enter(v, dock, DockStage.Turn);
            return;
        }

        var ground = Ground(world, physics, v, dock.Point.Y);
        if (Lies(v, v.Definition.Ramps[dock.Ramp], ground, dock.Spot.Yaw, out var stance, out _))
        {
            Land(world, v, dock, ground, stance);
            return;
        }

        if (VehicleBraces.Up(v) && dock.Felt < Feeling.Done && MathF.Abs(OnSpot(v, dock).Along) <= FeelBack)
        {
            var kept = dock.Felt;
            Enter(v, dock, DockStage.Feel);
            (dock.Felt, dock.FeltAt) = (kept == Feeling.None ? Feeling.On : kept, Flat(v.Position));
            return;
        }

        Elsewhere(world, v, dock, ground, Anew);
    }

    /// <summary>
    /// Its place did not do: off to another one, not within <paramref name="near"/> of it along the wall, or the docking is over.
    /// </summary>
    static void Elsewhere(World world, Vehicle v, DockTrip dock, DockGround ground, float near)
    {
        dock.Vain.Add((dock.Spot.At, near));
        if (++dock.Tries >= MaxTries)
        {
            End(world, v, Unaligned(world, v));
            return;
        }

        // Nowhere else: here again it would only come to stand as it does.
        if (DockPlan.Find(v.Definition, v.Definition.Ramps[dock.Ramp], Ride(v, ground), dock.From, Flat(dock.Point), ground, out _, dock.Vain) is not { } spot)
        {
            End(world, v, Unaligned(world, v));
            return;
        }

        (dock.Spot, dock.From) = (spot, From(v, spot, ground));
        (dock.Felt, dock.Squared, dock.Passes, dock.Shifts) = (Feeling.None, false, 0, 0);
        Enter(v, dock, DockStage.Back);
    }

    /// <summary>
    /// The ramp comes to lie on the wall from here: lowered, once the braces of a vehicle that has some stand it upright (the order drops the docking
    /// with the rest of the route).
    /// </summary>
    static void Land(World world, Vehicle v, DockTrip dock, DockGround ground, (Vector3 Position, Quaternion Rotation) stance)
    {
        if (VehicleBraces.Up(v) && VehicleBraces.Extend(v, ground.Top, stance))
        {
            // Where it stands is its place, whatever stage it was at.
            (dock.Spot, dock.Squared) = (new DockSpot(Flat(v.Position), MathF.Atan2(v.Forward.X, v.Forward.Z), 0), true);
            if (dock.Stage == DockStage.Survey) dock.From = From(v, dock.Spot, ground);
            Enter(v, dock, DockStage.Stand);
            return;
        }

        if (!VehicleBraces.Moving(v)) VehicleRamps.Order(world, v, lower: true, dock.Ramp);
    }

    /// <summary>
    /// The ramp doesn't come to lie on the wall as the vehicle stands (the ground leans it otherwise than planned): it creeps on along the line,
    /// then back past its place, until it does, and stands there; found nowhere, the try is over.
    /// </summary>
    static void Feel(World world, VehiclePhysics physics, Vehicle v, DockTrip dock)
    {
        var way = Nose(dock.Spot.Yaw) * v.Definition.Ramps[dock.Ramp].Out;
        bool back = dock.Felt == Feeling.Back;
        var to = dock.Spot.At + way * (back ? -FeelBack : FeelOn);
        if (Along(v, dock, to, back ? -way : way, v.Definition.Ramps[dock.Ramp].Out < 0 != back) is null)
        {
            dock.Felt++;
            Enter(v, dock, dock.Felt == Feeling.Done ? DockStage.Stand : DockStage.Feel);
            return;
        }

        if (Vector2.Distance(Flat(v.Position), dock.FeltAt) < FeelStep) return;

        dock.FeltAt = Flat(v.Position);
        if (Lies(v, v.Definition.Ramps[dock.Ramp], Ground(world, physics, v, dock.Point.Y), dock.Spot.Yaw, out _, out _)) Enter(v, dock, DockStage.Stand);
    }

    static void Enter(Vehicle v, DockTrip dock, DockStage stage)
    {
        (dock.Stage, dock.Clock, dock.Nearest, dock.Facing) = (stage, 0, float.MaxValue, float.MaxValue);
        v.Route.Set(null);
        v.Route.Dock = dock;
    }

    static void Steer(Vehicle v, DockTrip dock, Vector3 point, TacticalSteer steer)
    {
        v.Route.Steer(point, steer);
        v.Route.Dock = dock;
    }

    static void End(World world, Vehicle v, string why)
    {
        v.Route.Set(null);
        world.Post(why);
    }

    #endregion

    #region Where it stands

    /// <summary>
    /// The approach point: straight out from the place as far as the run-in goes, over ground the body stands on all the way and, past the least of
    /// it, no steeper than <see cref="RunInLean"/>.
    /// </summary>
    static Vector2 From(Vehicle v, DockSpot spot, DockGround ground)
    {
        var d = v.Definition;
        var away = -Nose(spot.Yaw) * d.Ramps[DockPlan.RampOf(d)].Out;
        float step = d.Size.Z / 4, full = d.Size.Z * (d.Turning is null ? RunIn : SkidRunIn), far = d.Size.Z * LeastRunIn;
        for (float t = step; t <= full; t += step)
        {
            if (DockPlan.Pose(d, 0, spot.At + away * t, spot.Yaw, ground) is not { } pose) break;
            if (t > far && Vector3.Transform(Vector3.UnitY, pose.Rotation).Y < MathF.Cos(RunInLean)) break;

            far = MathF.Max(far, t);
        }

        return spot.At + away * far;
    }

    /// <summary>
    /// Whether the vehicle is so near the line and so nearly square to the wall that it stands well at the end of it.
    /// </summary>
    static bool IsStraight(Vehicle v, DockTrip dock) =>
        MathF.Abs(OnSpot(v, dock).Off) <= MathF.Max(StraightOff, OnSpot(v, dock).Along * StraightOn) + (v.Definition.Braces?.Shift ?? 0)
        && MathF.Abs(Turned(v, dock.Spot.Yaw)) <= (v.Definition.Turning is null ? StraightTurn : SkidStraightTurn);

    /// <summary>
    /// How far the vehicle has still to go to its place along the line, and how far off the line it is.
    /// </summary>
    static (float Along, float Off) OnSpot(Vehicle v, DockTrip dock)
    {
        var way = Nose(dock.Spot.Yaw) * v.Definition.Ramps[dock.Ramp].Out;
        var to = dock.Spot.At - Flat(v.Position);
        return (Vector2.Dot(to, way), to.X * way.Y - to.Y * way.X);
    }

    /// <summary>
    /// Whether the approach point lies near the vehicle and not ahead of it (<see cref="NearBy"/>), or in its turning circle.
    /// </summary>
    static bool Passed(Vehicle v, DockTrip dock)
    {
        var to = dock.From - Flat(v.Position);
        float circle = VehicleDriver.TurningCircle(v.Definition) * Wide;
        var side = Vector2.Normalize(new Vector2(v.Forward.Z, -v.Forward.X));
        if (Vector2.Distance(to, side * circle * MathF.Sign(Vector2.Dot(to, side))) < circle) return true;

        return to.Length() < v.Definition.Size.Z * NearBy && Vector2.Dot(to, Flat(v.Forward)) < to.Length() / 2;
    }

    /// <summary>
    /// How far the vehicle faces off <paramref name="heading"/> (radians).
    /// </summary>
    static float Turned(Vehicle v, float heading) => MathF.IEEERemainder(MathF.Atan2(v.Forward.X, v.Forward.Z) - heading, MathF.Tau);

    /// <summary>
    /// Whether the ramp comes to lie on a wall's top as the vehicle stands, or as its braces can stand it: upright, turned to
    /// <paramref name="yaw"/> (null: as it is) where it faces about that way, and as far to a side as they can push it, the least that does. How
    /// it stands then, and where the ramp's free edge's middle is.
    /// </summary>
    static bool Lies(Vehicle v, RampDefinition ramp, DockGround ground, float? yaw, out (Vector3 Position, Quaternion Rotation) stance, out Vector3 edge)
    {
        stance = (v.Position, v.Rotation);
        float run;
        if (v.Definition.Braces is not { } braces || !VehicleBraces.Up(v))
        {
            bool lies = DockPlan.Lands(ramp, v.Position, v.Rotation, ground, out run, out _, tried: true) == DockPlan.Landing.Lies;
            edge = Edge(ramp, stance, run);
            return lies;
        }

        edge = default;
        if (yaw is { } way && MathF.Abs(Turned(v, way)) > SkidStraightTurn) yaw = null;
        var side = Vector3.Normalize(Vector3.Transform(Vector3.UnitX, v.Rotation) with { Y = 0 });
        float front = DockPlan.Front(v.Definition, ramp);
        for (float shift = 0; shift <= braces.Shift; shift = shift > 0 ? -shift : -shift + ShiftStep)
        {
            var braced = DockPlan.Braced(v.Definition, ramp, front, v.Position + side * shift, v.Rotation, ground, yaw, tried: true);
            if (braced.Landing != DockPlan.Landing.Lies) continue;

            (stance, edge) = (braced.Stance, Edge(ramp, braced.Stance, braced.Run));
            return true;
        }

        return false;
    }

    static Vector3 Edge(RampDefinition ramp, (Vector3 Position, Quaternion Rotation) stance, float run) =>
        stance.Position + Vector3.Transform(ramp.Edge(1, run / ramp.Length), stance.Rotation);

    /// <summary>
    /// How high the vehicle's middle stands over the ground, by the ground under its corners where it is now.
    /// </summary>
    static float Ride(Vehicle v, DockGround ground)
    {
        float yaw = MathF.Atan2(v.Forward.X, v.Forward.Z);
        var stands = VehicleBraces.OnWheels(v).Position;
        return DockPlan.Pose(v.Definition, 0, Flat(stands), yaw, ground) is { } pose
            ? Vector3.Dot(stands - pose.Position, Vector3.Transform(Vector3.UnitY, pose.Rotation)) : v.Definition.Size.Y / 2;
    }

    /// <summary>
    /// The heights a place is looked for by: the scene's tops (kept by <see cref="Cell"/>; not the vehicle's own body) and the floors characters
    /// walk on, which the lowered plate is fitted to as well.
    /// </summary>
    static DockGround Ground(World world, VehiclePhysics physics, Vehicle v, float near)
    {
        var tops = new Dictionary<(int, int), float?>();
        float? Top(float x, float z)
        {
            var cell = ((int)MathF.Round(x / Cell), (int)MathF.Round(z / Cell));
            if (!tops.TryGetValue(cell, out var y)) tops[cell] = y = physics.Top(cell.Item1 * Cell, cell.Item2 * Cell, near, v.Id.Value)?.Y;
            return y;
        }

        return new DockGround(Top, (x, z, y) => world.Walkability.GroundHeight(x, z, y));
    }

    static Vector2 Nose(float yaw) => new(MathF.Sin(yaw), MathF.Cos(yaw));

    static Vector2 Flat(Vector3 at) => new(at.X, at.Z);

    #endregion
}

/// <summary>
/// The stages of docking at a wall (<see cref="VehicleDocking"/>): the place looked for, the drive to the approach point, the turn about there, the
/// straight way to that point, the way along the line to the place, standing there, backing off along the line for another try, feeling along the
/// line for where the ramp comes to lie on the wall.
/// </summary>
internal enum DockStage : byte
{
    Survey,
    Approach,
    Turn,
    Shift,
    Line,
    Stand,
    Back,
    Feel,
}

/// <summary>
/// How far a vehicle at the wall has felt along its line for where its ramp comes to lie on it: not yet, on from its place, back past it, all of it.
/// </summary>
internal enum Feeling : byte
{
    None,
    On,
    Back,
    Done,
}

/// <summary>
/// A vehicle's docking at a wall (<see cref="VehicleDocking"/>, <see cref="VehicleRoute.Dock"/>).
/// </summary>
internal sealed class DockTrip
{
    /// <summary>
    /// The ordered point at the wall, and the ramp docked with.
    /// </summary>
    public Vector3 Point;
    public int Ramp;
    public DockStage Stage;
    /// <summary>
    /// Where it is to stand, and the approach point it comes from (world x, z).
    /// </summary>
    public DockSpot Spot;
    public Vector2 From;
    /// <summary>
    /// The seconds in this stage (on the line: since it last got nearer or turned toward it), the least way it had left on it and the least it
    /// was turned off it.
    /// </summary>
    public float Clock, Nearest = float.MaxValue, Facing = float.MaxValue;
    /// <summary>
    /// How many places did not do: the ramp did not come to lie on the wall there, or it could not keep to the line to it.
    /// </summary>
    public int Tries;
    /// <summary>
    /// The places it tried in vain with how near them no other is tried, and where on the line it feels for one at this one and last looked (world x, z).
    /// </summary>
    public readonly List<(Vector2 At, float Near)> Vain = [];
    public Feeling Felt;
    public Vector2 FeltAt;
    /// <summary>
    /// Whether it was squared up to the wall at this place (one that turns on the spot).
    /// </summary>
    public bool Squared;
    /// <summary>
    /// How many times it backed off the line to this place because it was not straight on it.
    /// </summary>
    public int Passes;
    /// <summary>
    /// The way it is to face next (its yaw), whether it is turned to it to drive straight to the approach point (backing there), and how many times
    /// it was.
    /// </summary>
    public float Heading;
    public bool Shifting, ShiftAstern;
    public int Shifts;
    /// <summary>
    /// The turn about: the side it turns to (1: its yaw grows, -1), the legs so far, whether this one backs and where it began (world x, z).
    /// </summary>
    public float Side;
    public int Legs;
    public bool Astern;
    public Vector2 LegFrom;
}
