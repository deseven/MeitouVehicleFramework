using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a route plan is at, for the map (README.md "Planning"): each candidate's way across the world and how much of it is driven
/// ahead so far, written by the plan's workers and read by the interface; once done, the candidate taken. Safe on any thread.
/// </summary>
internal sealed class PlanProgress(VehicleId vehicle, Vector3 from, Vector3 goal)
{
    /// <summary>
    /// The newest plan (null: none to show): the one in flight, or the one its vehicle drives now.
    /// </summary>
    internal static volatile PlanProgress? Latest;

    /// <summary>
    /// A candidate as the map draws it: its way across the world, what of it is driven ahead (both X, Z), and whether it is given up.
    /// </summary>
    public readonly record struct Candidate(Vector2[] Way, Vector2[] Driven, bool Failed, bool Reached)
    {
        /// <summary>
        /// Where the search for its way across the world is at (empty once the way is found).
        /// </summary>
        public Vector2[] Probe { get; init; } = [];
    }

    readonly object _lock = new();
    readonly List<(Vector2[] Way, Vector2[] Driven, bool Failed, bool Reached)> _candidates = [];
    readonly Dictionary<int, Vector2[]> _probes = [];
    long _doneAt;

    /// <summary>
    /// When the plan was asked for and when it finished (<see cref="Environment.TickCount64"/>; 0: not yet).
    /// </summary>
    public long StartedAt { get; } = Environment.TickCount64;
    public long DoneAt => Volatile.Read(ref _doneAt);
    volatile int _chosen = -1;
    volatile bool _done;

    /// <summary>
    /// Whose plan it is, and from where to where.
    /// </summary>
    public VehicleId Vehicle => vehicle;
    public Vector2 From => new(from.X, from.Z);
    public Vector2 Goal => _goal ?? new(goal.X, goal.Z);
    Vector2? _goal;

    /// <summary>
    /// The plan heads for <paramref name="fitted"/> instead of the goal as given.
    /// </summary>
    public void MoveGoal(Vector3 fitted) => _goal = new(fitted.X, fitted.Z);

    /// <summary>
    /// Whether the plan is finished, and the candidate taken (-1: none, or not yet).
    /// </summary>
    public bool Done => _done;
    public int Chosen => _chosen;

    /// <summary>
    /// Makes room for <paramref name="count"/> candidates.
    /// </summary>
    public void Start(int count)
    {
        lock (_lock)
            while (_candidates.Count < count) _candidates.Add(([], [], false, false));
    }

    /// <summary>
    /// Candidate <paramref name="index"/>'s way across the world (a new one: what was driven of the last is dropped).
    /// </summary>
    public void Way(int index, IReadOnlyList<Vector3> way)
    {
        lock (_lock)
        {
            _probes.Remove(index);
            if (index < _candidates.Count) _candidates[index] = (Flat(way), [], false, false);
        }
    }

    /// <summary>
    /// Where the search for candidate <paramref name="index"/>'s way across the world is at (null: it ended without one).
    /// </summary>
    public void Probe(int index, IReadOnlyList<Vector3>? reach)
    {
        lock (_lock)
        {
            if (reach is null) _probes.Remove(index);
            else _probes[index] = Flat(reach);
        }
    }

    /// <summary>
    /// What of candidate <paramref name="index"/> is driven ahead now.
    /// </summary>
    public void Driven(int index, IReadOnlyList<Vector3> points)
    {
        lock (_lock)
            if (index < _candidates.Count) _candidates[index] = _candidates[index] with { Driven = Flat(points) };
    }

    /// <summary>
    /// Candidate <paramref name="index"/> is given up.
    /// </summary>
    public void Fail(int index)
    {
        lock (_lock)
            if (index < _candidates.Count) _candidates[index] = _candidates[index] with { Failed = true };
    }

    /// <summary>
    /// Candidate <paramref name="index"/> reaches the goal, by <paramref name="path"/>.
    /// </summary>
    public void Reach(int index, IReadOnlyList<Vector3> path)
    {
        lock (_lock)
            if (index < _candidates.Count) _candidates[index] = _candidates[index] with { Driven = Flat(path), Reached = true };
    }

    /// <summary>
    /// The plan is finished: candidate <paramref name="chosen"/> is taken (-1: none), with <paramref name="path"/> its final path.
    /// </summary>
    public void Finish(int chosen, IReadOnlyList<Vector3> path)
    {
        lock (_lock)
            if (chosen >= 0 && chosen < _candidates.Count) _candidates[chosen] = _candidates[chosen] with { Driven = Flat(path) };

        _chosen = chosen;
        Volatile.Write(ref _doneAt, Environment.TickCount64);
        _done = true;
    }

    /// <summary>
    /// The candidates as they are now.
    /// </summary>
    public Candidate[] Candidates()
    {
        lock (_lock)
            return [.. _candidates.Select((c, k) => new Candidate(c.Way, c.Driven, c.Failed, c.Reached) { Probe = _probes.GetValueOrDefault(k) ?? [] })];
    }

    static Vector2[] Flat(IReadOnlyList<Vector3> points)
    {
        var flat = new Vector2[points.Count];
        for (int k = 0; k < flat.Length; k++) flat[k] = new Vector2(points[k].X, points[k].Z);

        return flat;
    }
}
