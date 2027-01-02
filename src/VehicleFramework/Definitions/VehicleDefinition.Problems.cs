using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What can be wrong with a definition, told to the mod's author as it is registered (<see cref="Problem"/>).
/// </summary>
public sealed partial record VehicleDefinition
{
    /// <summary>
    /// What is wrong with the definition, or null when it can be built. The mod's own (<see cref="Bare"/>) is checked as a new
    /// vehicle has it (<see cref="Stocked"/>) and with every slot empty; one made with components, as it is.
    /// </summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id)) return "A vehicle needs an id.";
        if (Plain is not null) return FitProblem();
        if (SlotProblem() is { } slotProblem) return slotProblem;
        if (!(Resistance >= 0) || !float.IsFinite(Resistance)) return "The resistance cannot be negative.";
        if (!(LeastClimb is >= 0 and < 90)) return "The least climb must be 0 to 90 degrees.";
        if (BackShare is { } back && !(back is > 0 and <= 1)) return "The share it backs at must be over 0 and at most 1.";
        if (Gearing?.Problem() is { } gearing) return gearing;
        if (!(PictureSize >= 0) || !float.IsFinite(PictureSize)) return "The picture's size cannot be negative.";
        if (Slots.Count == 0) return Templates.Count > 0 ? "A vehicle without slots has no templates." : WithInstalled(Installed).FitProblem();
        if (Stocked.FitProblem() is { } stocked) return $"With its stock components: {stocked}";
        if (TemplateProblem() is { } templateProblem) return templateProblem;

        return WithInstalled(new Dictionary<string, ComponentDefinition>()).FitProblem() is { } empty ? $"With every slot empty: {empty}" : null;
    }

    /// <summary>
    /// What is wrong with the slots, or null.
    /// </summary>
    string? SlotProblem()
    {
        if (Slots.Any(s => string.IsNullOrWhiteSpace(s.Id)) || Slots.DistinctBy(s => s.Id).Count() != Slots.Count)
            return "Every slot needs an id of its own.";

        return Slots.Select(s => s.Problem()).FirstOrDefault(p => p is not null);
    }

    /// <summary>
    /// What is wrong with the mod's templates, or null: each named as a template may be, unique and none of the built-in names, and each a
    /// fit that can be built, the slots taking every component it names.
    /// </summary>
    string? TemplateProblem()
    {
        foreach (var template in Templates)
        {
            if (!VehicleTemplate.Named(template.Name)) return $"The template '{template.Name}' needs a name of letters, digits, dashes and underscores.";
            if (TemplateNames.Count(n => n.Equals(template.Name, StringComparison.OrdinalIgnoreCase)) != 1)
                return $"The template '{template.Name}' has a name another template has.";

            if (template.Cargo.Any(c => string.IsNullOrWhiteSpace(c.Key) || c.Value < 1))
                return $"Template '{template.Name}': its cargo needs an item and a count of 1 or more.";

            var kept = Kept(template.Components).Kept;
            if (template.Components.FirstOrDefault(c => !(kept.TryGetValue(c.Key, out var has) && has.Id == c.Value.Id)) is { Key: not null } refused)
                return $"Template '{template.Name}': the slot '{refused.Key}' doesn't take '{refused.Value.Id}' (no such slot, it doesn't fit, or not beside the rest).";
            if (WithInstalled(kept).FitProblem() is { } problem) return $"Template '{template.Name}': {problem}";
        }

        return null;
    }

    /// <summary>
    /// What is wrong with the definition as a vehicle would have it (<see cref="WithInstalled"/>), or null: every one can be
    /// built, and one that is operable can be driven.
    /// </summary>
    internal string? FitProblem()
    {
        var bare = Bare;
        if (Medium != bare.Medium) return "A component may not change the medium.";
        if (Power.Source == PowerSource.None ? Seats.Any(s => s.Driver) : Seats.Count(s => s.Driver) != 1)
            return Power.Source == PowerSource.None ? "A vehicle without a drive has no driver's seat." : "Exactly one seat must be the driver's.";
        if (Seats.Count != bare.Seats.Count + bare.Slots.Sum(s => Installed.TryGetValue(s.Id, out var c) ? c.Seats.Count : 0))
            return "A component may add only its own seats.";
        if (!(Mass > 0) || !(Size.X > 0 && Size.Y > 0 && Size.Z > 0)) return "The mass and the size must be positive.";
        if (Size != bare.Size) return "A component may not change the body's size.";
        if (MassSize is { } spread && !(spread.X > 0 && spread.Y > 0 && spread.Z > 0)) return "The box the mass is spread over must have a positive size.";
        if (Ramps.Select(r => r.Problem()).FirstOrDefault(p => p is not null) is { } rampProblem) return rampProblem;
        if (DeckProblem() is { } deckProblem) return deckProblem;
        if (EquipmentProblem() is { } equipmentProblem) return equipmentProblem;
        if (Boxes.Any(b => !(b.Size.X > 0 && b.Size.Y > 0 && b.Size.Z > 0))) return "Every body box needs a positive size.";
        if (Wheels.Any(w => w.MeshSize is { } m && !(m.X > 0 && m.Y > 0 && float.IsFinite(m.X) && float.IsFinite(m.Y))))
            return "A wheel's mesh size must be positive.";
        if (Wheels.Select(w => w.Track?.Problem()).FirstOrDefault(p => p is not null) is { } trackProblem) return trackProblem;
        if (Wheels.Any(w => w.Track is { } t && t.Wheels.Any(r => r.Rides is { } k && (k < 0 || k >= Wheels.Count)))) return "A track's wheel rides a wheel the vehicle has not.";
        if (Skid is { } skid && !(skid.TurnRate > 0 && skid.Scrub is >= 0 and <= 1)) return "Skid steering needs a positive turn rate and a scrub from 0 to 1.";
        if (!(Health > 0)) return "The health must be positive.";
        if (Lights.Any(l => l.Problem() is not null)) return Lights.Select(l => l.Problem()).First(p => p is not null);
        if (NavigationLights.Select(l => l.Problem()).FirstOrDefault(p => p is not null) is { } navigationProblem) return navigationProblem;
        if (!(Crashes.MinG > 0 && Crashes.RiderFullG > Crashes.RiderMinG && Crashes.BreakSpeed > 0 && Crashes.RiderBlunt >= 0
              && Crashes.VerticalShare >= 0))
            return "A crash definition needs a positive least jolt and break speed, a full rider jolt above the rider's least, "
                + "and no negative damage.";
        if (Operable && Power.Source switch { PowerSource.Engine => !(Power.Watts > 0), PowerSource.Manual => !(Power.Efficiency > 0), _ => false })
            return "The power must be positive.";
        if (!(Power.Generates >= 0) || !(Power.UnitWatts >= 0)) return "A generator's output and its cost cannot be negative.";
        if (Power.Problem() is { } powerProblem) return powerProblem;
        if (Burn > 0 && (Power.Steam is not null || Power.Electric is not null)) return "A steam engine and an electric drive burn no fuel.";
        if (Wheels.Any(w => !(w.Watts >= 0) || !float.IsFinite(w.Watts))) return "A wheel's own power cannot be negative.";
        if (Wheels.Any(w => w.Watts > 0 && !w.Driven)) return "A wheel with power of its own must be driven.";
        if (Wheels.Sum(w => w.Watts) is > 0 and var motors && (Power.Source != PowerSource.Engine || motors > Power.Watts * 1.001f))
            return "The wheels' own power is part of an engine's: together it can't be more.";

        if (CouplingProblem() is { } couplingProblem) return couplingProblem;

        return Medium switch
        {
            VehicleMedium.Water => WaterProblem(),
            VehicleMedium.Air => AirProblem(),
            // Without a required component it may stand on no wheels at all.
            _ => !Operable && Wheels.Count == 0 ? null : GroundProblem(),
        };
    }

    /// <summary>
    /// What is wrong with its hitch, its drawbar and the wheels that fold with it, or null.
    /// </summary>
    string? CouplingProblem()
    {
        if (Wheels.Any(w => !(w.Folds >= 0) || !float.IsFinite(w.Folds))) return "How far a wheel folds up cannot be negative.";
        if (Wheels.Any(w => w.Folds > 0) && Drawbar is null) return "Only a vehicle with a drawbar folds wheels up.";
        if (Power.Source == PowerSource.None && (Medium != VehicleMedium.Ground || Walker is not null || Balance is not null))
            return "Only a ground vehicle that stands on its wheels does without a drive.";
        if (Hitch is null && Drawbar is null) return null;
        if (Medium != VehicleMedium.Ground || Walker is not null || Balance is not null) return "Only a ground vehicle that stands on its wheels has a hitch or a drawbar.";
        if (Hitch is { } hitch && (!float.IsFinite(hitch.Position.LengthSquared()) || !(hitch.Position.Z < CentreOfMass.Z))) return "A hitch must lie behind the centre of mass.";
        if (Drawbar is not { } drawbar) return null;
        if (!(drawbar.Pivot.Z > CentreOfMass.Z)) return "A drawbar's pivot must lie ahead of the centre of mass.";
        if (Operable && drawbar.Steers && (!Wheels.Any(w => w.Steers) || Wheels.All(w => w.Steers))) return "A drawbar that steers needs wheels that steer and others that don't.";

        return drawbar.Problem();
    }

    /// <summary>
    /// What is wrong with an air vehicle's flight and landing gear, or null.
    /// </summary>
    string? AirProblem()
    {
        if (Flight is not { } flight) return "An air vehicle needs its flight definition.";
        if (Wheels.Count < 3) return "An air vehicle needs at least three wheels to stand on.";
        if (Wheels.Any(w => !(w.Radius > 0) || !(w.Travel > 0) || !(w.Frequency > 0))) return "A wheel's radius, travel and frequency must be positive.";
        if (Drivetrain is not null) return "An air vehicle has no drivetrain.";
        if (Power.Source != PowerSource.Engine) return "An air vehicle needs an engine.";
        if (!(flight.RotorRadius > 0 && flight.Efficiency is > 0 and <= 1 && flight.CruiseHeight > 0 && flight.Clearance > 0
              && flight.MaxTilt is > 0 and < 1.2f && flight.TurnRate > 0 && flight.MaxClimb > 0 && flight.SinkRate > 0 && flight.TouchRate > 0
              && flight.SpoolSeconds > 0 && flight.SpotSlope > 0))
            return "A flight definition needs a positive rotor radius, efficiency (at most 1), heights, tilt (under 1.2 rad), turn rate, climb, sink and touch rates, spool time and spot slope.";
        if (flight.Gas is { } gas && !(gas.Lift > 0 && gas.Spare > 0 && gas.Radius > 0 && gas.PropellerRadius > 0 && gas.LeakSink > 0 && gas.Keel > 0 && gas.Astern is > 0 and <= 1))
            return "A gas lift needs a positive lift, spare lift, radius, propeller radius, leak sink and keel, and a share astern over 0 and at most 1.";
        if (flight.Rotors.Any(r => string.IsNullOrWhiteSpace(r.Mesh) || !(r.Axis.LengthSquared() > 0) || !(r.Rpm > 0)))
            return "A drawn rotor needs a mesh, an axis and a positive speed.";
        if (flight.Sound is { } sound && !(sound.Blades >= 1 && sound.Rpm > 0 && sound.Reach > 0)) return "A rotor sound needs blades, a speed and a reach.";

        return null;
    }

    /// <summary>
    /// What is wrong with the deck, its pockets and the mount nodes, or null.
    /// </summary>
    string? DeckProblem()
    {
        if (Ramps.Select(r => r.Id).Distinct().Count() != Ramps.Count) return "Every ramp needs an id of its own.";
        if (Deck is not { } deck)
            return Mounts.Count > 0 ? "Mount nodes need a deck." : Ramps.Any(r => r.Side is RampSide.Port or RampSide.Starboard) ? "A ramp at a side needs a deck." : null;
        if (!(deck.TiltLimit > 0 && deck.KnockOutSeconds >= 0)) return "A deck needs a positive tilt limit.";
        if (!(deck.Step > 0)) return "A deck's step must be positive.";
        var half = Size / 2;
        if (deck.Levels.Any(l => !(l.Max.X > l.Min.X && l.Max.Y > l.Min.Y) || l.Min.X < -half.X || l.Max.X > half.X || l.Min.Y < -half.Z || l.Max.Y > half.Z))
            return "A deck level needs a positive size inside the body's box.";
        if (deck.Levels.Any(l => !(l.Aft >= deck.Height && l.Fore >= deck.Height && float.IsFinite(l.Aft) && float.IsFinite(l.Fore))))
            return "A deck level's floor may not lie under the deck's height.";
        if (Ramps.FirstOrDefault(r => r.Side is RampSide.Port or RampSide.Starboard && !VehicleDeckNav.OnSideEdge(deck, r)) is { } off)
            return $"The ramp '{off.Id}' must be hinged on its side's edge of the deck, its width within the deck's length.";
        if (deck.Pockets.Any(p => deck.SideOf(p) == 0 || !(p.Max.X > p.Min.X && p.Max.Y > p.Min.Y)))
            return "A deck pocket needs a positive size and must touch the deck's left or right side.";
        if (Mounts.Any(m => !deck.Holds(m.Position))) return "Every mount node must stand on the deck or one of its pockets.";

        return null;
    }

    /// <summary>
    /// What is wrong with the inventory, the sounds, the exhaust and the seats' turrets, or null.
    /// </summary>
    string? EquipmentProblem()
    {
        if (Inventory?.Problem() is { } inventoryProblem) return inventoryProblem;
        if (AmmoStore?.Problem() is { } ammoProblem) return ammoProblem;
        if (!(DesignLoad >= 0)) return "The design load cannot be negative.";
        if (!(FuelCapacity >= 0) || !float.IsFinite(FuelCapacity) || !(FuelCargoCapacity >= 0) || !float.IsFinite(FuelCargoCapacity) || !(Burn >= 0)
            || !float.IsFinite(Burn))
            return "The fuel capacity, the fuel cargo capacity and the burn cannot be negative.";
        if (!(FuelUse > 0) || !float.IsFinite(FuelUse)) return "The fuel use must be positive.";
        if (!Held(WaterCapacity, s => s.Water) || !Held(CarbonCapacity, s => s.Carbon) || !Held(BatteryCapacity, s => s.Battery) || !Held(ChargeRate, s => s.ChargeRate))
            return "Water, carbon and charge are held by components only: the chassis has no store of its own for them.";
        if (BuiltInTanks.Count > 0 && (BuiltInTanks.Any(t => string.IsNullOrWhiteSpace(t.Name) || !(t.Capacity > 0) || !float.IsFinite(t.Capacity)
                || !float.IsFinite(t.Position.LengthSquared()))
            || !(MathF.Abs(BuiltInTanks.Sum(t => t.Capacity) - FuelTanks.Own(this, FuelPool.Tanks)) < 0.5f)))
            return "Built-in tanks need a name, a positive capacity and a finite place, and their litres must add up to the chassis' own fuel capacity.";
        if (EngineSound?.Problem() is { } soundProblem) return soundProblem;
        if (Horn is { } horn && !(horn.Pitch is > 20 and < 4000 && horn.Interval is >= 1 and <= 4 && horn.Harmonics is >= 1 and <= 32 && horn.Reach > 0))
            return "A horn needs a pitch from 20 to 4000 Hz, an interval from 1 to 4, 1 to 32 harmonics and a positive reach.";
        if (Exhausts.Any(p => !(p.Direction.LengthSquared() > 0) || !float.IsFinite(p.Position.LengthSquared())))
            return "An exhaust pipe needs a finite end and a direction.";
        if (Smoke is { } s && !(s.IdleSize > 0 && s.FullSize > 0 && s.Idle is >= 0 and <= 1 && s.Puff >= 0
                && s.Tint.X is >= 0 and <= 4 && s.Tint.Y is >= 0 and <= 4 && s.Tint.Z is >= 0 and <= 4))
            return "An exhaust smoke needs positive sizes, an idle density from 0 to 1, a puff of 0 or more and a tint from 0 to 4.";

        if (DriverSeat < 0 && Stations.Any(s => s.Definition.Operator.IsDriver)) return "A weapon station on a vehicle without a driver's seat needs a gunner's seat to work it.";

        return WeaponStationDefinition.Problem(Bare.Weapons, Bare.Seats, Bare.Slots);

        bool Held(float capacity, Func<FuelSlot, float> of) => MathF.Abs(capacity - FuelSlots.Sum(of)) < 0.01f;
    }

    /// <summary>
    /// What is wrong with a ground vehicle's wheels, or null.
    /// </summary>
    string? GroundProblem()
    {
        if (Walker is { } walker)
        {
            if (Wheels.Count > 0 || Balance is not null || Skid is not null || Drivetrain is not null) return "A walker has no wheels, balance, skid steering or drivetrain.";
            return walker.Problem();
        }

        if (Balance is null && Wheels.Count < 3) return "A ground vehicle needs at least three wheels.";
        if (Balance is not null && (Wheels.Count < 2 || Skid is not null)) return "A balanced vehicle needs at least two wheels and steers by them.";
        if (Balance?.Problem() is { } balanceProblem) return balanceProblem;
        // One whose axles are driven by what lies in its slots has none driven without it.
        if (Power.Source == PowerSource.None ? Wheels.Any(w => w.Driven) : Operable && !Wheels.Any(w => w.Driven))
            return Power.Source == PowerSource.None ? "A vehicle without a drive drives no wheel." : "No wheel is driven.";
        if (Wheels.Any(w => !(w.Radius > 0) || !(w.Travel > 0) || !(w.Frequency > 0) || !(w.Share > 0))) return "A wheel's radius, travel, frequency and share must be positive.";
        if (Drivetrain is { } drivetrain && (string.IsNullOrWhiteSpace(drivetrain.Mesh) || !(drivetrain.Radius > 0)))
            return "A drivetrain needs a mesh and a positive radius.";

        return null;
    }

    /// <summary>
    /// What is wrong with a water vehicle's hull, or null.
    /// </summary>
    string? WaterProblem()
    {
        if (Wheels.Count > 0) return "A water vehicle has no wheels.";
        if (Drivetrain is not null) return "A water vehicle has no drivetrain.";
        var hull = Hull ?? new WaterHull();
        if (!(hull.Draft > 0 && hull.Draft < Size.Y) || !(hull.Drag > 0) || !(hull.SideDrag >= 1) || !(hull.TurnRate > 0) || hull.Astern is not (> 0 and <= 1))
            return "The hull's draft must lie within the body's height, its drag, side drag and turn rate must be positive, and its share astern over 0 and at most 1.";
        if (!(hull.RampRoughness >= 0)) return "The hull's ramp roughness must not be negative.";
        if (!(hull.SeaKeeping >= 0 && float.IsFinite(hull.SeaKeeping))) return "The hull's sea keeping must not be negative.";
        if (hull.ScrewDiameter is { } diameter && !(diameter > 0 && float.IsFinite(diameter))) return "The hull's screw diameter must be positive.";
        if (hull.ScrewPitch is { } pitch && !(pitch > 0 && float.IsFinite(pitch))) return "The hull's screw pitch must be positive.";
        if (hull.Response is { } response && !(response > 0 && float.IsFinite(response))) return "The hull's response must be positive.";
        if (hull.Screw is { } screw && !(float.IsFinite(screw.X) && float.IsFinite(screw.Y) && float.IsFinite(screw.Z))) return "The hull's screw must lie at a finite point.";
        foreach (var more in hull.MoreScrews)
        {
            if (!(more.Diameter > 0 && float.IsFinite(more.Diameter))) return "The hull's screw diameter must be positive.";
            if (more.Pitch is { } morePitch && !(morePitch > 0 && float.IsFinite(morePitch))) return "The hull's screw pitch must be positive.";
            if (!Finite(more.Position)) return "The hull's screw must lie at a finite point.";
        }

        if (hull.Thrusters is { } thrusters)
        {
            if (!(thrusters.Watts >= 0 && float.IsFinite(thrusters.Watts))) return "The hull's thrusters' power must not be negative.";
            if (thrusters.Diameter is { } tunnel && !(tunnel > 0 && float.IsFinite(tunnel))) return "The hull's thrusters' diameter must be positive.";
            if (!Finite(thrusters.Bow ?? default) || !Finite(thrusters.Stern ?? default)) return "The hull's thrusters must lie at finite points.";
        }

        if (hull.Form?.Problem() is { } form) return form;
        if (hull.Anchors?.Problem() is { } anchors) return anchors;

        return null;

        static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    }
}
