namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's load: its riders and deck passengers, each its body (<see cref="MaleBody"/> or <see cref="FemaleBody"/>) and
/// everything in its inventory (what it wears included), its own inventory's items (fuel items by their litres, tanks with theirs), the fuel in its tanks and its water and carbon (<see cref="FuelTanks.Density"/>), and the vehicles held on its closed deck, each its whole
/// mass with its own load (<see cref="VehicleLoads"/>: held, they push nothing on it; one on an open deck stands on it through its wheels
/// already). Counted once a second, each vehicle on its own tick of
/// the second so the counts spread out, and at once when someone gets on or off; the body takes the new mass when it changes. Serial phases.
/// </summary>
internal static class VehicleWeights
{
    /// <summary>
    /// A man's and a woman's body (kg), without what they carry.
    /// </summary>
    const float MaleBody = 80, FemaleBody = 60;
    /// <summary>
    /// How often a vehicle's load is counted again while nobody gets on or off (ticks).
    /// </summary>
    const int Every = 30;
    /// <summary>
    /// The least change of load the body is given (kg).
    /// </summary>
    const float Least = 0.5f;

    /// <summary>
    /// Before the step: <paramref name="v"/>'s load counted when its second comes round, who is aboard changed or it has a new definition (an
    /// component), and its body given the new mass.
    /// </summary>
    public static void Update(World world, VehiclePhysics physics, Vehicle v, IReadOnlyList<Vehicle> all, IReadOnlyDictionary<string, float> fuels,
        IReadOnlyDictionary<string, ComponentDefinition> components)
    {
        int key = Aboard(v, all);
        if (key == v.LoadKey && (world.Tick + v.Id.Value) % Every != 0) return;

        v.LoadKey = key;
        float load = Count(world, v, all, fuels, components);
        if (MathF.Abs(load - v.Load) >= Least) v.Load = load;
        if (v.Held || MathF.Abs(v.Mass - v.BodyMass) < Least) return;

        // A held (kinematic) body takes it when it is let go (VehicleSystem.Hold).
        physics.Simulation.Bodies[v.Body].SetLocalInertia(VehiclePhysics.InertiaOf(v.Definition, v.Mass));
        v.BodyMass = v.Mass;
    }

    /// <summary>
    /// A key of who and what is aboard: the riders, deck passengers and carried vehicles, so one getting on, off or swapping places changes it
    /// (FNV-1a over their ids: deterministic, unlike <see cref="HashCode"/>'s seeded one).
    /// </summary>
    static int Aboard(Vehicle v, IReadOnlyList<Vehicle> all)
    {
        uint hash = 2166136261;
        foreach (var r in v.Riders) hash = Mix(Mix(hash, r.Slot), r.Generation);
        hash = Mix(hash, -2);
        foreach (var a in v.Aboard) hash = Mix(Mix(hash, a.Slot), a.Generation);
        if (v.Definition.Deck is not null)
        {
            hash = Mix(hash, -3);
            foreach (var c in all)
                if (c.Carrier?.Vehicle == v.Id) hash = Mix(hash, c.Id.Value);
        }

        return (int)(hash & int.MaxValue);

        static uint Mix(uint hash, int value) => (hash ^ (uint)value) * 16777619;
    }

    /// <summary>
    /// The load now: every rider's and deck passenger's weight, the items in each of its inventories and in its ammo store, what its stores hold, and each carried vehicle's
    /// mass (its load as last counted). A fuel item (<paramref name="fuels"/>) in its own storage weighs what its litres do, not its record's
    /// weight: fuel's load is the same in a tank and in cans; a tank (<paramref name="components"/>) lying there weighs its record's weight and its
    /// fuel's.
    /// </summary>
    internal static float Count(World world, Vehicle v, IReadOnlyList<Vehicle> all, IReadOnlyDictionary<string, float> fuels,
        IReadOnlyDictionary<string, ComponentDefinition> components)
    {
        var tanks = FuelTanks.Of(v);
        float load = tanks.Sum(t => FuelTanks.IsFuel(t.Pool) ? FuelTanks.Litres(v, t) : 0) * VehicleDefinition.FuelDensity
            + tanks.Sum(t => FuelTanks.IsFuel(t.Pool) ? 0 : FuelTanks.Litres(v, t) * FuelTanks.Density(t.Pool));
        foreach (var inventory in v.Inventories) load += Held(inventory, fuels, components);
        load += v.AmmoStore?.ContentWeight() ?? 0;
        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Definition.Seats[s].Walks) load += Person(world, v.Riders[s]);   // a walker carries itself
        foreach (var a in v.Aboard) load += Person(world, a);
        if (v.Definition.Deck is not null)
            foreach (var c in all)
                if (c.Carrier?.Vehicle == v.Id) load += c.Mass;

        return load;
    }

    /// <summary>
    /// What the items in a storage weigh: a fuel item by its litres, a tank (or any other store) with what it holds, anything else by its record.
    /// </summary>
    internal static float Held(Meitou.Simulation.Items.Inventory inventory, IReadOnlyDictionary<string, float> fuels, IReadOnlyDictionary<string, ComponentDefinition> components)
    {
        float load = inventory.ContentWeight();
        foreach (var item in inventory.Items)
            if (fuels.TryGetValue(item.Record, out float litres))
                load += item.Quantity * (litres * VehicleDefinition.FuelDensity - item.UnitWeight);
            else if (components.TryGetValue(item.Record, out var tank) && tank.Holds is > 0 and var holds)
                load += ((item.Quantity - 1) * holds + FuelTanks.Litres(item, holds)) * FuelTanks.Density(FuelTanks.PoolOf(tank));
        return load;
    }

    /// <summary>
    /// A character's weight: its body and everything in its inventory (none for one that is gone).
    /// </summary>
    static float Person(World world, CharacterId id)
    {
        if (id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold) return 0;

        return Person(cold);
    }

    /// <summary>
    /// A character's weight: its body and everything in its inventory.
    /// </summary>
    internal static float Person(CharacterCold cold)
    {
        float body = cold.Appearance?.Female == true ? FemaleBody : MaleBody;
        return body + (cold.Inventory?.ContentWeight(skipDeath: cold.Medical is not { Dead: true }) ?? 0);
    }
}
