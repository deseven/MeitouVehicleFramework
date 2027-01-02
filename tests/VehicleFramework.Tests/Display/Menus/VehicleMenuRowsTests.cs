using Meitou.Game.Ui;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The rows of a vehicle's menu (<see cref="VehicleMenuRows"/>): which there are for whom is selected, in what order, and what each does.
/// </summary>
public class VehicleMenuRowsTests
{
    static readonly VehicleDefinition OneSeat = TestVehicles.Car() with { Seats = [TestVehicles.Driver()] };

    /// <summary>
    /// The vehicle coupled to nothing, with nothing at its hitch.
    /// </summary>
    static readonly CouplingView Alone = new(VehicleId.None, VehicleId.None, MenuScene.Vehicle);

    static StoreView Store(string key, bool ammo = false) => new(key, ammo, 10, 5, 12, 34.5f);

    [Fact]
    public void OneBesideItBoardsThroughThePickerAndOneInItMayChangeSeatOrExit()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        scene.Selected = [scene.Add("Hep")];
        Assert.Equal(["Board", "Vehicle info"], scene.Captions());
        scene.Row("Board").Choose();
        Assert.IsType<SeatPicker>(Assert.Single(scene.Pickers));
        Assert.Empty(scene.Sent);

        scene.Pickers.Clear();
        var ruka = scene.Add("Ruka", MenuScene.Bench);
        scene.Selected = [ruka];

        Assert.Equal(["Change seat", "Exit vehicle", "Vehicle info"], scene.Captions());
        scene.Row("Change seat").Choose();
        Assert.IsType<SeatPicker>(Assert.Single(scene.Pickers));
        scene.Row("Exit vehicle").Choose();
        Assert.Equal([ruka], Assert.IsType<LeaveVehicleOrder>(Assert.Single(scene.Sent)).Characters);
    }

    [Fact]
    public void OfSeveralWithSomeInItTheOthersBoardAndThoseExit()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        CharacterId ruka = scene.Add("Ruka", MenuScene.DriverSeat), beep = scene.Add("Beep"), hep = scene.Add("Hep", MenuScene.Bench);
        scene.Selected = [ruka, beep, hep];

        Assert.Equal(["Board", "Exit vehicle", "Set combat AI: evade", "Vehicle info"], scene.Captions());
        scene.Row("Board").Choose();
        scene.Row("Exit vehicle").Choose();
        var board = Assert.IsType<BoardOrder>(scene.Sent[0]);
        Assert.Equal([beep], board.Characters);
        Assert.True(board.SeatIndex < 0, "it names no seat");
        Assert.Equal([ruka, hep], Assert.IsType<LeaveVehicleOrder>(scene.Sent[1]).Characters);

        // As a job a seat is for those in it too.
        scene.Shift = true;
        scene.Row("Board").Choose();
        var job = Assert.IsType<SeatJobOrder>(scene.Sent[2]);
        Assert.Equal([ruka, beep, hep], job.Characters);
        Assert.Equal(SeatJobOrder.Each, job.SeatIndex);
        Assert.Empty(scene.Pickers);
    }

    [Fact]
    public void OneWhoCarriesSomebodyPutsThemIn()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        var hep = scene.Add("Hep");
        CharacterId ruka = scene.Add("Ruka", carrying: hep), beep = scene.Add("Beep");
        scene.Selected = [ruka];

        Assert.Equal(["Put in", "Vehicle info"], scene.Captions());
        scene.Row("Put in").Choose();
        Assert.IsType<SeatPicker>(Assert.Single(scene.Pickers));

        scene.Kill(hep);
        Assert.True(scene.Row("Put in").Unavailable, "a dead one is put in no seat");
        scene.Selected = [ruka, beep];
        Assert.Equal("Board", scene.Captions()[0]);
    }

    [Fact]
    public void AVehiclesOnlySeatIsTakenDirectlyWhileItIsFree()
    {
        var scene = new MenuScene(OneSeat);
        CharacterId hep = scene.Add("Hep"), ruka = scene.Add("Ruka"), beep = scene.Add("Beep", carrying: hep);
        scene.Selected = [ruka];
        scene.Row("Board").Choose();
        scene.Shift = true;
        scene.Row("Board").Choose();
        scene.Selected = [beep];
        scene.Row("Put in").Choose();

        Assert.Empty(scene.Pickers);
        Assert.Collection(scene.Sent,
            sent => Assert.Equal(0, Assert.IsType<BoardOrder>(sent).SeatIndex),
            sent => Assert.Equal((ruka, 0), (Assert.IsType<SeatJobOrder>(sent).Characters.Single(), ((SeatJobOrder)sent).SeatIndex)),
            sent => Assert.Equal((beep, 0), (Assert.IsType<SeatBodyOrder>(sent).Characters.Single(), ((SeatBodyOrder)sent).SeatIndex)));
    }

    [Fact]
    public void AVehiclesOnlySeatTakenIsLeftToThePicker()
    {
        var scene = new MenuScene(OneSeat);
        CharacterId hep = scene.Add("Hep", seat: 0), ruka = scene.Add("Ruka");
        scene.Selected = [ruka];

        var board = scene.Row("Board");
        Assert.False(board.Unavailable, "the picker shows by whom, and gives a job");
        board.Choose();
        Assert.Single(scene.Pickers);
        Assert.Empty(scene.Sent);

        scene.Selected = [hep];
        Assert.Equal(["Change seat", "Exit vehicle", "Set combat AI: evade", "Vehicle info"], scene.Captions());
        scene.Row("Change seat").Choose();
        Assert.Equal(2, scene.Pickers.Count);
    }

    [Fact]
    public void ACartsShaftsKeepTheirName()
    {
        var scene = new MenuScene(MenuScene.Cart);
        scene.Selected = [scene.Add("Ruka")];
        Assert.Equal(["Pull", "Vehicle info"], scene.Captions());
    }

    [Fact]
    public void WithoutASeatForThemTheRowIsUnavailable()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        CharacterId dog = scene.Add("Dog", animal: true), ruka = scene.Add("Ruka"), beep = scene.Add("Beep");
        scene.Selected = [dog];
        Assert.False(scene.Row("Board").Unavailable, "an animal has the bench");

        scene.Add("Hep", MenuScene.Bench);
        Assert.False(scene.Row("Board").Unavailable, "a taken seat is shown in the picker");
        scene.Selected = [ruka];
        Assert.False(scene.Row("Board").Unavailable, "a person has the other seats");
        scene.Selected = [scene.Add("Mai", carrying: dog)];
        Assert.True(scene.Row("Put in").Unavailable, "the only seat for an animal is taken");
        scene.Selected = [ruka];

        scene.Change(v => v with { Broken = true });
        Assert.True(scene.Row("Board").Unavailable, "a broken vehicle seats nobody");
        scene.Selected = [ruka, beep];
        Assert.True(scene.Row("Board").Unavailable, "nor several");

        scene.Change(v => v with { Destroyed = true });
        Assert.Equal(["Vehicle info"], scene.Captions());
    }

    [Fact]
    public void OneInventoryOpensDirectlyAndSeveralInThePicker()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        scene.Selected = [scene.Add("Ruka")];
        Assert.DoesNotContain("Inventory", scene.Captions());

        foreach (var only in new[] { Store("grid"), Store("shells", ammo: true) })
        {
            scene.Change(v => v with { Stores = [only] });
            scene.Row("Inventory").Choose();
            Assert.Equal(only.Key, scene.Opened[^1]);
        }

        Assert.Empty(scene.Pickers);
        scene.Change(v => v with { Stores = [Store("grid"), Store("shells", ammo: true)] });
        scene.Row("Inventory").Choose();
        Assert.IsType<StorePicker>(Assert.Single(scene.Pickers));
        Assert.Equal(2, scene.Opened.Count);
    }

    [Fact]
    public void TheRowsStandInTheirOrder()
    {
        var scene = new MenuScene(MenuScene.ArmedCar with { Lights = [new VehicleLight(default, default)], Ramps = [new RampDefinition(default, 1, 1)] });
        scene.Selected = [scene.Add("Ruka", MenuScene.DriverSeat)];
        var cart = scene.Park("Cart");
        scene.Change(v => v with
        {
            Health = 0.5f, Refuelable = true, Recoverable = true, Stores = [Store("grid")],
            Flight = new FlightView(FlightMode.Land, default, 0, 0, 0) { CruiseHeight = 300 }, Coupling = Alone with { Offer = cart },
        });

        Assert.Equal(["Change seat", "Exit vehicle", "Lower ramp", "Attach Cart", "Turn lights off", "Set mode: fly and hover", "Set flying height: 40 m",
            "Set combat AI: evade", "Repair", "Refuel", "Recover", "Inventory", "Vehicle info"], scene.Captions());
        // The game's sort knows its own captions to the letter: one of the same word would leave its place.
        Assert.All(scene.Rows(), row => Assert.NotEqual(row.Caption.Trim(), row.Caption));
        scene.Row("Vehicle info").Choose();
        Assert.Equal(1, scene.InfoShown);
    }

    /// <summary>
    /// Beside the toolbar only the work on it is left to the menu.
    /// </summary>
    [Fact]
    public void WaterSteamAndThePlugHaveTheirRowsForAnybody()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        scene.Selected = [scene.Add("Ruka")];
        scene.Change(v => v.OnSteam(DriveViews.Hot) with { Refillable = true });
        Assert.Equal(["Board", "Draw water", "Keep steam up", "Refill water and carbon", "Vehicle info"], scene.Captions());
        foreach (string row in new[] { "Draw water", "Keep steam up", "Refill water and carbon" }) scene.Row(row).Choose();
        scene.Shift = true;
        scene.Row("Refill water and carbon").Choose();
        Assert.Equal([new DrawWater(MenuScene.Vehicle, true) { Tick = MenuScene.Tick }, new KeepSteam(MenuScene.Vehicle, true) { Tick = MenuScene.Tick }], scene.Sent.Take(2));
        Assert.Equal(MenuScene.Vehicle, Assert.IsType<RefillVehicleOrder>(scene.Sent[2]).Vehicle);
        Assert.Equal(scene.Selected, Assert.IsType<RefillJobOrder>(scene.Sent[3]).Characters);

        scene.OnToolbar = true;
        Assert.Equal(["Board", "Refill water and carbon", "Vehicle info"], scene.Captions());

        scene = new MenuScene(MenuScene.ArmedCar);
        scene.Selected = [scene.Add("Ruka")];
        scene.Change(v => v.OnBatteries(DriveViews.Unplugged));
        Assert.Equal(["Board", "Plug in", "Vehicle info"], scene.Captions());
        scene.Row("Plug in").Choose();
        Assert.Equal([new PlugVehicle(MenuScene.Vehicle, true) { Tick = MenuScene.Tick }], scene.Sent);
        scene.OnToolbar = true;
        Assert.Equal(["Board", "Vehicle info"], scene.Captions());
    }

    /// <summary>
    /// A beginning is refused with its reason, an end never.
    /// </summary>
    [Fact]
    public void WaterAndThePlugAreRefusedWithTheReasonAndCanAlwaysBeEnded()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        scene.Selected = [scene.Add("Ruka")];
        scene.Change(v => v.OnSteam(DriveViews.Hot) with { DrawRefusal = "No water here." });
        Assert.True(scene.Row("Draw water (No water here)").Unavailable);
        scene.Change(v => v with { DrawsWater = true, Boiler = DriveViews.Hot with { Keep = true } });
        Assert.False(scene.Row("Stop drawing water").Unavailable);
        scene.Row("Stop drawing water").Choose();
        scene.Row("Stop keeping steam up").Choose();
        Assert.Equal([new DrawWater(MenuScene.Vehicle, false) { Tick = MenuScene.Tick }, new KeepSteam(MenuScene.Vehicle, false) { Tick = MenuScene.Tick }], scene.Sent);

        scene.Change(v => v with { Boiler = null, Charging = new ChargeView(false, "No electricity here.", null) });
        Assert.True(scene.Row("Plug in (No electricity here)").Unavailable);
        scene.Change(v => v with { Charging = new ChargeView(true, "No electricity here.", "Heng") });
        Assert.False(scene.Row("Unplug").Unavailable);
        scene.Row("Unplug").Choose();
        Assert.Equal(new PlugVehicle(MenuScene.Vehicle, false) { Tick = MenuScene.Tick }, scene.Sent[^1]);
    }

    [Fact]
    public void WhatTheToolbarSetsIsLeftOutOfTheMenu()
    {
        var ramp = new RampDefinition(default, 1, 1);
        var oneRamp = MenuScene.ArmedCar with { Lights = [new VehicleLight(default, default)], Ramps = [ramp] };
        foreach (var definition in new[] { oneRamp, oneRamp with { Ramps = [ramp with { Name = "Bow" }, ramp with { Name = "Stern" }] } })
        {
            var scene = new MenuScene(definition) { OnToolbar = true };
            scene.Selected = [scene.Add("Ruka", MenuScene.DriverSeat)];
            scene.Change(v => v with
            {
                Flight = new FlightView(FlightMode.Land, default, 0, 0, 0), Anchors = [new AnchorView(AnchorPhase.Stowed, default, default, default, 0, 0, 0)],
            });

            string[] ramps = definition.Ramps.Count == 1 ? [] : ["Lower: Bow", "Lower: Stern"];
            Assert.Equal(["Change seat", "Exit vehicle", .. ramps, "Vehicle info"], scene.Captions());
        }
    }

    [Fact]
    public void ADriverSetsHeightAndCombatAiInTheMenuAndAPassengerDoesNot()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        CharacterId ruka = scene.Add("Ruka", MenuScene.DriverSeat), beep = scene.Add("Beep", MenuScene.Bench);
        scene.Selected = [ruka];
        scene.Change(v => v with { CombatStance = CombatStance.Off, Flight = new FlightView(FlightMode.Land, default, 0, 0, 0) { CruiseHeight = 500 } });

        scene.Row("Set flying height: 10 m").Choose();
        scene.Row("Set combat AI: auto").Choose();
        Assert.Equal(
        [
            new SetFlightHeight(MenuScene.Vehicle, 10) { Tick = MenuScene.Tick },
            new SetCombatStance(MenuScene.Vehicle, CombatStance.Auto) { Tick = MenuScene.Tick },
        ], scene.Sent);

        scene.Selected = [beep];
        Assert.Equal(["Change seat", "Exit vehicle", "Set mode: fly and hover", "Vehicle info"], scene.Captions());
    }

    /// <summary>
    /// For anybody beside it, whether or not the toolbar has the vehicle.
    /// </summary>
    [Fact]
    public void AVehicleIsAttachedToWhatTowsItAndDetachedOnEitherOfThem()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        scene.Selected = [scene.Add("Ruka")];
        VehicleId cart = scene.Park("Cart"), lorry = scene.Park("Lorry");
        scene.Change(v => v with { Coupling = Alone });
        Assert.Equal(["Board", "Vehicle info"], scene.Captions());

        foreach (bool toolbar in new[] { false, true })
        {
            scene.OnToolbar = toolbar;
            scene.Sent.Clear();
            scene.Change(v => v with { Coupling = Alone with { Offer = cart } });
            Assert.Equal(["Board", "Attach Cart", "Vehicle info"], scene.Captions());
            scene.Row("Attach Cart").Choose();

            scene.Change(v => v with { Coupling = Alone with { Tows = cart, TowedBy = lorry, Head = lorry } });
            Assert.Equal(["Board", "Detach Cart", "Detach from Lorry", "Vehicle info"], scene.Captions());
            scene.Row("Detach Cart").Choose();
            scene.Row("Detach from Lorry").Choose();
            Assert.Equal(
            [
                new CoupleVehicle(MenuScene.Vehicle) { Towed = cart, Tick = MenuScene.Tick },
                new UncoupleVehicle(cart) { Tick = MenuScene.Tick }, new UncoupleVehicle(MenuScene.Vehicle) { Tick = MenuScene.Tick },
            ], scene.Sent);
        }
    }

    /// <summary>
    /// The reason is the towed one's on both of them.
    /// </summary>
    [Fact]
    public void WhatCantBeDetachedNowTellsWhy()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        scene.Selected = [scene.Add("Ruka")];
        VehicleId lorry = scene.Park("Lorry"), cart = scene.Park("Cart", new CouplingView(MenuScene.Vehicle, VehicleId.None, lorry) { Refusal = "Cart moves." });
        scene.Change(v => v with { Coupling = new CouplingView(lorry, cart, lorry) });
        Assert.Equal((true, false), (scene.Row("Detach Cart (Cart moves)").Unavailable, scene.Row("Detach from Lorry").Unavailable));

        scene.Change(v => v with { Coupling = v.Coupling! with { Refusal = "It moves." } });
        Assert.True(scene.Row("Detach from Lorry (It moves)").Unavailable);
    }

    /// <summary>
    /// A trailer: nobody can sit in it, so anybody lowers its ramp.
    /// </summary>
    [Fact]
    public void AVehicleWithoutSeatsIsNotBoardedAndItsRampIsAnybodys()
    {
        var ramp = new RampDefinition(default, 1, 1);
        var scene = new MenuScene(MenuScene.ArmedCar with { Seats = [], Ramps = [ramp] });
        CharacterId hep = scene.Add("Hep"), ruka = scene.Add("Ruka", carrying: hep), beep = scene.Add("Beep");
        foreach (CharacterId[] selected in new CharacterId[][] { [beep], [ruka], [ruka, beep] })
        {
            scene.Selected = selected;
            Assert.Equal(["Lower ramp", "Vehicle info"], scene.Captions());
        }

        scene.Row("Lower ramp").Choose();
        Assert.Equal(new RampOrder(MenuScene.Vehicle, true) { Tick = MenuScene.Tick }, scene.Sent.Single());

        scene = new MenuScene(MenuScene.ArmedCar with { Ramps = [ramp] });
        scene.Selected = [scene.Add("Ruka", MenuScene.Bench)];
        Assert.DoesNotContain("Lower ramp", scene.Captions());
    }

    /// <summary>
    /// A mod's own rows are for the vehicle the menu names, and for no other object.
    /// </summary>
    [Fact]
    public void AModIsToldWhichVehicleAMenuIsFor()
    {
        var id = new VehicleId(12);
        var menu = new UiMenuTarget(UiMenuTargetKind.ModObject, "Car", default) { Id = VehicleMenus.ObjectId(id), Record = VehicleFrameworkMod.Id };
        Assert.Equal(id, VehicleFrameworkMod.MenuVehicle(menu));
        foreach (var other in new[] { menu with { Record = "another mod" }, menu with { Id = "12" }, menu with { Id = null }, menu with { Kind = UiMenuTargetKind.Building } })
            Assert.Null(VehicleFrameworkMod.MenuVehicle(other));
    }
}
