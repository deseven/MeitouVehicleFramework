using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests;

public class SetupTests
{
    [Fact]
    public void TheEngineAndTheFrameworkLoad()
    {
        Assert.True(new Meitou.Simulation.WorldSettings().TickSeconds > 0);
        Assert.NotNull(new VehicleDefinition("test").Problem());
    }
}
