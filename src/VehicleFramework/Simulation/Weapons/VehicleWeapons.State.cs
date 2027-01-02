namespace VehicleFramework.Vehicles;

/// <summary>
/// What a vehicle's stations keep: over a refit (<see cref="Refit"/>), in the save (<see cref="Saved"/> with <see cref="Restore"/>, and the
/// targets by lasting id, <see cref="Targets"/> with <see cref="Retarget"/>) and in the state hash (<see cref="Hash"/>). A weapon's numbers are
/// saved by their place: a switch or a number more changes <see cref="Saved"/>, <see cref="Restore"/>, <see cref="Fits"/> and <see cref="Hash"/> alike.
/// </summary>
internal sealed partial class VehicleWeapons
{
    /// <summary>
    /// The states for <paramref name="next"/>'s stations: a station kept (its id) keeps its targets and its last shot's alert, its carriage's
    /// stand while the carriage is the same, and each weapon still in its slot its switches and numbers. The alerts of the stations that go are
    /// added to <paramref name="dropped"/>, for their shooters to leave those targets' engaged lists.
    /// </summary>
    public static StationState[] Refit(StationState[] old, VehicleDefinition? before, VehicleDefinition next, List<(CharacterId Target, CharacterId By)>? dropped = null)
    {
        var made = new StationState[next.Stations.Count];
        for (int i = 0; i < made.Length; i++)
        {
            var station = next.Stations[i];
            int was = Array.FindIndex(old, s => s.Id == station.Id);
            var kept = was >= 0 ? old[was] : null;
            var state = made[i] = new StationState(station.Id);
            if (kept is not null)
                (state.Target, state.Ordered, state.Alerted, state.AlertedBy) = (kept.Target, kept.Ordered, kept.Alerted, kept.AlertedBy);
            bool same = kept is not null && before is not null && was < before.Stations.Count && Same(before.Stations[was], station);
            if (same) state.Angles = kept!.Angles;
            state.Weapons = [.. station.Weapons.Select(w => Kept(kept, before, was, w) ?? new WeaponState { Memory = new float[w.Weapon.Memory] })];
        }

        foreach (var gone in old)
            if (!gone.Alerted.IsNone && !made.Any(s => s.Id == gone.Id)) dropped?.Add((gone.Alerted, gone.AlertedBy));

        return made;
    }

    static bool Same(WeaponStation a, WeaponStation b) => a.Building == b.Building && (ReferenceEquals(a.Carriage, b.Carriage) || a.Carriage == b.Carriage);

    /// <summary>
    /// The state of <paramref name="weapon"/> on the station it stood on before; null: it was not there (all of the game's turrets share one
    /// behaviour, so its building tells them apart).
    /// </summary>
    static WeaponState? Kept(StationState? kept, VehicleDefinition? before, int was, MountedWeapon weapon)
    {
        if (kept is null || before is null || was >= before.Stations.Count) return null;

        var old = before.Stations[was].Weapons;
        for (int k = 0; k < old.Count && k < kept.Weapons.Length; k++)
            if (old[k].Index == weapon.Index && old[k].Slot == weapon.Slot && ReferenceEquals(old[k].Weapon.Behaviour, weapon.Weapon.Behaviour)
                && old[k].Weapon.Building == weapon.Weapon.Building && kept.Weapons[k].Memory.Length == weapon.Weapon.Memory)
                return kept.Weapons[k];

        return null;
    }

    /// <summary>
    /// <paramref name="v"/>'s stations for the save, by id (null: it has none): each the count of its weapons, its carriage's angles (their
    /// count first) and each weapon's count of numbers, shots, switches (<see cref="Switches"/>) and numbers.
    /// </summary>
    public static Dictionary<string, float[]>? Saved(Vehicle v)
    {
        if (v.Stations.Length == 0) return null;

        var saved = new Dictionary<string, float[]>();
        foreach (var state in v.Stations)
        {
            var numbers = new List<float> { state.Weapons.Length, state.Angles.Length };
            numbers.AddRange(state.Angles);
            foreach (var weapon in state.Weapons)
            {
                numbers.Add(weapon.Memory.Length);
                numbers.Add(weapon.Shots);
                numbers.Add(Switches(weapon));
                numbers.AddRange(weapon.Memory);
            }

            saved[state.Id] = [.. numbers];
        }

        return saved;
    }

    /// <summary>
    /// <paramref name="weapon"/>'s switches as one number: 1 armed, 2 firing at will, their sum both.
    /// </summary>
    static int Switches(WeaponState weapon) => (weapon.Armed ? 1 : 0) + (weapon.AtWill ? 2 : 0);

    /// <summary>
    /// Gives <paramref name="v"/>'s stations what <paramref name="saved"/> holds of them: a station the save does not know, or one that
    /// is another by now (another count of angles, of weapons or of a weapon's numbers), stays as it is made.
    /// </summary>
    public static void Restore(Vehicle v, Dictionary<string, float[]>? saved)
    {
        if (saved is null) return;

        foreach (var state in v.Stations)
        {
            if (!saved.TryGetValue(state.Id, out var numbers) || numbers is null || !Fits(state, numbers)) continue;

            int at = 2 + (int)numbers[1];
            state.Angles = numbers[2..at];
            foreach (var weapon in state.Weapons)
            {
                int switches = (int)numbers[at + 2];
                (weapon.Shots, weapon.Armed, weapon.AtWill) = ((int)numbers[at + 1], (switches & 1) != 0, (switches & 2) != 0);
                numbers.AsSpan(at + WeaponHead, weapon.Memory.Length).CopyTo(weapon.Memory);
                at += WeaponHead + weapon.Memory.Length;
            }
        }
    }

    /// <summary>
    /// What a save holds of a weapon before its own numbers: their count, its shots and its switches.
    /// </summary>
    const int WeaponHead = 3;

    /// <summary>
    /// Whether <paramref name="numbers"/> are a save of exactly <paramref name="state"/>'s weapons (<see cref="Saved"/>).
    /// </summary>
    static bool Fits(StationState state, float[] numbers)
    {
        if (numbers.Length < 2 || !numbers.All(float.IsFinite) || numbers[0] != state.Weapons.Length || !(numbers[1] >= 0) || numbers[1] > numbers.Length) return false;

        int at = 2 + (int)numbers[1];
        foreach (var weapon in state.Weapons)
        {
            if (at + WeaponHead > numbers.Length || numbers[at] != weapon.Memory.Length || numbers[at + 2] is not (0 or 1 or 2 or 3)) return false;

            at += WeaponHead + weapon.Memory.Length;
        }

        return at == numbers.Length;
    }

    /// <summary>
    /// <paramref name="v"/>'s stations' targets for the save, by id: the lasting ids of its target and of the one it was ordered onto (none:
    /// <see cref="LastingId.None"/>'s); null when none has either. Given when they were taken (<see cref="Lasting"/>), never during the save.
    /// </summary>
    public static Dictionary<string, ulong[]>? Targets(World? world, Vehicle v)
    {
        if (world is null || v.Stations.All(s => s.Target.IsNone && s.Ordered.IsNone)) return null;

        ulong Of(CharacterId id) => world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot)?.LastingId.Value ?? 0 : 0;
        return v.Stations.Where(s => !s.Target.IsNone || !s.Ordered.IsNone).ToDictionary(s => s.Id, s => new[] { Of(s.Target), Of(s.Ordered) });
    }

    /// <summary>
    /// Gives <paramref name="v"/>'s stations the targets a save named (<see cref="Targets"/>), once the characters are in the world.
    /// </summary>
    public static void Retarget(World world, Vehicle v, Dictionary<string, ulong[]> saved)
    {
        foreach (var state in v.Stations)
        {
            if (!saved.TryGetValue(state.Id, out var ids) || ids is not { Length: 2 }) continue;

            state.Target = world.LastingIds.Find(new LastingId(ids[0]));
            state.Ordered = world.LastingIds.Find(new LastingId(ids[1]));
        }
    }

    /// <summary>
    /// Adds <paramref name="v"/>'s stations to the state hash: nothing for a vehicle without any.
    /// </summary>
    public static void Hash(ref StateHasher hasher, Vehicle v)
    {
        foreach (var state in v.Stations)
        {
            hasher.Add(state.Target);
            hasher.Add(state.Ordered);
            foreach (float angle in state.Angles) hasher.Add(angle);
            foreach (var weapon in state.Weapons)
            {
                hasher.Add(weapon.Shots);
                hasher.Add(Switches(weapon));
                foreach (float number in weapon.Memory) hasher.Add(number);
            }
        }
    }

    /// <summary>
    /// Gives <paramref name="target"/> a lasting id, as the save names a station's targets by it (serial phases).
    /// </summary>
    static void Lasting(World world, CharacterId target)
    {
        if (!target.IsNone && world.Characters.Phase != TablePhase.Parallel) world.LastingIds.GetOrGive(target);
    }
}
