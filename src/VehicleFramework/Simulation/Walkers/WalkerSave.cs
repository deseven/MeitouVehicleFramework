using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A walker's legs and gait as numbers for the save and the state hash: its own state, each leg's, then its run's (<see cref="RunState.Pass"/>) if it has one. What of it is not
/// saved is worked out anew every step. A save whose numbers are more or fewer than these is an older one: the walker stands anew, so a new field at the end
/// of a list costs every walker of the saves before it its step, its fall or its run.
/// </summary>
internal static class WalkerSave
{
    public static float[] Write(WalkState walk)
    {
        List<float> written = [];
        var numbers = new StateNumbers(written);
        Pass(ref numbers, walk);
        return [.. written];
    }

    /// <summary>
    /// The state <paramref name="numbers"/> hold for <paramref name="walker"/>, or null when they are not one's (it stands anew).
    /// </summary>
    public static WalkState? Read(float[] numbers, WalkerDefinition walker)
    {
        int legs = walker.Legs.Count, walks = Write(new WalkState(legs)).Length, runs = Write(new WalkState(legs) { Run = new RunState(legs) }).Length;
        if (numbers.Length != walks && numbers.Length != runs || !numbers.All(float.IsFinite)) return null;

        // The run of one that can't run any more is left where it is, at the end.
        var walk = new WalkState(legs) { Run = numbers.Length == runs && walker.Strides ? new RunState(legs) : null };
        var read = new StateNumbers(numbers);
        Pass(ref read, walk);
        walk.RollWay = Math.Clamp(walk.RollWay, 0, WalkerDynamics.RollAxes.Length);
        // A bone with no turn is none: the leg locks anew.
        foreach (ref var leg in walk.Legs.AsSpan())
            leg.Jointed = leg.Jointed && leg.Upper.Orientation.LengthSquared() > 0.5f && leg.Lower.Orientation.LengthSquared() > 0.5f;

        return walk;
    }

    /// <summary>
    /// All that is saved of <paramref name="walk"/>, in the order it is saved in.
    /// </summary>
    static void Pass(ref StateNumbers numbers, WalkState walk)
    {
        numbers.Pass(ref walk.Fallen);
        numbers.Pass(ref walk.Swinging);
        numbers.Pass(ref walk.Phase);
        numbers.Pass(ref walk.Next);
        numbers.Pass(ref walk.Speed);
        numbers.Pass(ref walk.Stagger);
        numbers.Pass(ref walk.Set);
        numbers.Pass(ref walk.Balance);
        numbers.Pass(ref walk.Toward);
        numbers.Pass(ref walk.Toppling);
        numbers.Pass(ref walk.Turn);
        numbers.Pass(ref walk.Surge);
        numbers.Pass(ref walk.Rocking);
        numbers.Pass(ref walk.Lift);
        numbers.Pass(ref walk.Rise);
        numbers.Pass(ref walk.RiseFrom);
        numbers.Pass(ref walk.RiseTurn);
        numbers.Pass(ref walk.RiseTo);
        numbers.Pass(ref walk.RiseYaw);
        numbers.Pass(ref walk.Lain);
        numbers.Pass(ref walk.Rises);
        numbers.Pass(ref walk.Striking);
        numbers.Pass(ref walk.StrikeAt);
        numbers.Pass(ref walk.Lies);
        numbers.Pass(ref walk.Slide);
        numbers.Pass(ref walk.Aloft);
        numbers.Pass(ref walk.Pull);
        walk.Stage = (RiseStage)(int)numbers.Pass((float)walk.Stage);
        numbers.Pass(ref walk.RollWay);
        numbers.Pass(ref walk.RollSpin);
        numbers.Pass(ref walk.RollStill);
        foreach (ref var leg in walk.Legs.AsSpan()) Pass(ref numbers, ref leg);
        walk.Run?.Pass(ref numbers);
    }

    static void Pass(ref StateNumbers numbers, ref LegState leg)
    {
        numbers.Pass(ref leg.Foot);
        numbers.Pass(ref leg.Yaw);
        numbers.Pass(ref leg.Normal);
        numbers.Pass(ref leg.Planted);
        numbers.Pass(ref leg.Rests);
        leg.Ground = (GroundType)(byte)numbers.Pass((float)leg.Ground);
        numbers.Pass(ref leg.From);
        numbers.Pass(ref leg.FromYaw);
        numbers.Pass(ref leg.Swings);
        numbers.Pass(ref leg.Swung);
        numbers.Pass(ref leg.Push);
        numbers.Pass(ref leg.Lasts);
        numbers.Pass(ref leg.Rest);
        numbers.Pass(ref leg.Bend);
        numbers.Pass(ref leg.Locked);
        numbers.Pass(ref leg.Upper);
        numbers.Pass(ref leg.UpperMotion);
        numbers.Pass(ref leg.Lower);
        numbers.Pass(ref leg.LowerMotion);
        numbers.Pass(ref leg.Lock);
        numbers.Pass(ref leg.Jointed);
        numbers.Pass(ref leg.Blocked);
        numbers.Pass(ref leg.Mark);
        numbers.Pass(ref leg.Marked);
        numbers.Pass(ref leg.Slope);
        numbers.Pass(ref leg.Toes);
    }
}
