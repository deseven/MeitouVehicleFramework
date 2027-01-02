using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The shells in the world (<see cref="ShellDefinition"/>), stepped once a tick after the weapons: each flies under its gravity, moved exactly
/// along its parabola, and bursts where that first meets a building (a roof, a wall: <see cref="BuildingCover"/>, a little short of it) or the
/// ground as the walkability has it (the terrain, a floor; on open water the waves as drawn where they are read, else the level:
/// <see cref="ShellWater"/>), or where it is when its lifetime is over. A burst is a small blast at its
/// point in its shooter's name (<see cref="VehicleBlasts.Burst"/>), which a building between shelters from; buildings themselves take nothing. They belong to the world, not to the vehicle that
/// launched them: one destroyed meanwhile leaves its shells flying. Serial phases.
/// </summary>
internal sealed class VehicleShells(IReadOnlyDictionary<string, ShellDefinition> known)
{
    /// <summary>
    /// How many halvings find where a tick's arc meets the ground, and how long a burst stays in the snapshot for the display (ticks).
    /// </summary>
    const int Halvings = 12, BurstTicks = 30;
    /// <summary>
    /// Sets the bursts' rolls apart from the vehicles' blasts.
    /// </summary>
    const ulong Salt = 0x5348_454C_4C00UL;

    readonly List<Shell> _flying = [];
    readonly List<BurstView> _bursts = [];
    int _next;

    public int Count => _flying.Count;

    internal IReadOnlyList<Shell> Flying => _flying;

    /// <summary>
    /// Launches <paramref name="shell"/> from <paramref name="from"/> to land at <paramref name="point"/>, off by <paramref name="error"/>, in
    /// <paramref name="shooter"/>'s name (<see cref="WeaponTick.Launch(ShellDefinition, Vector3, Vector3?, LaunchError)"/>); false when its
    /// elevation does not get it there.
    /// </summary>
    public bool Launch(World world, ShellDefinition shell, Vector3 from, Vector3 point, CharacterId shooter, LaunchError error = default)
    {
        if (shell.Velocity(from, point, error) is not { } velocity || !float.IsFinite(from.LengthSquared())) return false;

        var lasting = shooter.IsNone ? LastingId.None : world.LastingIds.GetOrGive(shooter);
        _flying.Add(new Shell(++_next, shell) { Position = from, Velocity = velocity, Shooter = lasting });
        return true;
    }

    /// <summary>
    /// One tick: every shell moves on, and those that met a building of <paramref name="cover"/> (null: none) or the ground (the water as
    /// <paramref name="water"/> has it) or ran out of time burst (<paramref name="burst"/>, at the point, with the shooter's slot or -1 and the
    /// shell's number for its rolls).
    /// </summary>
    public void Step(World world, BuildingCover? cover, ShellWater water, Action<Shell, Vector3, int> burst)
    {
        Func<Vector3, Vector3, Vector3?>? buildings = cover is null ? null : (from, seg) => cover.Struck(world, from, seg);
        float dt = world.TickSeconds;
        _bursts.RemoveAll(b => world.Tick - b.Tick > BurstTicks);
        for (int k = 0; k < _flying.Count; k++)
        {
            var shell = _flying[k];
            int id = shell.Id;
            if (Fly(shell, dt, (x, z, t) => water.Height(id, x, z, t / dt), buildings, out bool landed) is not { } point) continue;

            _flying.RemoveAt(k--);
            int shooter = world.Characters.TryResolveNext(world.LastingIds.Find(shell.Shooter), out int slot) ? slot : -1;
            burst(shell, point, shooter);
            _bursts.Add(new BurstView(shell.Id, shell.Definition, point, world.Tick) { Water = landed && water.Wet(point.X, point.Z) });
        }
    }

    /// <summary>
    /// Moves <paramref name="shell"/> on by <paramref name="dt"/> along its parabola over <paramref name="ground"/> and among
    /// <paramref name="buildings"/> (where a straight flight from a point along a way bursts on one; null: none); where it bursts, or null while it
    /// flies on. Within a tick the arc is taken for its chord when it is looked at for buildings (it sags a hundredth of a unit).
    /// </summary>
    internal static Vector3? Fly(Shell shell, float dt, Func<float, float, float> ground, Func<Vector3, Vector3, Vector3?>? buildings = null) =>
        Fly(shell, dt, (x, z, _) => ground(x, z), buildings, out _);

    /// <summary>
    /// As <see cref="Fly(Shell, float, Func{float, float, float}, Func{Vector3, Vector3, Vector3?}?)"/> over a <paramref name="ground"/> that
    /// changes within the tick (its third argument the seconds into it: the waves); whether it burst on the ground (<paramref name="landed"/>),
    /// not on a building or at its time's end.
    /// </summary>
    internal static Vector3? Fly(Shell shell, float dt, Func<float, float, float, float> ground, Func<Vector3, Vector3, Vector3?>? buildings,
        out bool landed)
    {
        var start = shell.Position;
        var startVelocity = shell.Velocity;
        var pull = new Vector3(0, -shell.Definition.Gravity, 0);
        Vector3 At(float t) => start + startVelocity * t + pull * (0.5f * t * t);
        bool Under(float t) => At(t) is var p && p.Y <= ground(p.X, p.Z, t);

        shell.Age += dt;
        shell.Position = At(dt);
        shell.Velocity = startVelocity + pull * dt;
        Vector3? down = Under(dt) ? At(Crossing(Under, dt)) : null;
        landed = false;
        if (buildings?.Invoke(start, (down ?? shell.Position) - start) is { } struck) return struck;

        landed = down is not null;
        if (down is not null) return down;

        return shell.Age >= shell.Definition.Lifetime ? shell.Position : null;
    }

    /// <summary>
    /// When within the tick's <paramref name="dt"/> seconds the arc goes <paramref name="under"/> the ground, found by halving.
    /// </summary>
    static float Crossing(Func<float, bool> under, float dt)
    {
        float above = 0, below = dt;
        for (int i = 0; i < Halvings; i++)
        {
            float mid = (above + below) / 2;
            if (under(mid)) below = mid;
            else above = mid;
        }

        return below;
    }

    #region Display, save and hash

    /// <summary>
    /// The shells in flight and the bursts of the last second, for the snapshot.
    /// </summary>
    public ShellView[] Views() => [.. _flying.Select(s => new ShellView(s.Id, s.Definition, s.Position, s.Velocity))];

    public BurstView[] Bursts() => [.. _bursts];

    /// <summary>
    /// The shells as the save keeps them, and the next number.
    /// </summary>
    public (IReadOnlyList<SavedShell> Shells, int Next) Saved() =>
        ([.. _flying.Select(s => new SavedShell(s.Id, s.Definition.Id, s.Position, s.Velocity, s.Shooter, s.Age))], _next);

    /// <summary>
    /// The shells a save holds: one whose definition no registered weapon names any more is dropped.
    /// </summary>
    public void Restore(IReadOnlyList<SavedShell>? shells, int next)
    {
        _flying.Clear();
        _next = Math.Max(0, next);
        foreach (var s in shells ?? [])
        {
            if (s.Definition is null || !known.TryGetValue(s.Definition, out var definition)) continue;
            if (!float.IsFinite(s.Position.LengthSquared() + s.Velocity.LengthSquared() + s.Age)) continue;

            _flying.Add(new Shell(s.Id, definition) { Position = s.Position, Velocity = s.Velocity, Shooter = s.Shooter, Age = s.Age });
            _next = Math.Max(_next, s.Id);
        }
    }

    /// <summary>
    /// Adds the shells to the state hash: nothing while there are none and none was launched.
    /// </summary>
    public void Hash(ref StateHasher hasher)
    {
        if (_flying.Count == 0 && _next == 0) return;

        hasher.Add(_next);
        hasher.Add(_flying.Count);
        foreach (var s in _flying)
        {
            hasher.Add(s.Id);
            hasher.Add(Rng.StableHash(s.Definition.Id));
            hasher.Add(s.Position);
            hasher.Add(s.Velocity);
            hasher.Add(s.Age);
            hasher.Add(s.Shooter.Value);
        }
    }

    /// <summary>
    /// The salt of shell <paramref name="id"/>'s burst's rolls.
    /// </summary>
    public static ulong Key(int id) => Salt ^ (ulong)(uint)id;

    #endregion
}
