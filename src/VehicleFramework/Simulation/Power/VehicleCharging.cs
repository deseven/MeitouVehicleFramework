namespace VehicleFramework.Vehicles;

/// <summary>
/// That a vehicle is plugged in (<see cref="Vehicle.Plug"/>). Only that it is, is saved and hashed: the rest is found again every tick.
/// </summary>
internal sealed class PlugState
{
    /// <summary>
    /// What its batteries ask for at this tick and what they get (units; null: not known yet, its town has had no turn since it was plugged in).
    /// </summary>
    public float Asked;
    public float? Got;
    /// <summary>
    /// What the place's own batteries take meanwhile (units): they come first.
    /// </summary>
    public float OwnBatteries;
    /// <summary>
    /// What they got and what went out of them meanwhile, for the drive and aboard, averaged to be read (null: nothing known yet). Shown only.
    /// </summary>
    public (float Got, float Used)? Shown;
}

/// <summary>
/// What a vehicle is plugged in to: the one whose deck it is on, or (null) the grid of a town or an outpost (<see cref="TownPower"/>); and its name.
/// </summary>
internal readonly record struct PowerPlace(Vehicle? Carrier, int Grid, string Name);

/// <summary>
/// The charging of an electric vehicle from outside (<see cref="PlugVehicle"/>): a switch, nobody's work (decided by the user). It is plugged in
/// where it stands still inside a town or an outpost with a generator (<see cref="TownPower"/>) or on the deck of a vehicle that has one, its
/// engine's or one built there (<see cref="VehicleElectrics"/>). On a deck the town comes first, as it costs no fuel, as long as the carrier
/// stands. Until it is unplugged it stays where it is and takes no orders, as at anchor (<see cref="Vehicle.Tied"/>), and its lamps and turrets
/// work. It comes unplugged by itself once there is nothing left to be plugged in to: it was shoved out of the town, its carrier drove off
/// with no generator, the last generator is gone. A place with nothing to spare leaves it plugged in, with nothing.
/// <para>Each tick each of its batteries asks for what it charges with (<see cref="ComponentDefinition.ChargeRate"/>) until it is full, and together
/// they get at most what the place has over after everything of its own, shared with the others plugged in there (<see cref="Share"/>). It is
/// honest electricity: a unit is a kilowatt and the hour the one its drive's use goes by (<see cref="VehicleFuel.SecondsPerHour"/>). What is used
/// aboard meanwhile comes out of the batteries as ever. With <see cref="VehicleCheat.FreePower"/> it gets all it asks for from nowhere.</para>
/// </summary>
internal static class VehicleCharging
{
    /// <summary>
    /// A battery asks for no more than would fill it in this many seconds: one kept full while lamps or turrets draw on it takes as much as they
    /// do, where it would otherwise ask for everything and for nothing by turns.
    /// </summary>
    const float TaperSeconds = 3;
    /// <summary>
    /// The share of their capacity the batteries are shown as full within (<see cref="ChargeView.SecondsLeft"/>).
    /// </summary>
    const float FullShare = 0.002f;
    /// <summary>
    /// The speed (units/s) up to which a hull on its way nowhere counts as standing: in the waves none is ever quite still.
    /// </summary>
    const float Drift = 20;

    /// <summary>
    /// Whether <paramref name="v"/> has the switch: it drives on batteries.
    /// </summary>
    static bool Offered(Vehicle v) => v.Definition.Power.Electric is not null && !v.Destroyed;

    /// <summary>
    /// The player's order to plug <paramref name="v"/> in or to unplug it: carried out, or refused with the reason told. Whatever it was to do ends
    /// there, silently, as when a hull comes to lie at anchor.
    /// </summary>
    public static void Order(World world, VehicleSystem system, Vehicle v, bool on)
    {
        if (!on || v.Plug is not null)
        {
            if (!on) v.Plug = null;
            return;
        }

        if (!Offered(v)) return;

        if (Look(world, system, v).Refusal is { } refused)
        {
            world.Post(refused);
            return;
        }

        v.Plug = new PlugState { Asked = Asks(v) };
        system.Orders.Moves.Withdraw(v.Head);
        v.Head.Route.Set(null);
    }

    /// <summary>
    /// What <paramref name="v"/> is or would be plugged in to now, or why it can't be, as the player is told. One that is plugged in
    /// already may move: it is being shoved, or its carrier sails.
    /// </summary>
    static (PowerPlace? Place, string? Refusal) Look(World world, VehicleSystem system, Vehicle v)
    {
        string name = v.Definition.Text(v.Definition.Name);
        if (!(v.Definition.ChargeRate > 0)) return (null, Texts.Tr("{1} has no battery to charge.", name));
        if (v.Plug is null && !Stands(v)) return (null, Texts.Tr("{1} can only be plugged in when it stands still.", name));

        var carrier = CarrierOf(system, v);
        var town = carrier is not null && !Stands(Lowest(system, carrier)) ? null : system.Towns.At(world, v.Position);
        if (town is var (grid, called) && system.Towns.Engine is not null) return (new PowerPlace(null, grid, called), null);
        if (carrier is not null && VehicleElectrics.HasGenerator(world, carrier)) return (new PowerPlace(carrier, 0, carrier.Definition.Text(carrier.Definition.Name)), null);

        return (null, town is not null
            ? Texts.Tr("{1} can't be charged from a town: this version of the game doesn't let it.", name)
            : Texts.Tr("{1} can only be plugged in where there is a generator: in a town, an outpost or on the deck of a vehicle.", name));
    }

    static bool Stands(Vehicle v) =>
        !VehicleExits.Moving(v) || v.Definition.Medium == VehicleMedium.Water && v.Route.Goal is null && v.GroundSpeed < Drift;

    /// <summary>
    /// The vehicle on whose deck <paramref name="v"/> is, fixed there or only standing on it (null: none).
    /// </summary>
    static Vehicle? CarrierOf(VehicleSystem system, Vehicle v) =>
        v.Carrier is { } mount ? system.Find(mount.Vehicle) : system.All.FirstOrDefault(c => c != v && VehicleLoads.OnDeck(v, c));

    /// <summary>
    /// The lowest of the vehicles <paramref name="v"/> is stacked on, itself where it is on none: it moves them all.
    /// </summary>
    static Vehicle Lowest(VehicleSystem system, Vehicle v)
    {
        for (int n = system.All.Count; n > 0 && CarrierOf(system, v) is { } under; n--) v = under;
        return v;
    }

    /// <summary>
    /// One tick, before anybody's electricity is worked out: each plugged-in vehicle asks where it is plugged in now, or comes unplugged. What a
    /// town had over is theirs at once; a carrier gives in its own turn (<see cref="VehicleElectrics.Step"/>).
    /// </summary>
    public static void Step(World world, VehicleSystem system, IReadOnlyList<Vehicle> vehicles)
    {
        foreach (var v in vehicles) v.Fed.Clear();
        system.Towns.Clear();
        foreach (var v in vehicles)
        {
            if (v.Plug is not { } plug) continue;

            var (place, refusal) = Offered(v) ? Look(world, system, v) : default;
            if (place is not { } at)
            {
                v.Plug = null;
                // Its batteries may have been taken out, which the refusal says.
                if (refusal is not null) world.Post(v.Definition.ChargeRate > 0 ? Texts.Tr("{1} came unplugged: there is no electricity here any more.", v.Definition.Text(v.Definition.Name)) : refusal);
                continue;
            }

            (plug.Asked, plug.Got, plug.OwnBatteries) = (Asks(v), null, 0);
            if (at.Carrier is { } carrier) carrier.Fed.Add(v);
            else system.Towns.Ask(world, at.Grid, v);
        }

        system.Towns.Share(world);
    }

    /// <summary>
    /// What <paramref name="plugged"/>, plugged in to the same place, ask of it together (units).
    /// </summary>
    public static float Ask(IReadOnlyList<Vehicle> plugged)
    {
        float asked = 0;
        foreach (var v in plugged) asked += Takes(v);
        return asked;
    }

    /// <summary>
    /// Shares what their place has <paramref name="over"/> (units) out among <paramref name="plugged"/>; what they take of it together. Its own
    /// batteries have had <paramref name="ownBatteries"/> of it before them.
    /// </summary>
    public static float Give(IReadOnlyList<Vehicle> plugged, float over, float ownBatteries)
    {
        if (plugged.Count == 0) return 0;

        float[] shares = Share([.. plugged.Select(Takes)], over);
        for (int i = 0; i < shares.Length; i++)
        {
            var plug = plugged[i].Plug!;
            (plug.Got, plug.OwnBatteries) = (Free(plugged[i]) ? plug.Asked : shares[i], ownBatteries);
        }

        return shares.Sum();
    }

    static float Takes(Vehicle v) => Free(v) ? 0 : v.Plug!.Asked;

    /// <summary>
    /// What each of those who ask for <paramref name="asked"/> gets of <paramref name="over"/>: all of it where that is enough for everybody, else no
    /// more than an equal share of what those asking for less leave, as the engine has it among a town's consumers.
    /// </summary>
    internal static float[] Share(IReadOnlyList<float> asked, float over)
    {
        float[] got = new float[asked.Count];
        int left = got.Length;
        foreach (int i in Enumerable.Range(0, got.Length).OrderBy(i => asked[i]))
        {
            got[i] = MathF.Min(asked[i], MathF.Max(0, over) / left--);
            over -= got[i];
        }

        return got;
    }

    static bool Free(Vehicle v) => v.Cheats.Contains(VehicleCheat.FreePower);

    /// <summary>
    /// What <paramref name="v"/>'s batteries ask for together as full as they are (units).
    /// </summary>
    static float Asks(Vehicle v) => Banks(v, Owed(v)?.Owed ?? 0).Sum(b => b.Asks);

    /// <summary>
    /// What is owed to (negative) and by <paramref name="v"/>'s batteries (null: its drive isn't electric).
    /// </summary>
    static FeedState? Owed(Vehicle v) => Array.Find(v.Feeds, f => f.Pool == FuelPool.Battery);

    /// <summary>
    /// <paramref name="v"/>'s batteries that can be charged, each with what it is short of full (kilowatt hours), what it charges with at most and
    /// what it asks for (units). <paramref name="owed"/>, what they still have to give, makes them shorter together, and what is on its way to them
    /// (negative) less short.
    /// </summary>
    static List<(FuelTank Bank, float Short, float Rate, float Asks)> Banks(Vehicle v, float owed)
    {
        List<(FuelTank Bank, float Short, float Rate)> banks = [.. from t in FuelTanks.Of(v)
            where t.Pool == FuelPool.Battery
            let rate = v.Definition.FuelSlots[t.Slot].ChargeRate
            where rate > 0
            select (t, t.Capacity - FuelTanks.Litres(v, t), rate)];
        float missing = banks.Sum(b => b.Short), share = missing > 0 ? MathF.Max(0, missing + owed) / missing : 0;
        return [.. banks.Select(b => (b.Bank, b.Short, b.Rate, MathF.Min(b.Rate, b.Short * share * VehicleFuel.SecondsPerHour / TaperSeconds)))];
    }

    /// <summary>
    /// One tick's electricity for <paramref name="v"/>'s batteries, after what it used (<see cref="VehicleFuel.Step"/>). It is less than their floats
    /// can tell, so it is owed to them (<see cref="FeedState.Owed"/> under zero) and put in a <see cref="VehicleFuel.Portion"/> at a time, into each by
    /// what it asks for. What finds no room is lost.
    /// </summary>
    public static void Charge(World world, Vehicle v)
    {
        if (v.Plug is not { Got: { } got } plug || Owed(v) is not { } feed) return;

        float used = -v.BatteryFlow, share = 1 - MathF.Exp(-world.TickSeconds / VehicleFuel.RateSettle);
        plug.Shown = plug.Shown is var (given, taken) ? (given + (got - given) * share, taken + (used - taken) * share) : (got, used);
        v.BatteryFlow += got;
        feed.Owed -= got * world.TickSeconds / VehicleFuel.SecondsPerHour;

        var banks = Banks(v, 0);
        float put = -feed.Owed, asked = banks.Sum(b => b.Asks);
        if (!(put >= VehicleFuel.Portion) && !(put > 0 && banks.Sum(b => b.Short) - put < FuelTanks.Snap)) return;

        foreach (var (bank, missing, _, asks) in banks)
        {
            if (!(asks > 0)) continue;

            float had = FuelTanks.Litres(v, bank);
            FuelTanks.Set(v, bank, had + MathF.Min(missing, put * asks / asked), world.Tick);
            feed.Owed += FuelTanks.Litres(v, bank) - had;
        }

        feed.Owed = MathF.Max(feed.Owed, -VehicleFuel.Portion);
    }

    /// <summary>
    /// <paramref name="v"/>'s plug as it is shown (null: it has none).
    /// </summary>
    public static ChargeView? View(World world, VehicleSystem system, Vehicle v)
    {
        if (!Offered(v)) return null;

        var (place, refusal) = Look(world, system, v);
        return new ChargeView(v.Plug is not null, v.Plug is null ? refusal : null, place?.Name)
        {
            Asked = Asks(v), Got = v.Plug?.Shown?.Got, OwnBatteries = v.Plug?.OwnBatteries ?? 0, SecondsLeft = SecondsLeft(v),
        };
    }

    /// <summary>
    /// The seconds until <paramref name="v"/>'s batteries are full at what they have been getting, no battery faster than it charges (0: they are
    /// full; null: they don't fill).
    /// </summary>
    static float? SecondsLeft(Vehicle v)
    {
        var banks = Banks(v, 0);
        float missing = banks.Sum(b => b.Short) + (Owed(v)?.Owed ?? 0);
        if (missing <= FullShare * v.Definition.BatteryCapacity) return 0;
        if (v.Plug?.Shown is not var (got, used) || !(got > used)) return null;

        return VehicleFuel.SecondsPerHour * MathF.Max(missing / (got - used), banks.Max(b => b.Short > 0 ? b.Short / b.Rate : 0));
    }
}
