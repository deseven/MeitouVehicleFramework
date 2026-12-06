using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's ramp: the driver's order lowers or raises it; it moves at its definition's pace. The vehicle drives only
/// with it fully raised (its driver holds it meanwhile); it lowers only while the vehicle stands (a goal it had is dropped), made long enough
/// for both of its free corners to reach the ground; it rises only while nobody but the player's characters stands on the deck, and whoever
/// stands on the plate then is put down on the ground behind it.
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
    internal const float MinStretch = 0.5f, MaxStretch = 3;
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
    /// Whether the vehicle may drive: it has no ramp, or its ramp is fully raised and not going down.
    /// </summary>
    public static bool Up(Vehicle v) => v.Definition.Ramp is null || v.RampLowered <= 0 && !v.RampDown;

    /// <summary>
    /// Whether <paramref name="v"/>'s deck is open: it has a deck and a ramp, the ramp is fully down and it reaches the ground. Open, the deck is
    /// a building in the navmesh that anyone walks onto; else it is closed, carrying those aboard in its own space.
    /// </summary>
    public static bool DeckOpen(Vehicle v) => v.Definition is { Deck: not null, Ramp: not null } && DeckOpen(v.RampDown, v.RampLowered, v.RampShort);

    /// <summary>
    /// <see cref="DeckOpen(Vehicle)"/> from the ramp's state (a vehicle or its snapshot with a deck and a ramp): fully down, not hanging short. A
    /// plate short of the ground leaves the deck an island nobody reaches, which the navmesh drops, those on it with it.
    /// </summary>
    public static bool DeckOpen(bool down, float lowered, bool hangsShort) => down && lowered >= 1 && !hangsShort;

    /// <summary>
    /// The ramp's plate as a box where it is drawn now: its size (the ramp's width, <see cref="VehicleDeckNav.PlateThickness"/> under its surface,
    /// its fitted length), its centre in the world and its turn; null without a ramp.
    /// </summary>
    public static (Vector3 Size, Vector3 Centre, Quaternion Rotation)? PlateBox(Vehicle v)
    {
        if (v.Definition.Ramp is not { } ramp) return null;

        var (origin, turn, length) = ramp.Plate(v.RampLowered, v.RampFit);
        float thickness = VehicleDeckNav.PlateThickness;
        var centre = v.Position + Vector3.Transform(origin + Vector3.Transform(new Vector3(0, -thickness / 2, -length / 2), turn), v.Rotation);
        return (new Vector3(ramp.Width, thickness, length), centre, v.Rotation * turn);
    }

    /// <summary>
    /// The ramp's gate as a box where it stands now (<see cref="RampGate"/>): its size (the ramp's width, its height and thickness), its centre in
    /// the world and its turn; null without a gate.
    /// </summary>
    public static (Vector3 Size, Vector3 Centre, Quaternion Rotation)? GateBox(Vehicle v)
    {
        if (v.Definition.Ramp is not { Gate: { } gate } ramp || ramp.GateAt(v.RampLowered) is not { } at) return null;

        var centre = v.Position + Vector3.Transform(at + new Vector3(0, gate.Height / 2, 0), v.Rotation);
        return (new Vector3(ramp.Width, gate.Height, gate.Thickness), centre, v.Rotation);
    }

    /// <summary>
    /// The driver's order (serial phases): the ramp starts down or up when the rules let it; the player is told why when they do not.
    /// </summary>
    public static void Order(World world, Vehicle v, bool lower)
    {
        if (v.Definition.Ramp is null || lower == v.RampDown) return;

        if (lower)
        {
            if (VehicleExits.Moving(v))
            {
                world.Post(Texts.Tr("The ramp can only be lowered when the vehicle stands still."));
                return;
            }

            v.Route.Set(null);
            v.RampDown = true;
            v.RampFitted = false;
            return;
        }

        if (v.Broken)
        {
            world.Post(Texts.Tr("The ramp can't be raised until the vehicle is repaired."));
            return;
        }

        if (StrangerAboard(world, v))
        {
            world.Post(Texts.Tr("The ramp can't be raised while strangers are on board."));
            return;
        }

        v.RampDown = false;
        DropOffPlate(world, v);
    }

    /// <summary>
    /// A broken vehicle's ramp falls: it goes down, whatever the vehicle's speed (fitted to the ground as it does).
    /// </summary>
    public static void Fall(Vehicle v)
    {
        // Not in the air: there it falls once the vehicle is down (Move).
        if (v.Definition.Ramp is null || v.RampDown || v.Airborne) return;

        v.RampDown = true;
        v.RampFitted = false;
    }

    /// <summary>
    /// One tick's travel of the plate toward where it is going; a ramp going down is fitted to the ground first.
    /// </summary>
    public static void Move(World world, Vehicle v, float dt)
    {
        if (v.Definition.Ramp is not { } ramp) return;

        if (v.Broken && v.Flight is { Airborne: false }) Fall(v);

        // A sliding plate is fitted once it is out and the body has knelt, just before it tilts. The driver hears of a short one as it comes down,
        // not when a ramp already down is fitted again (after a load).
        if (v.RampDown && !v.RampFitted && (!ramp.Slides || v.RampLowered >= ramp.TiltStart))
        {
            Fit(world, v, ramp);
            if (v.RampShort && v.RampLowered < 1) FlightPilot.Tell(world, v, Texts.Tr("The ramp doesn't reach the ground here, so nobody can walk aboard."));
        }

        float step = dt / ramp.Seconds * (v.Broken && v.RampDown ? FallSpeed : 1);
        v.RampLowered = Math.Clamp(v.RampLowered + (v.RampDown ? step : -step), 0, 1);
    }

    /// <summary>
    /// Makes the lowered plate long enough for both free corners to reach the ground: along its slope from each end of the hinge, the run to where
    /// it meets the ground; the longer of the two (within <see cref="MinStretch"/>..<see cref="MaxStretch"/> times the definition's length), so the
    /// corner over the deeper ground lands on it and the other ends a little into it. A corner that meets no ground within the longest stretch
    /// leaves the ramp short (<see cref="Vehicle.RampShort"/>).
    /// </summary>
    static void Fit(World world, Vehicle v, RampDefinition ramp)
    {
        if (ramp.Slides)
        {
            FitAngle(world, v, ramp);
            return;
        }

        float run = 0;
        bool met = true;
        foreach (float side in (ReadOnlySpan<float>)[-0.5f, 0.5f])
        {
            var (along, reached) = RunToGround(world, v, ramp, ramp.Hinge with { X = ramp.Hinge.X + side * ramp.Width });
            run = MathF.Max(run, along);
            met &= reached;
        }

        v.RampFit = Math.Clamp(run / ramp.Length, MinStretch, MaxStretch);
        v.RampShort = !met;
        v.RampFitted = true;
    }

    /// <summary>
    /// How far down the lowered plate's slope from <paramref name="corner"/> (a hinge end, vehicle space) the ground is met, by halving, and
    /// whether it is; the longest stretch's run when it is not met before.
    /// </summary>
    static (float Run, bool Met) RunToGround(World world, Vehicle v, RampDefinition ramp, Vector3 corner)
    {
        var slope = Vector3.Transform(new Vector3(0, 0, -1), ramp.Plate(1, 1).Turn);
        float low = 0, high = ramp.Length * MaxStretch;
        if (!Under(world, v, corner + slope * high)) return (high, false);

        for (int i = 0; i < SearchSteps; i++)
        {
            float mid = (low + high) / 2;
            if (Under(world, v, corner + slope * mid)) high = mid;
            else low = mid;
        }

        return (high, true);
    }

    /// <summary>
    /// A sliding plate's angle: the least that sets both free corners on the ground (the steeper of the two, so the corner over the deeper ground
    /// lands and the other ends a little in it), by halving between flat and <see cref="RampDefinition.Lowered"/>; that steepest when the ground
    /// lies deeper (the plate hangs short, <see cref="Vehicle.RampShort"/>), flat when it lies higher.
    /// </summary>
    static void FitAngle(World world, Vehicle v, RampDefinition ramp)
    {
        float angle = 0;
        bool met = true;
        foreach (float side in (ReadOnlySpan<float>)[-0.5f, 0.5f])
        {
            var corner = new Vector3(side * ramp.Width, 0, 0);
            float low = 0, high = ramp.Lowered;
            if (!Under(world, v, ramp.Edge(1, high) + corner))
            {
                angle = high;
                met = false;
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

        v.RampFit = angle;
        v.RampShort = !met;
        v.RampFitted = true;
    }

    /// <summary>
    /// Whether the point <paramref name="local"/> of the vehicle's space lies at or under the ground, or <see cref="WaterReach"/> under the water
    /// level (a swimmer climbs onto a plate ending there).
    /// </summary>
    static bool Under(World world, Vehicle v, Vector3 local)
    {
        var at = v.Position + Vector3.Transform(local, v.Rotation);
        var walk = world.Walkability;
        float ground = walk.GroundHeight(at.X, at.Z, at.Y);

        // Over water the walkable ground is the water's surface: the plate goes on to the bed, or that far under the surface.
        if (ground <= WorldWater.Height + SurfaceSlack) ground = MathF.Max(walk.TerrainHeight(at.X, at.Z), WorldWater.Height - WaterReach);
        return at.Y <= ground;
    }

    /// <summary>
    /// Whether a character not of the player's stands on the deck, on any of its levels (riders in seats aside).
    /// </summary>
    static bool StrangerAboard(World world, Vehicle v)
    {
        if (v.Definition.Deck is not { } deck) return false;

        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { IsPlayer: false, Riding: null }) continue;
            if (deck.LevelAt(Local(v, table.Next[s].Position)) is not null) return true;
        }

        return false;
    }

    /// <summary>
    /// Everyone standing on the plate is put down on the ground behind its free edge, where they stood across it.
    /// </summary>
    static void DropOffPlate(World world, Vehicle v)
    {
        var ramp = v.Definition.Ramp!;
        var edge = ramp.Edge(v.RampLowered, v.RampFit);
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Riding: null }) continue;

            var local = Local(v, hot.Position);
            if (!OnPlate(ramp, edge, local)) continue;

            var spot = v.Position + Vector3.Transform(new Vector3(local.X, edge.Y, edge.Z + ramp.Out * DropGap), v.Rotation);
            hot.Position = new Vector3(spot.X, world.Walkability.GroundHeight(spot.X, spot.Z, spot.Y), spot.Z);
            hot.Velocity = Vector3.Zero;
        }
    }

    /// <summary>
    /// Whether the point <paramref name="local"/> of the vehicle's space stands on the plate whose free edge's middle is <paramref name="edge"/>:
    /// across within its width, along between the hinge and the free edge, and within a character's height above its slope.
    /// </summary>
    static bool OnPlate(RampDefinition ramp, Vector3 edge, Vector3 local)
    {
        float along = (local.Z - ramp.Hinge.Z) * ramp.Out, length = (edge.Z - ramp.Hinge.Z) * ramp.Out;
        if (MathF.Abs(local.X - ramp.Hinge.X) > ramp.Width / 2 || along < 0 || along > length || length <= 0) return false;

        float surface = ramp.Hinge.Y + (edge.Y - ramp.Hinge.Y) * along / length;
        return local.Y > surface - PlateBelow && local.Y < surface + PlateAbove;
    }

    static Vector3 Local(Vehicle v, Vector3 at) => Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));
}
