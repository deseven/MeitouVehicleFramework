namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's load: its riders and deck passengers, each its body (<see cref="MaleBody"/> or <see cref="FemaleBody"/>) and
/// everything in its inventory (what it wears included), its own inventory's items, and the vehicles held on its closed deck, each its whole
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
    public static void Update(World world, VehiclePhysics physics, Vehicle v, IReadOnlyList<Vehicle> all)
    {
        int key = Aboard(v, all);
        if (key == v.LoadKey && (world.Tick + v.Id.Value) % Every != 0) return;

        v.LoadKey = key;
        float load = Count(world, v, all);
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
    /// The load now: every rider's and deck passenger's weight, the items in each of its inventories, and each carried vehicle's mass (its load as last
    /// counted).
    /// </summary>
    static float Count(World world, Vehicle v, IReadOnlyList<Vehicle> all)
    {
        float load = 0;
        foreach (var inventory in v.Inventories) load += inventory.ContentWeight();
        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Definition.Seats[s].Walks) load += Person(world, v.Riders[s]);   // a walker carries itself
        foreach (var a in v.Aboard) load += Person(world, a);
        if (v.Definition.Deck is not null)
            foreach (var c in all)
                if (c.Carrier?.Vehicle == v.Id) load += c.Mass;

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
