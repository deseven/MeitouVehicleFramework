using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// What the seat picker and the inventory picker show (<see cref="SeatPicker"/>, <see cref="StorePicker"/>), what choosing a button does, and
/// when they close.
/// </summary>
public class PickerTests
{
    static SeatPicker Seats(CharacterId who, CharacterId? carried = null) => new(MenuScene.Vehicle, who, carried ?? CharacterId.None);

    static PickerContent Shown(IPicker picker, MenuScene scene) => picker.Content(scene.View) ?? throw new InvalidOperationException("the picker closed");

    static PickerItem Seat(IPicker picker, MenuScene scene, string name) => Shown(picker, scene).Items.Single(i => i.Text == name);

    [Fact]
    public void TheSeatsStandUnderWhatTheirRidersDo()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        var ruka = scene.Add("Ruka");
        scene.Selected = [ruka];

        Assert.Collection(Shown(Seats(ruka), scene).Groups,
            g => Assert.Equal(("Driver", "Driver"), (g.Heading, string.Join(", ", g.Items.Select(i => i.Text)))),
            g => Assert.Equal(("Gunners", "Turret"), (g.Heading, string.Join(", ", g.Items.Select(i => i.Text)))),
            g => Assert.Equal(("Passengers", "Bench, Bare mount"), (g.Heading, string.Join(", ", g.Items.Select(i => i.Text)))));
    }

    [Fact]
    public void AFreeSeatSeatsAndWithShiftGivesTheJob()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        var ruka = scene.Add("Ruka");
        scene.Selected = [ruka];

        var order = Assert.IsType<BoardOrder>(Seat(Seats(ruka), scene, "Turret").Order);
        Assert.Equal((ruka, MenuScene.Vehicle, MenuScene.Turret, MenuScene.Tick), (order.Characters.Single(), order.Vehicle, order.SeatIndex, order.Tick));

        scene.Shift = true;
        var job = Assert.IsType<SeatJobOrder>(Seat(Seats(ruka), scene, "Turret").Order);
        Assert.Equal((ruka, MenuScene.Vehicle, MenuScene.Turret, MenuScene.Tick), (job.Characters.Single(), job.Vehicle, job.SeatIndex, job.Tick));
    }

    [Fact]
    public void ATakenSeatOnlyGivesTheJob()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        var ruka = scene.Add("Ruka", MenuScene.Bench);
        scene.Add("Hep", MenuScene.Turret);
        scene.Selected = [ruka];

        // The other's seat and its own.
        foreach (string seat in new[] { "Turret", "Bench" })
        {
            scene.Shift = false;
            Assert.False(Seat(Seats(ruka), scene, seat).Enabled);
            scene.Shift = true;
            Assert.Equal(ruka, Assert.IsType<SeatJobOrder>(Seat(Seats(ruka), scene, seat).Order).Characters.Single());
        }

        scene.Shift = false;
        scene.Change(v => v with { Broken = true });
        Assert.All(Shown(Seats(ruka), scene).Items, i => Assert.False(i.Enabled, "nobody sits down in a broken vehicle"));
    }

    [Fact]
    public void ACarriedOneIsPutInAFreeSeatAndGetsNoJob()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        CharacterId hep = scene.Add("Hep"), ruka = scene.Add("Ruka", carrying: hep);
        scene.Add("Beep", MenuScene.DriverSeat);
        scene.Selected = [ruka];
        var picker = Seats(ruka, hep);

        foreach (bool shift in new[] { false, true })
        {
            scene.Shift = shift;
            Assert.Equal("", Shown(picker, scene).Note);
            Assert.False(Seat(picker, scene, "Driver").Enabled);
            var order = Assert.IsType<SeatBodyOrder>(Seat(picker, scene, "Bench").Order);
            Assert.Equal((ruka, MenuScene.Bench), (order.Characters.Single(), order.SeatIndex));
        }

        scene.PutDown(ruka);
        Assert.NotEqual("", Shown(Seats(ruka), scene).Note);
    }

    [Fact]
    public void ASeatThatNeverTakesTheCharacterIsLeftOut()
    {
        var walked = MenuScene.ArmedCar with { Seats = [.. MenuScene.ArmedCar.Seats, TestVehicles.Passenger("Shafts") with { Walks = true }] };
        var scene = new MenuScene(walked);
        CharacterId dog = scene.Add("Dog", animal: true), hep = scene.Add("Hep"), ruka = scene.Add("Ruka", carrying: hep);

        scene.Selected = [dog];
        Assert.Equal("Bench", Assert.Single(Shown(Seats(dog), scene).Items).Text);
        scene.Selected = [ruka];
        Assert.DoesNotContain(Shown(Seats(ruka, hep), scene).Items, i => i.Text == "Shafts");
        scene.Selected = [hep];
        Assert.Contains(Shown(Seats(hep), scene).Items, i => i.Text == "Shafts");
    }

    [Fact]
    public void ASeatShowsItsRiderElseFadedWhoHasItAsAJob()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        CharacterId ruka = scene.Add("Ruka"), hep = scene.Add("Hep", MenuScene.Turret), agnu = scene.Add("Agnu", job: MenuScene.Bench);
        scene.Add("Beep", job: MenuScene.Turret);
        scene.Add("Stranger", job: MenuScene.DriverSeat, player: false);
        scene.Selected = [ruka];

        var turret = Seat(Seats(ruka), scene, "Turret");
        Assert.Equal((new PickerFace(hep, Faded: false), "Hep"), (turret.Face, turret.Tip));
        var bench = Seat(Seats(ruka), scene, "Bench");
        Assert.Equal(new PickerFace(agnu, Faded: true), bench.Face);
        Assert.Contains("Agnu", bench.Tip);
        Assert.NotEqual("Agnu", bench.Tip);
        Assert.True(bench.Enabled, "a job keeps nobody out of the seat");
        Assert.Null(Seat(Seats(ruka), scene, "Driver").Face);
    }

    [Fact]
    public void TheSeatPickerClosesWhenItMakesNoSenseAnyMore()
    {
        (string Why, Action<MenuScene, CharacterId, CharacterId> Happens)[] ends =
        [
            ("the vehicle is destroyed", (scene, _, _) => scene.Change(v => v with { Destroyed = true })),
            ("the vehicle is gone", (scene, _, _) => scene.Change(v => v with { Id = new VehicleId(99) })),
            ("the character is dead", (scene, ruka, _) => scene.Kill(ruka)),
            ("the character is gone", (scene, ruka, _) => scene.Remove(ruka)),
            ("nobody is selected", (scene, _, _) => scene.Selected = []),
            ("another is selected", (scene, _, hep) => scene.Selected = [hep]),
            ("another is selected too", (scene, ruka, hep) => scene.Selected = [ruka, hep]),
        ];
        foreach (var (why, happens) in ends)
        {
            var scene = new MenuScene(MenuScene.ArmedCar);
            CharacterId ruka = scene.Add("Ruka"), hep = scene.Add("Hep");
            scene.Selected = [ruka];
            Assert.NotNull(Seats(ruka).Content(scene.View));
            happens(scene, ruka, hep);
            Assert.True(Seats(ruka).Content(scene.View) is null, why);
        }
    }

    [Fact]
    public void PuttingInEndsWithTheOneCarried()
    {
        foreach (bool dead in new[] { false, true })
        {
            var scene = new MenuScene(MenuScene.ArmedCar);
            CharacterId hep = scene.Add("Hep"), ruka = scene.Add("Ruka", carrying: hep);
            scene.Selected = [ruka];
            Assert.NotNull(Seats(ruka, hep).Content(scene.View));
            if (dead) scene.Kill(hep);
            else scene.PutDown(ruka);
            Assert.Null(Seats(ruka, hep).Content(scene.View));
        }
    }

    [Fact]
    public void TheInventoryPickerOpensTheContainerPicked()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        StoreView grid = new("grid", Ammo: false, 10, 5, 12, 34.5f), ammo = new("shells", Ammo: true, 4, 4, 3, 7);
        var picker = new StorePicker(MenuScene.Vehicle);
        Assert.Null(picker.Content(scene.View));

        scene.Change(v => v with { Stores = [grid, ammo] });
        Assert.Equal([("Storage", "grid"), ("Ammunition", "shells")], Shown(picker, scene).Items.Select(i => (i.Text, i.Container!)));
        Assert.All(Shown(picker, scene).Items, i => Assert.True(i is { Enabled: true, Order: null }));
        string tip = Shown(picker, scene).Items.First().Tip;
        Assert.All(new[] { "12", "50", "34.5" }, figure => Assert.Contains(figure, tip));

        scene.Change(v => v with { Stores = [grid, grid with { Key = "second" }, ammo] });
        Assert.Equal(["Storage 1", "Storage 2", "Ammunition"], Shown(picker, scene).Items.Select(i => i.Text));

        scene.Change(v => v with { Destroyed = true });
        Assert.Null(picker.Content(scene.View));
    }
}
