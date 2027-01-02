using System.Numerics;
using Meitou.Game.Rendering.Terrain;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Where a wheel, a track unit or one half of a long belt's sole meets the ground, and the furrow it leaves (<see cref="TyreTracks"/>).
/// </summary>
/// <param name="Wheel">The vehicle's wheel it is, or that carries the belt.</param>
/// <param name="Rear">The rear half of a long belt.</param>
/// <param name="At">The contact's middle (world).</param>
/// <param name="Along">The forward direction of the body, or of its axle that a drawbar turns, seen from above (shorter on a slope, as the sole then is).</param>
/// <param name="Run">How long a stretch of belt lies there (units); 0: a wheel or a track unit.</param>
/// <param name="Width">The tread's or the belt's width (units).</param>
/// <param name="Stands">Whether it stands on something; what that takes of it is the engine's to say.</param>
readonly record struct TreadContact(int Wheel, bool Rear, Vector3 At, Vector2 Along, float Run, float Width, bool Stands)
{
    /// <summary>
    /// How much a furrow reaches past its ends (units), so the next joins it.
    /// </summary>
    const float Overlap = 0.5f;

    /// <summary>
    /// Every contact of a vehicle's wheels and belts, those that hang now too (<see cref="Stands"/>). A wheel that is not drawn has
    /// none: it stands for what else carries the body there (those who pull it). Nor has one under a long belt: the belt lies between them and
    /// the ground, and a furrow of each wheel's would only press the same strip again.
    /// </summary>
    internal static void Of(VehicleSnapshot v, List<TreadContact> into)
    {
        var wheels = v.Definition.Wheels;
        for (int w = 0; w < v.Wheels.Length; w++)
        {
            var wheel = wheels[w];
            var forward = Vector3.Transform(Vector3.UnitZ, v.Rotation * VehiclePieces.AxleTurn(v.Definition, wheel, v.Wheels[w].Steer));
            var along = new Vector2(forward.X, forward.Z);
            if (wheel.Track is { Long: true } track) Belt(v, w, track, along, into);
            else if ((wheel.Mesh is not null || wheel.Track is not null) && !UnderBelt(v.Definition, w))
                into.Add(new TreadContact(w, false, v.World(Foot(v, w)), along, 0, wheel.TreadWidth, v.Wheels[w].Grounded));
        }
    }

    /// <summary>
    /// A long belt's sole from the first to the last wheel it rides, in two halves: turning on the spot its middle only runs along itself while
    /// its ends sweep the ground, each its own way. A half stands while any wheel in it does.
    /// </summary>
    static void Belt(VehicleSnapshot v, int w, TrackDefinition track, Vector2 along, List<TreadContact> into)
    {
        float front = float.MinValue, rear = float.MaxValue;
        foreach (var round in track.Wheels)
        {
            if (Place(v, round) is not { } z) continue;

            (front, rear) = (MathF.Max(front, z), MathF.Min(rear, z));
        }

        if (front < rear) return;

        float middle = (front + rear) / 2;
        into.Add(Half(v, w, track, along, middle, front));
        if (front > rear) into.Add(Half(v, w, track, along, middle, rear));
    }

    /// <summary>
    /// The half of a belt's sole from its <paramref name="middle"/> to its <paramref name="end"/> (body z), under the belt's own line, not its wheels'.
    /// </summary>
    static TreadContact Half(VehicleSnapshot v, int w, TrackDefinition track, Vector2 along, float middle, float end)
    {
        float height = 0;
        bool stands = false;
        int count = 0;
        foreach (var round in track.Wheels)
        {
            if (Place(v, round) is not { } z || (end < middle ? z > middle : z < middle)) continue;

            height += Foot(v, round.Rides!.Value).Y;
            stands |= v.Wheels[round.Rides.Value].Grounded;
            count++;
        }

        var carrier = v.Definition.Wheels[w];
        var mount = new Vector3(carrier.Mount.X, height / count, (middle + end) / 2);
        return new TreadContact(w, end < middle, v.World(v.Definition.MountOf(carrier with { Mount = mount }, v.Wheels[w].Steer)), along, MathF.Abs(end - middle), carrier.TreadWidth, stands);
    }

    /// <summary>
    /// Where along the body (z) a belt's wheel stands on the ground; null for one fixed in the unit.
    /// </summary>
    static float? Place(VehicleSnapshot v, TrackWheel round) =>
        round.Rides is { } k && k < v.Wheels.Length ? v.Definition.Wheels[k].Mount.Z + round.Centre.X : null;

    static bool UnderBelt(VehicleDefinition definition, int w) =>
        definition.Wheels.Any(o => o.Track is { } track && track.Wheels.Any(r => r.Rides == w));

    /// <summary>
    /// The lowest point of a wheel (body space).
    /// </summary>
    static Vector3 Foot(VehicleSnapshot v, int w) =>
        v.Definition.MountOf(v.Definition.Wheels[w], v.Wheels[w].Steer) - new Vector3(0, v.Wheels[w].Drop + v.Definition.Wheels[w].Radius, 0);

    /// <summary>
    /// The furrow from where the contact was to where it is, under a vehicle of <paramref name="mass"/> (kg, its load included). It points the
    /// way the contact went; a belt dragged aside sweeps a strip wider by how much of its run lies across that way. A belt spreads its weight: it
    /// presses as deep as a tyre under so much less mass as its sole is longer than a tyre's (taken as long as it is wide).
    /// </summary>
    internal TrailStamp Furrow(Vector3 from, float mass)
    {
        var step = new Vector2(At.X - from.X, At.Z - from.Z);
        float length = step.Length();
        var way = step / length;
        float width = Width + Run * MathF.Abs(way.X * Along.Y - way.Y * Along.X);
        float borne = Run > 0 ? mass * Width / (Width + Run) : mass;
        var centre = new Vector2(At.X + from.X, At.Z + from.Z) / 2;
        return new TrailStamp(centre, way, length + 2 * Overlap, width, TyreTracks.Depth(borne), TrailKind.Drag);
    }
}
