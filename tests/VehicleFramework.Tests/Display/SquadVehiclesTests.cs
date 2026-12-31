using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// Whose vehicles the vehicles' dock shows, in what order, who their drivers are (<see cref="SquadVehicles"/>), and what the dock's buttons do with
/// all of them (<see cref="SquadButtons"/>).
/// </summary>
public class SquadVehiclesTests
{
    const long Tick = 500;
    const int Controls = 0, Bench = 1;

    static string[] Shown(DrivenScene scene) => [.. scene.Fleet.Vehicles.Select(s => $"{s.Vehicle.Id.Value}: {s.Driver.Name}, {s.Place}")];

    [Fact]
    public void TheSquadsVehiclesAreThereWhoeverOfItIsSelected()
    {
        var scene = new DrivenScene();
        var (car, truck, other) = (scene.Park(TestVehicles.Car()), scene.Park(TestVehicles.Car()), scene.Park(TestVehicles.Car()));
        var ann = scene.Seat("Ann", car, Controls);
        var bob = scene.Add("Bob", job: truck);
        var cid = scene.Add("Cid");
        var dee = scene.Seat("Dee", other, Controls);
        scene.ActiveSquad = scene.Squad(ann, bob, cid);
        scene.Squad(dee);

        string[] squads = ["1: Ann, AtControls", "2: Bob, OnFoot"];
        foreach (var selected in new CharacterId[][] { [], [ann], [cid], [ann, bob, cid] })
        {
            scene.Select(selected);
            Assert.Equal(squads, Shown(scene));
        }

        scene.Select(cid, dee);
        Assert.Equal([.. squads, "3: Dee, AtControls"], Shown(scene));
    }

    [Fact]
    public void OfAnotherSquadOnlyASelectedDriverBringsAVehicle()
    {
        var scene = new DrivenScene();
        var (car, truck) = (scene.Park(TestVehicles.Car()), scene.Park(TestVehicles.Car()));
        var ann = scene.Seat("Ann", car, Controls);
        var bob = scene.Seat("Bob", car, Bench);
        var cid = scene.Add("Cid", job: truck);
        var dee = scene.Add("Dee", job: truck, seat: Bench);
        scene.ActiveSquad = scene.Squad(scene.Add("Eve"));
        scene.Squad(ann, bob, cid, dee);

        scene.Select(bob, dee);
        Assert.Empty(Shown(scene));
        scene.Select(cid);
        Assert.Equal(["2: Cid, OnFoot"], Shown(scene));
    }

    [Fact]
    public void WithNoSquadChosenItIsTheSelectedOnesElseTheFirst()
    {
        var scene = new DrivenScene();
        var (car, truck) = (scene.Park(TestVehicles.Car()), scene.Park(TestVehicles.Car()));
        scene.Squad(scene.Seat("Ann", car, Controls, selected: false));
        var bob = scene.Add("Bob");
        scene.Squad(bob, scene.Seat("Cid", truck, Controls, selected: false));
        Assert.Equal(["1: Ann, AtControls"], Shown(scene));

        scene.Select(bob);
        Assert.Equal(["2: Cid, AtControls"], Shown(scene));
    }

    [Fact]
    public void WrecksAndTheVehiclesOfTheDeadAreLeftOut()
    {
        var scene = new DrivenScene();
        var (car, truck) = (scene.Park(TestVehicles.Car(), v => v with { Destroyed = true }), scene.Park(TestVehicles.Car()));
        var (ann, bob) = (scene.Add("Ann", job: car), scene.Add("Bob", job: truck));
        scene.Squad(ann, bob);
        Assert.Equal(["2: Bob, OnFoot"], Shown(scene));

        scene.Kill(bob);
        Assert.Empty(Shown(scene));
    }

    /// <summary>
    /// The places of the vehicles go by who has them as a job: nobody who gets in or out moves one.
    /// </summary>
    [Fact]
    public void TheyStandInThePortraitsOrderWhoeverIsIn()
    {
        var scene = new DrivenScene();
        var cars = Enumerable.Range(0, 3).Select(_ => scene.Park(TestVehicles.Car())).ToArray();
        CharacterId ann = scene.Add("Ann", job: cars[1]), bob = scene.Add("Bob", job: cars[0]), cid = scene.Add("Cid"), dee = scene.Add("Dee");
        scene.Squad(dee, cid, bob, ann);
        Assert.Equal(["1: Bob, OnFoot", "2: Ann, OnFoot"], Shown(scene));

        cars[1].Riders[Controls] = ann;
        Assert.Equal(["1: Bob, OnFoot", "2: Ann, AtControls"], Shown(scene));

        // The first of the squad takes the last one's vehicle, and another one nobody has as a job.
        cars[1].Riders[Controls] = dee;
        cars[2].Riders[Controls] = cid;
        Assert.Equal(["3: Cid, AtControls", "1: Bob, OnFoot", "2: Dee, AtControls"], Shown(scene));
    }

    [Fact]
    public void AVehicleTellsWhereItsDriverIs()
    {
        var scene = new DrivenScene();
        var (car, truck) = (scene.Park(TestVehicles.Car()), scene.Park(TestVehicles.Car()));
        var ann = scene.Add("Ann", job: car);
        scene.Squad(ann);
        void Is(DriverPlace place) => Assert.Equal([$"1: Ann, {place}"], Shown(scene));

        Is(DriverPlace.OnFoot);
        car.Riders[Bench] = ann;
        Is(DriverPlace.Aboard);
        (car.Riders[Bench], truck.Riders[Bench]) = (CharacterId.None, ann);
        Is(DriverPlace.Elsewhere);
        truck.Riders[Bench] = CharacterId.None;
        scene.Change(truck, v => v with { Aboard = [ann] });
        Is(DriverPlace.Elsewhere);
        scene.Change(truck, v => v with { Aboard = [] });
        car.Riders[Controls] = ann;
        Is(DriverPlace.AtControls);

        // Down at the controls the vehicle has nobody who drives, as on foot.
        scene.Change(car, v => v with { Passive = [true, false] });
        scene.KnockOut(ann);
        Is(DriverPlace.Down);
        car.Riders[Controls] = CharacterId.None;
        Is(DriverPlace.Down);
    }

    [Fact]
    public void WhoIsAtTheControlsIsTheDriverAndNotWhoHasThemAsAJob()
    {
        var scene = new DrivenScene();
        var car = scene.Park(TestVehicles.Car());
        var (ann, bob) = (scene.Add("Ann", job: car), scene.Add("Bob"));
        car.Riders[Controls] = bob;
        scene.Squad(ann, bob);

        Assert.Equal(["1: Bob, AtControls"], Shown(scene));
        Assert.Equal([bob], scene.Fleet.AtControls);
    }

    [Fact]
    public void OfATeamASelectedOneIsTheDriver()
    {
        var scene = new DrivenScene();
        var cart = scene.Park(DrivenScene.TeamCart);
        CharacterId ann = scene.Seat("Ann", cart, 0, selected: false), bob = scene.Seat("Bob", cart, 1, selected: false);
        scene.Squad(ann, bob);
        Assert.Equal(["1: Ann, AtControls"], Shown(scene));

        scene.Select(bob);
        Assert.Equal(["1: Bob, AtControls"], Shown(scene));
    }

    /// <summary>
    /// The engine shows the squad of the first one selected: with one of another squad's first the dock would change under the pointer.
    /// </summary>
    [Fact]
    public void AllDriversAreThoseAtTheControlsTheShownSquadsFirst()
    {
        var scene = new DrivenScene();
        var cars = Enumerable.Range(0, 4).Select(_ => scene.Park(TestVehicles.Car())).ToArray();
        CharacterId dee = scene.Seat("Dee", cars[0], Controls), ann = scene.Add("Ann", job: cars[0]), bob = scene.Seat("Bob", cars[1], Controls);
        scene.Add("Cid", job: cars[2]);
        scene.ActiveSquad = scene.Squad(ann, bob, new CharacterId(4, 1));
        scene.Squad(dee);
        Assert.Equal(["1: Dee, AtControls", "2: Bob, AtControls", "3: Cid, OnFoot"], Shown(scene));

        var button = SquadButtons.Drivers(scene.Fleet, add: false);
        Assert.False(button.Disabled);
        var order = Assert.IsType<SelectCommand>(Assert.Single(button.Click(false, Tick)));
        Assert.Equal([bob, dee], order.Characters);
        Assert.Equal((false, false, Tick), (order.Additive, order.Toggle, order.Tick));
        Assert.True(Assert.IsType<SelectCommand>(SquadButtons.Drivers(scene.Fleet, add: true).Click(false, Tick)[0]).Additive);

        cars[0].Riders[Controls] = cars[1].Riders[Controls] = CharacterId.None;
        Assert.True(SquadButtons.Drivers(scene.Fleet, add: false).Disabled);
    }

    [Fact]
    public void TheCrewsOfAllVehiclesAreToldToGetInWhileOneOfThemIsOut()
    {
        var scene = new DrivenScene();
        var (car, truck) = (scene.Park(TestVehicles.Car()), scene.Park(TestVehicles.Car()));
        CharacterId ann = scene.Seat("Ann", car, Controls), bob = scene.Seat("Bob", truck, Controls);
        scene.Squad(ann, bob);
        string nobody = SquadButtons.Enter(scene.Fleet).Tooltip;
        Assert.True(SquadButtons.Enter(scene.Fleet).Disabled, "nobody has a seat as a job");

        // A passenger of no squad shown, whose seat is a job: a crew is whoever has one.
        var cid = scene.Add("Cid", job: truck, seat: Bench);
        var enter = SquadButtons.Enter(scene.Fleet);
        Assert.False(enter.Disabled);
        var order = Assert.IsType<BoardCrewsOrder>(Assert.Single(enter.Click(false, Tick)));
        Assert.Equal([car.Id, truck.Id], order.Vehicles);
        Assert.Equal(Tick, order.Tick);

        truck.Riders[Bench] = cid;
        enter = SquadButtons.Enter(scene.Fleet);
        Assert.True(enter.Disabled, "everyone is in");
        Assert.NotEqual(nobody, enter.Tooltip);

        // One who went into another vehicle stays there.
        (truck.Riders[Bench], car.Riders[Bench]) = (CharacterId.None, cid);
        Assert.True(SquadButtons.Enter(scene.Fleet).Disabled, "nobody would come");
        car.Riders[Bench] = CharacterId.None;
        scene.KnockOut(cid);
        Assert.True(SquadButtons.Enter(scene.Fleet).Disabled, "one who is down can't");
    }

    [Fact]
    public void TheButtonsHaveTheirPicturesAndPlaces()
    {
        var buttons = SquadButtons.Of(SquadFleet.None, add: false);
        Assert.Equal(VehicleHudLayout.Buttons, buttons.Length);
        string folder = Path.Combine(GameAssemblies.RepoRoot, "mod", "ui", "toolbar");
        Assert.All(buttons, b => Assert.True(File.Exists(Path.Combine(folder, b.Icon + ".png")), b.Icon));
    }
}
