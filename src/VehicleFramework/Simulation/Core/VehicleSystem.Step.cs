using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The tick: its systems in their order (<see cref="Step"/>), and what they don't do themselves of each vehicle before the physics
/// (<see cref="Prepare"/>), in it (<see cref="StepOne"/>) and after it (<see cref="Settle(World, Vehicle)"/>).
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// Ticks a vehicle stands still with nobody taking it anywhere before it parks (its body held until it is driven again).
    /// </summary>
    internal const int ParkTicks = 60;

    /// <summary>
    /// Physics steps per tick (each of the solver's two substeps).
    /// </summary>
    const int Steps = 2;

    /// <summary>
    /// How fast a broken vehicle's speed dies away (per second; engine choice: to a tenth in about 0.8 s).
    /// </summary>
    const float BrokenStop = 3;
    const int ForgetEveryTicks = 60;

    /// <summary>
    /// The serial step: the riders checked, the walks to seats, the bodies stepped on their wheels and drivers, their hits on characters, the riders
    /// kept at their seats and unused tiles dropped.
    /// </summary>
    public void SlowWorld(World world)
    {
        _stepping = true;
        try
        {
            Step(world);
        }
        finally
        {
            _stepping = false;
        }

        Changes();
    }

    /// <summary>
    /// The systems of a tick in their order, each for all vehicles before the next: what one finds is what the ones after it go by, in this tick, so
    /// the order is part of the simulation's outcome. A world without vehicles has only orders, walks and shells.
    /// </summary>
    void Step(World world)
    {
        _strays.Step(world);
        _loadedFuel.Step(world);
        Orders.Step(world);
        SeatJobs.Step(world);
        Exits.Step(world, this);
        Spaces.Publish(world, _vehicles, Horns);   // where the bodies ended last tick, for this tick's movement
        VehicleCharging.Step(world, this, _vehicles);
        if (_vehicles.Count == 0)
        {
            StepShells(world);
            return;
        }

        long started = CombatTrace.On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        Sieges.Step(world);
        if (CombatTrace.On) CombatTrace.SiegeTime += System.Diagnostics.Stopwatch.GetTimestamp() - started;
        Repairs.Step(world);
        Refuels.Step(world);
        Refills.Step(world);

        Lead(world, Paths(world));
        int budget = TileBudget;
        // All of a train before any of it is driven: whoever pulls it makes the electricity for what the others have aboard.
        foreach (var v in _vehicles)
            if (v.InTrain) Man(world, v);
        foreach (var v in _vehicles) Prepare(world, v, ref budget);
        Couplings.Step(world);
        foreach (var v in _vehicles)
            if (v is { Towing: not null, Towed: false }) HoldOrFree(world, v);
        StepBodies(world);
        FollowUp(world);
    }

    /// <summary>
    /// Where the vehicles go and how fast they may, before each one's driver is asked: given-up orders, the mods' claims, the combat AI, columns,
    /// convoys and wedges, and keeping clear of each other.
    /// </summary>
    void Lead(World world, VehiclePaths paths)
    {
        // An order given up when a search answered: its column stops with it, before the column would take the vehicle out.
        foreach (var v in _vehicles)
            if (v.Route.Failure != RouteFailure.None) GiveUp(world, v);

        // One whose claim ends here is the combat AI's in the same tick.
        foreach (var v in _vehicles) v.Claim?.Step();

        // The combat AI reads the tip too: last tick's, or none after a load, made a loaded world's first plans differ.
        foreach (var v in _vehicles) v.Tip = Columns.Tip(v) ?? Stability.Tip(v);
        long started = CombatTrace.On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        Combat.Step(world, _vehicles, Map);
        if (CombatTrace.On) CombatTrace.AiTime += System.Diagnostics.Stopwatch.GetTimestamp() - started;

        foreach (var lost in VehicleConvoys.Check(_vehicles, Wedges))
            if (Halt(world, lost, "can't go on")) world.Post(HaltText(world, lost));
        VehicleBoiler.Await(_vehicles);
        SpeedLimits.Step(_vehicles, CharacterSpeeds);
        Columns.Step(world, _vehicles, paths.Map, paths.TerrainAt, world.TickSeconds, CharacterSpeeds);
        VehicleConvoys.Step(world, _vehicles, Columns, Wedges, CharacterSpeeds);
        foreach (var (lost, text) in Wedges.Step(_vehicles, world.TickSeconds, v => Who(world, v)))
        {
            world.Post(text);
            Halt(world, lost, "its flight stopped");
        }

        HullEvasion.Run(_vehicles, Columns, world.TickSeconds);
        GroundAvoidance.Run(_vehicles, Map, Columns, world.TickSeconds);

        GroundMap? Map(Vehicle v) => v.Definition.Medium == VehicleMedium.Ground ? paths.MapFor(v, _vehicles) : null;
    }

    /// <summary>
    /// The physics of the tick: what is about to be run into let go, the hulls' share of the waves, then the steps.
    /// </summary>
    void StepBodies(World world)
    {
        foreach (var v in _vehicles)
            if (!v.Held) Ram(world, v, _physics!.Simulation.Bodies[v.Body].Velocity);
        Couplings.Join();

        foreach (var v in _vehicles)
            if (v.Definition.Medium == VehicleMedium.Water) Calm(world, v);

        foreach (var v in _vehicles)
        {
            // A wreck has lost its wheels.
            if (v.Definition.Balance is not null) _physics!.Lay(v, v.Down && !v.Destroyed);
            if (v.Walk is { } walk)
                _physics!.SetTumbles(v.Body, walk.Toppling || walk.Fallen && _physics.Simulation.Bodies[v.Body].Velocity.Angular.LengthSquared() >= SlideSpin * SlideSpin);
        }

        float dt = world.TickSeconds / Steps;
        var surfaces = new VehicleDynamics.Surfaces(_ground, world.Walkability);
        foreach (var v in _vehicles) BlownBodies.Mend(_physics!, v);
        for (int step = 0; step < Steps; step++)
        {
            foreach (var v in _vehicles)
                if (!v.Held) StepOne(v, surfaces, v.Watts, dt, (world.Tick + step / (float)Steps) * world.TickSeconds, world.Tick + step / (double)Steps);

            foreach (var v in _vehicles) BlownBodies.Mend(_physics!, v);
            _physics!.Step(dt);
            foreach (var v in _vehicles) BlownBodies.Mend(_physics!, v);
            foreach (var v in _vehicles)
                if (v.Limbs is { } limbs && v.Walk is { } walk) limbs.Follow(v, _physics, walk);
        }
    }

    /// <summary>
    /// What follows from how the bodies moved: fuel, hits on characters, where everybody aboard is now, weapons, and the damage of water, fire and
    /// blasts.
    /// </summary>
    void FollowUp(World world)
    {
        foreach (var v in _vehicles)
        {
            VehicleFuel.Step(world, v);
            VehicleCharging.Charge(world, v);
        }

        foreach (var v in _vehicles) VehicleWater.Step(world, v);
        foreach (var v in _vehicles) _collisions.Step(world, v, _physics!);
        foreach (var v in _vehicles) _legs.Step(world, this, v, _vehicles, _physics!);
        foreach (var v in _vehicles) Settle(world, v);
        Couplings.Settle(world.TickSeconds);
        if (RouteTrace.On && Waves is not null)
            foreach (var v in _vehicles)
                if (v.Definition.Medium == VehicleMedium.Water && !v.Destroyed) TraceSea(world, v);
        foreach (var v in _vehicles) _weapons.Step(world, v);
        StepShells(world);
        foreach (var v in _vehicles) VehicleFlooding.Step(world, this, v);
        foreach (var v in _vehicles) Burn(world, v);
        foreach (var v in _vehicles) _blasts.Step(world, this, _physics!, v);
        Falls.Step(world, _data);
        _obstacles.Step(world, _vehicles, _physics!);
        _physics!.Tiles.Sweep(world.Tick);
        if (world.Tick % ForgetEveryTicks == 0)
        {
            _collisions.Forget(world.Tick);
            _legs.Forget(world.Tick);
        }
    }

    VehiclePaths Paths(World world)
    {
        // Without the game's data the world is not the game's (the tests' flat one): its searches read no heightmap of the install.
        return _paths ??= new VehiclePaths(world.Walkability, Environment(world), _ground, _data?.Roads, _synchronousPaths, heightmap: _data is not null) { SearchLimit = SearchLimit };
    }

    void StepShells(World world)
    {
        VehicleId[] hulls = Waves is null || Shells.Count == 0 ? [] : [.. _vehicles.Where(v => v.Definition.Medium == VehicleMedium.Water && !v.Destroyed).Select(v => v.Id)];
        var water = new ShellWater(world.Walkability, Waves, hulls, world.Tick);
        Shells.Step(world, ShellCover, water, (shell, point, shooter) => Burst(world, shell.Definition.Blast, point, shooter, VehicleShells.Key(shell.Id)));
    }

    /// <summary>
    /// One physics step of <paramref name="v"/> at the world's <paramref name="ticks"/>; a hull floats on the waves as they are then.
    /// </summary>
    void StepOne(Vehicle v, VehicleDynamics.Surfaces surfaces, float watts, float dt, float time, double ticks)
    {
        // Broken: it stops hard, whatever its wheels or hull do; one in the air falls, one that is towed rolls.
        if (v is { Broken: true, Airborne: false, Towed: false } && _world!.Tick >= v.ThrownUntil) _physics!.Simulation.Bodies[v.Body].Velocity.Linear *= MathF.Exp(-BrokenStop * dt);

        if (v.Definition.Medium == VehicleMedium.Air) FlightDynamics.Step(v, _physics!, surfaces, dt, time);
        else if (v.Definition.Medium == VehicleMedium.Water) HullDynamics.Step(v, _physics!, v.Input, watts, dt, Afloat(v), HullSea.For(v, Waves, ticks, _world!.TickSeconds));
        else if (v.Definition.Walker is not null) WalkerDynamics.Step(v, _physics!, surfaces, v.Input, watts, dt);
        else VehicleDynamics.Step(v, _physics!, surfaces, v.Input, watts, dt, _cheats.Contains(VehicleCheat.MaxGrip));
    }

    /// <summary>
    /// How long a destroyed hull takes to fill (seconds).
    /// </summary>
    const float SinkSeconds = 12;

    /// <summary>
    /// The share of its buoyancy <paramref name="v"/>'s hull has: all of it until it is destroyed, then less
    /// evenly over <see cref="SinkSeconds"/> from its blast to none (a loaded wreck: none), so it sinks.
    /// </summary>
    float Afloat(Vehicle v) =>
        !v.Destroyed ? 1 : v.WreckedTick < 0 ? 0 : Math.Clamp(1 - (_world!.Tick - v.WreckedTick) * _world.TickSeconds / SinkSeconds, 0, 1);

    /// <summary>
    /// One vehicle before the physics, each part going by what those before it found: what it is and who is aboard, the scene round it, its drive,
    /// and whether its body is held (a train's once all of it is through here).
    /// </summary>
    void Prepare(World world, Vehicle v, ref int budget)
    {
        if (!v.InTrain) Man(world, v);
        CoverRound(world, v, ref budget);
        VehicleRamps.Move(world, v, world.TickSeconds);
        RunAground(world, v);
        Drive(world, v);
        if (!v.InTrain) HoldOrFree(world, v);
        if (RouteTrace.On) RouteTrace.Shuffle(v, world.Tick);
    }

    /// <summary>
    /// What <paramref name="v"/> is now and who is aboard: fitted to its components, upright or down, its riders, deck passengers and cargo, and
    /// the power and the weight that come of them.
    /// </summary>
    void Man(World world, Vehicle v)
    {
        SeatWaiting(world, v);
        VehicleFitting.Sync(world, this, _physics!, v);
        Throws.Tip(world, v);
        GetUp(world, v);
        VehicleExits.Stamp(world, v);
        CheckRiders(world, v);
        v.Watts = Watts(world, v);
        VehicleDecks.Gather(world, v);
        VehicleWeights.Update(world, _physics!, v, _vehicles, Fuels, _components);
        bool closed = v.DeckClosed;
        VehicleCargo.Gather(world, v);
        if (v.DeckClosed && !closed && v.Cargo.Count > 0) (v.StowedAt, v.StowedGeneration) = (world.Tick, _environment!.Generation);
        VehicleLoads.Check(this, _physics!, v);
    }

    /// <summary>
    /// A beaching hull that came to touch the ground: its move ends there (not one steered by hand); on a convoy's way, the convoy stops for it.
    /// </summary>
    void RunAground(World world, Vehicle v)
    {
        bool aground = Aground(world, v);
        if (aground && !v.Aground && v.Route.Goal is not null && !v.Route.Steering)
        {
            if (Columns.Sailing(v)) v.Route.Fail(RouteFailure.Aground);
            else v.Route.Arrive(v);
        }

        v.Aground = aground;
    }

    /// <summary>
    /// What moves <paramref name="v"/> this tick: an order it can't carry out refused, its engine, its electricity and what that makes, then what
    /// its driver or pilot wants of it (<see cref="Vehicle.Input"/>) and the ways it asks for.
    /// </summary>
    void Drive(World world, Vehicle v)
    {
        var map = v.Definition.Medium == VehicleMedium.Ground ? _paths!.MapFor(v, _vehicles) : null;
        bool sent = v.Route.Goal is not null || v.Route.Final is not null;
        if (v.Definition.Powerless && sent) Refuse(world, v, PowerlessText(v.Definition));
        else if (sent && DryText(v) is { } dry) Refuse(world, v, dry);
        else if (sent && (v.PluggedIn is not null || v.Towed)) Refuse(world, v, VehicleOrders.TiedText(v));
        bool night = Night(world), runs = VehicleEngines.Step(world, v, night);
        VehicleElectrics.Step(world, v, runs, night);
        v.Attainable = v.Definition.Medium == VehicleMedium.Water ? HullDynamics.Attainable(v.Definition, v.Watts, v.Mass) : TopSpeeds.Attainable(v);
        if (v.Boiler is { Ready: false })
        {
            // What it makes is counted with its steam up; until then its engine gives nothing. Let go under direct control meanwhile it is done with
            // that point, as its driver would be, who isn't asked yet.
            v.Watts = 0;
            if (v.Route.Steering && v.Route.SinceOrder > PlayerMoves.ClickSeconds) v.Route.Arrive(v);
        }

        VehicleDeckRoutes.Follow(world, this, v);
        v.Route.SinceOrder += PlayerSeconds(world);
        v.Input = v.Flight is not null ? FlightPilot.Fly(world, this, _physics!, v, world.TickSeconds)
            : v.Driver.IsNone || v.Broken || !v.Definition.Operable || !runs || v.Awaits || !VehicleRamps.Up(v.Train) || v.Tied ? DriveInput.Hold
            : HullAground.Refloat(world, v, Grounded) ?? v.Manual ?? VehicleDriver.Drive(v, world.TickSeconds, map, v.Definition.Medium == VehicleMedium.Water ? _bed ??= _paths!.TerrainAt : null);
        VehicleExits.Stamp(world, v);
        if (v.Route.Goal is null && v.Route.Final is not null) VehicleDeckRoutes.Plan(world, this, v);   // a stage ended (or waits for its turn): the next one
        _paths!.Ask(v, _vehicles, world.Tick);
        if (v.Route.Failure != RouteFailure.None) GiveUp(world, v);
    }

    /// <summary>
    /// The drive's power now, in watts: an engine's own; a manual one's the work of its driver and of every other
    /// rider of a walking seat, each by its own strength (0 with nobody at it).
    /// </summary>
    static float Watts(World world, Vehicle v)
    {
        var d = v.Definition;
        if (d.Power.Source == PowerSource.Engine) return d.Power.Watts;

        float watts = 0;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (s != d.DriverSeat && !d.Seats[s].Walks || v.Passive[s]) continue;
            if (world.Characters.TryResolveNext(v.Riders[s], out int slot)) watts += d.Power.WattsFor(world.Characters.Cold(slot)?.Stats?.Strength ?? 0);
        }

        return watts;
    }

    /// <summary>
    /// Whether a hull that beaches (<see cref="WaterHull.Beaches"/>) touches the ground: the terrain within <see cref="GroundTouch"/> of a point of
    /// its body box's bottom (its corners, edge middles and middle). Its move ends when it comes to touch it, not while it leaves the shore it
    /// touched.
    /// </summary>
    static bool Aground(World world, Vehicle v) => v.Definition is { Medium: VehicleMedium.Water, Hull.Beaches: true } && Grounded(world, v);

    /// <summary>
    /// Hull <paramref name="v"/>'s room round it, looked at again every <see cref="HullRoom.Every"/> ticks (staggered by its id), and its share
    /// of the sea's waves by it (<see cref="HullSea"/>).
    /// </summary>
    void Calm(World world, Vehicle v)
    {
        VehicleAnchors.Step(world, v, world.TickSeconds);
        if (v.Destroyed) v.Room = float.PositiveInfinity;
        else if ((world.Tick + v.Id.Value) % HullRoom.Every == 0) v.Room = HullRoom.Of(_physics!, v);
        HullSea.Step(v, _vehicles, Orders.Boarding.Boards(v.Id), world.TickSeconds, Waves, world.Tick);
    }

    /// <summary>
    /// A hull's ride on the waves for <c>tools/hullplot.py --sea</c>: its bottom's height and the waves' under its middle over the water's level
    /// (as it reads them, its share in), its pitch and roll (degrees), its screw's immersion, its share of the waves, its speed, its jolt (g),
    /// whether it has waves to read, the sea's roughness (units) and the speed its driver takes it at in that sea (<see cref="SeaFeel.Safe"/>,
    /// what it makes when that does not hold it).
    /// </summary>
    void TraceSea(World world, Vehicle v)
    {
        var forward = v.Forward;
        var right = Vector3.Transform(Vector3.UnitX, v.Rotation);
        float bottom = v.Position.Y - v.Definition.Size.Y / 2 - WorldWater.Height;
        float surface = HullSea.For(v, Waves, world.Tick, world.TickSeconds).At(v.Position.X, v.Position.Z).Height - WorldWater.Height;
        RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"hull-sea {v.Definition.Id}#{v.Id.Value} {world.Tick} {bottom:0.00} {surface:0.00} {MathF.Asin(Math.Clamp(forward.Y, -1, 1)) * 180 / MathF.PI:0.0} {MathF.Asin(Math.Clamp(right.Y, -1, 1)) * 180 / MathF.PI:0.0} {v.Immersion:0.00} {v.SeaShare:0.00} {v.Speed:0.0} {v.Crash.Last:0.00} {(v.WavesCovered ? 1 : 0)} {HullSea.Roughness(v):0.00} {MathF.Min(SeaFeel.Safe(v), v.Makes):0.0}"));
    }

    /// <summary>
    /// After the step: a vehicle on a closed deck put where its carrier has it, the body's pose and speed taken back, the riders put at their seats,
    /// those on its deck and its cargo carried and its ramp's plate placed.
    /// </summary>
    void Settle(World world, Vehicle v)
    {
        VehicleLoads.Carry(this, _physics!, v);
        v.Tilt?.Step(_physics!, v, world.TickSeconds);
        var body = _physics!.Simulation.Bodies[v.Body];
        BlownBodies.Mend(v, body);

        v.Rotation = body.Pose.Orientation;
        v.Position = body.Pose.Position - Vector3.Transform(v.Definition.CentreOfMass, v.Rotation);
        if (!v.Paused)
        {
            v.Speed = Vector3.Dot(body.Velocity.Linear, v.Forward);
            v.GroundSpeed = new Vector2(body.Velocity.Linear.X, body.Velocity.Linear.Z).Length();
            v.Velocity = body.Velocity.Linear;
        }

        var touch = _physics.TakeTouch(v.Body);
        v.Touching = touch.Touched;
        v.TouchingVehicle = touch.Vehicle;
        // A standing walker's bounce and sway are its gait's, not crashes: only what was done to it counts.
        bool walking = v.Walk is { Toppling: false, Fallen: false };
        // A standing walker's turn is set on rails as its gait is: its seats are read with the body's motion alone.
        if (walking) _crashes.Step(world, this, v, body.Velocity.Linear - v.Walk!.Own, touch, walking);
        else _crashes.Step(world, this, v, body.Velocity.Linear, body.Velocity.Angular, body.Pose.Orientation, touch);
        if (RouteTrace.On && (v.Definition.Balance is not null || Stability.Across(v.Tip) is not null) && !v.Held) RouteTrace.Balance(v, world.Tick);
        if (RouteTrace.On && v.Walk is { } gait && !v.Held) RouteTrace.Walk(v, gait, world.Tick);
        VehicleRiders.Track(world, v);

        // Not the walkers: they are put at their places before the tick's animation (VehicleWalkers), so that it sees them move.
        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Definition.Seats[s].Walks && world.Characters.TryResolveNext(v.Riders[s], out int slot)) VehicleRiders.Keep(world, v, s, slot);

        VehicleDecks.Carry(world, v, body.Velocity, body.Pose.Position, world.TickSeconds, WaterOf(world, v));
        VehicleCargo.Carry(world, v);
        Plate(v, body);
    }

    /// <summary>
    /// The ramps' plates in the physics scene where they are drawn now, moving with the body: the other vehicles drive up them and are swept by
    /// them.
    /// </summary>
    void Plate(Vehicle v, BepuPhysics.BodyReference body)
    {
        var motion = body.Velocity;
        for (int i = 0; i < v.Ramps.Length; i++)
        {
            var state = v.Ramps[i];
            if (VehicleRamps.PlateBox(v, i) is { } plate)
            {
                var moving = new BepuPhysics.BodyVelocity(motion.Linear + Vector3.Cross(motion.Angular, plate.Centre - body.Pose.Position), motion.Angular);
                _physics!.SetPlate(ref state.Plate, v.Id.Value, plate.Size, new BepuPhysics.RigidPose(plate.Centre, plate.Rotation), moving);
            }

            // The ramp's gate, a box of the same kind: it closes the deck's gap to the other vehicles while it stands.
            if (VehicleRamps.GateBox(v, i) is { } gate)
            {
                var moving = new BepuPhysics.BodyVelocity(motion.Linear + Vector3.Cross(motion.Angular, gate.Centre - body.Pose.Position), motion.Angular);
                _physics!.SetPlate(ref state.Gate, v.Id.Value, gate.Size, new BepuPhysics.RigidPose(gate.Centre, gate.Rotation), moving);
            }
        }
    }

    /// <summary>
    /// The terrain's ground type a wheel finds at (x, z) where it is <paramref name="steepness"/> steep (dirt while its maps load).
    /// </summary>
    internal GroundType GroundAt(float x, float z, float steepness) => _ground.Terrain(x, z, steepness) ?? GroundType.Dirt;
}
