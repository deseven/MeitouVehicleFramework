namespace VehicleFramework.Vehicles;

/// <summary>
/// A column of hulls as it is laid out: who leads, and each one's place.
/// </summary>
internal static class HullFormation
{
    /// <summary>
    /// The formation: the water between two hulls one behind the other (units), between a flanker and the hull it flanks past half
    /// the width of the column's widest hull (a flanker clears that one too when it is the next or the one before), and between a
    /// tucked-in flanker and the one ahead of it. The distances sway (<see cref="DriverHabits.Wave"/>): by this share at most, each hull its own
    /// way.
    /// </summary>
    internal const float AsternGap = 300, FlankGap = 100, TuckGap = 60, Sway = 0.15f;

    /// <summary>
    /// A hull's place in the formation: how far to the route's right and how far behind the formation's head its middle is (units),
    /// how much farther back it lies tucked in astern of the hull it flanks, its row from the head, and the open water between it
    /// and the hull it flanks (what its distance to that one sways by).
    /// </summary>
    internal readonly record struct Slot(float Side, float Back, float Tuck, int Rank, float Play = 0);

    /// <summary>
    /// How many turrets a hull has (manned or not: what it can do, which does not change from one order to the next), and its class.
    /// </summary>
    static int Guns(Vehicle v) => v.Definition.Stations.Sum(s => s.Weapons.Count);
    static HullClass ClassOf(Vehicle v) => (v.Definition.Hull ?? new WaterHull()).Class;

    /// <summary>
    /// The hull that leads (engine choice): the one with the most turrets among the large ones, else among the medium ones, the small
    /// ones, the carriers; with no turret anywhere, the first of those classes that has a hull. Of equals, the first given.
    /// </summary>
    internal static Vehicle SeaLeader(List<Vehicle> members)
    {
        HullClass[] classes = [HullClass.Large, HullClass.Medium, HullClass.Small, HullClass.Carrier];
        foreach (bool armed in new[] { true, false })
            foreach (var cls in classes)
                if (members.Where(v => ClassOf(v) == cls && (!armed || Guns(v) > 0)).OrderByDescending(Guns).FirstOrDefault() is { } best) return best;

        return members[0];
    }

    /// <summary>
    /// The formation (engine choice): one column and its flankers. The column: the leader; then the carriers and the hulls without a
    /// turret; then the medium and large ones with turrets; within each group as they lie along the route, the foremost first
    /// (<paramref name="arcs"/>; none: as they are). The small ones with turrets flank the column's rows after the leader's, one to the
    /// left and one to the right of each, the carriers' first (the heaviest first), each on the side it lies on where it can; those
    /// left over sail two abreast astern. With no medium or large one with turrets to close the column, the hindmost small one does. The
    /// column's hulls in their order, for setting off.
    /// </summary>
    internal static (Dictionary<Vehicle, Slot> Slots, List<Vehicle> Sequence) Layout(VehicleColumn column, IReadOnlyDictionary<Vehicle, float> across, IReadOnlyDictionary<Vehicle, float>? arcs)
    {
        static float Length(Vehicle v) => v.Definition.Size.Z;
        static float Beam(Vehicle v) => v.Definition.Size.X;
        float Arc(Vehicle v) => arcs?.GetValueOrDefault(v) ?? 0;

        var lead = column.Members[0];
        var rest = column.Members.Skip(1).OrderByDescending(Arc).ToList();
        var small = rest.Where(v => Guns(v) > 0 && ClassOf(v) == HullClass.Small).ToList();
        var guarded = rest.Where(v => ClassOf(v) == HullClass.Carrier || Guns(v) == 0).ToList();
        var guards = rest.Except(small).Except(guarded).ToList();
        var sequence = new List<Vehicle> { lead };
        sequence.AddRange(guarded);
        sequence.AddRange(guards);
        if (guards.Count == 0 && guarded.Count > 0 && small.Count > 0)
        {
            sequence.Add(small[^1]);
            small.RemoveAt(small.Count - 1);
        }

        var slots = new Dictionary<Vehicle, Slot> { [lead] = new Slot(0, 0, 0, 0) };
        float back = 0;
        int rank = 0;
        float Astern(Vehicle a, Vehicle b) => (Length(a) + Length(b)) / 2 + AsternGap;
        for (int k = 1; k < sequence.Count; k++)
        {
            back += Astern(sequence[k - 1], sequence[k]);
            slots[sequence[k]] = new Slot(0, back, 0, ++rank);
        }

        // The flankers go to the carriers first, the heaviest first, then to the column's other rows in their order: to each the two
        // nearest along the route, the one farther to the right on its right; one alone on the side it lies on.
        float widest = sequence.Max(Beam);
        foreach (var row in sequence.Skip(1).OrderByDescending(v => ClassOf(v) == HullClass.Carrier).ThenByDescending(v => ClassOf(v) == HullClass.Carrier ? v.Mass : 0))
        {
            var flankers = small.OrderBy(v => MathF.Abs(Arc(v) - Arc(row))).Take(2).OrderByDescending(v => across.GetValueOrDefault(v)).ToList();
            small.RemoveAll(flankers.Contains);
            float tuck = 0;
            var tucked = row;
            for (int j = 0; j < flankers.Count; j++)
            {
                var v = flankers[j];
                float side = flankers.Count == 1 ? MathF.Sign(across.GetValueOrDefault(v) - across.GetValueOrDefault(row) + 0.001f) : j == 0 ? 1 : -1;
                float play = FlankGap + widest / 2;
                tuck += (Length(tucked) + Length(v)) / 2 + TuckGap;
                tucked = v;
                slots[v] = new Slot(side * ((Beam(row) + Beam(v)) / 2 + play), slots[row].Back, tuck, slots[row].Rank, play);
            }
        }

        // The small ones left over: two abreast astern of the column, about the route.
        var last = sequence[^1];
        for (int k = 0; k < small.Count; k += 2)
        {
            var pair = small.Skip(k).Take(2).OrderByDescending(v => across.GetValueOrDefault(v)).ToList();
            back += Astern(last, pair[0]);
            last = pair[0];
            rank++;
            for (int j = 0; j < pair.Count; j++)
            {
                float side = pair.Count == 1 ? 0 : (j == 0 ? 1 : -1) * (pair.Max(Beam) + FlankGap) / 2;
                slots[pair[j]] = new Slot(side, back, j == 0 ? 0 : (Length(pair[0]) + Length(pair[1])) / 2 + TuckGap, rank, pair.Count == 1 ? 0 : FlankGap / 2);
            }
        }

        return (slots, sequence);
    }
}
