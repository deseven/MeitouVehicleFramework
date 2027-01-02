using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles' part of the world's state hash.
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// Adds every vehicle, the walks to seats, the shells in the air and what else the vehicles keep between ticks. <c>VehicleStateTests</c> says which
    /// state of a vehicle is in neither this nor the save, and fails for a new one that is forgotten.
    /// </summary>
    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_vehicles.Count);
        foreach (var v in _vehicles) Hash(ref hasher, v);

        Orders.Hash(ref hasher);
        hasher.Add(Exits.Count);
        hasher.Add(Repairs.Count);
        // Only where it shows: a world nobody refuels in hashes as it did.
        if (Refuels.Count > 0) hasher.Add(Refuels.Count);
        if (Refills.Count > 0) hasher.Add(-Refills.Count);   // told apart from those who refuel
        hasher.Add(SeatJobs.Count);
        hasher.Add(_collisions.Count);
        hasher.Add(_legs.Count);
        hasher.Add(Horns.Count);
        hasher.Add(Falls.Count);
        hasher.Add(Wedges.Count);
        Shells.Hash(ref hasher);
        foreach (var cheat in _cheats.Order()) hasher.Add((int)cheat);
        hasher.Add(NoticeRead);
        _strays.Hash(ref hasher);
        if (CharacterSpeeds) hasher.Add(true);
        if (ClockSpeed != 1) hasher.Add(ClockSpeed);
    }

    /// <summary>
    /// One vehicle's part. What few vehicles have or few moments see is added only where it shows, so that every other world keeps its hash.
    /// </summary>
    void Hash(ref StateHasher hasher, Vehicle v)
    {
        hasher.Add(v.Id.Value);
        hasher.Add(v.Position);
        hasher.Add(v.Rotation.X);
        hasher.Add(v.Rotation.Y);
        hasher.Add(v.Rotation.Z);
        hasher.Add(v.Rotation.W);
        hasher.Add(v.Speed);
        hasher.Add(v.Held);
        hasher.Add(v.RampLowered);
        hasher.Add(v.RampDown);
        for (int i = 1; i < v.Ramps.Length; i++)
        {
            hasher.Add(v.Ramps[i].Lowered);
            hasher.Add(v.Ramps[i].Down);
        }
        hasher.Add(v.LightsOff);
        foreach (var w in v.Wheels) hasher.Add(w.Compression);
        foreach (var r in v.Riders) hasher.Add(r);
        foreach (var a in v.Aboard) hasher.Add(a);
        hasher.Add(v.Damage);
        hasher.Add(v.Load);
        HashStores(ref hasher, v);
        hasher.Add(v.Broken);
        hasher.Add(v.Destroyed);
        // Only once the player set one: the hash of a vehicle left as it came stays as it was.
        if (v.SpeedLimit != SpeedLimit.Max || v.CombatStance != CombatStance.Auto || HeightSet(v))
        {
            hasher.Add((int)v.SpeedLimit);
            hasher.Add((int)v.CombatStance);
            hasher.Add(v.CruiseHeight);
        }
        // Only while somebody is under the water: a world without it keeps its hash.
        if (v.Covered.Any(ticks => ticks != 0))
            foreach (int ticks in v.Covered) hasher.Add(ticks);
        HashPower(ref hasher, v);
        hasher.Add(v.Route.Goal ?? Vector3.Zero);
        hasher.Add(v.Route.Next);
        // Only while one stops: a world without one keeps its hash.
        if (v.Route.Stopping) hasher.Add(true);
        if (v.Route.StoppingFor > 0) hasher.Add(v.Route.StoppingFor);
        // The grace after a task only while it lasts: a world without one keeps its hash.
        if (_world is { } now && VehicleExits.Lingers(now, v)) hasher.Add(v.CommittedTick);
        v.Claim?.Hash(ref hasher);
        VehicleCombat.Hash(ref hasher, v);
        VehicleWeapons.Hash(ref hasher, v);
        if (v.Coupling is { } coupling) hasher.Add(coupling.Ahead.Id.Value);
        if (v.DrawbarTurn != 0) hasher.Add(v.DrawbarTurn);
        if (v.Definition.Balance is not null) hasher.Add(v.Down);
        if (v.Definition.Medium == VehicleMedium.Water)
        {
            hasher.Add(v.TiltedTicks);
            hasher.Add(v.ScrewShare);
            foreach (float share in v.MoreScrewShares) hasher.Add(share);
            // Only a hull with anchors: the hash of one without stays as it was.
            VehicleAnchors.Hash(ref hasher, v);
        }
        if (v.Walk is { } walk)
            foreach (float number in WalkerSave.Write(walk)) hasher.Add(number);
        // Only where it shows: the hash of a vehicle without moving clips stays as it was.
        if (v.Definition.Seats.Any(s => s.MovingClip is not null))
        {
            hasher.Add(v.Moving);
            hasher.Add(v.MovingAgainst);
        }
        if (v.Flight is { } flight) Hash(ref hasher, flight);
    }

    /// <summary>
    /// What it carries and what is fitted to it.
    /// </summary>
    static void HashStores(ref StateHasher hasher, Vehicle v)
    {
        hasher.Add(v.Cargo.Count);
        hasher.Add(v.Inventories.Length);
        foreach (var inventory in v.Inventories)
        {
            hasher.Add(inventory.Items.Count);
            foreach (var item in inventory.Items) hasher.Add(item.Quantity);
        }
        VehicleAmmo.Hash(ref hasher, v.AmmoStore);
        foreach (var slot in v.Definition.AllSlots)
            hasher.Add(v.Definition.Installed.TryGetValue(slot.Id, out var component) ? Rng.StableHash(component.Id) : 0);
    }

    /// <summary>
    /// Its engine, what it runs on and the switches of it.
    /// </summary>
    static void HashPower(ref StateHasher hasher, Vehicle v)
    {
        hasher.Add(v.EngineOn);
        hasher.Add(v.EngineIdle);
        foreach (var tank in FuelTanks.Of(v)) hasher.Add(FuelTanks.Litres(v, tank));
        // Only while some is owed: a vehicle that never burnt any keeps its hash.
        if (v.FuelOwed != 0) hasher.Add(v.FuelOwed);
        for (int i = 1; i < v.Feeds.Length; i++)
            if (v.Feeds[i].Owed != 0) hasher.Add(v.Feeds[i].Owed);
        if (v.Boiler is { } boiler)
        {
            hasher.Add(boiler.Temperature);
            if (boiler.Keep) hasher.Add(true);
            if (boiler.Draws) hasher.Add(-1);   // told apart from the switch
        }
        if (v.Plug is not null) hasher.Add(true);
        foreach (var tap in v.Taps.Concat(v.BuiltInTaps))
        {
            hasher.Add(tap.Use);
            hasher.Add(tap.Gives);
            hasher.Add(tap.Takes);
        }
    }

    static void Hash(ref StateHasher hasher, FlightState flight)
    {
        hasher.Add((int)flight.Mode);
        hasher.Add((int)flight.Phase);
        hasher.Add(flight.Power);
        hasher.Add(flight.Rotor);
        // Direct flight steer only while it lasts: a world without one keeps its hash.
        if (flight.DirectLeft > 0)
        {
            hasher.Add(flight.DirectSteer);
            hasher.Add(flight.DirectYaw ?? float.NaN);
            hasher.Add(flight.DirectLeft);
        }
    }
}
