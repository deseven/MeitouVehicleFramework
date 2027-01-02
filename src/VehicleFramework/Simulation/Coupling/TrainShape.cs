namespace VehicleFramework.Vehicles;

/// <summary>
/// The room a vehicle takes on its way with those it tows, for its plans, its driver and its column: each towed one cuts the bends further in than the one
/// ahead of it, and a drawbar turns only so far, so a train needs a wider way and wider turns than what pulls it. One that tows nothing has just its own
/// figures.
/// </summary>
internal static class TrainShape
{
    /// <summary>
    /// The share of its limits a drawbar is turned by at most in the turns a driver is given: bumps and a bend's start turn it further.
    /// </summary>
    const float Within = 0.9f;
    /// <summary>
    /// How much wider each turn that is looked at is than the last, and how many are.
    /// </summary>
    const float Wider = 1.1f;
    const int Tries = 40;

    /// <summary>
    /// The radius of the tightest turn <paramref name="v"/> drives (<see cref="VehicleDriver.TurningCircle"/>; units): with something in tow no tighter than
    /// its drawbars follow, and never on the spot.
    /// </summary>
    public static float Circle(Vehicle v)
    {
        float radius = VehicleDriver.TurningCircle(v.Definition);
        if (v.Towing is null) return radius;

        radius = MathF.Max(radius, v.Definition.Size.Z / 2);
        for (int i = 0; i < Tries && Widest(v, radius) is null; i++) radius *= Wider;
        return radius;
    }

    /// <summary>
    /// The share of its steering lock that turns <paramref name="v"/> on its <see cref="Circle"/>.
    /// </summary>
    public static float Lock(Vehicle v) =>
        v.Towing is null ? 1 : MathF.Min(1, MathF.Atan(Cornering.Wheelbase(v.Definition) / Circle(v)) / MathF.Max(v.Definition.MaxSteer, Cornering.MinLock));

    /// <summary>
    /// How far to either side of its way <paramref name="v"/> and those it tows reach at most (units): in its tightest turn, where the last one runs
    /// furthest in.
    /// </summary>
    public static float HalfWidth(Vehicle v) => v.Towing is null ? v.Definition.HalfWidth : Widest(v, Circle(v)) ?? v.Definition.HalfWidth;

    /// <summary>
    /// How far the tail of the last one that <paramref name="v"/> tows is behind its own, all in a line (units; 0: it tows nothing).
    /// </summary>
    public static float Behind(Vehicle v)
    {
        float behind = 0;
        for (var (ahead, towed) = (v, v.Towing); towed is not null; (ahead, towed) = (towed, towed.Towing))
            behind += towed.Definition.Drawbar!.Eye.Z + towed.Definition.Size.Z / 2 - ahead.Definition.Size.Z / 2 - ahead.Definition.Hitch!.Position.Z;

        return behind;
    }

    /// <summary>
    /// From the nose of <paramref name="v"/> to the tail of the last one it tows, all in a line (units).
    /// </summary>
    public static float Length(Vehicle v) => v.Definition.Size.Z + Behind(v);

    /// <summary>
    /// <see cref="HalfWidth"/> going round and round on a circle of <paramref name="radius"/>; null where a drawbar doesn't turn that far.
    /// </summary>
    static float? Widest(Vehicle v, float radius)
    {
        float half = v.Definition.HalfWidth, circle = radius;
        for (var (ahead, towed) = (v, v.Towing); towed is not null; (ahead, towed) = (towed, towed.Towing))
        {
            if (Followed(ahead.Definition, towed.Definition, circle) is not { } inner) return null;

            circle = inner;
            half = MathF.Max(half, towed.Definition.HalfWidth + radius - circle);
        }

        return half;
    }

    /// <summary>
    /// The circle that the axle of <paramref name="towed"/> rolls on behind <paramref name="ahead"/>, whose own rolls on <paramref name="circle"/> (units);
    /// null where its drawbar doesn't turn that far.
    /// </summary>
    static float? Followed(VehicleDefinition ahead, VehicleDefinition towed, float circle)
    {
        var bar = towed.Drawbar!;
        float behind = Axle(ahead) - ahead.Hitch!.Position.Z;
        // What a wheel rolls straight behind the eye on: the axle the drawbar turns, or that of the body that is one with it.
        float length = bar.Eye.Z - (bar.Steers ? bar.Pivot.Z : Axle(towed)), pulled = Inner(circle, behind, length);
        if (!(pulled > 0) || MathF.Atan(behind / circle) + MathF.Atan(length / pulled) > Within * CouplingShape.Swing(ahead, towed)) return null;
        if (!bar.Steers) return pulled;

        float reach = bar.Pivot.Z - Axle(towed), rear = Inner(pulled, 0, reach);
        return rear > 0 && MathF.Atan(reach / rear) <= Within * towed.MaxSteer ? rear : null;
    }

    /// <summary>
    /// The circle of an axle that is pulled at <paramref name="length"/> ahead of it by a point <paramref name="behind"/> one that rolls on
    /// <paramref name="circle"/> (units; 0: it can't follow).
    /// </summary>
    static float Inner(float circle, float behind, float length) => MathF.Sqrt(MathF.Max(0, circle * circle + behind * behind - length * length));

    /// <summary>
    /// Where along <paramref name="d"/> the middle of the wheels is that roll straight on, about which it turns; all of its wheels' where every one steers.
    /// </summary>
    public static float Axle(VehicleDefinition d)
    {
        float straight = 0, all = 0;
        int rolling = 0, down = 0;
        foreach (var wheel in d.Wheels)
        {
            if (wheel.Folds > 0) continue;

            (all, down) = (all + wheel.Mount.Z, down + 1);
            if (!wheel.Steers) (straight, rolling) = (straight + wheel.Mount.Z, rolling + 1);
        }

        return rolling > 0 ? straight / rolling : down > 0 ? all / down : 0;
    }
}
