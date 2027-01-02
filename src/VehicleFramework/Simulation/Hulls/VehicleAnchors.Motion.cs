using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// An anchor's way from tick to tick (<see cref="Step"/>): out of its place, down to the bed, dragged over it and back up, and the chain it holds the hull by
/// (<see cref="TetherOf"/>).
/// </summary>
internal static partial class VehicleAnchors
{
    /// <summary>
    /// The leash's give past its reach, as a share of the reach (<see cref="Tether.Give"/>), the period a hull swings in on its stretched
    /// chain (seconds, <see cref="Tether.Period"/>) and how much the chain dragged over the bed damps the hawse's motion (<see cref="Tether.Drag"/>):
    /// with none a hull at anchor was swept round its circle by the waves' push.
    /// </summary>
    const float GiveShare = 0.25f, LeashPeriod = 6, ChainDrag = 0.2f;
    /// <summary>
    /// The least share of its <see cref="AnchorGear.HaulSpeed"/> a line comes in at while the hull lags behind it (the anchor dragged then):
    /// what bounds the time weighing takes whatever holds the hull off.
    /// </summary>
    const float HeaveShare = 0.25f;
    /// <summary>
    /// How near its stowed place a hauled anchor counts as home (units).
    /// </summary>
    const float Home = 0.5f;
    /// <summary>
    /// What its anchors hold a hull with before they drag, all together (<see cref="Bound"/>): this times its mass's cube root, by its weight
    /// (an anchor is sized by its hull's displacement to the two thirds, as the classification rules' equipment number has it), at most
    /// <see cref="MostHold"/> g. Set for a game, as the line's stiffness is: a real grapnel drags long before it stops a boat this hard.
    /// </summary>
    const float HoldScale = 60, MostHold = 20;
    /// <summary>
    /// The speed whose way the chain's sag takes up softly before it comes bar taut (<see cref="Tether.Taut"/>, units a second): a hull let go
    /// at a crawl lies back on its chain as gently as ever, a faster one is snatched.
    /// </summary>
    const float CalmSpeed = 25;
    /// <summary>
    /// A bar-taut line's period (<see cref="Tether.TautPeriod"/>) is this times its hull's mass's cube root (seconds): a line's stretch grows
    /// with its length and its section with its hull's displacement to the two thirds, so its stiffness for the hull's mass falls with the
    /// hull's size (a 500 kg boat's rope snatches it in a tenth of a second, a 6,000 t barge's chain gives over seconds).
    /// </summary>
    const float TautScale = 0.05f;
    /// <summary>
    /// The steepest a chain pulls its hawse down (the tangent of its angle: three times as hard down as across); the hull's speed at which a falling anchor
    /// trails behind its hawse as far as it hangs under it (units a second).
    /// </summary>
    const float MostSlope = 3, TrailSpeed = 30;

    /// <summary>
    /// One tick of <paramref name="v"/>'s anchors: waits run down, let-go anchors run out of their places and fall to the bed and dig in, hauled
    /// ones come up to their hawses and go back into their places.
    /// </summary>
    public static void Step(World world, Vehicle v, float dt)
    {
        Fit(v);

        if (Gear(v.Definition) is not { } gear) return;

        for (int i = 0; i < v.Anchors.Length; i++)
        {
            var a = v.Anchors[i];
            var place = gear.Places[i];
            switch (a.Phase)
            {
                case AnchorPhase.Waiting:
                    a.Wait -= dt;
                    if (a.Wait <= 0) (a.Phase, a.Wait, a.Out, a.Sink, a.Yaw) = (AnchorPhase.Falling, 0, 0, 0, v.Yaw);
                    break;
                case AnchorPhase.Falling when a.Out < 1:
                    a.Out = MathF.Min(1, a.Out + Run(gear, place, dt));
                    if (a.Out >= 1) a.Position = World(v, place.Hawse);
                    break;
                case AnchorPhase.Falling:
                    a.Sink = MathF.Min(a.Sink + VehiclePhysics.Gravity * dt, gear.SinkSpeed);
                    a.Position.Y -= a.Sink * dt;
                    Trail(v, gear, place, a);
                    float bed = world.Walkability.TerrainHeight(a.Position.X, a.Position.Z);
                    float paid = Vector3.Distance(World(v, place.Hawse), a.Position);
                    // Its chain runs out before it reaches the bed: it does not hold.
                    if (paid >= gear.ChainLength && a.Position.Y > bed)
                    {
                        (a.Phase, a.Sink, a.Chain) = (AnchorPhase.Hauling, 0, gear.ChainLength);
                        world.Post(TooDeep());
                        break;
                    }

                    if (a.Position.Y - gear.Size > bed - gear.Size / 2) break;

                    if (Vector3.Distance(World(v, place.Hawse), a.Position with { Y = bed }) > gear.ChainLength)
                    {
                        (a.Phase, a.Sink, a.Chain) = (AnchorPhase.Hauling, 0, MathF.Min(paid, gear.ChainLength));
                        world.Post(TooDeep());
                    }
                    else
                    {
                        Bite(v);
                        Land(v, gear, place, a, bed);
                    }

                    break;

                case AnchorPhase.Down or AnchorPhase.Heaving:
                    var at = World(v, place.Hawse);
                    if (a.Phase == AnchorPhase.Heaving)
                    {
                        // Its line comes in as fast as the hull is drawn after it (no tauter than the leash's give), never slower than
                        // a share of its speed, dragging the anchor if the hull will not come; it breaks out once the line is nearly up and down.
                        // A hull under way is not drawn to it: the line comes in at its full speed, the anchor dragged after the hull.
                        float taut = HullDynamics.Idle(v) ? Vector3.Distance(at, a.Position) - GiveShare * LeashOf(v.Definition, gear) : 0;
                        a.Chain = MathF.Min(a.Chain - HeaveShare * gear.HaulSpeed * dt, MathF.Max(a.Chain - gear.HaulSpeed * dt, taut));
                        Within(world, a, at, a.Chain);
                        float deep = MathF.Max(0, at.Y - a.Position.Y);
                        if (a.Chain * a.Chain <= deep * deep + gear.Size * gear.Size / 4)
                        {
                            (a.Phase, a.Sink, a.Yaw) = (AnchorPhase.Hauling, 0, v.Yaw);
                            break;
                        }
                    }

                    // Pulled past its bound it drags over the bed toward the hawse, so the chain stretches no further.
                    if (TetherOf(v, i) is { } line && line.Stretch(at) - line.Yield(v.Mass) is > 0 and var past) Drag(world, a, at, past);
                    break;
                case AnchorPhase.Hauling when a.Out < 1:
                    a.Out -= Run(gear, place, dt);
                    if (a.Out <= 0) (a.Phase, a.Out, a.Sink, a.Chain) = (AnchorPhase.Stowed, 0, 0, 0);
                    break;
                case AnchorPhase.Hauling:
                    a.Chain -= gear.HaulSpeed * dt;
                    if (a.Chain <= Home)
                    {
                        (a.Position, a.Out, a.Chain) = (World(v, place.Hawse), MathF.BitDecrement(1), 0);
                        break;
                    }

                    Hang(world, v, gear, place, a);
                    break;
            }
        }
    }

    /// <summary>
    /// Anchor <paramref name="a"/> on the bed dragged <paramref name="past"/> (units) across it toward the hawse at <paramref name="at"/>, no
    /// further than under it.
    /// </summary>
    static void Drag(World world, AnchorState a, Vector3 at, float past)
    {
        var toward = new Vector2(at.X - a.Position.X, at.Z - a.Position.Z);
        float far = toward.Length();
        if (far > 1e-3f) (a.Position.X, a.Position.Z) = (a.Position.X + toward.X / far * MathF.Min(past, far), a.Position.Z + toward.Y / far * MathF.Min(past, far));
        a.Position.Y = world.Walkability.TerrainHeight(a.Position.X, a.Position.Z);
    }

    /// <summary>
    /// Anchor <paramref name="a"/> on the bed kept within <paramref name="line"/> (units) of the hawse at <paramref name="at"/>: a hull
    /// pulled off further drags it after it.
    /// </summary>
    static void Within(World world, AnchorState a, Vector3 at, float line)
    {
        float depth = MathF.Max(0, at.Y - a.Position.Y), reach = MathF.Sqrt(MathF.Max(0, line * line - depth * depth));
        float across = new Vector2(at.X - a.Position.X, at.Z - a.Position.Z).Length();
        if (across > reach) Drag(world, a, at, across - reach);
    }

    /// <summary>
    /// Anchor <paramref name="a"/> hauled up hangs under the hawse on the line still out (<see cref="AnchorState.Chain"/>), trailing behind it
    /// as a falling one does (never further than half the line) and lying on the bed where that is higher: never further from the hawse than
    /// the line, wherever the hull goes meanwhile.
    /// </summary>
    static void Hang(World world, Vehicle v, AnchorGear gear, AnchorPlace place, AnchorState a)
    {
        var hawse = World(v, place.Hawse);
        var way = new Vector2(v.Velocity.X, v.Velocity.Z);
        float speed = way.Length(), line = a.Chain;
        float behind = speed > 1e-3f ? MathF.Min(MathF.Min(line * speed / TrailSpeed, LeashOf(v.Definition, gear) / 2), line / 2) : 0;
        var back = speed > 1e-3f ? -way / speed * behind : Vector2.Zero;
        (a.Position.X, a.Position.Z) = (hawse.X + back.X, hawse.Z + back.Y);
        a.Position.Y = MathF.Max(hawse.Y - MathF.Sqrt(line * line - behind * behind), world.Walkability.TerrainHeight(a.Position.X, a.Position.Z));
    }

    /// <summary>
    /// The chain out to an anchor of <paramref name="v"/> lying on a bed at <paramref name="bed"/> (units): down to it and on to the leash's
    /// reach.
    /// </summary>
    static float Paid(Vehicle v, AnchorGear gear, AnchorPlace place, float bed)
    {
        float depth = MathF.Max(0, World(v, place.Hawse).Y - bed), leash = LeashOf(v.Definition, gear);
        return MathF.Sqrt(depth * depth + leash * leash);
    }

    /// <summary>
    /// How much of the way out of its place (or back in) an anchor goes in <paramref name="dt"/> seconds: all of it with no way to go.
    /// </summary>
    static float Run(AnchorGear gear, AnchorPlace place, float dt)
    {
        float pipe = Vector3.Distance(place.Shackle, place.Hawse);
        return pipe < Home ? 1 : gear.HaulSpeed * dt / pipe;
    }

    /// <summary>
    /// Anchor <paramref name="a"/> comes to lie on the bed at <paramref name="bed"/> (units) under where it is: its shackle on the bed, its
    /// shank pointing away from the hull (out from its middle through the hawse) and down, its crown half its size into the bed; its chain paid
    /// out from the hawse down to it and on to the leash's reach.
    /// </summary>
    static void Land(Vehicle v, AnchorGear gear, AnchorPlace place, AnchorState a, float bed)
    {
        var hawse = World(v, place.Hawse);
        var away = new Vector2(hawse.X - v.Position.X, hawse.Z - v.Position.Z);
        a.Yaw = away.LengthSquared() > 1e-6f ? MathF.Atan2(away.X, away.Y) : v.Yaw;
        (a.Phase, a.Sink, a.Position.Y, a.Chain) = (AnchorPhase.Down, 0, bed, Paid(v, gear, place, bed));
    }

    /// <summary>
    /// Falling anchor <paramref name="a"/> goes along under the hawse on its chain, behind it by as far as it hangs under the hull's bottom
    /// times the hull's speed over <see cref="TrailSpeed"/>, never more than half the leash: it comes down near the hull wherever it was let
    /// go. Down to the bottom it hangs straight under the hawse: trailing from the hawse's height, it went back into the hull.
    /// </summary>
    static void Trail(Vehicle v, AnchorGear gear, AnchorPlace place, AnchorState a)
    {
        var hawse = World(v, place.Hawse);
        var way = new Vector2(v.Velocity.X, v.Velocity.Z);
        float speed = way.Length();
        float bottom = World(v, place.Hawse with { Y = -v.Definition.Size.Y / 2 }).Y;
        float behind = speed > 1e-3f ? MathF.Min(MathF.Max(0, bottom - a.Position.Y) * speed / TrailSpeed, LeashOf(v.Definition, gear) / 2) : 0;
        var back = speed > 1e-3f ? -way / speed * behind : Vector2.Zero;
        (a.Position.X, a.Position.Z) = (hawse.X + back.X, hawse.Z + back.Y);
    }

    /// <summary>
    /// The most one of <paramref name="v"/>'s chains pulls before its anchor drags (g of its mass): its share of what they hold together
    /// (<see cref="HoldScale"/>).
    /// </summary>
    static float Bound(Vehicle v, AnchorGear gear) =>
        MathF.Min(MostHold, HoldScale / MathF.Cbrt(MathF.Max(v.Mass, 1))) / gear.Places.Count;

    /// <summary>
    /// The stretch past its reach at which a chain comes bar taut (units): its sag, over which the soft line (<paramref name="give"/>,
    /// <see cref="LeashPeriod"/>, damped at the tether's default) takes up the way of a hull at <see cref="CalmSpeed"/>.
    /// </summary>
    static float Taut(float give) => give / 2 + CalmSpeed / (4 * new Tether(default, default, 0).Damping * 2 * MathF.PI / LeashPeriod);

    /// <summary>
    /// The chain of anchor <paramref name="i"/> of <paramref name="v"/> as a leash (null: it is not down, or it is weighed and the hull under way).
    /// </summary>
    public static Tether? TetherOf(Vehicle v, int i)
    {
        if (Gear(v.Definition) is not { } gear || i >= v.Anchors.Length || v.Anchors[i] is not { } a || !OnBed(a.Phase)) return null;
        if (a.Phase == AnchorPhase.Heaving && !HullDynamics.Idle(v)) return null;

        float leash = LeashOf(v.Definition, gear);
        var hawse = World(v, gear.Places[i].Hawse);
        // Hauled in, its reach shrinks with the line: a hull nothing drives is drawn over its anchor.
        float depth = MathF.Max(0, hawse.Y - a.Position.Y);
        float reach = a.Phase == AnchorPhase.Heaving ? MathF.Min(leash, MathF.Sqrt(MathF.Max(0, a.Chain * a.Chain - depth * depth))) : leash;
        float across = new Vector2(hawse.X - a.Position.X, hawse.Z - a.Position.Z).Length();
        float bound = Bound(v, gear);
        float slope = MathF.Min(MostSlope, MathF.Max(0, hawse.Y - a.Position.Y) / MathF.Max(across, leash));
        return new Tether(gear.Places[i].Hawse, a.Position, reach)
        {
            Give = GiveShare * leash, Period = LeashPeriod, Drag = ChainDrag, Level = true, Slope = slope, MostPull = bound, Taut = Taut(GiveShare * leash),
            TautPeriod = TautScale * MathF.Cbrt(MathF.Max(v.Mass, 1)),
        };
    }
}
