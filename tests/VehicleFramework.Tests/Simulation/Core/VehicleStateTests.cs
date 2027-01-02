using System.Collections;
using System.Numerics;
using System.Reflection;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// No state of a vehicle is forgotten: every field of <see cref="Vehicle"/> and of the states in it is changed on its own, and the save has to show it and
/// bring it back, and the state hash has to show it, or the field stands in <see cref="Unsaved"/> or <see cref="Unhashed"/>.
/// A new field that fails here belongs into <c>SavedVehicle</c>, <c>VehicleSave</c> (written and read), <c>VehicleSystem.Saved</c> and <c>Restore</c>, and into
/// <c>VehicleSystem.Hash</c>; or, when it is found again after a load or may go with one, into the list.
/// </summary>
public class VehicleStateTests
{
    /// <summary>
    /// What a save leaves out, each with what becomes of it: a field, or a state with all in it.
    /// </summary>
    static readonly string[] Unsaved =
    [
        // Its items, which only the game's records make: VehicleSaveTests and SaveTests have some.
        "Components", "Inventories", "AmmoStore",
        // What it is made of: its definition and its components say it.
        "Definition", "Cheats",
        // Follows from its damage, its load, its speed and its riders.
        "Broken", "Destroyed", "Load", "LoadKey", "BodyMass", "Speed", "GroundSpeed", "Velocity", "Moving", "MovingKnown", "MovingAgainst", "Sheltering", "SeatedAt", "Aboard",
        // Orders, and who had it: a vehicle under way comes to a stop after a load.
        "Route", "PlayerMove", "Claim", "Combat", "Convoy", "Bound", "CommittedTick", "Input", "Manual",
        // One that was in the air hovers where it was.
        "Flight",
        // Waiting for the first step after a load, in the form the save had it in.
        "Waiting", "JobsWaiting", "TargetsWaiting", "Spilled",
        // Found again every tick, or looked at again soon.
        "DriveWork", "Watts", "Attainable", "LimitShare", "Slowed", "SpeedCap", "SoftCap", "Tip", "EngineDriver", "EngineOffAsked", "EngineRuns", "Awaits", "Boiler.Draws", "Boiler.Shore",
        "ElectricAsked", "ElectricLoad", "EngineLoad", "DeckMakes", "DeckFlow", "DeckDead", "LampsDead", "Fed", "FedLoad", "Plug.Asked", "Plug.Got", "Plug.OwnBatteries", "HelmRoom",
        "Wheels.Steer", "Wheels.SpinRate", "Wheels.Grounded", "Wheels.Spinning", "Wheels.Ground", "Wheels.Forces", "Aground", "Under", "Touching", "TouchingVehicle", "Room", "RoomChecked",
        "Carrier", "Towing", "Cages", "Floor", "DeckClosed", "StowedAt", "StowedGeneration", "Limbs",
        "Stations.Unpowered", "Stations.Worked", "Stations.Operator", "Stations.Aim", "Stations.Bears", "Stations.Range", "Stations.Ready",
        "Stations.Weapons.Range", "Stations.Weapons.Tolerance", "Stations.Weapons.MinRange", "Stations.Weapons.Elevation", "Stations.Weapons.Bears", "Stations.Weapons.Unready",
        // Set and used up within a step of a walker.
        "Walk.Asked", "Walk.KickUp", "Walk.KickSurge", "Walk.KickSpin", "Walk.Own", "Walk.StrikeAsk", "Walk.Stance", "Walk.Aims",
        // The sea is the drawn water's, and a hull eases onto it anew.
        "SeaShare", "Immersion", "Added", "WaterWas", "WavesCovered", "SeaSettle", "SeaRough", "RoughTicks", "SeaEased", "SeaSteady", "SeaAir",
        // Lasts a moment: a blow, a fall, a blast, a fire, keeping clear of others. A ramp on its way is there at once, and so is one on its way to a hitch.
        "Coupling.Move", "Coupling.Astray", "Coupling.Joints", "Crash", "Tilt", "ThrownUntil", "BurnUntil", "BlastsLeft", "NextBlast", "Kept", "KeptAt", "Avoid", "EvadeTurn", "EvadeSide", "EvadeHold", "Unalerted", "Stations.Alerted", "Stations.AlertedBy",
        "Ramps.Lowered", "Ramps.Fit", "Ramps.Fitted", "Ramps.Plate", "Ramps.Gate",
        // Shown, heard or traced only.
        "Feeds.Burn", "Feeds.Rate", "Feeds.RateSum", "Feeds.Trip", "RateSeconds", "TripWay", "TripSeconds", "BatteryFlow", "Plug.Shown", "Boiler.Fire", "Boiler.Told", "Wheels.Spin", "Rudder",
        "BowThrust", "SternThrust", "DrawbarTilt", "BrokeTick", "BlastTick", "WreckedTick", "BlastPoint", "BlastFloor", "Blown", "HornTick", "StruckTick", "Stations.Weapons.FiredTick", "Walk.Drained",
    ];

    /// <summary>
    /// What a save has and the hash doesn't.
    /// </summary>
    static readonly string[] Unhashed =
    [
        // How long the engine has run and the vehicle has stood: whether it runs and is held is hashed.
        "EngineStarted", "StillTicks",
        // Whether the engine had a driver: one who does something there, or the one a load has yet to seat.
        "Passive", "EngineResumed",
    ];

    /// <summary>
    /// What a load doesn't put back from the save but finds anew: the buildings on a deck are taken aboard where they stand.
    /// </summary>
    static readonly string[] FoundAnew = ["Cargo"];

    /// <summary>
    /// What these vehicles show of each field: whether the save changes with it and comes back the same, and whether the hash changes.
    /// </summary>
    sealed class Seen
    {
        public bool Saved, Back, Hashed;
    }

    /// <summary>
    /// A field on its own: its name, how it is changed and how it is put back.
    /// </summary>
    sealed record Probe(string Name, Action Change, Action Undo);

    [Fact]
    public void EveryFieldIsSavedAndHashedOrLeftOutOnPurpose()
    {
        var fields = new Dictionary<string, Seen>();
        foreach (var (sim, v) in Scenes())
        {
            using var _ = sim;
            byte[] save = sim.Save();
            ulong hash = sim.Hash();
            Assert.Equal(System.Text.Encoding.UTF8.GetString(save), System.Text.Encoding.UTF8.GetString(Loaded(save)));
            foreach (var probe in Probes("", v))
            {
                if (!fields.TryGetValue(probe.Name, out var seen)) fields[probe.Name] = seen = new Seen();
                probe.Change();
                byte[] now = sim.Save();
                if (!now.AsSpan().SequenceEqual(save))
                {
                    seen.Saved = true;
                    seen.Back |= Loaded(now).AsSpan().SequenceEqual(now);
                }

                seen.Hashed |= sim.Hash() != hash;
                probe.Undo();
            }

            Assert.Equal(hash, sim.Hash());
            Assert.Equal(save, sim.Save());
        }

        bool Listed(string[] list, string field) => list.Any(l => field == l || field.StartsWith(l + ".", StringComparison.Ordinal));
        Assert.Multiple(
            () => None("not in the save", fields.Where(f => !f.Value.Saved && !Listed(Unsaved, f.Key)).Select(f => f.Key)),
            () => None("in the save, but lost or changed as it is loaded", fields.Where(f => f.Value is { Saved: true, Back: false } && !Listed(FoundAnew, f.Key)).Select(f => f.Key)),
            () => None("in the save, but not in the state hash", fields.Where(f => f.Value is { Saved: true, Hashed: false } && !Listed(Unhashed, f.Key)).Select(f => f.Key)),
            () => None("listed here, but gone or not left out any more", [.. Unsaved.Where(l => !fields.Any(f => !f.Value.Saved && Listed([l], f.Key))),
                .. Unhashed.Where(l => !fields.Any(f => f.Value is { Saved: true, Hashed: false } && Listed([l], f.Key)))]));

        static void None(string what, IEnumerable<string> fields) => Assert.True(!fields.Any(), $"{what}: {string.Join(", ", fields.Order(StringComparer.Ordinal))}");
    }

    /// <summary>
    /// What is kept for each seat has as many places as there are seats once a component brought some (<see cref="Vehicle.Redefine"/>).
    /// </summary>
    [Fact]
    public void WhatIsKeptForEachSeatGrowsWithTheSeats()
    {
        using var sim = new SimWorld();
        var v = sim.Get(sim.Spawn(TestVehicles.Car));
        int before = v.Riders.Length;
        string[] BySeat(int seats) => [.. typeof(Vehicle).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => f.GetValue(v) is Array all && all.Length == seats).Select(f => f.Name)];
        string[] had = BySeat(before);

        sim.Fit(v.Id, TestVehicles.RackSlot, TestVehicles.GunRack);
        Assert.NotEqual(before, v.Definition.Seats.Count);
        Assert.Contains(had, name => name.Contains(nameof(Vehicle.Riders)));
        Assert.Empty(had.Except(BySeat(v.Definition.Seats.Count)));
    }

    /// <summary>
    /// What the save of a world loaded from <paramref name="save"/> is.
    /// </summary>
    static byte[] Loaded(byte[] save)
    {
        using var loaded = new SimWorld(save: save, definitions: Definitions);
        return loaded.Save();
    }

    #region The vehicles

    /// <summary>
    /// A car with its own tank and a transport tank, two ramps and a rack of guns.
    /// </summary>
    static readonly VehicleDefinition Laden = TestVehicles.PoweredDefinition with
    {
        Id = "test-laden", FuelCapacity = 80, FuelCargoCapacity = 50,
        Ramps = [new RampDefinition(new Vector3(0, -3, -12), 8, 6), new RampDefinition(new Vector3(0, -3, 12), 8, 6) { AtFront = true }],
    };

    static readonly VehicleDefinition Steamer = TestVehicles.CartDefinition with
    {
        Id = "test-steamer", Power = VehiclePower.Engine(30000) with { Steam = new SteamPlant { Water = 1, Carbon = 0.2f, HeatSeconds = 60 } },
    };

    static readonly VehicleDefinition Twin = TestVehicles.CarDefinition with
    {
        Id = "test-twin", FuelCapacity = 80, BuiltInTanks = [new BuiltInTank("Port tank", 40, new Vector3(5, 0, 0)), new BuiltInTank("Starboard tank", 40, new Vector3(-5, 0, 0))],
    };

    static readonly VehicleDefinition Ship = TestVehicles.BoatDefinition with
    {
        Id = "test-ship",
        Hull = TestVehicles.BoatDefinition.Hull! with
        {
            MoreScrews = [new ScrewDefinition(new Vector3(-3, -2, -18), 2)],
            Anchors = new AnchorGear { Places = [new AnchorPlace(new Vector3(4, 2, 16))], Size = 3, ChainLength = 500 },
        },
    };

    static readonly IReadOnlyDictionary<string, VehicleDefinition> Definitions =
        TestTrailers.All.Values.Concat([Laden, Steamer, Twin, Ship]).ToDictionary(d => d.Id);

    /// <summary>
    /// Vehicles that have between them every kind of state, with what is saved or hashed only while it lasts going on.
    /// </summary>
    static IEnumerable<(SimWorld Sim, Vehicle Vehicle)> Scenes()
    {
        yield return Scene(Laden, (sim, v) =>
        {
            sim.Fit(v.Id, TestVehicles.RackSlot, TestVehicles.GunRack);
            sim.Fit(v.Id, TestVehicles.GunSlot1, TestVehicles.Rifle);
            Assert.True(sim.Seat(v.Id, sim.AddCharacter(20, 0)));
            Assert.True(v.EngineOn);
            // In the order a load puts them back in.
            v.Components.Items.Sort((a, b) => string.CompareOrdinal(a.Section, b.Section));
            v.Plug = new PlugState();
            v.Stations[0].Angles = [0.5f, 0.25f];
        });
        yield return Scene(Steamer, (_, v) => v.Boiler!.Temperature = 100);
        yield return Scene(Twin, (_, v) => v.EngineOn = true);
        yield return Scene(TestVehicles.BikeDefinition);
        yield return Scene(Ship);
        yield return Towed();
        yield return Scene(TestVehicles.HeliDefinition, (_, v) => v.Flight!.DirectLeft = 1);
        yield return Scene(TestVehicles.WalkerDefinition, (_, v) =>
        {
            var walk = v.Walk!;
            (walk.Rise, walk.Striking, walk.Run) = (1, 0, new RunState(walk.Legs.Length) { Foothold = Vector3.One });
            for (int i = 0; i < walk.Legs.Length; i++) walk.Legs[i].Upper.Orientation = walk.Legs[i].Lower.Orientation = Quaternion.Identity;
        });

        static (SimWorld, Vehicle) Towed()
        {
            var sim = new SimWorld(definitions: Definitions);
            var (_, towed, _) = TestTrailers.Train(sim, TestTrailers.Lorry, TestTrailers.Wagon);
            towed[0].DrawbarTurn = 0.5f;
            return (sim, towed[0]);
        }

        static (SimWorld, Vehicle) Scene(VehicleDefinition d, Action<SimWorld, Vehicle>? set = null)
        {
            bool sea = d.Medium == VehicleMedium.Water;
            var sim = new SimWorld(definitions: Definitions, lakeBed: sea ? -100 : null);
            var v = sim.Get(sim.Spawn(d.Id, sea ? FlatGround.LakeCentre.X : 0));
            sim.RunSeconds(1);
            set?.Invoke(sim, v);
            return (sim, v);
        }
    }

    #endregion

    #region The fields

    static IEnumerable<Probe> Probes(string path, object holder)
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var field in holder.GetType().GetFields(All))
        {
            // What never changes (an id, its body, the vehicle it is coupled to), and the state that stands for no ramp, which nothing moves.
            if (holder is not ValueType && field.IsInitOnly && (field.FieldType.IsValueType || field.FieldType == typeof(string) || field.FieldType == typeof(Vehicle)) || field.Name == "_noRamp") continue;

            // A property's field is named <Property>k__BackingField.
            string name = path + field.Name.Trim('<').Split('>')[0];
            foreach (var probe in Of(name, field.FieldType, new NullabilityInfoContext().Create(field).WriteState == NullabilityState.Nullable, () => field.GetValue(holder), x => field.SetValue(holder, x))) yield return probe;
        }
    }

    /// <summary>
    /// How the field <paramref name="name"/> can be changed: a plain value to another, a state or null to the other of the two, a list by another entry,
    /// and the fields of the state or of the first entry each on its own. One of nothing that can be changed is a probe that changes nothing.
    /// </summary>
    static IEnumerable<Probe> Of(string name, Type type, bool nullable, Func<object?> get, Action<object?> set)
    {
        object? was = get();
        var plain = Nullable.GetUnderlyingType(type) ?? type;
        if (Other(plain, was) is { } other) return [new Probe(name, () => set(other), () => set(was))];

        if (was is IList { IsFixedSize: false } list)
            return list.GetType().GetGenericArguments() is [var entry] && Other(entry, entry == typeof(string) ? "" : null) is { } one
                ? [new Probe(name, () => list.Add(one), () => list.RemoveAt(list.Count - 1))] : [new Probe(name, () => { }, () => { })];

        if (was is Array { Length: > 0 } array) return Of(name, type.GetElementType()!, false, () => array.GetValue(0), x => array.SetValue(x, 0));

        bool state = plain.IsValueType || plain.IsClass && plain.Assembly == typeof(Vehicle).Assembly && plain != typeof(VehicleDefinition) && plain != typeof(Vehicle);
        if (!state) return [new Probe(name, () => { }, () => { })];
        if (was is null) return [new Probe(name, plain.IsValueType ? () => set(Activator.CreateInstance(plain)) : () => { }, () => set(null))];

        // A struct is changed in its box and put back where it came from.
        var fields = Probes(name + ".", was).Select(p => plain.IsValueType ? new Probe(p.Name, () => { p.Change(); set(was); }, () => { p.Undo(); set(was); }) : p);
        return nullable && !plain.IsValueType ? fields.Prepend(new Probe(name, () => set(null), () => set(was))) : fields;
    }

    /// <summary>
    /// Another value of <paramref name="type"/> than <paramref name="was"/>, near it where it is a number (null: no plain value).
    /// </summary>
    static object? Other(Type type, object? was) => (type.IsValueType ? was ?? Activator.CreateInstance(type) : was) switch
    {
        bool b => !b,
        byte b => (byte)(b ^ 1),
        sbyte b => (sbyte)(b ^ 1),
        int i => i + 1,
        long l => l + 1,
        float x => x is 0 or float.MaxValue or float.MinValue or float.PositiveInfinity ? 0.01f : x * 0.75f,
        Vector2 x => x + new Vector2(0.01f, 0.02f),
        Vector3 x => x + new Vector3(0.01f, 0.02f, 0.03f),
        Vector4 x => x + new Vector4(0.01f, 0.02f, 0.03f, 0.04f),
        Quaternion q => Quaternion.Normalize(q * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.01f)),
        Enum e => Enum.GetValues(type).Cast<object>().First(x => !x.Equals(e)),
        CharacterId => new CharacterId(77, 1),
        string s => s + "x",
        _ => null,
    };

    #endregion
}
