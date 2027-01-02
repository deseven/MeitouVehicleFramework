using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The commands that come in at the start of a tick, and while the game is paused: what each does to its vehicle. The orders to riders are taken
/// before them (<see cref="VehicleOrders"/>).
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// The tick's commands with the riders' orders taken out (see <see cref="VehicleOrders.Take"/>); serial, the table in its inputs phase.
    /// </summary>
    public IReadOnlyList<SimCommand> Take(World world, IReadOnlyList<SimCommand> commands) => Orders.Take(world, commands);

    /// <summary>
    /// This tick's spawn and removal commands, then the path answers. While paused (<see cref="IPausedCommandHandler"/>) only the commands
    /// marked <see cref="IPausedCommand"/> come, the components and the lights, beside the game's own interface commands: after any of
    /// them the vehicles are fitted to their components, so one moved by hand in the paused game is followed at once.
    /// </summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        _world = world;
        foreach (var v in _vehicles) VehicleCargo.KeepCages(world, v);
        foreach (var command in commands) Switch(world, command);

        // The game's own commands move items too (a component dragged in or out of a slot), also while paused, when no tick follows.
        if (commands.Count > 0 && _physics is { } physics)
        {
            _stepping = true;
            try
            {
                foreach (var v in _vehicles) VehicleFitting.Sync(world, this, physics, v);
            }
            finally
            {
                _stepping = false;
            }
        }

        Changes();
        _paths?.Answer(_vehicles);
    }

    /// <summary>
    /// What the player's interface sends about a vehicle (<c>VehicleSwitches.cs</c>); any other command is looked for among the dev tools'.
    /// </summary>
    void Switch(World world, SimCommand command)
    {
        switch (command)
        {
            case RampOrder ramp when Find(ramp.Vehicle) is { } v:
                VehicleRamps.Order(world, v, ramp.Lower, ramp.Ramp);
                break;
            case AnchorOrder anchor when Find(anchor.Vehicle) is { } v:
                VehicleAnchors.Order(world, v, anchor.Drop, _rolls);
                break;
            case VehicleLightsOrder lights when Find(lights.Vehicle) is { } v:
                v.LightsOff = lights.Off;
                break;
            case KeepSteam keep when Find(keep.Vehicle) is { Destroyed: false, Boiler: { } boiler }:
                boiler.Keep = keep.On;
                break;
            case PlugVehicle plug when Find(plug.Vehicle) is { } v:
                VehicleCharging.Order(world, this, v, plug.On);
                break;
            case DrawWater draw when Find(draw.Vehicle) is { } v:
                VehicleWater.Order(world, v, draw.On);
                break;
            case CoupleVehicle couple when Find(couple.Vehicle) is { } v:
                Couplings.Couple(world, v, couple.Towed);
                break;
            case UncoupleVehicle uncouple when Find(uncouple.Towed) is { } v:
                Couplings.Order(world, v);
                break;
            case FlightModeOrder mode when Find(mode.Vehicle) is { Flight: { } flight } v:
                // Taken from a mod it lands where it is, as from the combat AI.
                bool claimed = v.Claim is not null;
                v.Claim?.End(ClaimEnd.Ordered);
                Combat.Ordered(world, v, mode.Mode);
                SetMode(flight, mode.Mode);
                if (claimed && mode.Mode == FlightMode.Land) flight.LandAsked = true;
                break;
            case SetSpeedLimit limit when Find(limit.Vehicle) is { Destroyed: false } v && Enum.IsDefined(limit.Limit):
                v.SpeedLimit = limit.Limit;
                break;
            case SetFlightHeight height when Find(height.Vehicle) is { Flight: not null, Destroyed: false } v:
                FlightHeights.Set(v, height.Metres, Wedges.Of(v)?.Wedge);
                break;
            case SetCombatStance stance when Find(stance.Vehicle) is { Destroyed: false } v && Enum.IsDefined(stance.Stance):
                Combat.Set(world, v, stance.Stance);
                break;
            case SetSpeedControl control:
                CharacterSpeeds = control.Characters;
                break;
            case SetClockSpeed { Speed: > 0 } clock when float.IsFinite(clock.Speed):
                ClockSpeed = clock.Speed;
                break;
            case SetWeaponSwitch weapon when Find(weapon.Vehicle) is { Destroyed: false } v:
                VehicleWeapons.Set(v, weapon);
                break;
            case SetFuelTap tap when Find(tap.Vehicle) is { Destroyed: false } v:
                SetTap(v, tap);
                break;
            case RecoverVehicle recover when Find(recover.Vehicle) is { } v:
                Recover(world, v, recover.At);
                break;
            case InstallComponent install when Find(install.Vehicle) is { } v:
                VehicleFitting.Install(world, this, _physics!, v, install);
                break;
            case RemoveComponent strip when Find(strip.Vehicle) is { } v:
                VehicleFitting.Remove(world, this, _physics!, v, strip);
                break;
            case ReadVehicleNotice read:
                NoticeRead = Math.Max(NoticeRead, read.Number);
                break;
            default:
                Develop(world, command);
                break;
        }
    }

    /// <summary>
    /// What the dev tools and the tests send (<c>DevCommands.cs</c>).
    /// </summary>
    void Develop(World world, SimCommand command)
    {
        switch (command)
        {
            case SpawnVehicle spawn:
                Spawned(world, spawn);
                break;
            case RemoveVehicle remove:
                Remove(world, remove.Vehicle);
                break;
            case FlightSteerOrder steer when Find(steer.Vehicle) is { Flight: { } flight, Destroyed: false } v:
                SteerFlight(world, v, flight, steer);
                break;
            case DamageVehicle hit when Find(hit.Vehicle) is { } v && hit.Damage > 0:
                Hurt(world, v, hit.Damage, DamageCause.Command);
                break;
            case SetVehicleFuel fill when Find(fill.Vehicle) is { Destroyed: false } v && float.IsFinite(fill.Litres):
                FuelTanks.Fill(v, fill.Litres, fill.Slot, world.Tick, fill.Pool);
                break;
            case FillVehicle full when Find(full.Vehicle) is { Destroyed: false } v:
                foreach (var pool in FuelTanks.Pools.Where(p => p != FuelPool.Cargo)) FuelTanks.Fill(v, FuelTanks.Capacity(v.Definition, pool), null, world.Tick, pool);
                break;
            case SetBoiler heat when Find(heat.Vehicle) is { Destroyed: false, Boiler: { } boiler } && float.IsFinite(heat.Temperature):
                boiler.Temperature = Math.Clamp(heat.Temperature, SteamPlant.Ambient, SteamPlant.Working);
                break;
            case StowVehicleItems stow when Find(stow.Vehicle) is { Destroyed: false } v:
                Stow(v, stow.Record, stow.Count);
                break;
            case PlaceVehicle place when Find(place.Vehicle) is { } v:
                Couplings.Uncouple(world, v);
                Place(v, place);
                break;
            case ShoveVehicle shove when Find(shove.Vehicle) is { } v:
                Shove(v, shove.Velocity, shove.At);
                break;
            case SetVehicleCombat combat when Find(combat.Vehicle) is { } v && CombatSetting.Parse(combat.Setting) is { } setting:
                Combat.Set(world, v, setting);
                break;
            case RefitVehicle refit when Find(refit.Vehicle) is { } v:
                VehicleFitting.Replace(world, this, _physics!, v, refit.Components);
                break;
            case TiltVehicle tilt when Find(tilt.Vehicle) is { } v:
                v.Tilt = new VehicleTilt(tilt, v.Position, TiltTurn(tilt, v));
                break;
            case SetVehicleCheat { On: true } cheat:
                _cheats.Add(cheat.Cheat);
                break;
            case SetVehicleCheat cheat:
                _cheats.Remove(cheat.Cheat);
                break;
        }
    }

    /// <summary>
    /// The switch of a fuel slot's tank, or of the built-in tank whose key it names (<see cref="FuelTanks.BuiltInKey"/>).
    /// </summary>
    static void SetTap(Vehicle v, SetFuelTap tap)
    {
        var d = v.Definition;
        if (d.FuelSlots.ToList().FindIndex(s => s.Slot == tap.Slot) is >= 0 and var at && FuelTanks.Settable(d.FuelSlots[at], tap.Switch))
            v.Taps[at] = v.Taps[at].With(tap.Switch, tap.On);
        else if (FuelTanks.BuiltInOf(d, tap.Slot) is >= 0 and var tank && tank < v.BuiltInTaps.Length)
            v.BuiltInTaps[tank] = v.BuiltInTaps[tank].With(tap.Switch, tap.On);
    }

    /// <summary>
    /// A <see cref="SpawnVehicle"/>: the vehicle, its driver seated, then its passengers in the free seats; its ramp starts down.
    /// </summary>
    void Spawned(World world, SpawnVehicle spawn)
    {
        var id = Spawn(world, spawn.Definition, _spots.For(world, spawn), spawn.Yaw, spawn.Components);
        if (id.IsNone)
        {
            Console.Error.WriteLine($"vehicles  no vehicle '{spawn.Definition}' put at {spawn.Position}: no such definition, no water near or too deep");
            if (_definitions.TryGetValue(spawn.Definition, out var d))
            {
                world.Post(d.Medium == VehicleMedium.Water
                    ? Texts.Tr("{1} needs water to be put on.", d.Text(d.Name))
                    : Texts.Tr("{1} can't be put in deep water.", d.Text(d.Name)));
            }

            return;
        }

        if (!spawn.Driver.IsNone) Seat(world, id, spawn.Driver);
        foreach (var passenger in spawn.Passengers) Seat(world, id, passenger);

        if (Find(id) is not { } v) return;

        // In the record ids' order: the commands' dictionaries have none of their own.
        foreach (var (record, count) in (spawn.Cargo ?? new Dictionary<string, int>()).OrderBy(c => c.Key, StringComparer.Ordinal)) Stow(v, record, count);

        // One with a ramp starts lowering it at once: with its deck closed nobody could get to it. One with anchors lets them go first, where
        // they reach the bed, and lowers it only then (VehicleAnchors.RampFalls).
        if (v.Ramps.Length > 0 && VehicleAnchors.Gear(v.Definition) is not null && VehicleAnchors.DropRefusal(world, v) is null) VehicleAnchors.LetGo(world, v, _rolls);
        VehicleRamps.Fall(world, v);
    }

    /// <summary>
    /// An air vehicle's mode set: to land, one hovering with nowhere to go lands where it is; to hover, one
    /// looking for its spot or coming down stays in the air.
    /// </summary>
    static void SetMode(FlightState flight, FlightMode mode)
    {
        flight.Mode = mode;
        if (flight.Target is not null) return;

        if (mode == FlightMode.Land && flight is { Phase: FlightPhase.Hover, Landing: false }) flight.LandAsked = true;
        else if (mode == FlightMode.Hover && flight.Phase is FlightPhase.Hover or FlightPhase.Descend)
            (flight.Phase, flight.Landing, flight.Spot, flight.LandAsked) = (FlightPhase.Hover, false, null, false);
    }

    /// <summary>
    /// Direct 3D steering (<see cref="FlightSteerOrder"/>): ignored unless crewed, operable, fuelled and not in emergency, falling or adrift;
    /// clamps the vector, clears any route or landing, notifies combat AI, and refreshes <see cref="VehicleRoute.SteerGap"/> (a zero vector
    /// without a heading hands back to the stock pilot at once).
    /// </summary>
    void SteerFlight(World world, Vehicle v, FlightState flight, FlightSteerOrder order)
    {
        if (v.Driver.IsNone || !v.Definition.Operable || v.Broken || v.Dry) return;
        if (flight.Phase is FlightPhase.Emergency or FlightPhase.Falling or FlightPhase.Adrift) return;
        if (!float.IsFinite(order.Steer.X) || !float.IsFinite(order.Steer.Y) || !float.IsFinite(order.Steer.Z)) return;
        if (order.Yaw is { } y && !float.IsFinite(y)) return;

        var flat = new Vector2(order.Steer.X, order.Steer.Z);
        if (flat.LengthSquared() > 1) flat = Vector2.Normalize(flat);
        var clamped = new Vector3(flat.X, Math.Clamp(order.Steer.Y, -1, 1), flat.Y);

        if (clamped == Vector3.Zero && order.Yaw is null)
        {
            if (flight.DirectLeft > 0) FlightPilot.ReleaseDirect(v, flight);
            return;
        }

        if (v.Tied)
        {
            VehicleOrders.Refuse(world, v, VehicleOrders.TiedText(v));
            return;
        }

        Orders.Moves.Withdraw(v);
        v.Claim?.End(ClaimEnd.Ordered);
        Combat.Ordered(world, v);
        if (v.Route.Goal is not null) v.Route.Set(null);
        // Flown by hand it is out of its wedge: let go, it looks for a spot round where it is, not round the wedge's old point.
        (flight.Target, flight.Landing, flight.LandAsked, flight.Spot, flight.Together) = (null, false, false, null, null);
        (flight.DirectSteer, flight.DirectYaw, flight.DirectLeft) = (clamped, order.Yaw, VehicleRoute.SteerGap);
    }
}
