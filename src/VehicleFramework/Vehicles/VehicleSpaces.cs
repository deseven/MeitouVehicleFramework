using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles' spaces published to the engine each tick (docs/modding.md "Carriers"), where the bodies ended last tick, for this tick's
/// movement. The decks of the vehicles with a deck and a ramp are carrier floors (closed while the ramp is not fully down: nothing outside
/// reaches them; open: walked onto and built on, README.md "Deck"). The lanes are those of the characters stepping out of a vehicle's way
/// (<see cref="VehicleHorns"/>).
/// </summary>
internal sealed class VehicleSpaces
{
    /// <summary>
    /// The framework's owner value.
    /// </summary>
    static readonly uint Owner = CarrierId.OwnerOf(VehicleFrameworkMod.Id);

    /// <summary>
    /// This tick's lanes, reused.
    /// </summary>
    readonly List<CarrierLane> _lanes = [];
    /// <summary>
    /// This tick's floors, reused.
    /// </summary>
    readonly List<CarrierFloor> _floors = [];
    /// <summary>
    /// Each definition's deck as floor areas and nodes.
    /// </summary>
    readonly Dictionary<VehicleDefinition, (FloorArea[] Areas, FloorNode[] Nodes)> _decks = [];

    /// <summary>
    /// Publishes the lanes of the characters stepping out of the vehicles' way (<paramref name="horns"/>' step) and the decks as floors.
    /// </summary>
    public void Publish(World world, IReadOnlyList<Vehicle> vehicles, VehicleHorns horns)
    {
        _lanes.Clear();
        _floors.Clear();
        foreach (var v in vehicles)
            if (v.Definition is { Deck: { } deck, Ramp: not null }) _floors.Add(Floor(v, deck));

        horns.Step(world, vehicles, _lanes);

        world.CarrierSpaces.SetLanes(Owner, _lanes);
        world.CarrierSpaces.SetFloors(Owner, _floors);
    }

    /// <summary>
    /// A vehicle's deck as a carrier floor: its rectangle and pockets, its mounts as nodes, closed unless its ramp is fully down.
    /// </summary>
    CarrierFloor Floor(Vehicle v, DeckDefinition deck)
    {
        if (!_decks.TryGetValue(v.Definition, out var made))
        {
            FloorArea[] areas = [new(deck.Min, deck.Max), .. deck.Pockets.Select(p => new FloorArea(p.Min, p.Max))];
            FloorNode[] nodes = [.. v.Definition.Mounts.Select(m => new FloorNode(m.NodeType, m.Position, m.Yaw))];
            _decks[v.Definition] = made = (areas, nodes);
        }

        bool open = v.RampDown && v.RampLowered >= 1;
        return new CarrierFloor(v.Id.Carrier, v.Position, v.Rotation, deck.Height, made.Areas) { Closed = !open, Nodes = made.Nodes };
    }
}
