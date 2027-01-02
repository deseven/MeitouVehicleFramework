using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// What components make of a definition (<see cref="VehicleDefinition.WithInstalled"/>): what fits where, what a vehicle is without
/// one it needs, its mass and its top speed.
/// </summary>
public class VehicleFittingTests
{
    static readonly ComponentDefinition Engine = TestVehicles.Component("engine-a", "engine", 100) with { Watts = 30000 };
    static readonly ComponentDefinition BigEngine = TestVehicles.Component("engine-b", "engine", 180) with { Watts = 60000 };
    static readonly ComponentDefinition Box = TestVehicles.Component("box", "bed", 100) with { Seats = [TestVehicles.Passenger("Back")] };
    static readonly ComponentDefinition Rack = TestVehicles.Component("rack", "bed", 30);

    /// <summary>
    /// A car whose engine is a component it needs, with a bed for a box or a rack.
    /// </summary>
    static VehicleDefinition Chassis() => TestVehicles.Car() with
    {
        Power = VehiclePower.Engine(0),
        Resistance = 0.2f,
        Slots = [TestVehicles.Slot("engine", "engine", Engine, required: true), TestVehicles.Slot("bed", "bed")],
    };

    [Fact]
    public void ASlotTakesAComponentOfItsKindAndExactSizeOnly()
    {
        var slot = TestVehicles.Slot("engine", "engine");

        Assert.Null(VehicleDefinition.Refusal(slot, Engine));
        Assert.NotNull(VehicleDefinition.Refusal(slot, Rack));
        Assert.NotNull(VehicleDefinition.Refusal(slot, Engine with { Width = 3 }));
        Assert.NotNull(VehicleDefinition.Refusal(slot, Engine with { Height = 1 }));
        Assert.NotNull(VehicleDefinition.Refusal(slot with { Width = 3 }, Engine));
    }

    [Fact]
    public void ASlotTakesTheSmallerFootprintsItNamesAndNoOthers()
    {
        var slot = TestVehicles.Slot("engine", "engine") with { Width = 3, Height = 3, Smaller = [(Engine.Width, Engine.Height)] };

        Assert.Null(slot.Problem());
        Assert.True(slot.Takes(Engine));
        Assert.True(slot.Takes(Engine with { Width = 3, Height = 3 }));
        Assert.False(slot.Takes(Engine with { Width = 1, Height = 1 }));
        Assert.False(slot.Takes(Rack));
        Assert.NotNull((slot with { Smaller = [(4, 1)] }).Problem());
    }

    [Fact]
    public void ASlotsOwnRuleRefusesWhatKindAndSizeLetIn()
    {
        var slot = TestVehicles.Slot("engine", "engine") with { Refuses = c => c.Watts > 40000 ? "Too strong for this frame." : null };

        Assert.Null(VehicleDefinition.Refusal(slot, Engine));
        Assert.Equal("Too strong for this frame.", VehicleDefinition.Refusal(slot, BigEngine));
    }

    [Fact]
    public void AComponentThatDoesNotFitItsSlotIsNotInstalled()
    {
        var made = Chassis().WithInstalled(new Dictionary<string, ComponentDefinition> { ["engine"] = Rack, ["bed"] = Engine, ["nowhere"] = Box });

        Assert.Empty(made.Installed);
        Assert.False(made.Operable);
    }

    [Fact]
    public void WithoutARequiredComponentItIsInoperableAndSaysWhatItLacks()
    {
        var stocked = Chassis().Stocked;
        Assert.True(stocked.Operable);
        Assert.False(stocked.Installed.ContainsKey("bed"));
        var bare = stocked.With("engine", null);

        Assert.False(bare.Operable);
        Assert.Equal("engine", Assert.Single(bare.Missing).Id);
        Assert.Equal(0, bare.Power.Watts);
        Assert.Null(bare.Problem());
    }

    [Fact]
    public void AComponentIsAlwaysInstalledIntoTheBareDefinitionNotAddedOnTop()
    {
        var chassis = Chassis();
        var twice = chassis.Stocked.With("bed", Box).With("bed", Rack);

        Assert.Equal(chassis.Mass + Engine.Weight + Rack.Weight, twice.Mass);
        Assert.Equal(chassis.Seats.Count, twice.Seats.Count);
        Assert.Same(chassis, twice.Bare);
        Assert.Same(chassis, twice.With("bed", null).With("engine", null).Bare);
    }

    [Fact]
    public void TheTopSpeedGrowsWithTheInstalledPowerAndIsNoneWithoutAnEngine()
    {
        var chassis = Chassis();
        float last = 0;
        foreach (float watts in (float[])[5000, 15000, 30000, 45000, 60000, 120000])
        {
            float top = chassis.Stocked.With("engine", Engine with { Watts = watts }).TopSpeed;
            Assert.True(top > last, $"{watts} W gives {top}, no more than {last}");
            last = top;
        }

        Assert.Equal(0, chassis.Stocked.With("engine", null).TopSpeed);
    }

    [Fact]
    public void TwoEnginesAddTheirPower()
    {
        var twin = Chassis() with
        {
            Slots = [TestVehicles.Slot("left", "engine", Engine, required: true), TestVehicles.Slot("right", "engine", Engine)],
        };

        Assert.Equal(2 * Engine.Watts, twin.Stocked.Power.Watts);
        Assert.Equal(Engine.Watts, twin.Stocked.With("right", null).Power.Watts);
        Assert.True(twin.Stocked.TopSpeed > twin.Stocked.With("right", null).TopSpeed);
    }

    [Fact]
    public void AComponentChangesAWorkedOutTopSpeedOnlyThroughWhatItIsWorkedOutOf()
    {
        var chassis = Chassis();
        var dragging = TestVehicles.Component("wide", "bed", apply: d => d with { Resistance = d.Resistance * 2 });
        var geared = TestVehicles.Component("tall", "bed", apply: d => d with { TopSpeed = 1 });

        Assert.True(chassis.Stocked.With("bed", dragging).TopSpeed < chassis.Stocked.TopSpeed);
        Assert.Equal(chassis.Stocked.TopSpeed, chassis.Stocked.With("bed", geared).TopSpeed);
        Assert.True(chassis.Stocked.With("bed", Box).TopSpeed < chassis.Stocked.TopSpeed, "a heavier car is no slower");
    }

    [Fact]
    public void WithoutAResistanceTheTopSpeedIsTheDefinitionsOwn()
    {
        var plain = Chassis() with { Resistance = 0, TopSpeed = 123 };

        Assert.Equal(123, plain.Stocked.TopSpeed);
        Assert.Equal(123, plain.Stocked.With("engine", BigEngine).TopSpeed);
    }

    [Fact]
    public void OfSeveralEnginesTheMostPowerfulOneIsHeard()
    {
        var small = Engine with { Sound = new EngineSoundDefinition(900, 5000) };
        var big = BigEngine with { Sound = new EngineSoundDefinition(600, 3000) };
        var twin = Chassis() with
        {
            Slots = [TestVehicles.Slot("left", "engine", small, required: true), TestVehicles.Slot("right", "engine")],
        };

        Assert.Equal(900, twin.Stocked.EngineSound!.IdleRpm);
        Assert.Equal(600, twin.Stocked.With("right", big).EngineSound!.IdleRpm);
        Assert.Equal(600, twin.Stocked.With("left", big).With("right", small).EngineSound!.IdleRpm);
        Assert.Equal(900, twin.Stocked.With("right", small with { Id = "engine-c", Sound = new EngineSoundDefinition(700, 4000) }).EngineSound!.IdleRpm);
    }

    [Fact]
    public void ASlotGivesASharedComponentItsLooksAndItsSeatsPlacesOnThisVehicle()
    {
        var here = new SeatDefinition(new Vector3(1, 2, 3)) { Name = "Bed seat" };
        var part = new VehiclePart("box-on-this-car.mesh");
        var chassis = Chassis() with
        {
            Slots =
            [
                TestVehicles.Slot("engine", "engine", Engine, required: true),
                TestVehicles.Slot("bed", "bed") with { Adapt = c => c.Seats.Count == 1 ? c with { Seats = [here], Parts = [part] } : c },
            ],
        };

        var d = chassis.Stocked.With("bed", Box);

        Assert.Equal(here, d.Seats[^1]);
        Assert.Contains(part, d.Parts);
        Assert.Contains(part, d.ComponentParts);
        Assert.Same(Box, d.Installed["bed"]);
        Assert.Null(d.Problem());
        Assert.NotNull((chassis with { Slots = [chassis.Slots[0], chassis.Slots[1] with { Adapt = c => c with { Seats = [] } }] }).Stocked.With("bed", Box).Problem());
    }

    [Fact]
    public void ASlotCanShapeAComponentByWhatElseIsInstalled()
    {
        var bare = new VehiclePart("box-alone.mesh");
        var beside = new VehiclePart("box-beside-the-engine.mesh");
        var chassis = Chassis() with
        {
            Slots =
            [
                TestVehicles.Slot("engine", "engine", Engine),
                TestVehicles.Slot("bed", "bed") with
                {
                    Adapt = c => c with { Parts = [bare] },
                    AdaptBeside = (c, installed) => installed.TryGetValue("engine", out var engine) && engine.Id == Engine.Id && c.Parts is { } parts && parts.Contains(bare) ? c with { Parts = [beside] } : c,
                },
            ],
        };

        Assert.Contains(beside, chassis.Stocked.With("bed", Box).Parts);
        Assert.Contains(bare, chassis.Stocked.With("bed", Box).With("engine", null).Parts);
        Assert.Same(Box, chassis.Stocked.With("bed", Box).Installed["bed"]);
    }

    [Fact]
    public void AComponentsSeatsComeAfterTheVehiclesOwnInTheSlotsOrder()
    {
        var chassis = Chassis() with
        {
            Slots = [TestVehicles.Slot("engine", "engine", Engine, required: true), TestVehicles.Slot("front", "bed"), TestVehicles.Slot("back", "bed")],
        };
        var d = chassis.Stocked.With("back", Box).With("front", Box);
        int own = chassis.Seats.Count;

        Assert.Equal((own, 1), d.SeatsOf("front"));
        Assert.Equal((own + 1, 1), d.SeatsOf("back"));
        Assert.Equal(own + 2, d.Seats.Count);
        Assert.Equal("Back", d.Seats[^1].Name);
    }

    [Fact]
    public void AComponentsSeatsAndMeshAreSetAtItsSlotsMount()
    {
        var mount = new Vector3(0, 2, -10);
        var seated = Box with { Mesh = "box.mesh" };
        var chassis = Chassis() with
        {
            Slots = [TestVehicles.Slot("engine", "engine", Engine, required: true), TestVehicles.Slot("bed", "bed") with { Mount = mount }],
        };

        var d = chassis.Stocked.With("bed", seated);

        Assert.Equal(TestVehicles.Passenger().Position + mount, d.Seats[^1].Position);
        var part = Assert.Single(d.ComponentParts);
        Assert.Equal("box.mesh", part.Mesh);
        Assert.Equal(mount, part.Offset);
        Assert.Contains(part, d.Parts);
        Assert.Equal(d.ComponentParts, d.Debris);
    }

    [Fact]
    public void ASlotThatDoesNotDrawStillGivesItsComponentsMeshToTheDebris()
    {
        var chassis = Chassis() with
        {
            Slots = [TestVehicles.Slot("engine", "engine", Engine with { Mesh = "engine.mesh" }, required: true) with { Draws = false }],
        };

        Assert.Empty(chassis.Stocked.ComponentParts);
        Assert.Equal("engine.mesh", Assert.Single(chassis.Stocked.Debris).Mesh);
    }

    [Fact]
    public void AnInventoryOfAComponentReplacesTheVehiclesOwn()
    {
        var own = new InventoryDefinition(2, 2);
        var bigger = new InventoryDefinition(6, 4);
        var chassis = Chassis() with { Inventory = own };

        Assert.Equal(bigger, chassis.Stocked.With("bed", Rack with { Inventory = bigger }).Inventory);
        Assert.Equal(own, chassis.Stocked.With("bed", Rack).Inventory);
    }

    [Fact]
    public void WhatComponentsDoIsAppliedInTheSlotsOrderAfterAllTheirData()
    {
        var seen = new List<string>();
        ComponentDefinition Noting(string id, string kind, float weight) =>
            TestVehicles.Component(id, kind, weight, d => { seen.Add($"{id} at {d.Mass}"); return d; });
        var chassis = Chassis() with
        {
            Slots =
            [
                TestVehicles.Slot("engine", "engine", Noting("e", "engine", 100), required: true)
                    with { Fit = (d, c) => { seen.Add($"slot of {c.Id}"); return d; } },
                TestVehicles.Slot("bed", "bed", Noting("b", "bed", 10)),
            ],
        };

        float mass = chassis.Stocked.Mass;

        Assert.Equal(chassis.Mass + 110, mass);
        Assert.Equal([$"e at {mass}", "slot of e", $"b at {mass}"], seen);
    }

    [Fact]
    public void AnEmptySlotMakesTheVehicleWhatItSaysItIsWithoutIt()
    {
        var chassis = Chassis() with
        {
            Slots =
            [
                TestVehicles.Slot("engine", "engine", Engine, required: true),
                TestVehicles.Slot("tyres", "tyres", TestVehicles.Component("road", "tyres", 40), required: true) with { Empty = SlotDefinition.NoWheels },
            ],
        };

        Assert.Equal(4, chassis.Stocked.Wheels.Count);
        Assert.Empty(chassis.Stocked.With("tyres", null).Wheels);
        Assert.Null(chassis.Problem());
    }
}
