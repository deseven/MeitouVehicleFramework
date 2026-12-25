using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles' spaces published to the engine each tick (docs/modding.md "Carriers"), where the bodies ended last tick, for this tick's
/// movement. The decks of the vehicles with a deck and a ramp are carrier floors (closed while the ramp is not fully down: nothing outside
/// reaches them; open: walked onto and built on). The lanes are those of the characters stepping out of a vehicle's way
/// (<see cref="VehicleHorns"/>).
/// </summary>
internal sealed class VehicleSpaces
{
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
    /// Each definition's deck as floors: each one's height, areas and nodes.
    /// </summary>
    readonly Dictionary<VehicleDefinition, (float Height, FloorArea[] Areas, FloorNode[] Nodes)[]> _decks = [];

    /// <summary>
    /// Publishes the lanes of the characters stepping out of the vehicles' way (<paramref name="horns"/>' step) and the decks as floors.
    /// </summary>
    public void Publish(World world, IReadOnlyList<Vehicle> vehicles, VehicleHorns horns)
    {
        _lanes.Clear();
        _floors.Clear();
        foreach (var v in vehicles)
            if (v.Definition is { Deck: { } deck, Ramp: not null }) Floors(v, deck);

        horns.Step(world, vehicles, _lanes);

        world.CarrierSpaces.SetLanes(Owner, _lanes);
        world.CarrierSpaces.SetFloors(Owner, _floors);
    }

    /// <summary>
    /// A vehicle's deck as carrier floors, closed unless it is open (<see cref="Vehicle.DeckOpen"/>): the main one (its rectangle less its levels', and its
    /// pockets) and one for each level at its middle's height (<see cref="DeckDefinition.Levels"/>), each with the mounts standing on it as nodes.
    /// </summary>
    void Floors(Vehicle v, DeckDefinition deck)
    {
        if (!_decks.TryGetValue(v.Definition, out var made)) _decks[v.Definition] = made = Made(v.Definition, deck);

        bool open = v.DeckOpen;
        foreach (var (height, areas, nodes) in made)
            _floors.Add(new CarrierFloor(v.Id.Carrier, v.Position, v.Rotation, height, areas) { Closed = !open, Nodes = nodes });
    }

    /// <summary>
    /// The floors of a definition's deck (<see cref="Floors"/>).
    /// </summary>
    static (float Height, FloorArea[] Areas, FloorNode[] Nodes)[] Made(VehicleDefinition d, DeckDefinition deck)
    {
        var main = new List<FloorArea> { new(deck.Min, deck.Max) };
        // A hollow level leaves the floor under it.
        foreach (var level in deck.Levels.Where(l => !l.Hollow)) main = [.. main.SelectMany(a => Minus(a, level))];

        FloorNode[] On(int floor) =>
            [.. d.Mounts.Where(m => LevelOf(deck, m.Position) == floor).Select(m => new FloorNode(m.NodeType, m.Position, m.Yaw))];

        var floors = new List<(float, FloorArea[], FloorNode[])> { (deck.Height, [.. main, .. deck.Pockets.Select(p => new FloorArea(p.Min, p.Max))], On(-1)) };
        for (int i = 0; i < deck.Levels.Count; i++)
        {
            var l = deck.Levels[i];
            floors.Add(((l.Aft + l.Fore) / 2, [new FloorArea(l.Min, l.Max)], On(i)));
        }

        return [.. floors];
    }

    /// <summary>
    /// The level whose floor holds <paramref name="local"/>: the last one over its point (x, z) whose floor is the one its height stands on
    /// (<see cref="DeckDefinition.FloorAt(Vector2, float)"/>), -1 for the main deck.
    /// </summary>
    static int LevelOf(DeckDefinition deck, Vector3 local)
    {
        var xz = new Vector2(local.X, local.Z);
        float floor = deck.FloorOr(xz, local.Y);
        for (int i = deck.Levels.Count - 1; i >= 0; i--)
            if (deck.Levels[i].Contains(xz) && MathF.Abs(deck.Levels[i].HeightAt(xz.Y) - floor) < 1e-3f) return i;

        return -1;
    }

    /// <summary>
    /// The rectangle <paramref name="a"/> less <paramref name="level"/>'s: itself when they don't overlap, else the up to four pieces round it.
    /// </summary>
    static IEnumerable<FloorArea> Minus(FloorArea a, DeckLevel level)
    {
        var (lo, hi) = (Vector2.Max(a.Min, level.Min), Vector2.Min(a.Max, level.Max));
        if (lo.X >= hi.X || lo.Y >= hi.Y)
        {
            yield return a;
            yield break;
        }

        if (a.Min.Y < lo.Y) yield return new FloorArea(a.Min, new Vector2(a.Max.X, lo.Y));
        if (hi.Y < a.Max.Y) yield return new FloorArea(new Vector2(a.Min.X, hi.Y), a.Max);
        if (a.Min.X < lo.X) yield return new FloorArea(new Vector2(a.Min.X, lo.Y), new Vector2(lo.X, hi.Y));
        if (hi.X < a.Max.X) yield return new FloorArea(new Vector2(hi.X, lo.Y), new Vector2(a.Max.X, hi.Y));
    }
}
