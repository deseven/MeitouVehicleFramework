using System.Numerics;
using Meitou.Data.World;
using static VehicleFramework.Vehicles.BodySpace;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's ramps, each on its own: the driver's order lowers or raises one or all of them; each moves at its definition's pace. The
/// vehicle drives only with all of them fully raised (its driver holds it meanwhile); it lowers only while the vehicle stands (a goal it had is dropped), made long enough
/// for both of its free corners to reach the ground, and a hull's not on a sea too rough for it (<see cref="HullSea.TooRough"/>; once down it
/// stays down and the hull calm however the sea rises, what stands on its open deck being in the world), and a hull's with anchors only at
/// anchor or touching the bottom (<see cref="VehicleAnchors.RampRefusal"/>); it rises whoever stands on the deck, strangers and enemies too (user: shutting them in is
/// the player's choice), and whoever stands on the plate then is put down on the ground behind it.
/// </summary>
internal static class VehicleRamps
{
    /// <summary>
    /// How far behind the lowered plate's free edge a character standing on it is put down when it rises (units).
    /// </summary>
    const float DropGap = 8;
    /// <summary>
    /// The plate's stretch at least (ground nearer than that under both corners is dug into) and at most (ground deeper than that under a corner
    /// leaves it short).
    /// </summary>
    const float MinStretch = 0.5f, MaxStretch = 3;
    /// <summary>
    /// The halvings of the search along a corner's slope for the ground.
    /// </summary>
    const int SearchSteps = 16;
    /// <summary>
    /// How far under the water level the plate reaches at most (units; 1 m).
    /// </summary>
    const float WaterReach = 10;
    /// <summary>
    /// How many times faster a broken vehicle's ramp falls than it is lowered.
    /// </summary>
    const float FallSpeed = 4;
    /// <summary>
    /// How far over the water level the walkable height still counts as the water's surface (units).
    /// </summary>
    const float SurfaceSlack = 1;
    /// <summary>
    /// How far under and over the plate's slope a character still stands on it (units).
    /// </summary>
    const float PlateBelow = 6, PlateAbove = 12;

    /// <summary>
    /// Whether the vehicle may drive: every ramp it has is fully raised and not going down.
    /// </summary>
    public static bool Up(Vehicle v)
    {
        foreach (var r in v.Ramps)
            if (r.Lowered > 0 || r.Down) return false;

        return true;
    }

    /// <summary>
    /// Whether <paramref name="train"/> may drive: every ramp of all its vehicles is up.
    /// </summary>
    public static bool Up(Train train)
    {
        foreach (var v in train)
            if (!Up(v)) return false;

        return true;
    }

    /// <summary>
    /// Whether any of <paramref name="ramps"/> is fully down and staying down (the deck is open).
    /// </summary>
    public static bool AnyOpen(IReadOnlyList<RampState> ramps)
    {
        foreach (var r in ramps)
            if (r.Open) return true;

        return false;
    }

    /// <summary>
    /// Whether any ramp of <paramref name="v"/> is going down, down, or on its way up.
    /// </summary>
    public static bool AnyMoved(Vehicle v)
    {
        foreach (var r in v.Ramps)
            if (r.Down || r.Lowered > 0) return true;

        return false;
    }

    /// <summary>
    /// How far the body has sunk for its ramps (units): the largest of what each kneels at its travel.
    /// </summary>
    public static float Kneeled(VehicleDefinition d, RampState[] ramps)
    {
        float kneel = 0;
        for (int i = 0; i < d.Ramps.Count && i < ramps.Length; i++) kneel = MathF.Max(kneel, d.Ramps[i].Kneeled(ramps[i].Lowered));
        return kneel;
    }

    /// <summary>
    /// Ramp <paramref name="index"/>'s plate as a box where it is drawn now: its size (the ramp's width, <see cref="VehicleDeckNav.PlateThickness"/>
    /// under its surface, its fitted length), its centre in the world and its turn; null without that ramp.
    /// </summary>
    public static (Vector3 Size, Vector3 Centre, Quaternion Rotation)? PlateBox(Vehicle v, int index)
    {
        if (index >= v.Definition.Ramps.Count || index >= v.Ramps.Length) return null;

        var ramp = v.Definition.Ramps[index];
        var state = v.Ramps[index];
        var (origin, turn, length) = ramp.Plate(state.Lowered, state.Fit);
        float thickness = VehicleDeckNav.PlateThickness;
        var centre = InWorld(v, origin + Vector3.Transform(new Vector3(0, -thickness / 2, -length / 2), turn));
        return (new Vector3(ramp.Width, thickness, length), centre, v.Rotation * turn);
    }

    /// <summary>
    /// Ramp <paramref name="index"/>'s gate as a box where it stands now (<see cref="RampGate"/>): its size (the ramp's width, its height and
    /// thickness; across and along the vehicle's x and z), its centre in the world and its turn; null without a gate.
    /// </summary>
    public static (Vector3 Size, Vector3 Centre, Quaternion Rotation)? GateBox(Vehicle v, int index)
    {
        if (index >= v.Definition.Ramps.Count || index >= v.Ramps.Length) return null;

        var ramp = v.Definition.Ramps[index];
        if (ramp is not { Gate: { } gate } || ramp.GateAt(v.Ramps[index].Lowered) is not { } at) return null;

        var centre = InWorld(v, at + new Vector3(0, gate.Height / 2, 0));
        bool across = ramp.Side is RampSide.Port or RampSide.Starboard;
        return (across ? new Vector3(gate.Thickness, gate.Height, ramp.Width) : new Vector3(ramp.Width, gate.Height, gate.Thickness), centre, v.Rotation);
    }

    /// <summary>
    /// The driver's order (serial phases) for ramp <paramref name="index"/> (<see cref="RampOrder.All"/>: every one): each starts down or up when
    /// the rules let it; the player is told why when they do not.
    /// </summary>
    public static void Order(World world, Vehicle v, bool lower, int index = 0)
    {
        var ramps = v.Ramps;
        var chosen = new List<int>();
        for (int i = 0; i < ramps.Length && i < v.Definition.Ramps.Count; i++)
            if ((index == RampOrder.All || index == i) && ramps[i].Down != lower) chosen.Add(i);

        if (chosen.Count == 0) return;

        if (lower)
        {
            if (LowerRefusal(world, v) is { } refused)
            {
                world.Post(refused);
                return;
            }

            v.Head.Route.Set(null);
            foreach (int i in chosen) (ramps[i].Down, ramps[i].Fitted) = (true, false);
            return;
        }

        if (v.Broken)
        {
            world.Post(Texts.Tr("The ramp can't be raised until the vehicle is repaired."));
            return;
        }

        foreach (int i in chosen)
        {
            ramps[i].Down = false;
            DropOffPlate(world, v, i);
        }
    }

    /// <summary>
    /// Why <paramref name="v"/>'s ramps can't be lowered now (null: they can): it moves, the sea is too rough, or a hull with anchors is
    /// neither at anchor nor aground. The order and the menu both go by it.
    /// </summary>
    public static string? LowerRefusal(World world, Vehicle v) =>
        VehicleExits.Moving(v) ? Texts.Tr("The ramp can only be lowered when the vehicle stands still.")
        : HullSea.TooRough(v) ? Texts.Tr("The sea is too rough to lower the ramp: find calmer water near the coast.")
        : VehicleAnchors.RampRefusal(world, v, VehicleSystem.Grounded);

    /// <summary>
    /// A broken vehicle's ramps fall: they go down, whatever the vehicle's speed (fitted to the ground as they do); not a hull's on a sea too
    /// rough for them (<see cref="HullSea.TooRough"/>: they stay up, and are lowered by order once the water is calm), nor one's with anchors
    /// that are not let go while it floats (<see cref="VehicleAnchors.RampFalls"/>).
    /// </summary>
    public static void Fall(World world, Vehicle v)
    {
        // Not in the air, nor of one in tow, which rolls on: there they fall once the vehicle is down, or off the hitch (Move).
        if (v.Ramps.Length == 0 || v.Airborne || v.Towed || HullSea.TooRough(v) || !VehicleAnchors.RampFalls(world, v, VehicleSystem.Grounded)) return;

        foreach (var r in v.Ramps)
        {
            if (r.Down) continue;

            (r.Down, r.Fitted) = (true, false);
        }
    }

    /// <summary>
    /// One tick's travel of each plate toward where it is going; a ramp going down is fitted to the ground first.
    /// </summary>
    public static void Move(World world, Vehicle v, float dt)
    {
        if (v.Ramps.Length == 0) return;

        if (v.Broken && (v.Flight is not null || v.Definition.Drawbar is not null)) Fall(world, v);

        for (int i = 0; i < v.Ramps.Length && i < v.Definition.Ramps.Count; i++)
        {
            var ramp = v.Definition.Ramps[i];
            var state = v.Ramps[i];
            // A sliding plate is fitted once it is out and the body has knelt, just before it tilts.
            if (state.Down && !state.Fitted && (!ramp.Slides || state.Lowered >= ramp.TiltStart)) Fit(world, v, ramp, state);

            float step = dt / ramp.Seconds * (v.Broken && state.Down ? FallSpeed : 1);
            state.Lowered = Math.Clamp(state.Lowered + (state.Down ? step : -step), 0, 1);
        }
    }

    /// <summary>
    /// Makes the lowered plate long enough for both free corners to reach the ground: along its slope from each end of the hinge, the run to where
    /// it meets the ground; the longer of the two (within <see cref="MinStretch"/>..<see cref="MaxStretch"/> times the definition's length), so the
    /// corner over the deeper ground lands on it and the other ends a little into it.
    /// </summary>
    static void Fit(World world, Vehicle v, RampDefinition ramp, RampState state)
    {
        if (ramp.Slides)
        {
            FitAngle(world, v, ramp, state);
            return;
        }

        float run = 0;
        foreach (float side in (ReadOnlySpan<float>)[-0.5f, 0.5f])
            run = MathF.Max(run, RunToGround(world, v, ramp, ramp.FromRamp(new Vector3(side * ramp.Width, 0, 0))));

        state.Fit = Math.Clamp(run / ramp.Length, MinStretch, MaxStretch);
        state.Fitted = true;
    }

    /// <summary>
    /// How far down the lowered plate's slope from <paramref name="corner"/> (a hinge end, vehicle space) the ground is met, by halving; the
    /// longest stretch's run when it is not met before.
    /// </summary>
    static float RunToGround(World world, Vehicle v, RampDefinition ramp, Vector3 corner)
    {
        var slope = Vector3.Transform(new Vector3(0, 0, -1), ramp.Plate(1, 1).Turn);
        float low = 0, high = ramp.Length * MaxStretch;
        if (!Under(world, v, corner + slope * high)) return high;

        for (int i = 0; i < SearchSteps; i++)
        {
            float mid = (low + high) / 2;
            if (Under(world, v, corner + slope * mid)) high = mid;
            else low = mid;
        }

        return high;
    }

    /// <summary>
    /// A sliding plate's angle: the least that sets both free corners on the ground (the steeper of the two, so the corner over the deeper ground
    /// lands and the other ends a little in it), by halving between flat and <see cref="RampDefinition.Lowered"/>; that steepest when the ground
    /// lies deeper (the plate hangs short), flat when it lies higher.
    /// </summary>
    static void FitAngle(World world, Vehicle v, RampDefinition ramp, RampState state)
    {
        float angle = 0;
        foreach (float side in (ReadOnlySpan<float>)[-0.5f, 0.5f])
        {
            var corner = ramp.Turned(new Vector3(side * ramp.Width, 0, 0));
            float low = 0, high = ramp.Lowered;
            if (!Under(world, v, ramp.Edge(1, high) + corner))
            {
                angle = high;
                continue;
            }

            for (int i = 0; i < SearchSteps; i++)
            {
                float mid = (low + high) / 2;
                if (Under(world, v, ramp.Edge(1, mid) + corner)) high = mid;
                else low = mid;
            }

            angle = MathF.Max(angle, high);
        }

        state.Fit = angle;
        state.Fitted = true;
    }

    /// <summary>
    /// Whether the point <paramref name="local"/> of the vehicle's space lies at or under the ground, or <see cref="WaterReach"/> under the water
    /// level (a swimmer climbs onto a plate ending there).
    /// </summary>
    static bool Under(World world, Vehicle v, Vector3 local)
    {
        var at = InWorld(v, local);
        var walk = world.Walkability;
        float ground = walk.GroundHeight(at.X, at.Z, at.Y);

        // Over water the walkable ground is the water's surface: the plate goes on to the bed, or that far under the surface.
        if (ground <= WorldWater.Height + SurfaceSlack) ground = MathF.Max(walk.TerrainHeight(at.X, at.Z), WorldWater.Height - WaterReach);
        return at.Y <= ground;
    }

    /// <summary>
    /// Everyone standing on ramp <paramref name="index"/>'s plate is put down on the ground behind its free edge, where they stood across it.
    /// </summary>
    static void DropOffPlate(World world, Vehicle v, int index)
    {
        var ramp = v.Definition.Ramps[index];
        var state = v.Ramps[index];
        var edge = ramp.ToRamp(ramp.Edge(state.Lowered, state.Fit));
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Riding: null }) continue;

            var local = ramp.ToRamp(Local(v, hot.Position));
            if (!OnPlate(ramp, edge, local)) continue;

            var spot = InWorld(v, ramp.FromRamp(new Vector3(local.X, edge.Y, edge.Z - DropGap)));
            hot.Position = new Vector3(spot.X, world.Walkability.GroundHeight(spot.X, spot.Z, spot.Y), spot.Z);
            hot.Velocity = Vector3.Zero;
        }
    }

    /// <summary>
    /// Whether the point <paramref name="local"/> of the ramp's own frame (<see cref="RampDefinition.ToRamp"/>) stands on the plate whose free
    /// edge's middle is <paramref name="edge"/> (the same frame): across within its width, along between the hinge and the free edge, and within a
    /// character's height above its slope.
    /// </summary>
    static bool OnPlate(RampDefinition ramp, Vector3 edge, Vector3 local)
    {
        float along = -local.Z, length = -edge.Z;
        if (MathF.Abs(local.X) > ramp.Width / 2 || along < 0 || along > length || length <= 0) return false;

        float surface = edge.Y * along / length;
        return local.Y > surface - PlateBelow && local.Y < surface + PlateAbove;
    }
}
