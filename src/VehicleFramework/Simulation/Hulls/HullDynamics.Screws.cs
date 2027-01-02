using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's screws: what the driver asks of them, how they come to it, and their push (<see cref="Drive"/>).
/// </summary>
internal static partial class HullDynamics
{
    /// <summary>
    /// A screw's response by the hull's design mass: the root of its tonnes in seconds, from <see cref="LeastResponse"/> to
    /// <see cref="MostResponse"/>; paddles answer in <see cref="PaddleResponse"/>.
    /// </summary>
    const float LeastResponse = 1, MostResponse = 15, PaddleResponse = 0.5f;
    /// <summary>
    /// The speed (units per second) above which the hull's way is its motion's direction, not its throttle's.
    /// </summary>
    const float MovingSpeed = 1;
    /// <summary>
    /// How deep the stern's bottom must be in the water for its screw to push fully, as a share of the draft, and the least (units).
    /// </summary>
    const float ScrewShare = 0.5f, MinScrew = 0.5f;
    /// <summary>
    /// How far off the middle line two screws must be (a share of the beam) to turn the hull one ahead and one astern.
    /// </summary>
    const float ApartShare = 0.1f;

    /// <summary>
    /// What a driver's <paramref name="input"/> asks of the screws of hull <paramref name="v"/> going <paramref name="along"/>: its throttle,
    /// else its brake as the screws turned against its way. A hull that is <paramref name="moored"/> (nothing drives it,
    /// <see cref="Idle"/>, or it lies at anchor) idles its screws: nobody commands them (braked by them against every
    /// surge of the waves, a parked hull's engine worked to and fro with them).
    /// </summary>
    internal static float Asked(Vehicle v, VehicleDefinition d, DriveInput input, float along, bool moored)
    {
        if (input.Throttle != 0) return Math.Clamp(input.Throttle, -1, 1);

        return input.Brake > 0 && !moored && MathF.Abs(along) > MovingSpeed ? -MathF.Sign(along) * MathF.Min(1, input.Brake) : 0;
    }

    /// <summary>
    /// Moves screw <paramref name="i"/> of hull <paramref name="v"/> (0: its main one, <see cref="Vehicle.ScrewShare"/>; the others
    /// <see cref="Vehicle.MoreScrewShares"/>) for one step toward <paramref name="asked"/> at its response's rate (<see cref="ResponseOf"/>):
    /// to go the other way it first comes back to idle, where its gear is shifted. With the engine stopped it runs down to idle. Its share
    /// now, signed: ahead or astern.
    /// </summary>
    internal static float Follow(Vehicle v, VehicleDefinition d, int i, float asked, float dt)
    {
        if (!(v.EngineRuns || d.Power.Source == PowerSource.Manual)) asked = 0;
        float now = i == 0 ? v.ScrewShare : v.MoreScrewShares[i - 1], step = dt / ResponseOf(d);
        float toward = now * asked < 0 ? 0 : asked;
        now = now < toward ? MathF.Min(toward, now + step) : MathF.Max(toward, now - step);
        if (i == 0) v.ScrewShare = now;
        else v.MoreScrewShares[i - 1] = now;
        return now;
    }

    /// <summary>
    /// How long <paramref name="d"/>'s screw takes from idle to full (seconds): its <see cref="WaterHull.Response"/>, else by its size, the root
    /// of its design mass in tonnes (a skiff's second, a 600 t ship's fifteen); paddles answer at once.
    /// </summary>
    public static float ResponseOf(VehicleDefinition d)
    {
        if (d.Hull?.Response is { } response) return response;
        if (d.Power.Source == PowerSource.Manual) return PaddleResponse;

        return Math.Clamp(MathF.Sqrt(d.DesignMass / 1000), LeastResponse, MostResponse);
    }

    /// <summary>
    /// The push of screw <paramref name="i"/> of <paramref name="d"/> at <paramref name="share"/> of it (<see cref="HullScrew"/>; astern
    /// <see cref="WaterHull.Astern"/> of it), whichever way the hull goes <paramref name="along"/> (against its way, its push from rest), a force
    /// in the world's units along the hull. Nothing holds it to the top speed: the water does. Paddlers keep the pace given them (a paddled hull's
    /// <see cref="VehicleDefinition.TopSpeed"/>, and <see cref="TopSpeeds.Astern"/> astern).
    /// </summary>
    internal static float Drive(VehicleDefinition d, WaterHull hull, int i, float share, float along, float watts)
    {
        if (share == 0) return 0;
        float scale = share * (share < 0 ? hull.Astern : 1);
        if (along * share < 0) return scale * HullScrew.Thrust(d, i, watts, 0);
        if (d.Power.Source == PowerSource.Manual && MathF.Abs(along) > (share < 0 ? TopSpeeds.Astern(d) : d.TopSpeed)) return 0;

        return scale * HullScrew.Thrust(d, i, watts, MathF.Abs(along));
    }

    /// <summary>
    /// Whether any of hull <paramref name="v"/>'s screws still turns: held so, one stopped hard by its anchor's chain kept its screws turning.
    /// </summary>
    internal static bool Turning(Vehicle v)
    {
        if (v.ScrewShare != 0) return true;

        foreach (float share in v.MoreScrewShares)
            if (share != 0) return true;

        return false;
    }

    /// <summary>
    /// The screws' share of their full push now, signed by the way they push the hull on the whole (1: full ahead, -1: full astern;
    /// <see cref="Vehicle.ScrewShare"/>, following its driver at its response's rate): their mean. What its sound goes by.
    /// </summary>
    public static float Screw(Vehicle v)
    {
        float sum = v.ScrewShare;
        foreach (var share in v.MoreScrewShares) sum += share;
        return sum / (1 + v.MoreScrewShares.Length);
    }

    /// <summary>
    /// How hard the screws work now, ahead or astern (0 to 1): their shares' mean size. What its engine burns by.
    /// </summary>
    public static float Work(Vehicle v)
    {
        float sum = MathF.Abs(v.ScrewShare);
        foreach (var share in v.MoreScrewShares) sum += MathF.Abs(share);
        return sum / (1 + v.MoreScrewShares.Length);
    }

    /// <summary>
    /// Whether <paramref name="d"/> has screws off its middle line on both sides (<see cref="ApartShare"/> of its beam): its helmsman turns it
    /// with one ahead and one astern.
    /// </summary>
    internal static bool ScrewsApart(VehicleDefinition d)
    {
        bool left = false, right = false;
        float apart = ApartShare * d.Size.X;
        for (int i = 0; i < HullScrew.Count(d); i++)
        {
            float x = HullScrew.Of(d, i).Position.X - d.CentreOfMass.X;
            (left, right) = (left || x < -apart, right || x > apart);
        }

        return left && right && d.Power.Source != PowerSource.Manual;
    }

    /// <summary>
    /// How deep the screw of <paramref name="d"/> lies in the water (units; below 0 out of it).
    /// </summary>
    static float ScrewDepth(VehicleDefinition d, RigidPose pose, Vector3 origin, HullSea.Water water)
    {
        var point = origin + Vector3.Transform(HullScrew.Position(d), pose.Orientation);
        return water.At(point.X, point.Z).Height - point.Y;
    }

    /// <summary>
    /// How much of a screw under a stern <paramref name="depth"/> units deep in the water pushes, for a hull of <paramref name="draft"/>: all of it
    /// from <see cref="ScrewShare"/> of the draft down, none out of the water, in a straight line between.
    /// </summary>
    internal static float Immersed(float depth, float draft) => Math.Clamp(depth / MathF.Max(MinScrew, ScrewShare * draft), 0, 1);
}
