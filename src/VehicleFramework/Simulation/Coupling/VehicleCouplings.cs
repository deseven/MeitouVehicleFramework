using System.Numerics;
using BepuPhysics;
using static VehicleFramework.Vehicles.BodySpace;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Vehicles coupled to one another: the drawbar of one (<see cref="DrawbarDefinition"/>) on the hitch of the one ahead of it
/// (<see cref="HitchDefinition"/>), several in a row a train (<see cref="Train"/>). Coupled by the player's order, or a mod's, where the two stand near
/// each other (<see cref="Offer"/>): the towed one is moved over to the hitch, quickly and past the physics, with those it tows (user), unless something
/// or somebody is in the way. From then on joints hold the bodies together (<see cref="CouplingJoints"/>), which still collide. Towed, a vehicle does
/// nothing of its own: its engine is off, it brakes with the one that pulls the train and its front wheels go where its drawbar points.
/// <para>Whatever puts a vehicle of a train elsewhere (recovered, freed from a rock, a command), those it tows are put at its hitch again, and a towed
/// one at the hitch ahead of it. They come apart by an order while they stand, and by themselves as either is destroyed or removed, as it gets other
/// components that don't fit the other any more, or as only one of them is taken on by a deck.</para>
/// Serial phases.
/// </summary>
internal sealed class VehicleCouplings(VehicleSystem vehicles)
{
    /// <summary>
    /// How far across the ground a drawbar's eye may be from a hitch for the two to be coupled, and how far above or under it (units; 2 m is the user's).
    /// </summary>
    const float Reach = 20, Rise = 15;
    /// <summary>
    /// How fast a vehicle is moved over to a hitch (units per second), and the least and the most time that takes (seconds).
    /// </summary>
    const float MoveSpeed = 30, LeastMove = 0.3f, MostMove = 1.5f;
    /// <summary>
    /// How far a vehicle moves between two looks for what is in its way, and how much smaller than its body it is then, so that what it only touches doesn't
    /// count (units).
    /// </summary>
    const float LookEvery = 2, LookShrink = 1;
    /// <summary>
    /// How far apart a coupled eye and hitch may come before the towed vehicle is put back there (units): joints hold them within hundredths.
    /// </summary>
    const float Slack = 3;
    /// <summary>
    /// The speed from which wheels that turn as casters follow the way they go (units per second): slower, they stay as they are.
    /// </summary>
    const float CasterSpeed = 3;
    /// <summary>
    /// How fast a drawbar sinks back to where it is modelled once it is off a hitch (radians per second).
    /// </summary>
    const float SinkRate = 1;

    #region Who may be coupled

    /// <summary>
    /// The vehicle whose drawbar would go onto the hitch of <paramref name="ahead"/> now: of those in reach the nearest (null: none).
    /// </summary>
    public Vehicle? Offer(Vehicle ahead)
    {
        if (ahead.Definition.Hitch is null || ahead.Towing is not null || !Stands(ahead)) return null;

        Vehicle? nearest = null;
        float least = float.MaxValue;
        foreach (var v in vehicles.All)
            if (Far(ahead, v) is { } far && far < least) (nearest, least) = (v, far);

        return nearest;
    }

    /// <summary>
    /// How far across the ground the eye of <paramref name="v"/>'s drawbar is from the hitch of <paramref name="ahead"/> (units); null where the one
    /// can't go onto the other as they stand.
    /// </summary>
    static float? Far(Vehicle ahead, Vehicle v)
    {
        if (v.Towed || v == ahead.Head || !Fits(ahead.Definition, v.Definition)) return null;

        var apart = InWorld(ahead, ahead.Definition.Hitch!.Position) - InWorld(v, CouplingShape.Eye(v.Definition, v.DrawbarTurn, 0));
        float far = Flat(apart).Length();
        return far <= Reach && MathF.Abs(apart.Y) <= Rise && Stands(v) ? far : null;
    }

    static bool Fits(VehicleDefinition ahead, VehicleDefinition towed) => ahead.Hitch is { } hitch && towed.Drawbar is { } drawbar && hitch.Takes(drawbar);

    /// <summary>
    /// Whether <paramref name="v"/> stands to be coupled: as one that is worked at, not waiting for its turn at a ramp, upright, and none of its train on
    /// its way to a hitch or with a ramp down, whose deck is part of the world and would leave behind what is on it.
    /// </summary>
    static bool Stands(Vehicle v) =>
        VehicleWorkers.Standing(v) && v is { Head.Route.Final: null, Tilt: null, Train.Moving: false } && VehicleRamps.Up(v.Train)
        && !VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.GroundTilt);

    /// <summary>
    /// Why <paramref name="v"/> can't be detached from the one that tows it now, as the player is told (null: it can, or nothing tows it).
    /// </summary>
    public static string? UncoupleRefusal(Vehicle v) =>
        v.Towed && (VehicleExits.Moving(v) || v.Train.Moving) ? Texts.Tr("{1} can't be detached while it is moving.", Name(v)) : null;

    static string Name(Vehicle v) => v.Definition.Text(v.Definition.Name);

    /// <summary>
    /// What <paramref name="v"/> is coupled to, as the display gets it (null: it has nothing to be coupled by).
    /// </summary>
    public CouplingView? View(Vehicle v) => v.Definition is { Hitch: null, Drawbar: null } ? null
        : new CouplingView(v.Coupling?.Ahead.Id ?? VehicleId.None, v.Towing?.Id ?? VehicleId.None, v.Head.Id)
        {
            Offer = Offer(v)?.Id ?? VehicleId.None, Refusal = UncoupleRefusal(v), Lit = VehicleElectrics.LampsOn(v.Head), Turn = v.DrawbarTurn, Tilt = v.DrawbarTilt,
        };

    #endregion

    #region Coupling and uncoupling

    /// <summary>
    /// The order to couple vehicle <paramref name="asked"/> to <paramref name="ahead"/> (none: the one it is offered): it sets off for the hitch with
    /// those it tows, or the player is told why not.
    /// </summary>
    public void Couple(World world, Vehicle ahead, VehicleId asked)
    {
        var towed = Offer(ahead);
        if (!asked.IsNone && towed is not null) towed = vehicles.Find(asked) is { } named && Far(ahead, named) is not null ? named : null;
        if (towed is null || vehicles.Scene is not { } physics)
        {
            world.Post(Texts.Tr("There is nothing near {1} to attach to it.", Name(ahead)));
            return;
        }

        if (Ways(world, physics, ahead, towed) is not { } ways)
        {
            world.Post(Texts.Tr("{1} can't be attached to {2} here: the ground is too uneven.", Name(towed), Name(ahead)));
            return;
        }

        bool blocked = InTheWay(physics, ways);
        if (blocked || Somebody(world, ways))
        {
            world.Post(blocked ? Texts.Tr("{1} can't be attached to {2}: something is in the way.", Name(towed), Name(ahead))
                : Texts.Tr("{1} can't be attached to {2}: somebody is in the way.", Name(towed), Name(ahead)));
            return;
        }

        Release(towed);
        Link(ahead, towed);
        int ticks = Math.Max(1, (int)(Math.Clamp(ways.Max(w => w.Length) / MoveSpeed, LeastMove, MostMove) / world.TickSeconds));
        // None of them is parked until it is there: saved and loaded meanwhile, it is let go and drawn up to the hitch.
        foreach (var way in ways) (way.Vehicle.Coupling!.Move, way.Vehicle.StillTicks) = (new CouplingMove(way.From, way.To, ticks), 0);
        vehicles.Listeners.Coupled(world, ahead.Id, towed.Id);
    }

    /// <summary>
    /// <paramref name="v"/>, about to be towed, has nothing of its own to do any more.
    /// </summary>
    void Release(Vehicle v)
    {
        v.Claim?.End(ClaimEnd.Unable);
        vehicles.Orders.Moves.Withdraw(v);
        VehicleCombat.Claimed(v);
        vehicles.Columns.Forget(v);
        v.Convoy = 0;
        v.Route.Set(null);
    }

    static void Link(Vehicle ahead, Vehicle towed) => (towed.Coupling, ahead.Towing) = (new Coupling(ahead), towed);

    /// <summary>
    /// The order to detach <paramref name="v"/> from the one that tows it: the player is told why not while it moves.
    /// </summary>
    public void Order(World world, Vehicle v)
    {
        if (UncoupleRefusal(v) is { } why) world.Post(why);
        else Uncouple(world, v);
    }

    /// <summary>
    /// Takes <paramref name="v"/> off the hitch it hangs on (nothing when it hangs on none), with those it tows. Its body is let go, to come down on its
    /// own wheels.
    /// </summary>
    public void Uncouple(World world, Vehicle v)
    {
        if (v.Coupling is not { Ahead: var ahead }) return;

        CouplingJoints.Drop(vehicles.Scene!, v);
        (v.Coupling, ahead.Towing) = (null, null);
        v.StillTicks = 0;
        vehicles.Listeners.Uncoupled(world, ahead.Id, v.Id);
    }

    /// <summary>
    /// <paramref name="v"/> got other components: what doesn't fit any more, it on its hitch or another on its own, comes apart before anything goes by how
    /// the two hang together.
    /// </summary>
    public void Refitted(World world, Vehicle v)
    {
        if (v.Coupling is { Ahead: var ahead } && !Fits(ahead.Definition, v.Definition)) Uncouple(world, v);
        if (v.Towing is { } behind && !Fits(v.Definition, behind.Definition)) Uncouple(world, behind);
    }

    /// <summary>
    /// Takes <paramref name="v"/> off both the hitch it hangs on and the drawbar that hangs on its own: it is destroyed or about to be gone.
    /// </summary>
    public void Leave(World world, Vehicle v)
    {
        Uncouple(world, v);
        if (v.Towing is { } behind) Uncouple(world, behind);
    }

    /// <summary>
    /// Couples the loaded vehicles again as <paramref name="towed"/> names them (the id of each towed one and of the one ahead of it, 0: of none); one
    /// whose other is gone, or fits it no more, stands alone, let go to come down on its own wheels.
    /// </summary>
    public void Restore(IEnumerable<(int Towed, int Ahead)> towed)
    {
        foreach (var (id, by) in towed)
        {
            if (by == 0 || vehicles.Find(new VehicleId(id)) is not { Coupling: null, Destroyed: false } v) continue;

            if (vehicles.Find(new VehicleId(by)) is { Towing: null, Destroyed: false } ahead && ahead.Head != v && Fits(ahead.Definition, v.Definition)) Link(ahead, v);
            else v.StillTicks = 0;
        }
    }

    #endregion

    #region The way over

    /// <summary>
    /// How a vehicle stands now and how it will at the hitch.
    /// </summary>
    sealed record Way(Vehicle Vehicle, Stand From, Stand To)
    {
        /// <summary>
        /// How far its middle, its nose or its tail goes, whichever goes furthest (units).
        /// </summary>
        public float Length { get; } = new[] { -1, 0, 1 }.Max(end =>
        {
            var at = new Vector3(0, 0, end * Vehicle.Definition.Size.Z / 2);
            return Vector3.Distance(From.World(at), To.World(at));
        });

        /// <summary>
        /// Where it is on its way there, every <see cref="LookEvery"/> units.
        /// </summary>
        public IEnumerable<Stand> Along()
        {
            int looks = Math.Max(1, (int)MathF.Ceiling(Length / LookEvery));
            for (int i = 1; i <= looks; i++) yield return Stand.Between(From, To, (float)i / looks);
        }
    }

    /// <summary>
    /// The ways of <paramref name="towed"/> to the hitch of <paramref name="ahead"/> and of those behind it after it; null where the ground doesn't let one
    /// of them stand there.
    /// </summary>
    static List<Way>? Ways(World world, VehiclePhysics physics, Vehicle ahead, Vehicle towed)
    {
        var ways = new List<Way>();
        var (before, at) = (ahead, Stand.Of(ahead));
        foreach (var v in towed.Train)
        {
            var was = Stand.Of(v);
            var ball = at.World(before.Definition.Hitch!.Position);
            float heading = v == towed ? CouplingShape.Toward(v, was, ball) : CouplingShape.Heading(was);
            if (CouplingShape.AtHitch(before, at, v, was, heading, Ground(world, physics, v, ball.Y, ahead.Train, towed.Train)) is not { } to) return null;

            ways.Add(new Way(v, was, to));
            (before, at) = (v, to);
        }

        return ways;
    }

    /// <summary>
    /// The ground as <paramref name="v"/> stands on it at about <paramref name="near"/>: that of the scene, past the vehicles of the
    /// <paramref name="trains"/>; where the scene isn't built, the world's.
    /// </summary>
    static GroundAt Ground(World world, VehiclePhysics physics, Vehicle v, float near, params ReadOnlySpan<Train> trains)
    {
        var ids = new HashSet<int>();
        foreach (var train in trains)
            foreach (var one in train) ids.Add(one.Id.Value);

        return (x, z) => physics.Floor(x, z, near, v.Id.Value, ids)?.Y ?? world.Walkability.GroundHeight(x, z, near);
    }

    /// <summary>
    /// Whether anything stands where the vehicles of <paramref name="ways"/> would go: something built or grown, or another vehicle, the one they are coupled
    /// to too. What they have in common with each other on the way doesn't count, nor does the bare ground.
    /// </summary>
    static bool InTheWay(VehiclePhysics physics, List<Way> ways)
    {
        var moved = ways.Select(w => w.Vehicle.Id.Value).ToHashSet();
        foreach (var way in ways)
        {
            var d = way.Vehicle.Definition;
            foreach (var at in way.Along())
                foreach (var box in d.Boxes.Prepend(new BodyBox(Vector3.Zero, d.Size)))
                {
                    var half = box.Size / 2 - new Vector3(LookShrink);
                    if (half is { X: > 0, Y: > 0, Z: > 0 } && physics.Blocked(half, new RigidPose(at.World(box.Centre), at.Rotation), way.Vehicle.Id.Value, moved)) return true;
                }
        }

        return false;
    }

    /// <summary>
    /// Whether the vehicles of <paramref name="ways"/> would go over anybody, standing or down: the physics know nothing of them.
    /// </summary>
    static bool Somebody(World world, List<Way> ways)
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Riding: null, Deck: null } cold) continue;

            var at = hot.Position;
            float round = MathF.Max(0, Combat.CombatSteering.Radius(cold) - LookShrink);
            if (ways.Any(way => way.Along().Any(stand => VehicleCollisions.Meets(way.Vehicle.Definition, stand, at, round)))) return true;
        }

        return false;
    }

    #endregion

    #region Each tick

    /// <summary>
    /// Before the bodies are held or let go: the trains a deck took a part of come apart, those on their way over to a hitch go a tick further, those that
    /// lost it are put back there, and what every towed vehicle does.
    /// </summary>
    public void Step(World world)
    {
        foreach (var v in vehicles.All)
            if (v.Coupling is { Ahead: var ahead } && v.Carrier?.Vehicle != ahead.Carrier?.Vehicle) Uncouple(world, v);

        foreach (var head in vehicles.All)
        {
            if (head.Towed) continue;

            // Left alone, a trailer's axle stays turned as it was.
            if (head.Definition is { Drawbar.Steers: true, Power.Source: PowerSource.None, MaxSteer: > 0 and var most }) head.Input = head.Input with { Steer = head.DrawbarTurn / most };
            foreach (var v in head.Train)
                if (v.Towed) Tow(world, v, head);
        }
    }

    void Tow(World world, Vehicle v, Vehicle head)
    {
        var coupling = v.Coupling!;
        if (coupling is { Move: { } move, Astray: false })
        {
            var was = Stand.Of(v);
            Put(v, move.Next(), Vector3.Zero);
            Roll(v, was);
            if (move.Done)
            {
                coupling.Move = null;
                Settled(v);
            }
        }

        // The one ahead may have been put elsewhere since it set off: joined across such a gap the two were torn about and wrecked.
        if (coupling.Astray || coupling.Move is null && v.Carrier is null && Off(v) > Slack) Return(world, v);

        v.Input = new DriveInput(0, head.Input.Brake, v.Definition.MaxSteer is > 0 and var most ? Math.Clamp(Aside(v) / most, -1, 1) : 0);
    }

    /// <summary>
    /// How far <paramref name="v"/>'s wheels that steer are to be turned as it is towed (radians): as its drawbar has the axle, or where that doesn't steer them
    /// as casters, the way the axle goes. Turned as the one ahead is headed instead, they scrubbed a quarter of the way sideways in a bend.
    /// </summary>
    float Aside(Vehicle v)
    {
        var d = v.Definition;
        if (d.Drawbar!.Steers) return v.DrawbarTurn;

        var (axle, steered) = (Vector3.Zero, 0);
        foreach (var wheel in d.Wheels)
            if (wheel.Steers) (axle, steered) = (axle + wheel.Mount, steered + 1);

        if (steered == 0) return 0;

        var velocity = vehicles.Scene!.Simulation.Bodies[v.Body].Velocity;
        var going = Vector3.Transform(velocity.Linear + Vector3.Cross(velocity.Angular, Vector3.Transform(axle / steered - d.CentreOfMass, v.Rotation)), Quaternion.Conjugate(v.Rotation));
        return MathF.Abs(going.Z) > CasterSpeed ? MathF.Atan(going.X / going.Z) : v.Input.Steer * d.MaxSteer;
    }

    /// <summary>
    /// How far <paramref name="v"/>'s drawbar is from reaching the hitch it hangs on (units).
    /// </summary>
    static float Off(Vehicle v)
    {
        var (d, ahead) = (v.Definition, v.Coupling!.Ahead);
        var bar = d.Drawbar!;
        var ball = Local(v, InWorld(ahead, ahead.Definition.Hitch!.Position));
        return bar.Steers ? MathF.Abs(Vector3.Distance(ball, bar.Pivot) - bar.Length) : Vector3.Distance(ball, CouplingShape.Eye(d, 0, CouplingShape.Raise(ahead.Definition, d)));
    }

    /// <summary>
    /// Puts <paramref name="v"/> back at the hitch it hangs on, or there at once when it was still on its way, headed as it was or else straight behind it,
    /// and going as the one ahead does. Where the ground lets it do neither it comes off.
    /// </summary>
    void Return(World world, Vehicle v)
    {
        var ahead = v.Coupling!.Ahead;
        var (at, was) = (Stand.Of(ahead), Stand.Of(v));
        var ground = Ground(world, vehicles.Scene!, v, at.World(ahead.Definition.Hitch!.Position).Y, v.Train);
        if ((CouplingShape.AtHitch(ahead, at, v, was, CouplingShape.Heading(was), ground) ?? CouplingShape.AtHitch(ahead, at, v, at, CouplingShape.Heading(at), ground)) is not { } to)
        {
            Uncouple(world, v);
            return;
        }

        (v.Coupling.Astray, v.Coupling.Move) = (false, null);
        Put(v, to, v.Held ? Vector3.Zero : ahead.Velocity);
        Settled(v);
        // Those it tows follow it there.
        if (v.Towing is { } behind) behind.Coupling!.Astray = true;
    }

    /// <summary>
    /// Sets the body of <paramref name="v"/> to stand as <paramref name="to"/>, going <paramref name="velocity"/>.
    /// </summary>
    void Put(Vehicle v, in Stand to, Vector3 velocity)
    {
        var physics = vehicles.Scene!;
        CouplingJoints.Drop(physics, v);
        var body = physics.Simulation.Bodies[v.Body];
        body.Pose = new RigidPose(to.World(v.Definition.CentreOfMass), to.Rotation);
        body.Velocity = new BodyVelocity(velocity);
        (v.Position, v.Rotation) = (to.Position, to.Rotation);
        Point(v, to.Turn, to.Tilt);
    }

    /// <summary>
    /// <paramref name="v"/> was put where it stands: that was no jolt, it isn't parked yet, and the room round it is looked at again.
    /// </summary>
    static void Settled(Vehicle v)
    {
        v.Crash.Clear();
        (v.StillTicks, v.RoomChecked) = (0, null);
    }

    /// <summary>
    /// Turns the wheels of <paramref name="v"/> as far as it came since it stood as <paramref name="was"/>.
    /// </summary>
    static void Roll(Vehicle v, in Stand was)
    {
        float along = Vector3.Dot(v.Position - was.Position, v.Forward);
        for (int i = 0; i < v.Wheels.Length; i++) v.Wheels[i].Spin = (v.Wheels[i].Spin + along / v.Definition.Wheels[i].Radius) % MathF.Tau;
    }

    /// <summary>
    /// Points the drawbar of <paramref name="v"/>, and one that steers its axle with it.
    /// </summary>
    public static void Point(Vehicle v, float turn, float tilt)
    {
        v.DrawbarTilt = tilt;
        if (v.Definition.Drawbar is not { Steers: true }) return;

        v.DrawbarTurn = Math.Clamp(turn, -v.Definition.MaxSteer, v.Definition.MaxSteer);
        for (int i = 0; i < v.Wheels.Length; i++)
            if (v.Definition.Wheels[i].Steers) v.Wheels[i].Steer = v.DrawbarTurn;
    }

    /// <summary>
    /// Right before the bodies move: joins those that are free to.
    /// </summary>
    public void Join()
    {
        foreach (var v in vehicles.All)
            if (v.Coupling is { Move: null, Joints.Count: 0, Ahead.Held: false } && !v.Held) CouplingJoints.Make(vehicles.Scene!, v);
    }

    /// <summary>
    /// After the bodies moved: every drawbar points at its hitch, or sinks back when it is off one; one that steers a vehicle which drives itself turns
    /// with its wheels.
    /// </summary>
    public void Settle(float seconds)
    {
        foreach (var v in vehicles.All)
        {
            var d = v.Definition;
            if (d.Drawbar is not { } bar) continue;

            if (v.Coupling is { Ahead: var ahead } coupling)
            {
                if (coupling.Move is not null) continue;

                var (turn, tilt) = bar.Steers ? CouplingShape.Aim(d, Local(v, InWorld(ahead, ahead.Definition.Hitch!.Position))) : (0, CouplingShape.Raise(ahead.Definition, d));
                Point(v, turn, tilt);
                continue;
            }

            v.DrawbarTilt = MathF.CopySign(MathF.Max(0, MathF.Abs(v.DrawbarTilt) - SinkRate * seconds), v.DrawbarTilt);
            if (!bar.Steers || d.Power.Source == PowerSource.None) continue;

            for (int i = 0; i < v.Wheels.Length; i++)
                if (d.Wheels[i].Steers)
                {
                    v.DrawbarTurn = v.Wheels[i].Steer;
                    break;
                }
        }
    }

    #endregion
}
