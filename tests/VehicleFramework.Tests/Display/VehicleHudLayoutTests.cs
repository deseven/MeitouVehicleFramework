using Meitou.Data.Ui;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;
using TestDrives = VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The vehicles' dock laid out (<see cref="VehicleHudLayout"/>): each vehicle a block with the bars it has or a line of percentages, one under the
/// other or side by side, after the dock's buttons.
/// </summary>
public class VehicleHudLayoutTests
{
    static readonly HudMetrics s_metrics = new(1, 15, 14, 27);

    static readonly FuelTap s_used = new(true, false, true), s_unused = new(false, false, true);

    static HudPlan Plan(DrivenScene scene, HudLook look = default, HudMetrics? metrics = null) =>
        VehicleHudLayout.Arrange(scene.Fleet.Vehicles, look, metrics ?? s_metrics)!;

    /// <summary>
    /// <paramref name="count"/> vehicles of a squad's, by turns with fuel and ammunition, with their health alone, without fuel, getting up steam and
    /// on batteries.
    /// </summary>
    static DrivenScene Drive(int count)
    {
        var scene = new DrivenScene();
        for (int i = 0; i < count; i++)
        {
            int kind = i % 5;
            scene.Drive(DrivenScene.Car, v => kind switch
            {
                0 => v with { Tanks = [new(0, FuelPool.Tanks, 60, 30, s_used)], Fuel = 30, AmmoFill = 0.25f },
                1 => v,
                2 => v with { AmmoFill = 0.25f },
                3 => v.OnSteam(DriveViews.Heating) with { AmmoFill = 0.25f },
                _ => v.OnBatteries(DriveViews.Unplugged),
            });
        }

        return scene;
    }

    static readonly HudLook[] s_looks = [new(false, false), new(false, true), new(true, false), new(true, true)];

    static float Right(UiRect r) => r.X + r.Width;

    static float Bottom(UiRect r) => r.Y + r.Height;

    /// <summary>
    /// All that is drawn or written of a vehicle.
    /// </summary>
    static IEnumerable<UiRect> Parts(HudCell c) => new[] { c.Name, c.Info, c.Driver }.Concat(c.Bars.SelectMany(b => new[] { b.Icon, b.Bar, b.Figure })).OfType<UiRect>();

    [Fact]
    public void ThereIsNothingToShowWithoutVehicles()
    {
        Assert.Null(VehicleHudLayout.Arrange([], default, s_metrics));
    }

    [Theory, InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public void EveryVehicleIsThereInOneRowOrColumnHoweverMany(bool vertical, bool compact)
    {
        const int Many = 60;
        var cells = Plan(Drive(Many), new(vertical, compact)).Cells;

        Assert.Equal(Enumerable.Range(1, Many), cells.Select(c => c.Shown.Vehicle.Id.Value));
        Assert.Single(cells.Select(c => vertical ? c.Box.X : c.Box.Y).Distinct());
        Assert.All(cells.Zip(cells.Skip(1)), p => Assert.True(vertical ? Bottom(p.First.Box) < p.Second.Box.Y : Right(p.First.Box) < p.Second.Box.X));
    }

    [Theory, InlineData(false), InlineData(true)]
    public void ALineHasTheDriverAndFiguresOnlyAndABlockTheRestToo(bool vertical)
    {
        Assert.All(Plan(Drive(5), new(vertical, Compact: false)).Cells,
            c => Assert.True(c.Name is not null && c.Info is not null && c.Bars.All(b => b.Icon is not null)));
        var lines = Plan(Drive(5), new(vertical, Compact: true)).Cells;
        Assert.All(lines, c => Assert.True(c.Name is null && c.Info is null && c.Bars.All(b => b.Icon is null && b.Mark is null)));

        // Whatever a vehicle has, a gauge's percentage stands at one place in its line.
        var places = lines.SelectMany(c => c.Bars.Select(b => (b.Gauge, X: b.Bar.X - c.Box.X))).Distinct().ToList();
        Assert.Equal(places.Count, places.Select(p => p.Gauge).Distinct().Count());
    }

    [Fact]
    public void AVehiclesButtonIsInItsTopRightCorner()
    {
        Assert.All(Plan(Drive(3), new(Vertical: true, Compact: false)).Cells, c =>
        {
            var info = Assert.NotNull(c.Info);
            Assert.Equal((Right(c.Box), c.Box.Y), (Right(info), info.Y));
        });
    }

    [Theory]
    [InlineData(1, 15, 14, 27), InlineData(1.11f, 17, 15, 31), InlineData(0.65f, 14, 13, 18), InlineData(2.25f, 54, 50, 100)]
    public void EverythingIsInWholePixelsInsideTheDockAndApart(float scale, float nameLine, float driverLine, float percentage)
    {
        foreach (var look in s_looks)
        {
            var plan = Plan(Drive(5), look, new(scale, nameLine, driverLine, percentage));

            List<UiRect> boxes =
            [
                .. plan.Buttons,
                .. plan.Cells.SelectMany(Parts),
            ];
            for (int i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                Assert.True(box is { X: > 0, Y: > 0, Width: > 0, Height: > 0 } && Right(box) < plan.Size.X && Bottom(box) < plan.Size.Y, $"{look}: {box} leaves {plan.Size}");
                Assert.All(new[] { box.X, box.Y, box.Width, box.Height }, v => Assert.Equal(MathF.Round(v), v));
                for (int j = 0; j < i; j++) Assert.True(box.Intersect(boxes[j]) is { Width: 0 } or { Height: 0 }, $"{look}: {box} lies on {boxes[j]}");
            }
        }
    }

    /// <summary>
    /// A click between two vehicles is for neither, and one beside them for the dock's buttons or the world. Side by side the frames are alike high.
    /// </summary>
    [Theory]
    [InlineData(1, 15, 14, 27), InlineData(1.11f, 17, 15, 31), InlineData(0.65f, 14, 13, 18), InlineData(2.25f, 54, 50, 100)]
    public void AVehiclesFrameHoldsItAndNothingElse(float scale, float nameLine, float driverLine, float percentage)
    {
        foreach (var look in s_looks)
        {
            var plan = Plan(Drive(5), look, new(scale, nameLine, driverLine, percentage));
            for (int i = 0; i < plan.Cells.Count; i++)
            {
                var (frame, box) = (plan.Cells[i].Frame, plan.Cells[i].Box);
                Assert.True(frame.X < box.X && frame.Y < box.Y && Right(frame) > Right(box) && Bottom(frame) > Bottom(box), $"{look}: {frame} round {box}");
                Assert.All(Parts(plan.Cells[i]), part =>
                    Assert.True(part.X >= box.X && part.Y >= box.Y && Right(part) <= Right(box) && Bottom(part) <= Bottom(box), $"{look}: {part} leaves {box}"));
                Assert.True(frame is { X: >= 0, Y: >= 0 } && Right(frame) <= plan.Size.X && Bottom(frame) <= plan.Size.Y, $"{look}: {frame} leaves {plan.Size}");
                foreach (var other in plan.Buttons.Concat(plan.Cells.Take(i).Select(c => c.Frame)))
                    Assert.True(frame.Intersect(other) is { Width: 0 } or { Height: 0 }, $"{look}: {frame} lies on {other}");
            }

            if (!look.Vertical) Assert.Single(plan.Cells.Select(c => (c.Frame.Y, c.Frame.Height)).Distinct());
        }
    }

    [Fact]
    public void TheButtonsStandOverAColumnAndLeftOfARow()
    {
        foreach (var look in s_looks)
        {
            var plan = Plan(Drive(3), look);
            Assert.Equal(VehicleHudLayout.Buttons, plan.Buttons.Count);
            Assert.All(plan.Buttons, b => Assert.All(plan.Cells, c => Assert.True(look.Vertical ? Bottom(b) < c.Frame.Y : Right(b) < c.Frame.X, $"{look}: {b} and {c.Frame}")));
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public void AVehicleHasTheGaugesOfWhatItHas(bool compact)
    {
        var scene = new DrivenScene();
        scene.Drive(DrivenScene.Car, v => v with { Health = 0.8f, Fuel = 30, AmmoFill = 0, Tanks = [new(0, FuelPool.Tanks, 40, 30, s_used), new(1, FuelPool.Tanks, 50, 50, s_unused), new(2, FuelPool.Cargo, 500, 100, s_unused)] });
        scene.Drive(DrivenScene.Car, v => v with { FuelCargo = 100, Tanks = [new(0, FuelPool.Cargo, 500, 100, s_unused)] });
        scene.Drive(TestVehicles.Car(), v => v with { AmmoFill = 0.5f });
        var cells = Plan(scene, new(Vertical: true, compact)).Cells;

        // The fuel is that of the tanks the engine uses, as the vehicle's window has it.
        Assert.Equal([(HudGauge.Health, 0.8f), (HudGauge.Fuel, 0.75f), (HudGauge.Ammunition, 0f)], cells[0].Bars.Select(b => (b.Gauge, b.Fill)));
        Assert.Equal([HudGauge.Health], cells[1].Bars.Select(b => b.Gauge));
        Assert.Equal([HudGauge.Health, HudGauge.Ammunition], cells[2].Bars.Select(b => b.Gauge));
    }

    [Theory, InlineData(false), InlineData(true)]
    public void WhateverAVehicleRunsOnHasAGaugeOfItsOwn(bool compact)
    {
        var scene = new DrivenScene();
        scene.Drive(DrivenScene.Car, v => v.OnSteam(DriveViews.Heating, water: TestDrives.Water / 4, carbon: TestDrives.Carbon) with { AmmoFill = 1 });
        scene.Drive(DrivenScene.Car, v => v.OnSteam(DriveViews.Hot));
        scene.Drive(DrivenScene.Car, v => v.OnBatteries(DriveViews.Unplugged, charge: TestDrives.Charge / 5));
        var cells = Plan(scene, new(Vertical: true, compact)).Cells;

        // Half of the way from cold to the heat its engine works at.
        Assert.Equal([(HudGauge.Health, 1f), (HudGauge.Water, 0.25f), (HudGauge.Carbon, 1f), (HudGauge.Ammunition, 1f), (HudGauge.Boiler, 0.5f)], cells[0].Bars.Select(b => (b.Gauge, b.Fill)));
        Assert.Equal([HudGauge.Health, HudGauge.Water, HudGauge.Carbon], cells[1].Bars.Select(b => b.Gauge));
        Assert.Equal([(HudGauge.Health, 1f), (HudGauge.Charge, 0.2f)], cells[2].Bars.Select(b => (b.Gauge, b.Fill)));
        // Only the boiler's is a figure of its own and not a share; beside a bar it is written out.
        Assert.Equal(compact ? [] : [HudGauge.Boiler], cells.SelectMany(c => c.Bars).Where(b => b.Figure is not null).Select(b => b.Gauge));
    }

    /// <summary>
    /// Each more column would take room in every other vehicle's line too.
    /// </summary>
    [Fact]
    public void FuelWaterAndChargeStandInOneColumnOfTheLines()
    {
        var lines = Plan(Drive(5), new(Vertical: true, Compact: true)).Cells;
        Assert.Equal(3, lines.SelectMany(c => c.Bars.Where(b => b.Gauge is HudGauge.Fuel or HudGauge.Water or HudGauge.Charge)).GroupBy(b => b.Bar.X).Single().Count());
    }

    [Fact]
    public void TheHealthIsMarkedWhereTheVehicleBreaksDown()
    {
        foreach (var (definition, share) in new[] { (TestVehicles.Car(), 0.3f), (TestVehicles.Helicopter(), 0.5f), (TestVehicles.Car() with { BreaksUnder = 0.8f }, 0.8f) })
        {
            var scene = new DrivenScene();
            scene.Drive(definition, v => v with { AmmoFill = 1 });
            var bars = Plan(scene).Cells[0].Bars;

            var (bar, mark) = (bars[0].Bar, Assert.NotNull(bars[0].Mark));
            Assert.Equal(bar.X + bar.Width * share, mark.X + mark.Width / 2, 1f);
            Assert.Null(bars[1].Mark);
        }
    }
}
