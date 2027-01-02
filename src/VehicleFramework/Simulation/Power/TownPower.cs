using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Modding;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The electricity a town or an outpost has over for the vehicles plugged in there (<see cref="VehicleCharging"/>; PATCHES.md "Town power"). About
/// once a second the engine shares out what the generators of a grid make: first among its lamps, turrets and machines, then among its batteries.
/// What that leaves is the vehicles' until the next time, so nothing of the town's goes without for them, not even for a second. A patch on that turn
/// adds what they take to the grid's demand and has the engine work out the generators' load by it: they burn fuel for it and the town's panel shows
/// it. A level town with no machine of its own is never shared out: what it makes and what it asks for are looked at here instead, as the engine's
/// panel has them, and its generators burn nothing. With any fault no town gives anything, and plugging in to one is refused (<see cref="Engine"/>).
/// </summary>
internal sealed class TownPower
{
    /// <summary>
    /// The engine's grid, internal there, and the private members used of it and of the system that shares them out.
    /// </summary>
    const string GridType = "Meitou.Simulation.Production.PowerGrid", TownField = "Town", PowerField = "Power", GrantsField = "Grants", AnewMethod = "Invalidate";
    const string TurnMethod = "Share", LoadsMethod = "SetGridLoads", UnsharedMethod = "UnframedPower", SharedField = "_framedTowns";

    /// <summary>
    /// The ticks between two looks at a town that is never shared out: the longest the engine leaves one it shares out (its <c>PowerRoundTicks</c>).
    /// </summary>
    const int LookEvery = 30;
    /// <summary>
    /// The ticks without a grid's turn after which the patch is taken for lost: one .NET compiles a method again under goes without a word.
    /// </summary>
    const int Silence = 10 * LookEvery;

    /// <summary>
    /// What is reached in the engine.
    /// </summary>
    internal sealed record Reached(MethodInfo Turn, MethodInfo Loads, MethodInfo Unshared, FieldInfo Shared, FieldInfo Town, FieldInfo Power, FieldInfo Grants, MethodInfo Anew)
    {
        /// <summary>
        /// Has <paramref name="grid"/> shared out anew at its next turn: the engine keeps what the last one gave while nothing of its own changes.
        /// </summary>
        public void Renew(object grid) => Anew.Invoke(Grants.GetValue(grid), null);

        /// <summary>
        /// Whether the engine shares <paramref name="grid"/> out: it has a machine. With none left anywhere its power step stands still, and the list
        /// stays as it was.
        /// </summary>
        public bool Shares(World world, Production.ProductionSystem system, int grid) =>
            world.Machines.Count > 0 && ((List<int>)Shared.GetValue(system)!).BinarySearch(grid) >= 0;

        /// <summary>
        /// What the level town of <paramref name="grid"/> that isn't shared out makes and asks for now.
        /// </summary>
        public Production.TownPower Totals(Production.ProductionSystem system, World world, int grid) =>
            (Production.TownPower)Unshared.Invoke(system, [world, -grid - 1])!;
    }

    /// <summary>
    /// A grid with vehicles plugged in: those of this tick in their order, what they ask for together, what it had over the last time (negative: it
    /// had no turn yet), what its own batteries took then and the tick of that; and the engine's own grid.
    /// </summary>
    sealed class Grid
    {
        public readonly List<Vehicle> Plugged = [];
        public object? Shared;
        public float Asked, Over = -1, Batteries;
        public long At;
    }

    static ModContext? _mod;
    static Reached? _patched;
    static int _ran;

    /// <summary>
    /// The grids with vehicles plugged in, by the engine's key: an outpost's number, a level town's <c>-(index + 1)</c>. Changed in the vehicles' tick
    /// alone; the engine may share out several grids at once, each on a worker of its own, which changes only its grid's.
    /// </summary>
    readonly Dictionary<int, Grid> _grids = [];
    /// <summary>
    /// The grids with a generator that is a machine, as of tick <see cref="_makersAt"/>.
    /// </summary>
    readonly HashSet<int> _makers = [];
    long _makersAt = -1;

    /// <summary>
    /// What it reaches in the engine; null: the patch isn't there, and no town can be plugged in to.
    /// </summary>
    internal Reached? Engine { get; set; } = _patched;

    /// <summary>
    /// The town or outpost that would supply a vehicle at <paramref name="at"/>, whoever's it is: the nearest of those whose radius holds it and that
    /// have a generator, running or not (null: none). Of a placed town and the outpost standing for it (the engine's <c>TownTwins</c>), which have a
    /// grid each, the outpost where a generator was built there.
    /// </summary>
    public (int Grid, string Name)? At(World world, Vector3 at)
    {
        if (world.SystemOf<Production.ProductionSystem>() is not { } system) return null;

        var makers = Makers(world, system);
        (int, string)? found = null;
        float best = float.PositiveInfinity;
        bool Nearer(Vector3 middle, float radius, out float far) =>
            (far = Vector2.DistanceSquared(new Vector2(middle.X, middle.Z), new Vector2(at.X, at.Z))) <= radius * radius && far < best;

        foreach (var town in world.Buildings.Towns)
            if (Nearer(town.Position, town.Radius, out float far) && makers.Contains(town.Number) && !world.Buildings.IsTownHibernated(town.Number))
                (best, found) = (far, (town.Number, town.Name));

        foreach (var site in world.SystemOf<Population.PopulationSystem>()?.Data.Sites ?? [])
            if (Nearer(site.Position, site.Town.Radius, out float far)
                && (makers.Contains(-site.Index - 1) || site.Buildings.Any(b => b.Generators > 0 && !world.Fixtures.IsDestroyed(b))))
                (best, found) = (far, (-site.Index - 1, site.Town.ShownName()));

        return found;
    }

    HashSet<int> Makers(World world, Production.ProductionSystem system)
    {
        if (_makersAt == world.Tick) return _makers;

        _makersAt = world.Tick;
        _makers.Clear();
        foreach (var machine in world.Machines.All)
            if (machine.Data.IsGenerator && world.Buildings.Find(machine.Site) is { } site) _makers.Add(system.GridOf(world, site));

        return _makers;
    }

    /// <summary>
    /// Before the vehicles plugged in ask (<see cref="Ask"/>): nobody is yet this tick.
    /// </summary>
    public void Clear()
    {
        foreach (var grid in _grids.Values) grid.Plugged.Clear();
    }

    /// <summary>
    /// <paramref name="v"/>, plugged in to <paramref name="grid"/>, asks for <see cref="PlugState.Asked"/>.
    /// </summary>
    public void Ask(World world, int grid, Vehicle v)
    {
        if (!_grids.TryGetValue(grid, out var asking)) _grids[grid] = asking = new Grid { At = world.Tick - LookEvery };
        asking.Plugged.Add(v);
    }

    /// <summary>
    /// After all have asked: each grid's vehicles get what it had over the last time, and those nobody is plugged in to any more are forgotten.
    /// </summary>
    public void Share(World world)
    {
        foreach (var (number, grid) in _grids)
        {
            if (grid.Plugged.Count == 0)
            {
                // Its generators would go on working for them.
                if (grid.Shared is { } shared) Engine?.Renew(shared);
                _grids.Remove(number);
                continue;
            }

            grid.Asked = VehicleCharging.Ask(grid.Plugged);
            if (Engine is { } engine && world.SystemOf<Production.ProductionSystem>() is { } system)
            {
                if (engine.Shares(world, system, number))
                {
                    if (world.Tick - grid.At > Silence) Off(this, $"no turn of grid {number} came by in {Silence} ticks");
                }
                else if (number < 0 && world.Tick - grid.At >= LookEvery) Look(world.Tick, grid, engine.Totals(system, world, number));
            }

            if (grid.Over >= 0) VehicleCharging.Give(grid.Plugged, grid.Over, grid.Batteries);
        }
    }

    static void Look(long tick, Grid grid, Production.TownPower power) =>
        (grid.At, grid.Over, grid.Batteries) = (tick, MathF.Max(0, power.Generated - power.Demand - power.Charging), power.Charging);

    /// <summary>
    /// Patches the engine's sharing (from the framework's <see cref="IMod.Initialize"/>). False, with the reason logged, when it no longer has what
    /// the patch needs or Harmony refuses it.
    /// </summary>
    internal static bool Install(ModContext mod)
    {
        _mod = mod;
        try
        {
            var engine = Reach();
            mod.Harmony.Patch(engine.Turn, new HarmonyMethod(typeof(TownPower), nameof(BeforeTurn)), new HarmonyMethod(typeof(TownPower), nameof(AfterTurn)));
            if (Harmony.GetPatchInfo(engine.Turn) is not { } patches || !patches.Prefixes.Any(p => p.owner == mod.Id) || !patches.Postfixes.Any(p => p.owner == mod.Id))
                throw new MissingMethodException("the patch was not applied");

            _patched = engine;
            return true;
        }
        catch (Exception e)
        {
            mod.LogError($"vehicles can't be charged from towns: {e.GetType().Name}: {e.Message}.");
            return false;
        }
    }

    /// <summary>
    /// Finds what the patch needs of the engine; throws naming what is not there or not as expected.
    /// </summary>
    internal static Reached Reach()
    {
        const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var system = typeof(Production.ProductionSystem);
        var grid = system.Assembly.GetType(GridType) ?? throw new TypeLoadException(GridType);
        // By name too: a patch takes its arguments by the method's own names for them.
        MethodInfo Method(Type of, BindingFlags flags, string name, Type returns, params (Type Type, string Name)[] takes) =>
            of.GetMethod(name, flags, [.. takes.Select(t => t.Type)]) is { } m && m.ReturnType == returns && m.GetParameters().Select(p => p.Name).SequenceEqual(takes.Select(t => t.Name))
                ? m : throw new MissingMethodException(of.Name, name);
        FieldInfo Field(Type of, string name, Type? type = null) =>
            of.GetField(name, Own) is { } f && (type is null || f.FieldType == type) ? f : throw new MissingFieldException(of.Name, name);

        var grants = Field(grid, GrantsField);
        return new Reached(Method(system, Own, TurnMethod, typeof(void), (typeof(World), "world"), (grid, "grid")),
            Method(system, BindingFlags.NonPublic | BindingFlags.Static, LoadsMethod, typeof(void), (grid, "grid")),
            Method(system, Own, UnsharedMethod, typeof(Production.TownPower), (typeof(World), "world"), (typeof(int), "site")),
            Field(system, SharedField, typeof(List<int>)), Field(grid, TownField, typeof(int)), Field(grid, PowerField, typeof(Production.TownPower)),
            grants, Method(grants.FieldType, Own, AnewMethod, typeof(void)));
    }

    /// <summary>
    /// The prefix on a grid's turn: one with vehicles is shared out anew, so that the totals <see cref="AfterTurn"/> finds are the grid's own. On a
    /// worker with several grids at once, as that is.
    /// </summary>
    internal static void BeforeTurn(World world, object grid) => Plugged(world, grid, static (_, grid, engine, _) => engine.Renew(grid));

    /// <summary>
    /// The postfix: everybody on <paramref name="grid"/> has what this turn gives them. What is over is its vehicles', and what they take of it, as
    /// they last asked, goes into its demand.
    /// </summary>
    internal static void AfterTurn(World world, object grid) => Plugged(world, grid, static (world, grid, engine, asking) =>
    {
        if (Interlocked.Exchange(ref _ran, 1) == 0) _mod?.Log("the town power patch runs.");
        var power = (Production.TownPower)engine.Power.GetValue(grid)!;
        asking.Shared = grid;
        Look(world.Tick, asking, power);
        if (MathF.Min(asking.Over, asking.Asked) is not (> 0 and var taken)) return;

        engine.Power.SetValue(grid, power with { Demand = power.Demand + taken });
        engine.Loads.Invoke(null, [grid]);
    });

    /// <summary>
    /// Does <paramref name="what"/> where vehicles are plugged in to <paramref name="grid"/>; nothing ever again after a fault in it.
    /// </summary>
    static void Plugged(World world, object grid, Action<World, object, Reached, Grid> what)
    {
        if (world.SystemOf<VehicleSystem>()?.Towns is not { Engine: { } engine } towns || towns._grids.Count == 0) return;

        try
        {
            if (towns._grids.TryGetValue((int)engine.Town.GetValue(grid)!, out var asking)) what(world, grid, engine, asking);
        }
        catch (Exception e)
        {
            Off(towns, $"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// A fault: no town gives anything for the session.
    /// </summary>
    static void Off(TownPower towns, string why)
    {
        _patched = towns.Engine = null;
        _mod?.LogError($"the town power patch failed and is off: {why}");
    }
}
