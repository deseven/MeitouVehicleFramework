using System.Reflection;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A walker's state in the save and the state hash: a new field of it goes into both, or is named here as one that doesn't.
/// </summary>
public class WalkerSaveTests
{
    /// <summary>
    /// What is worked out anew every step or taken in the tick it is asked (<see cref="WalkState.KickSurge"/> at the next step: a load drops it), and the
    /// run, which is looked into itself.
    /// </summary>
    static readonly string[] NotKept = ["Walk.Run", "Walk.Asked", "Walk.KickUp", "Walk.KickSurge", "Walk.KickSpin", "Walk.Own", "Walk.Drained", "Walk.StrikeAsk", "Walk.Stance", "Walk.Aims"];

    /// <summary>
    /// The numbers of a save in their order, as field:count. Saves are read by it: what it says of a field never changes.
    /// </summary>
    const string Walk = "Fallen:1 Swinging:1 Phase:1 Next:1 Speed:1 Stagger:2 Set:3 Balance:1 Toward:2 Toppling:1 Turn:1 Surge:1 Rocking:3 Lift:1 Rise:1 RiseFrom:3 RiseTurn:4"
        + " RiseTo:3 RiseYaw:1 Lain:1 Rises:1 Striking:1 StrikeAt:3 Lies:2 Slide:2 Aloft:1 Pull:1 Stage:1 RollWay:1 RollSpin:1 RollStill:1";
    const string Leg = "Foot:3 Yaw:1 Normal:3 Planted:1 Rests:1 Ground:1 From:3 FromYaw:1 Swings:1 Swung:1 Push:1 Lasts:1 Rest:3 Bend:3 Locked:1 Upper:7 UpperMotion:6 Lower:7"
        + " LowerMotion:6 Lock:2 Jointed:1 Blocked:1 Mark:3 Marked:1 Slope:2 Toes:3";
    const string Run = "On:1 Came:1 Beat:1 Stood:1 Aloft:1 Phase:1 Pace:1 Grade:1 Rise:1 Foothold:4 Rocks:2 Rocking:2 Late:2 Fades:2 Up:3 Turning:3 Falls:1 Caught:1 Drops:1";
    const string RunLeg = "Turn:4 Turning:4 Side:2 Stood:1 Gone:1 Over:1 Meets:1 Aim:3 Bed:3 Due:1";

    const int Legs = 2;

    static WalkState Blank() => new(Legs) { Run = new RunState(Legs) };

    /// <summary>
    /// What of <paramref name="walk"/> has fields of its own: each with the way to put it back, changed (the legs are structs).
    /// </summary>
    static IEnumerable<(string Name, object State, Action<object> Back)> Parts(WalkState walk)
    {
        yield return ("Walk", walk, _ => { });
        yield return ("Leg", walk.Legs[1], leg => walk.Legs[1] = (LegState)leg);
        yield return ("Run", walk.Run!, _ => { });
        yield return ("RunLeg", walk.Run!.Legs[1], leg => walk.Run.Legs[1] = (RunLeg)leg);
    }

    /// <summary>
    /// Every field of <paramref name="walk"/> and its parts that is kept, by its name.
    /// </summary>
    static IEnumerable<(string Name, FieldInfo Field, int Part)> Kept(WalkState walk) => Parts(walk).SelectMany((part, i) => StateFields.Of(part.State.GetType())
        .Select(f => ($"{part.Name}.{f.Name}", f, i))).Where(f => !NotKept.Contains(f.Item1));

    static WalkState Filled()
    {
        var walk = Blank();
        float next = 2;
        foreach (var (_, field, part) in Kept(walk))
        {
            var (_, state, back) = Parts(walk).ElementAt(part);
            field.SetValue(state, StateFields.Other(field, state, ref next));
            back(state);
        }

        return walk;
    }

    [Fact]
    public void EveryFieldHasItsPlaceInTheSave()
    {
        var blank = WalkerSave.Write(Blank());
        var places = new Dictionary<string, SortedList<int, string>>();
        foreach (var (name, field, part) in Kept(Blank()))
        {
            var walk = Blank();
            var (of, state, back) = Parts(walk).ElementAt(part);
            float next = 2;
            field.SetValue(state, StateFields.Other(field, state, ref next));
            back(state);
            var numbers = WalkerSave.Write(walk);
            int[] at = [.. Enumerable.Range(0, blank.Length).Where(i => numbers[i] != blank[i])];
            Assert.True(at.Length > 0, $"{name} is not in the save: add it to WalkerSave (or RunState), or to NotKept here");
            Assert.Equal(Enumerable.Range(at[0], at.Length), at);
            Assert.True(at.Zip(at.Skip(1)).All(p => numbers[p.First] < numbers[p.Second]), $"the numbers of {name} changed places");
            if (!places.TryGetValue(of, out var list)) places[of] = list = [];
            list.Add(at[0], $"{field.Name}:{at.Length}");
        }

        string Order(string part) => string.Join(" ", places[part].Values);
        Assert.Equal(Walk, Order("Walk"));
        Assert.Equal(Leg, Order("Leg"));
        Assert.Equal(Run, Order("Run"));
        Assert.Equal(RunLeg, Order("RunLeg"));
        // One after another without a gap: the walk, its legs, the run, its legs.
        static int Count(string order) => order.Split(' ').Sum(f => int.Parse(f.Split(':')[1]));
        Assert.Equal(Count(Walk) + Legs * Count(Leg) + Count(Run) + Legs * Count(RunLeg), blank.Length);
        Assert.Equal([0, Count(Walk) + Count(Leg), Count(Walk) + Legs * Count(Leg), Count(Walk) + Legs * Count(Leg) + Count(Run) + Count(RunLeg)], places.Values.Select(p => p.Keys[0]));
    }

    [Fact]
    public void WhatIsSavedComesBack()
    {
        var walk = Filled();
        var strides = TestVehicles.WalkerDefinition.Walker! with { Flight = 0.5f };
        Assert.True(strides.Strides);
        var loaded = WalkerSave.Read(WalkerSave.Write(walk), strides);

        Assert.NotNull(loaded);
        Assert.NotNull(loaded.Run);
        foreach (var (name, field, part) in Kept(walk))
            Assert.True(Equals(field.GetValue(Parts(walk).ElementAt(part).State), field.GetValue(Parts(loaded).ElementAt(part).State)), $"{name} came back as another");
    }

    [Fact]
    public void EveryFieldKeptTellsInTheStateHash()
    {
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        walker.Walk = Filled();
        var hash = sim.Hash();
        List<string> silent = [];
        foreach (var (name, field, part) in Kept(walker.Walk))
        {
            var (_, state, back) = Parts(walker.Walk).ElementAt(part);
            var was = field.GetValue(state);
            float next = 1000;
            field.SetValue(state, StateFields.Other(field, state, ref next));
            back(state);
            if (sim.Hash() == hash) silent.Add(name);
            field.SetValue(state, was);
            back(state);
        }

        Assert.Equal(hash, sim.Hash());
        Assert.Empty(silent);
    }
}
