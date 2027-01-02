namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles coupled together, from the one that pulls them (<paramref name="head"/>) to the last. A vehicle coupled to nothing is a train of its
/// own, so a rule for trains needs no other for single vehicles.
/// </summary>
internal readonly struct Train(Vehicle head)
{
    public Vehicle Head { get; } = head;

    /// <summary>
    /// What all of them weigh with their loads (kg).
    /// </summary>
    public float Mass
    {
        get
        {
            float mass = 0;
            foreach (var v in this) mass += v.Mass;
            return mass;
        }
    }

    /// <summary>
    /// Whether one of them is being moved over to its hitch now (<see cref="Coupling.Move"/>).
    /// </summary>
    public bool Moving
    {
        get
        {
            foreach (var v in this)
                if (v.Coupling is { Move: not null }) return true;

            return false;
        }
    }

    public Enumerator GetEnumerator() => new(Head);

    public struct Enumerator(Vehicle head)
    {
        Vehicle? _next = head;
        public Vehicle Current { get; private set; } = head;

        public bool MoveNext()
        {
            if (_next is null) return false;

            (Current, _next) = (_next, _next.Towing);
            return true;
        }
    }
}
