namespace VehicleFramework.Vehicles;

/// <summary>
/// The riders of walking seats (README.md "Walking seats"; <see cref="SeatDefinition.Walks"/>) put at their places before the tick's
/// animation, each in its own partition: the animation plays a character's gait for the way it moved in the tick, and one put there after
/// it (as the seated are, <see cref="VehicleSystem"/>'s step) would stand still to it. They are a tick behind their vehicle's body for it.
/// </summary>
public sealed class VehicleWalkers : ITickSystem
{
    /// <summary>
    /// The world's vehicles, found once a tick (serial).
    /// </summary>
    VehicleSystem? _vehicles;

    /// <summary>
    /// Finds the vehicle system.
    /// </summary>
    public void Schedule(World world) => _vehicles = world.SystemOf<VehicleSystem>();

    /// <summary>
    /// Puts the partition's walkers at their places (<see cref="VehicleRiders.Walk"/>).
    /// </summary>
    public void Act(World world, Partition partition, EffectBuffer effects)
    {
        if (_vehicles is not { } vehicles) return;

        var table = world.Characters;
        foreach (var v in vehicles.All)
        {
            for (int s = 0; s < v.Riders.Length; s++)
            {
                var id = v.Riders[s];
                if (id.IsNone || !v.Definition.Seats[s].Walks || id.Slot < partition.Start || id.Slot >= partition.End) continue;
                if (table.IdOf(id.Slot) == id && table.Cold(id.Slot)?.Riding is { } seat && seat.Vehicle == v.Id) VehicleRiders.Walk(world, v, s, id.Slot);
            }
        }
    }
}
