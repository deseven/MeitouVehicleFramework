using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The kinds of store a vehicle has. All of a kind are filled, drawn from and used as one; workers work at each kind one at a time unless it is
/// shared.
/// </summary>
public enum FuelPool : byte
{
    /// <summary>
    /// Regular tanks, whose fuel an engine may burn (<see cref="VehicleDefinition.FuelCapacity"/>, litres).
    /// </summary>
    Tanks,
    /// <summary>
    /// Transport tanks, whose fuel it only carries (<see cref="VehicleDefinition.FuelCargoCapacity"/>, litres).
    /// </summary>
    Cargo,
    /// <summary>
    /// A steam engine's water (<see cref="VehicleDefinition.WaterCapacity"/>, litres).
    /// </summary>
    Water,
    /// <summary>
    /// The carbon its boiler is fired with (<see cref="VehicleDefinition.CarbonCapacity"/>, kilograms).
    /// </summary>
    Carbon,
    /// <summary>
    /// An electric drive's batteries (<see cref="VehicleDefinition.BatteryCapacity"/>, kilowatt hours).
    /// </summary>
    Battery,
}

/// <summary>
/// What an engine uses of one kind of store (<see cref="VehicleDefinition.Feed"/>): how much an hour at its full rated power (litres, kilograms,
/// kilowatt hours) and the share of that it uses idling.
/// </summary>
internal readonly record struct EngineFeed(FuelPool Pool, float Full, float Idle);

/// <summary>
/// What a tank's switches for workers (<see cref="FuelTap.Gives"/>, <see cref="FuelTap.Takes"/>) make of it.
/// </summary>
internal enum FuelClass
{
    /// <summary>
    /// Refuelled from any fuel, never drawn from: the usual tank, and the chassis' own.
    /// </summary>
    TakesOnly,
    /// <summary>
    /// Drawn from for tanks that take only, and refuelled only with spare fuel (fuel items or a gives-only tank).
    /// </summary>
    Both,
    /// <summary>
    /// Neither: workers leave it alone (the engine still burns it when it is used).
    /// </summary>
    Neither,
    /// <summary>
    /// A pure source: drawn from, never refuelled.
    /// </summary>
    GivesOnly,
}

/// <summary>
/// One of a vehicle's tanks: a fuel slot's (its index in <see cref="VehicleDefinition.FuelSlots"/>), the chassis' own of a kind
/// (<see cref="OwnFuel"/>, <see cref="OwnCargo"/>) or one of its named built-in tanks (<see cref="BuiltInSlot"/>), the kind, the litres it
/// holds and its switches.
/// </summary>
internal readonly record struct FuelTank(int Slot, FuelPool Pool, float Capacity, FuelTap Tap)
{
    public const int OwnFuel = -1, OwnCargo = -2;

    /// <summary>
    /// The chassis' built-in tank <paramref name="index"/> (<see cref="VehicleDefinition.BuiltInTanks"/>) as a tank's slot.
    /// </summary>
    public static int BuiltInSlot(int index) => -3 - index;

    public bool Own => Slot < 0;

    public bool BuiltIn => Slot <= -3;

    /// <summary>
    /// Whether it is filled and drawn from together with those like it beside it, not before or after them.
    /// </summary>
    public bool Together => BuiltIn || Pool == FuelPool.Battery;

    /// <summary>
    /// Its index among the chassis' built-in tanks (for one that is).
    /// </summary>
    public int Index => -3 - Slot;

    public FuelClass Class => FuelTanks.ClassOf(Tap);
}

/// <summary>
/// The fuel in a vehicle's tanks, each holding its own, and in the same way the water, the carbon and the charge in its stores of those (what is
/// said here of a tank, its litres and its fuel goes for them; they are components' only, never the chassis' own, and a battery's switches are
/// fixed: used, and no worker's business). A fuel slot's tank keeps it in its component's item, as a kit keeps its charges: the
/// item's record has the tank's litres as its charges (<see cref="VehicleComponents.AddRecords"/>), so a full tank's
/// <see cref="ItemInstance.Charges"/> are its litres, and the engine shows them in its tooltip and charge bar and keeps them wherever the item
/// goes (a tank taken out keeps its fuel, in another vehicle too; decided by the user). The game's price goes by the charges as well: an
/// empty tank sells for nothing, which is accepted. In a vehicle a tank holds its share of full of its slot's
/// <see cref="FuelSlot.Capacity"/> (the same litres unless the slot adapts the component). A part-full tank's item carries a mark of the
/// framework's own (<see cref="Mark"/>, one per tank) that keeps it out of every stack and join: the engine pools two charged items of a kind
/// into one unit where their charges fit in one, and two half-empty tanks would have made one, the other gone. The chassis' own tank of each
/// kind has no item: the vehicle keeps its litres (<see cref="Vehicle.OwnFuel"/>, <see cref="Vehicle.OwnCargo"/>); it takes fuel, has no
/// switches and is burnt last. A chassis with named built-in tanks (<see cref="VehicleDefinition.BuiltInTanks"/>) has them instead of its own
/// regular tank: each holds its own litres (<see cref="Vehicle.BuiltIn"/>) and has its own switches (<see cref="Vehicle.BuiltInTaps"/>,
/// starting used, taking and not giving), comes after the fuel slots' in their class, and where several of them are worked in a row
/// (burnt, poured into, drawn from) the litres are shared among them by what each holds or has room for, so tanks equally full stay so
/// (a pair port and starboard keeps the trim). Batteries are worked together in the same way, as banks wired in parallel are: one after the
/// other, all but the last would be empty long before the vehicle is, and only those would charge.
/// <para>The engine burns only regular tanks that are used (<see cref="FuelTap.Use"/>): gives-only first, then both, neither and takes-only,
/// slot order within a class, the chassis' own last, so what workers may draw goes first and the reserve last. Workers fill takes-only room
/// from any fuel and both-on room only from spare fuel (<see cref="Room"/>), draw from giving tanks (<see cref="Drawable"/>), and leave
/// gives-only and neither tanks unfilled: fuel goes from gives-only tanks to the others and from both-on ones to takes-only ones, never round.</para>
/// </summary>
internal static class FuelTanks
{
    /// <summary>
    /// Litres a tank is taken to be empty or full within (what is poured and drawn is worked out in floats).
    /// </summary>
    public const float Snap = 1e-4f;

    /// <summary>
    /// The kinds of store there are, in the order they are listed in.
    /// </summary>
    public static readonly IReadOnlyList<FuelPool> Pools = [FuelPool.Tanks, FuelPool.Cargo, FuelPool.Water, FuelPool.Carbon, FuelPool.Battery];

    public static float Capacity(VehicleDefinition d, FuelPool pool) => pool switch
    {
        FuelPool.Tanks => d.FuelCapacity,
        FuelPool.Cargo => d.FuelCargoCapacity,
        FuelPool.Water => d.WaterCapacity,
        FuelPool.Carbon => d.CarbonCapacity,
        _ => d.BatteryCapacity,
    };

    public static bool Shared(VehicleDefinition d, FuelPool pool) => pool switch
    {
        FuelPool.Tanks => d.FuelShared,
        FuelPool.Cargo => d.FuelCargoShared,
        FuelPool.Water => d.WaterShared,
        FuelPool.Carbon => d.CarbonShared,
        _ => false,
    };

    /// <summary>
    /// What a litre, a kilogram or a kilowatt hour of <paramref name="pool"/> weighs (kg).
    /// </summary>
    public static float Density(FuelPool pool) => pool switch
    {
        FuelPool.Tanks or FuelPool.Cargo => VehicleDefinition.FuelDensity,
        FuelPool.Water => VehicleDefinition.WaterDensity,
        FuelPool.Carbon => 1,
        _ => 0,
    };

    public static FuelPool PoolOf(FuelSlot slot) => PoolOf(slot.Cargo, slot.Water, slot.Carbon, slot.Battery);

    /// <summary>
    /// The kind of store <paramref name="component"/> is, for one that holds something (<see cref="ComponentDefinition.Holds"/>).
    /// </summary>
    public static FuelPool PoolOf(ComponentDefinition component) => PoolOf(component.FuelCargo, component.Water, component.Carbon, component.Battery);

    static FuelPool PoolOf(float cargo, float water, float carbon, float battery) =>
        cargo > 0 ? FuelPool.Cargo : water > 0 ? FuelPool.Water : carbon > 0 ? FuelPool.Carbon : battery > 0 ? FuelPool.Battery : FuelPool.Tanks;

    /// <summary>
    /// The switches the store <paramref name="component"/> starts with (<see cref="FuelSlot.Default"/>): as it says, a transport tank's fuel never
    /// used; a battery's <see cref="BatteryTap"/>.
    /// </summary>
    public static FuelTap DefaultOf(ComponentDefinition component) => component.Battery > 0
        ? BatteryTap
        : new FuelTap(!(component.FuelCargo > 0) && component.FuelUsed, component.FuelGives, component.FuelTakes);

    /// <summary>
    /// A battery's switches, which nobody sets: used, neither giving nor taking, since no worker carries electricity.
    /// </summary>
    public static readonly FuelTap BatteryTap = new(Use: true, Gives: false, Takes: false);

    /// <summary>
    /// Whether <paramref name="slot"/>'s switch <paramref name="which"/> can be set: a transport tank's fuel is never used, a battery has no switches.
    /// </summary>
    public static bool Settable(FuelSlot slot, FuelSwitch which) => PoolOf(slot) switch
    {
        FuelPool.Battery => false,
        FuelPool.Cargo => which != FuelSwitch.Use,
        _ => true,
    };

    /// <summary>
    /// The litres of <paramref name="pool"/> the chassis holds of its own (no slot's): of fuel only.
    /// </summary>
    public static float Own(VehicleDefinition d, FuelPool pool) => pool is not (FuelPool.Tanks or FuelPool.Cargo) ? 0
        : MathF.Max(0, Capacity(d, pool) - d.FuelSlots.Where(s => PoolOf(s) == pool).Sum(s => s.Capacity));

    /// <summary>
    /// The switches a built-in tank starts with: used, taking fuel, giving none (as a tank component's defaults).
    /// </summary>
    public static readonly FuelTap BuiltInDefault = new(Use: true, Gives: false, Takes: true);

    /// <summary>
    /// The key a built-in tank's switches go by in commands and saves, in place of a fuel slot's id (<see cref="SetFuelTap.Slot"/>).
    /// </summary>
    public static string BuiltInKey(int index) => FormattableString.Invariant($"built-in-{index}");

    /// <summary>
    /// The built-in tank <paramref name="key"/> names (<see cref="BuiltInKey"/>) of <paramref name="d"/>, or -1.
    /// </summary>
    public static int BuiltInOf(VehicleDefinition d, string key)
    {
        for (int i = 0; i < d.BuiltInTanks.Count; i++)
            if (key == BuiltInKey(i)) return i;
        return -1;
    }

    /// <summary>
    /// <paramref name="litres"/> of a chassis' own regular fuel spread over its built-in tanks <paramref name="tanks"/> in proportion to what
    /// each holds.
    /// </summary>
    static float[] Spread(IReadOnlyList<BuiltInTank> tanks, float litres)
    {
        float all = tanks.Sum(t => t.Capacity);
        return [.. tanks.Select(t => all > 0 ? Math.Clamp(litres * t.Capacity / all, 0, t.Capacity) : 0)];
    }

    /// <summary>
    /// How many workers may work at <paramref name="pool"/> of <paramref name="d"/> at once: any number where it is shared, else one per named
    /// built-in tank (one with none).
    /// </summary>
    public static int Places(VehicleDefinition d, FuelPool pool) =>
        Shared(d, pool) ? int.MaxValue : pool == FuelPool.Tanks ? Math.Max(1, d.BuiltInTanks.Count) : 1;

    /// <summary>
    /// <paramref name="tap"/>'s switch <paramref name="which"/>, and the switches with it set to <paramref name="on"/>.
    /// </summary>
    public static bool Is(this FuelTap tap, FuelSwitch which) => which switch
    {
        FuelSwitch.Use => tap.Use,
        FuelSwitch.Gives => tap.Gives,
        _ => tap.Takes,
    };

    public static FuelTap With(this FuelTap tap, FuelSwitch which, bool on) => which switch
    {
        FuelSwitch.Use => tap with { Use = on },
        FuelSwitch.Gives => tap with { Gives = on },
        _ => tap with { Takes = on },
    };

    public static FuelClass ClassOf(FuelTap tap) => (tap.Gives, tap.Takes) switch
    {
        (false, true) => FuelClass.TakesOnly,
        (true, true) => FuelClass.Both,
        (false, false) => FuelClass.Neither,
        _ => FuelClass.GivesOnly,
    };

    /// <summary>
    /// <paramref name="d"/>'s tanks: the chassis' own regular ones (its built-in tanks, each with its switches from
    /// <paramref name="builtIn"/>, else its own tank) and transport one (where it has them), then its fuel slots' in their order, each with its
    /// switches from <paramref name="taps"/> (one per fuel slot; one missing is its component's default).
    /// </summary>
    public static List<FuelTank> Of(VehicleDefinition d, IReadOnlyList<FuelTap> taps, IReadOnlyList<FuelTap>? builtIn = null)
    {
        var tanks = new List<FuelTank>(d.FuelSlots.Count + d.BuiltInTanks.Count + 2);
        float fuel = Own(d, FuelPool.Tanks), cargo = Own(d, FuelPool.Cargo);
        if (d.BuiltInTanks.Count > 0)
            for (int i = 0; i < d.BuiltInTanks.Count; i++)
                tanks.Add(new FuelTank(FuelTank.BuiltInSlot(i), FuelPool.Tanks, d.BuiltInTanks[i].Capacity,
                    builtIn is not null && i < builtIn.Count ? builtIn[i] : BuiltInDefault));
        else if (fuel > 0) tanks.Add(new FuelTank(FuelTank.OwnFuel, FuelPool.Tanks, fuel, new FuelTap(Use: true, Gives: false, Takes: true)));
        if (cargo > 0) tanks.Add(new FuelTank(FuelTank.OwnCargo, FuelPool.Cargo, cargo, new FuelTap(Use: false, Gives: false, Takes: true)));
        for (int i = 0; i < d.FuelSlots.Count; i++)
        {
            var slot = d.FuelSlots[i];
            var tap = i < taps.Count ? taps[i] : slot.Default;
            if (slot.Capacity > 0) tanks.Add(new FuelTank(i, PoolOf(slot), slot.Capacity, slot.Cargo > 0 ? tap with { Use = false } : slot.Battery > 0 ? BatteryTap : tap));
        }

        return tanks;
    }

    public static List<FuelTank> Of(Vehicle v) => Of(v.Definition, v.Taps, v.BuiltInTaps);

    /// <summary>
    /// The charges of a full item of a tank (its record's).
    /// </summary>
    static float Full(ItemInstance item) => item.MaxCharges > 0 ? item.MaxCharges : 1;

    /// <summary>
    /// How full the tank <paramref name="item"/> is (0 to 1).
    /// </summary>
    public static float Share(ItemInstance item) => Math.Clamp(item.Charges / Full(item), 0, 1);

    /// <summary>
    /// The litres in the tank <paramref name="item"/> holding <paramref name="capacity"/> when full.
    /// </summary>
    public static float Litres(ItemInstance item, float capacity) =>
        Full(item) == capacity ? Math.Clamp(item.Charges, 0, capacity) : capacity * Share(item);

    /// <summary>
    /// The framework's mark on a tank's item while it is not full: one of its own (made of the tick, the vehicle and the tank), so that it never
    /// stacks or joins with another.
    /// </summary>
    internal static string Mark(long tick, Vehicle v, int slot) => FormattableString.Invariant($"tank {tick}.{v.Id.Value}.{slot}");

    /// <summary>
    /// Puts <paramref name="litres"/> into the tank <paramref name="item"/> holding <paramref name="capacity"/>, marked with
    /// <paramref name="mark"/> where it has no mark and is not full (a full one loses its mark: full tanks stack and join as new ones do).
    /// </summary>
    internal static void Put(ItemInstance item, float capacity, float litres, string mark)
    {
        litres = capacity - litres < Snap ? capacity : litres < Snap ? 0 : Math.Clamp(litres, 0, capacity);
        float share = capacity > 0 ? litres / capacity : 0;
        // A tank in a slot that holds what its record does keeps the litres themselves.
        item.Charges = Full(item) == capacity ? litres : share * Full(item);
        bool marked = item.TagOf(VehicleFrameworkMod.Id).Length > 0;
        if (share >= 1 && marked) item.SetTag(VehicleFrameworkMod.Id, "");
        else if (share < 1 && !marked) item.SetTag(VehicleFrameworkMod.Id, mark);
    }

    /// <summary>
    /// The tank <paramref name="item"/> as a load brought it put right, true when it changed: one saved with more litres than its record has now
    /// (the engine takes saved charges as they are, and prices the item by them) is full, and a part-full one without a mark (the engine's
    /// container saves, a chest's, a shop's, a vehicle's storage and components, keep none) gets <paramref name="mark"/>.
    /// </summary>
    internal static bool Settle(ItemInstance item, string mark)
    {
        var was = (item.Charges, item.Tags);
        Put(item, Full(item), item.Charges, mark);
        return was != (item.Charges, item.Tags);
    }

    /// <summary>
    /// The item of fuel slot tank <paramref name="slot"/> of <paramref name="v"/> (null: none lies there, or not yet the slot's component).
    /// </summary>
    static ItemInstance? Item(Vehicle v, int slot)
    {
        var fuel = v.Definition.FuelSlots[slot];
        return VehicleComponents.In(v.Components, fuel.Slot) is { } item && item.Record == fuel.Component ? item : null;
    }

    public static float Litres(Vehicle v, FuelTank t) => t.Slot switch
    {
        FuelTank.OwnFuel => v.OwnFuel,
        FuelTank.OwnCargo => v.OwnCargo,
        < FuelTank.OwnCargo => t.Index < v.BuiltIn.Length ? v.BuiltIn[t.Index] : 0,
        _ => Item(v, t.Slot) is { } item ? Litres(item, t.Capacity) : 0,
    };

    /// <summary>
    /// Sets the litres in tank <paramref name="t"/> of <paramref name="v"/> (within its capacity), at tick <paramref name="tick"/>.
    /// </summary>
    public static void Set(Vehicle v, FuelTank t, float litres, long tick)
    {
        litres = Math.Clamp(litres, 0, t.Capacity);
        if (t.Slot == FuelTank.OwnFuel) v.OwnFuel = litres;
        else if (t.Slot == FuelTank.OwnCargo) v.OwnCargo = litres;
        else if (t.BuiltIn) { if (t.Index < v.BuiltIn.Length) v.BuiltIn[t.Index] = litres; }
        else if (Item(v, t.Slot) is { } item) Put(item, t.Capacity, litres, Mark(tick, v, t.Slot));
    }

    /// <summary>
    /// The litres in <paramref name="v"/>'s tanks of <paramref name="pool"/>.
    /// </summary>
    public static float Total(Vehicle v, FuelPool pool) => Of(v).Where(t => t.Pool == pool).Sum(t => Litres(v, t));

    /// <summary>
    /// The stores of <paramref name="pool"/> its engine uses (its regular tanks for <see cref="FuelPool.Tanks"/>), in the order it uses them (see
    /// the type).
    /// </summary>
    public static IEnumerable<FuelTank> Burnt(Vehicle v, FuelPool pool = FuelPool.Tanks) => Of(v)
        .Where(t => t.Pool == pool && t.Tap.Use)
        .OrderBy(t => t.Own ? 1 : 0)
        .ThenBy(t => t.Class switch { FuelClass.GivesOnly => 0, FuelClass.Both => 1, FuelClass.Neither => 2, _ => 3 });

    /// <summary>
    /// The litres in the stores of <paramref name="pool"/> its engine uses.
    /// </summary>
    public static float Used(Vehicle v, FuelPool pool = FuelPool.Tanks) => Burnt(v, pool).Sum(t => Litres(v, t));

    /// <summary>
    /// Burns up to <paramref name="litres"/> out of <paramref name="v"/>'s used stores of <paramref name="pool"/> in their order; the litres that
    /// left them, which a big tank's float makes a little more or less than asked.
    /// </summary>
    public static float Burn(Vehicle v, float litres, long tick, FuelPool pool = FuelPool.Tanks)
    {
        List<FuelTank> tanks = [.. Burnt(v, pool)];
        float[] had = [.. tanks.Select(t => Litres(v, t))];
        Move(v, tanks, litres, put: false, tick);
        return tanks.Select((t, i) => had[i] - Litres(v, t)).Sum();
    }

    /// <summary>
    /// Takes (or with <paramref name="put"/> pours) up to <paramref name="litres"/> out of (into) <paramref name="tanks"/> in their order, one
    /// by one, built-in tanks in a row (and batteries) together, each by what it holds (or has room for); the litres moved.
    /// </summary>
    static float Move(Vehicle v, List<FuelTank> tanks, float litres, bool put, long tick)
    {
        float left = litres;
        for (int i = 0; i < tanks.Count;)
        {
            if (!(left > 0)) break;
            var t = tanks[i];
            if (!t.Together)
            {
                i++;
                float has = Litres(v, t), move = MathF.Min(put ? t.Capacity - has : has, left);
                if (!(move > 0)) continue;

                Set(v, t, put ? has + move : has - move, tick);
                left -= move;
                continue;
            }

            int end = i;
            while (end < tanks.Count && tanks[end].Together) end++;
            float room = 0;
            for (int k = i; k < end; k++) room += put ? tanks[k].Capacity - Litres(v, tanks[k]) : Litres(v, tanks[k]);
            float share = room > 0 ? MathF.Min(left, room) / room : 0;
            for (; i < end; i++)
            {
                float has = Litres(v, tanks[i]), move = (put ? tanks[i].Capacity - has : has) * share;
                if (!(move > 0)) continue;

                Set(v, tanks[i], put ? has + move : has - move, tick);
                left -= MathF.Abs(Litres(v, tanks[i]) - has);
            }
        }

        return litres - left;
    }

    /// <summary>
    /// The tanks of <paramref name="pool"/> workers fill, in their order: the takes-only ones (the chassis' own first, then slot order), or
    /// with <paramref name="spare"/> the both-on ones.
    /// </summary>
    public static IEnumerable<FuelTank> Filled(Vehicle v, FuelPool pool, bool spare) =>
        Of(v).Where(t => t.Pool == pool && t.Class == (spare ? FuelClass.Both : FuelClass.TakesOnly));

    /// <summary>
    /// The litres workers fill <paramref name="pool"/> of <paramref name="v"/> with: its takes-only tanks' room, with <paramref name="spare"/>
    /// its both-on tanks'.
    /// </summary>
    public static float Room(Vehicle v, FuelPool pool, bool spare) => Filled(v, pool, spare).Sum(t => t.Capacity - Litres(v, t));

    /// <summary>
    /// The tanks of <paramref name="pool"/> workers draw from, in their order: the gives-only ones, then (unless for <paramref name="spare"/>
    /// room: one both-on tank never fills another) the both-on ones, slot order within each.
    /// </summary>
    public static IEnumerable<FuelTank> Drawn(Vehicle v, FuelPool pool, bool spare) => Of(v)
        .Where(t => t.Pool == pool && (t.Class == FuelClass.GivesOnly || !spare && t.Class == FuelClass.Both))
        .OrderBy(t => t.Class == FuelClass.GivesOnly ? 0 : 1);

    public static float Drawable(Vehicle v, FuelPool pool, bool spare) => Drawn(v, pool, spare).Sum(t => Litres(v, t));

    /// <summary>
    /// Pours up to <paramref name="litres"/> into <paramref name="v"/>'s tanks that workers fill (<see cref="Filled"/>) in their order; the
    /// litres poured.
    /// </summary>
    public static float Pour(Vehicle v, FuelPool pool, bool spare, float litres, long tick) =>
        Move(v, [.. Filled(v, pool, spare)], litres, put: true, tick);

    /// <summary>
    /// Draws up to <paramref name="litres"/> out of <paramref name="v"/>'s giving tanks (<see cref="Drawn"/>) in their order; the litres drawn.
    /// </summary>
    public static float Draw(Vehicle v, FuelPool pool, bool spare, float litres, long tick) =>
        Move(v, [.. Drawn(v, pool, spare)], litres, put: false, tick);

    /// <summary>
    /// Sets <paramref name="v"/>'s fuel to <paramref name="litres"/> (a test tool): into the fuel slot <paramref name="slot"/>'s tank (or the
    /// built-in tank its key names, <see cref="BuiltInKey"/>), else into its stores of <paramref name="pool"/> (its regular tanks) in their order
    /// (the chassis' own first; its built-in tanks, and batteries, together, each by what it holds), the rest of them emptied.
    /// </summary>
    public static void Fill(Vehicle v, float litres, string? slot, long tick, FuelPool pool = FuelPool.Tanks)
    {
        var d = v.Definition;
        float builtIn = pool == FuelPool.Tanks && d.BuiltInTanks.Count > 0 ? MathF.Min(Own(d, FuelPool.Tanks), MathF.Max(litres, 0)) : 0;
        if (slot is null) litres -= builtIn;
        float[] spread = Spread(d.BuiltInTanks, builtIn);
        float charged = Capacity(d, pool) > 0 ? MathF.Max(litres, 0) / Capacity(d, pool) : 0;
        foreach (var t in Of(v))
        {
            if (slot is not null)
            {
                if (!t.Own && d.FuelSlots[t.Slot].Slot == slot || t.BuiltIn && BuiltInKey(t.Index) == slot) Set(v, t, litres, tick);
                continue;
            }
            if (t.Pool != pool) continue;
            if (t.BuiltIn)
            {
                Set(v, t, spread[t.Index], tick);
                continue;
            }
            if (t.Together)
            {
                Set(v, t, t.Capacity * charged, tick);
                continue;
            }

            float put = MathF.Min(t.Capacity, MathF.Max(litres, 0));
            Set(v, t, put, tick);
            litres -= put;
        }
    }

    /// <summary>
    /// Every tank of <paramref name="v"/> emptied (a destroyed vehicle's fuel burnt with it).
    /// </summary>
    public static void Spill(Vehicle v, long tick)
    {
        foreach (var t in Of(v)) Set(v, t, 0, tick);
    }
}
