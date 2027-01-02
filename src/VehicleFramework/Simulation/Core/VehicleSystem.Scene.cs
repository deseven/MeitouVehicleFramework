using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The physics scene round the vehicles, and what mods see of it: its ground and its buildings are made as they are needed, a few tiles a tick.
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// Ground tile units the vehicles may build in one tick (as the ragdolls' budget).
    /// </summary>
    const int TileBudget = 8;
    const float TileMargin = 16;
    /// <summary>
    /// How much farther round the footprint tiles are built ahead of need (units, and seconds of the vehicle's speed): a new tile's buildings are
    /// read on a worker, and the body is held while a tile it needs waits for them, so a big body crossing into fresh tiles stopped dead every few
    /// seconds.
    /// </summary>
    const float TileLead = 2 * Physics.StaticTiles.TileSize, TileLeadSeconds = 1.5f;
    /// <summary>
    /// The spots along its way ahead the ground is made ready round.
    /// </summary>
    const int TileLeadSteps = 3;

    /// <summary>
    /// How far round <paramref name="v"/> the scene must stand for its body to be free (units).
    /// </summary>
    static float SceneNeeded(Vehicle v) => v.Definition.Radius + TileMargin;

    /// <summary>
    /// Builds the scene round <paramref name="v"/> and along its way, as far as the tick's <paramref name="budget"/> goes.
    /// The ground round it first, then along where it heads: a disc wide enough for its speed all round took more tiles a tick than
    /// the budget gives where every tile has trees, the ground under a fast car was not ready, and it was stopped dead for it.
    /// </summary>
    void CoverRound(World world, Vehicle v, ref int budget)
    {
        float reach = SceneNeeded(v);
        _physics!.Tiles.Cover(v.Position, reach + TileLead, _environment!, world.Tick, ref budget);
        Unstick(world, v);
        if (!(v.GroundSpeed > VehicleExits.ExitSpeed) || v.Paused) return;

        // An air vehicle goes any way, and needs the scene as far ahead as it takes to stop: its pilot flies no faster than it
        // sees (FlightSight.Sight), and what stands tall there (a wall, a tower) is only in the scene once its tile is built.
        bool flying = v.Flight is not null;
        var heading = flying ? v.Velocity with { Y = 0 } : v.Forward * v.Speed;
        for (int step = 1; step <= TileLeadSteps; step++)
            _physics.Tiles.Cover(v.Position + heading * (step * TileLeadSeconds / TileLeadSteps), reach + TileLead / 2, _environment!, world.Tick, ref budget);

        // Not for a wedge's follower: its leader has the scene built for them all, and three long leads shared the tick's
        // budget so that none was built far enough.
        if (flying && v.Definition.Flight is { } rotor && v.Flight!.Slot is null)
        {
            var way = Vector3.Normalize(heading);
            float far = FlightSight.SightFor(v, v.Definition.TopSpeed);
            for (float ahead = heading.Length() * TileLeadSeconds + TileLead; ahead <= far; ahead += TileLead)
                _physics.Tiles.Cover(v.Position + way * ahead, rotor.Sweep + v.Flight!.FlockHalf + TileLead / 2, _environment!, world.Tick, ref budget);
        }
    }

    /// <summary>
    /// The first thing a ray from <paramref name="from"/> along <paramref name="way"/> meets within <paramref name="length"/> (units) in the scene the
    /// vehicles collide with: the ground (from above), buildings with all that stands on them (a wall's battlements), rocks, trunks and other
    /// vehicles' bodies, but no characters. Seen by <paramref name="except"/>: not its own body, nor the trees if it goes through them
    /// (<see cref="VehicleDefinition.TreeCollisions"/>). Null for nothing, also where the scene isn't built (<see cref="SceneReady"/>). Serial phases.
    /// </summary>
    public SceneHit? Raycast(Vector3 from, Vector3 way, float length, VehicleId except = default)
    {
        float unit = way.Length();
        return _physics is not null && float.IsFinite(from.LengthSquared()) && float.IsFinite(unit) && unit > 0 && length > 0 && float.IsFinite(length)
            ? _physics.Raycast(from, way / unit, length, except.Value)
            : null;
    }

    /// <summary>
    /// The farthest round a point <see cref="SceneReady"/> builds the scene (units: 50 m).
    /// </summary>
    public const float SceneReach = 500;

    /// <summary>
    /// Whether the scene (<see cref="Raycast"/>) is built round <paramref name="at"/> within <paramref name="reach"/> (units, at most
    /// <see cref="SceneReach"/>). It stands only round the vehicles and, for a minute, where this asked for it; it is built as it is asked for, a
    /// little a tick for all mods together (10 m round a point: at once on open ground, about a second among buildings). So ask before each look,
    /// and look once it says yes. Never where the world has no vehicle. Serial phases.
    /// </summary>
    public bool SceneReady(World world, Vector3 at, float reach)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfNegative(reach);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reach, SceneReach);
        if (_physics is null || _vehicles.Count == 0 || !float.IsFinite(at.LengthSquared())) return false;

        if (_lookTick != world.Tick) (_lookTick, _lookBudget) = (world.Tick, LookBudget);
        _physics.Tiles.Cover(at, reach, Environment(world), world.Tick, ref _lookBudget);
        return _physics.Tiles.Covered(at, reach);
    }

    /// <summary>
    /// Ground tile units all mods' looks together may build in one tick, besides the vehicles' own (<see cref="TileBudget"/>), and what is left of
    /// it in the tick of the last look.
    /// </summary>
    const int LookBudget = 8;
    int _lookBudget;
    long _lookTick = -1;

    /// <summary>
    /// Ground tile units a tick an air vehicle's look for a landing spot may build.
    /// </summary>
    const int SpotBudget = 16;

    /// <summary>
    /// Makes the physics ground round <paramref name="at"/> ready within <paramref name="reach"/>, a few tiles a call (an air vehicle's
    /// look for a landing spot).
    /// </summary>
    internal void Cover(World world, Vector3 at, float reach)
    {
        int budget = SpotBudget;
        _physics!.Tiles.Cover(at, reach, _environment!, world.Tick, ref budget);
    }
}
