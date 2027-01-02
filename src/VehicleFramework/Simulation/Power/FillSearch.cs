using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a worker of one of the two works (<paramref name="refill"/>) fills next and from where, by the rules <see cref="VehicleRefuels"/> gives, which
/// carries it out: for its job (<see cref="Pick"/>), for the player's order on one vehicle (<see cref="OrderWork"/>) and, once what it took its items
/// from has none left, anew (<see cref="Source"/>). Only looks: nothing is moved or kept here. Who already works where it reads from
/// <paramref name="jobs"/>.
/// </summary>
internal sealed class FillSearch(VehicleSystem vehicles, Refill refill, IReadOnlyList<VehicleRefuels.Job> jobs)
{
    /// <summary>
    /// How far a vehicle to fill and one to take from are looked for, squared (<see cref="VehicleWorkers.JobRange"/>).
    /// </summary>
    const float RangeSquared = VehicleWorkers.JobRange * VehicleWorkers.JobRange;

    #region What may be filled

    /// <summary>
    /// Whether <paramref name="pool"/> of <paramref name="v"/> is workers' business at all: not the regular tanks of a vehicle that needs no fuel, nor
    /// the water tanks of one that draws its own.
    /// </summary>
    static bool Wanted(Vehicle v, FuelPool pool) => FuelTanks.Capacity(v.Definition, pool) > 0
        && pool switch { FuelPool.Tanks => v.Definition.Fuelled, FuelPool.Water => !v.DrawsWater, _ => true };

    /// <summary>
    /// The litres workers fill <paramref name="pool"/> of <paramref name="v"/> with: its takes-only tanks' room, with <paramref name="spare"/>
    /// its both-on tanks' instead (<see cref="FuelTanks.Room"/>); none under a unit (<see cref="Goods.Unit"/>: they count as full) or where workers
    /// have no business (<see cref="Wanted"/>).
    /// </summary>
    public static float Room(Vehicle v, FuelPool pool, bool spare)
    {
        float room = Wanted(v, pool) ? FuelTanks.Room(v, pool, spare) : 0;
        return room >= Goods.Of(pool).Unit ? room : 0;
    }

    /// <summary>
    /// The pools and kinds of room <paramref name="v"/> is filled in, in order: each pool's takes-only tanks, then each pool's both-on tanks, those
    /// that lack the larger share of what they hold first where the work has it so (<see cref="Refill.NeediestFirst"/>).
    /// </summary>
    IEnumerable<(FuelPool Pool, bool Spare)> Kinds(Vehicle v)
    {
        foreach (bool spare in (bool[])[false, true])
        {
            IEnumerable<FuelPool> pools = refill.NeediestFirst ? refill.Pools.OrderByDescending(pool => Lack(v, pool, spare)) : refill.Pools;
            foreach (var pool in pools) yield return (pool, spare);
        }
    }

    static float Lack(Vehicle v, FuelPool pool, bool spare)
    {
        float holds = FuelTanks.Filled(v, pool, spare).Sum(t => t.Capacity);
        return holds > 0 ? FuelTanks.Room(v, pool, spare) / holds : 0;
    }

    /// <summary>
    /// Whether a tank of <paramref name="v"/> lacks at least a unit, whatever its switches.
    /// </summary>
    bool Lacks(Vehicle v) => FuelTanks.Of(v)
        .Any(t => refill.Pools.Contains(t.Pool) && Wanted(v, t.Pool) && t.Capacity - FuelTanks.Litres(v, t) >= Goods.Of(t.Pool).Unit);

    /// <summary>
    /// Whether somebody other than <paramref name="character"/> works at <paramref name="pool"/> of <paramref name="v"/> (fills it, fetches or
    /// draws for it, or draws from it) as many as it takes at once (<see cref="FuelTanks.Places"/>).
    /// </summary>
    bool Claimed(Vehicle v, FuelPool pool, CharacterId character) => !FuelTanks.Shared(v.Definition, pool)
        && jobs.Count(j => j.Character != character && (j.Target == v.Id && j.Pool == pool || j.Source == v.Id && j.From == pool))
            >= FuelTanks.Places(v.Definition, pool);

    #endregion

    #region Items

    /// <summary>
    /// The items that fill <paramref name="pool"/>: what one is worth, by item record.
    /// </summary>
    public IReadOnlyDictionary<string, float> Worth(FuelPool pool) => vehicles.Supplies(Goods.Of(pool).Supply);

    /// <summary>
    /// The first item for <paramref name="pool"/> in <paramref name="inventory"/> (its backpack's too) that goes whole into <paramref name="room"/>
    /// litres and that <paramref name="carrier"/>, when given, has room to carry; null: none.
    /// </summary>
    public Items.ItemInstance? FuelIn(Items.Inventory inventory, FuelPool pool, float room, Items.Inventory? carrier = null)
    {
        var worth = Worth(pool);
        return inventory.Searched(false).FirstOrDefault(i => worth.TryGetValue(i.Record, out float litres) && litres <= room && carrier?.HasRoomFor(i) != false);
    }

    /// <summary>
    /// What is left of <paramref name="room"/> litres of <paramref name="pool"/> once the items of <paramref name="inventory"/> that fit are poured
    /// into them.
    /// </summary>
    public float Left(Items.Inventory inventory, FuelPool pool, float room)
    {
        var worth = Worth(pool);
        foreach (var item in inventory.Searched(false))
            if (worth.TryGetValue(item.Record, out float litres)) room -= litres * MathF.Min(item.Quantity, MathF.Floor(room / litres));
        return room;
    }

    /// <summary>
    /// The item the worker pours next into <paramref name="room"/> litres of <paramref name="pool"/> of <paramref name="target"/> and where it lies:
    /// what it carries before the vehicle's own storage; null: none.
    /// </summary>
    public (Items.ItemInstance Item, Items.Inventory From)? Pourable(CharacterCold cold, Vehicle target, FuelPool pool, float room)
    {
        if (cold.Inventory is { } own && FuelIn(own, pool, room) is { } carried) return (carried, own);
        foreach (var storage in target.Inventories)
            if (FuelIn(storage, pool, room) is { } stored) return (stored, storage);

        return null;
    }

    /// <summary>
    /// Whether <paramref name="v"/> stands and its storage has an item for <paramref name="room"/> litres of <paramref name="pool"/> that
    /// <paramref name="carrier"/> takes.
    /// </summary>
    public bool HasFuel(Vehicle v, FuelPool pool, float room, Items.Inventory carrier) =>
        VehicleWorkers.Standing(v) && v.Inventories.Any(i => FuelIn(i, pool, room, carrier) is not null);

    /// <summary>
    /// Whether <paramref name="cold"/>'s inventory takes one of the game's own items of <paramref name="supply"/>.
    /// </summary>
    public bool Carries(CharacterCold cold, Supply supply) => cold.Inventory?.HasRoomFor(FuelItems.Make(vehicles.Factory, supply)) == true;

    /// <summary>
    /// What a player is told when a character has no room to carry the <paramref name="supply"/> it would fetch (the engine's own text).
    /// </summary>
    public string NoRoom(Supply supply) => Loc.Tr("No room to carry {1}.", FuelItems.Make(vehicles.Factory, supply).ShownName());

    /// <summary>
    /// Whether <paramref name="character"/> may draw from <paramref name="pool"/> of <paramref name="v"/> now, for a target's takes-only room or
    /// with <paramref name="spare"/> a both-on tank's: it stands, its giving tanks hold at least a unit (<see cref="Goods.Unit"/>; for spare room
    /// its gives-only ones, <see cref="FuelTanks.Drawable"/>) and nobody else works at it while it takes one worker at a time.
    /// </summary>
    public bool MayDraw(Vehicle v, FuelPool pool, CharacterId character, bool spare) =>
        VehicleWorkers.Standing(v) && FuelTanks.Drawable(v, pool, spare) >= Goods.Of(pool).Unit && !Claimed(v, pool, character);

    #endregion

    #region What to do

    /// <summary>
    /// Where fuel for a target comes from: <see cref="VehicleId.None"/> (what the worker carries or the target's storage), a vehicle's storage
    /// (<see cref="From"/> null) or one of its pools drawn.
    /// </summary>
    public readonly record struct Origin(VehicleId Vehicle, FuelPool? From)
    {
        public static Origin AtHand => new(VehicleId.None, null);
    }

    /// <summary>
    /// Where fuel for <paramref name="pool"/> of <paramref name="target"/> (with <paramref name="spare"/>, its both-on tanks) comes from for
    /// <paramref name="character"/> at <paramref name="at"/> (<see cref="VehicleRefuels"/>): at hand, else the nearest of each kind within
    /// <see cref="VehicleWorkers.JobRange"/> in its turn (none from a closed deck, none it has no room to carry; the target's own giving tanks among them: they are
    /// never the ones it fills); null: none to be had.
    /// </summary>
    public Origin? Source(Vector3 at, CharacterCold cold, CharacterId character, Vehicle target, FuelPool pool, bool spare)
    {
        float room = Room(target, pool, spare);
        if (Pourable(cold, target, pool, room) is not null) return Origin.AtHand;
        if (cold.Deck is not null || cold.Inventory is not { } own) return null;

        if (Nearest(at, v => v != target && HasFuel(v, pool, room, own)) is { } store) return new Origin(store.Id, null);
        if (!Carries(cold, Goods.Of(pool).Supply)) return null;

        Origin? best = null;
        float nearest = RangeSquared;
        foreach (var v in vehicles.All)
        {
            float d = Vector3.DistanceSquared(at, v.Position);
            foreach (var from in Goods.Of(pool).Givers)
            {
                if (d >= nearest || !MayDraw(v, from, character, spare)) continue;

                (best, nearest) = (new Origin(v.Id, from), d);
            }
        }

        return best;
    }

    /// <summary>
    /// The nearest vehicle to <paramref name="at"/> within <see cref="VehicleWorkers.JobRange"/> that <paramref name="takes"/>; null: none.
    /// </summary>
    Vehicle? Nearest(Vector3 at, Func<Vehicle, bool> takes)
    {
        Vehicle? best = null;
        float nearest = RangeSquared;
        foreach (var v in vehicles.All)
        {
            float d = Vector3.DistanceSquared(at, v.Position);
            if (d >= nearest || !takes(v)) continue;

            (best, nearest) = (v, d);
        }

        return best;
    }

    /// <summary>
    /// What <paramref name="character"/> at <paramref name="at"/> would fill of <paramref name="v"/> in <paramref name="kind"/>, from where; null:
    /// it has too little room, somebody else works at it or there is no fuel for it.
    /// </summary>
    VehicleRefuels.Work? Fill(Vector3 at, CharacterCold cold, CharacterId character, Vehicle v, (FuelPool Pool, bool Spare) kind) =>
        Room(v, kind.Pool, kind.Spare) == 0 || Claimed(v, kind.Pool, character)
            || Source(at, cold, character, v, kind.Pool, kind.Spare) is not { } source
            ? null
            : new VehicleRefuels.Work(v, kind.Pool, kind.Spare, source.Vehicle, source.From);

    /// <summary>
    /// The nearest standing vehicle within <see cref="VehicleWorkers.JobRange"/> (<paramref name="only"/>: that one alone, wherever it is) that
    /// <paramref name="character"/> would refuel, its takes-only room or with <paramref name="spare"/> its both-on room, its pools in their order
    /// (<see cref="Kinds"/>); null: none.
    /// </summary>
    VehicleRefuels.Work? Nearest(Vector3 at, CharacterCold cold, CharacterId character, bool spare, Vehicle? only = null)
    {
        VehicleRefuels.Work? best = null;
        float nearest = RangeSquared;
        foreach (var v in only is null ? vehicles.All : [only])
        {
            float d = only is null ? Vector3.DistanceSquared(at, v.Position) : 0;
            if (d >= nearest || !VehicleWorkers.Standing(v)) continue;

            foreach (var kind in Kinds(v))
                if (kind.Spare == spare && Fill(at, cold, character, v, kind) is { } work)
                {
                    (best, nearest) = (work, d);
                    break;
                }
        }

        return best;
    }

    /// <summary>
    /// What <paramref name="character"/> at <paramref name="at"/> does for a Refuel order on <paramref name="v"/>: the first kind of room (see
    /// <see cref="Kinds"/>) it may fill and has fuel for, its both-on room only while no vehicle in range has takes-only room it could fill;
    /// null with <paramref name="why"/> the player's reason (null: nothing lacking to tell of).
    /// </summary>
    public VehicleRefuels.Work? OrderWork(Vector3 at, CharacterCold cold, CharacterId character, Vehicle v, out string? why)
    {
        why = null;
        if (!VehicleWorkers.Standing(v)) return null;

        bool taken = false, needed = false;
        List<Supply> dry = [];
        bool? others = null;
        foreach (var kind in Kinds(v))
        {
            if (Room(v, kind.Pool, kind.Spare) == 0) continue;
            if (Claimed(v, kind.Pool, character))
            {
                taken = true;
                continue;
            }
            if (kind.Spare && (others ??= Nearest(at, cold, character, spare: false) is not null))
            {
                needed = true;
                continue;
            }
            if (Fill(at, cold, character, v, kind) is { } work) return work;
            if (Goods.Of(kind.Pool).Supply is var supply && !dry.Contains(supply)) dry.Add(supply);
        }

        var d = v.Definition;
        int heavy = taken ? -1 : dry.FindIndex(supply => !Carries(cold, supply));
        why = taken ? refill.Taken(d) : heavy >= 0 ? NoRoom(dry[heavy]) : dry.Count > 0 ? refill.None(d, dry)
            : needed ? refill.Spare(d) : Lacks(v) ? refill.NoTake(d) : null;
        return null;
    }

    /// <summary>
    /// What the job of the character in <paramref name="slot"/> does next: the nearest standing vehicle within <see cref="VehicleWorkers.JobRange"/>
    /// with takes-only room it may work at (<see cref="Claimed"/>) and has fuel for (<see cref="Source"/>); with none, the nearest with both-on
    /// room the same way, which is filled only with spare fuel. On a closed deck, only that deck's vehicle. Null: nothing.
    /// </summary>
    public VehicleRefuels.Work? Pick(World world, int slot, CharacterCold cold)
    {
        var at = world.Characters.Next[slot].Position;
        var id = world.Characters.IdOf(slot);
        var only = cold.Deck is { } place ? vehicles.Find(place.Vehicle) : null;
        if (cold.Deck is not null && only is null) return null;

        return Nearest(at, cold, id, spare: false, only) ?? Nearest(at, cold, id, spare: true, only);
    }

    #endregion
}
