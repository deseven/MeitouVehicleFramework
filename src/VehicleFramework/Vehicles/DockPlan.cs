using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ground and the buildings a dock is planned on, by height at a point (world x, z).
/// </summary>
/// <param name="Top">The highest solid thing there (null: none, or its scene is not built).</param>
/// <param name="Floor">The floor a character about as high as the third argument walks on there (null: nobody walks there).</param>
internal readonly record struct DockGround(Func<float, float, float?> Top, Func<float, float, float, float?> Floor);

/// <summary>
/// Where a vehicle stands to lower a ramp onto a wall: its middle (world x, z), its nose's yaw there and how long the lowered plate is then.
/// </summary>
internal readonly record struct DockSpot(Vector2 At, float Yaw, float Run);

/// <summary>
/// Why no place to dock was found.
/// </summary>
internal enum DockRefusal
{
    None,
    NoWall,
    TooHigh,
    NoLanding,
}

/// <summary>
/// Finds the place before a wall from which a ramp hung high on a vehicle (<see cref="Reaches"/>) comes to lie on its top. The wall's face is
/// found from its heights along several lines toward the ordered point (<see cref="Face"/>), and with it the way to face. Then places along the
/// face and away from it are tried (<see cref="Find"/>): the body stands clear on the ground as it lies there, the plate lowered at its angle
/// (from the vehicle straightened by its braces, <see cref="VehicleBraces"/>, when it has some) passes over everything on its way (a battlement
/// stops it, a gap between two lets it by), and what it comes down on is walked on, well past its edge (<see cref="Lands"/>). The nearest to the
/// ordered point with the shortest plate is taken. Pure: heights in, a place out.
/// </summary>
internal static class DockPlan
{
    /// <summary>
    /// How high a ramp's hinge hangs over the ground at least for its vehicle to dock with it, and a wall's face rises at least (units: over what
    /// anybody climbs or drives over).
    /// </summary>
    public const float LeastRise = 25;
    /// <summary>
    /// How far each way along the wall from the ordered point its face is looked for, and places are tried (units), and the step of both.
    /// </summary>
    const float FaceSide = 40, Side = 100, SideStep = 5;
    /// <summary>
    /// How far before and past the ordered point a line looks for the face, and its step (units). A point on the top may lie well inside.
    /// </summary>
    const float FaceBefore = 150, FacePast = 60, FaceStep = 2;
    /// <summary>
    /// How far off the face's line a point of it may lie (units: buttresses, battlements), and how many points make a face at least.
    /// </summary>
    const float FaceSlack = 4;
    const int LeastFace = 5;
    /// <summary>
    /// The room between the body and the face: at least, and its step (units).
    /// </summary>
    const float Gap = 6, GapStep = 4;
    /// <summary>
    /// How far something may stand over the ground plane under the body, and over the plate (units: a step anybody climbs).
    /// </summary>
    const float Clear = 6, PlateClear = 3;
    /// <summary>
    /// How far past the plate's edge the wall's top is walked on at least and as good as any more (units; people get off its last stretch
    /// at its sides too, <see cref="VehicleRamps"/>, but need some room before it to get round what stands there), and how far its floor may lie from
    /// the plate's edge in height.
    /// </summary>
    const float Beyond = 8, Roomy = 14, Step = 5;
    /// <summary>
    /// How far one side of the plate may run on under the wall's top before the other comes down (units): on a top that slopes across it.
    /// </summary>
    const float Dug = 8;
    /// <summary>
    /// How much nearer a vehicle that stands before the wall may come to those two limits than a place planned for it (units).
    /// </summary>
    const float Margin = 2;
    /// <summary>
    /// What a unit of the plate's length, and one of the room past it short of <see cref="Roomy"/>, cost against a unit along the wall.
    /// </summary>
    const float RunCost = 0.5f, RoomCost = 2;
    /// <summary>
    /// How far to the side of its place a vehicle comes to stand on uneven ground (units), and what a place costs whose plate, that far off it,
    /// would strike something (a battlement beside it) or miss the top.
    /// </summary>
    const float Sway = 4, SwayCost = 40;
    /// <summary>
    /// The step along the plate at which what stands under it is looked at (units).
    /// </summary>
    const float PlateStep = 2;
    /// <summary>
    /// How much higher than they need braces raise a vehicle for its ramp to clear what stands before the wall's top, and the step it is tried in
    /// (units).
    /// </summary>
    const float MostLift = 12, LiftStep = 4;

    /// <summary>
    /// The ramp <paramref name="d"/> docks with: the first at its front or back whose hinge hangs <see cref="LeastRise"/> over its wheels, and
    /// that tilts down (one that slides out is fitted to the ground); -1: none.
    /// </summary>
    public static int RampOf(VehicleDefinition d)
    {
        if (d.Medium != VehicleMedium.Ground) return -1;

        for (int i = 0; i < d.Ramps.Count; i++)
            if (Reaches(d, d.Ramps[i])) return i;

        return -1;
    }

    static bool Reaches(VehicleDefinition d, RampDefinition ramp) =>
        ramp is { Slides: false, Side: RampSide.Front or RampSide.Back } && ramp.Hinge.Y + d.Size.Y / 2 >= LeastRise;

    /// <summary>
    /// The place to dock at the wall by <paramref name="point"/> for a vehicle coming from <paramref name="from"/> whose middle stands
    /// <paramref name="ride"/> over the ground, or null and why. None so near along the wall to the places it tried in vain (<paramref name="vain"/>).
    /// </summary>
    public static DockSpot? Find(VehicleDefinition d, RampDefinition ramp, float ride, Vector2 from, Vector2 point, DockGround ground, out DockRefusal why,
        IReadOnlyList<(Vector2 At, float Near)>? vain = null)
    {
        why = DockRefusal.NoWall;
        if (Face(from, point, ground) is not { } face) return null;

        // Into the wall and along it; the ramp points into it, the nose with it or, for a ramp at the back, away.
        var into = face.Into;
        var along = new Vector2(into.Y, -into.X);
        float yaw = MathF.Atan2(into.X * ramp.Out, into.Y * ramp.Out);
        float front = Front(d, ramp), hinge = ramp.Hinge.Z * ramp.Out;
        float at = Vector2.Dot(point - face.At, along), longest = ramp.Length * VehicleRamps.MaxStretch;

        DockSpot? best = null;
        float cost = float.MaxValue;
        bool blocked = false, astray = false;
        // Where none does with something to spare, between the places looked at first too, and with nothing to spare: a gap in the battlements may be
        // hardly wider than the ramp, and standing there it tries to come before it more closely.
        foreach (float first in (ReadOnlySpan<float>)[0, SideStep / 2])
        {
            if (best is not null) break;

            bool tight = first > 0;
            for (float side = first; side <= Side && MathF.Abs(side) < cost; side = side > 0 ? -side : -side + SideStep)
            {
                float off = MathF.Abs(side);
                float place = Vector2.Dot(face.At, along) + at + side;
                if (vain is not null && vain.Any(p => MathF.Abs(Vector2.Dot(p.At, along) - place) < p.Near)) continue;

                for (float gap = Gap; gap + front - hinge < longest; gap += GapStep)
                {
                    if (off + RunCost * (gap + front - hinge) >= cost) break;

                    var middle = face.At + along * (at + side) - into * (gap + front);
                    if (Pose(d, ride, middle, yaw, ground) is not { } pose || !Clears(d, ramp, front, pose.Position, pose.Rotation, ground)) continue;

                    // With braces it comes there leaning as the ground has it, and lowers its ramp standing upright.
                    float run, room;
                    Landing landing;
                    if (d.Braces is null) landing = Lands(ramp, pose.Position, pose.Rotation, ground, out run, out room, tight);
                    else (pose, landing, run, room) = Braced(d, ramp, front, pose.Position, pose.Rotation, ground, tried: tight);
                    blocked |= landing == Landing.Blocked;
                    astray |= landing == Landing.Astray;
                    float its = off + RunCost * run + RoomCost * (Roomy - room);
                    if (landing != Landing.Lies || its >= cost) continue;

                    if (!Sways(ramp, pose.Position, pose.Rotation, ground)) its += SwayCost;
                    if (its < cost) (cost, best) = (its, new DockSpot(middle, yaw, run));
                }
            }
        }

        why = best is not null ? DockRefusal.None : blocked && !astray ? DockRefusal.TooHigh : DockRefusal.NoLanding;
        return best;
    }

    /// <summary>
    /// How far the body and its boxes reach out from its middle the way the ramp points (units).
    /// </summary>
    public static float Front(VehicleDefinition d, RampDefinition ramp)
    {
        float front = d.Size.Z / 2;
        foreach (var b in d.Boxes) front = MathF.Max(front, b.Centre.Z * ramp.Out + b.Size.Z / 2);
        return MathF.Max(front, ramp.Hinge.Z * ramp.Out);
    }

    #region The wall's face

    /// <summary>
    /// The wall's face by <paramref name="point"/> as seen from <paramref name="from"/>: a point of it and the way into it. Looked for toward the
    /// point first, then square to what that found (seen aslant, the lines met other stretches of it). Null where nothing stands up.
    /// </summary>
    internal static (Vector2 At, Vector2 Into)? Face(Vector2 from, Vector2 point, DockGround ground)
    {
        var way = point - from;
        if (way.LengthSquared() < 1) return null;

        way = Vector2.Normalize(way);
        if (Line(way, point, ground) is not { } first) return null;

        return Line(first.Into, point, ground) ?? first;
    }

    /// <summary>
    /// The line most of the first rises lie on that lines along <paramref name="way"/> on both sides of <paramref name="point"/> meet, of every
    /// two of them, and the way into it nearest <paramref name="way"/>.
    /// </summary>
    static (Vector2 At, Vector2 Into)? Line(Vector2 way, Vector2 point, DockGround ground)
    {
        var across = new Vector2(way.Y, -way.X);
        var met = new List<Vector2>();
        for (float side = -FaceSide; side <= FaceSide; side += SideStep)
            if (Rise(point + across * side, way, ground) is { } at) met.Add(at);

        int most = 0;
        float wide = 0;
        (Vector2 At, Vector2 Into)? best = null;
        for (int i = 0; i < met.Count; i++)
        {
            for (int k = i + 1; k < met.Count; k++)
            {
                var line = Vector2.Normalize(met[k] - met[i]);
                var into = new Vector2(-line.Y, line.X);
                if (Vector2.Dot(into, way) < 0) into = -into;
                int on = 0;
                foreach (var p in met)
                    if (MathF.Abs(Vector2.Dot(p - met[i], into)) <= FaceSlack) on++;

                // Of as many, the two farthest apart give the truest line.
                float apart = Vector2.Distance(met[i], met[k]);
                if (on < most || on == most && apart <= wide) continue;

                (most, wide, best) = (on, apart, (met[i], into));
            }
        }

        if (most < LeastFace || best is not { } face) return null;

        // Its foremost point of those on it: nothing of the face stands out before it.
        float foremost = met.Where(p => MathF.Abs(Vector2.Dot(p - face.At, face.Into)) <= FaceSlack).Min(p => Vector2.Dot(p - face.At, face.Into));
        return (face.At + face.Into * foremost, face.Into);
    }

    /// <summary>
    /// Where the heights along <paramref name="way"/> through <paramref name="at"/> first rise <see cref="LeastRise"/> within a step or two,
    /// from well before it on.
    /// </summary>
    static Vector2? Rise(Vector2 at, Vector2 way, DockGround ground)
    {
        float? last = null, before = null;
        for (float t = -FaceBefore; t <= FacePast; t += FaceStep)
        {
            var p = at + way * t;
            float? top = ground.Top(p.X, p.Y);
            if (top is { } y && (last is { } low && y - low >= LeastRise || before is { } lower && y - lower >= LeastRise)) return p - way * FaceStep;

            (before, last) = (last, top);
        }

        return null;
    }

    #endregion

    #region A place

    /// <summary>
    /// How the vehicle lies on the ground with its middle over <paramref name="at"/>, by the heights under its wheels (<see cref="Lie"/>); null
    /// where something stands up under it, or its ground is not known.
    /// </summary>
    internal static (Vector3 Position, Quaternion Rotation)? Pose(VehicleDefinition d, float ride, Vector2 at, float yaw, DockGround ground)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        float x = d.Size.X / 2, z = d.Size.Z / 2;
        Vector3? Under(float across, float ahead)
        {
            var p = new Vector3(at.X, 0, at.Y) + Vector3.Transform(new Vector3(across, 0, ahead), turn);
            return ground.Top(p.X, p.Z) is { } y ? p with { Y = y } : null;
        }

        if (Lie(d, Under) is not { } plane) return null;

        var middle = new Vector3(at.X, plane.Height, at.Y);
        var ahead = Vector3.Normalize(Vector3.Transform(new Vector3(0, plane.Ahead, 1), turn));
        var up = Vector3.Normalize(Vector3.Cross(ahead, Vector3.Transform(new Vector3(1, plane.Across, 0), turn)));
        const int Lines = 4;
        for (int i = 0; i <= Lines; i++)
        {
            for (int k = 0; k <= Lines; k++)
            {
                if (Under(x * (2f * i / Lines - 1), z * (2f * k / Lines - 1)) is not { } p || Vector3.Dot(p - middle, up) > Clear) return null;
            }
        }

        // The turn that takes the upright axes to these: the yaw's, leaned to the ground.
        var right = Vector3.Normalize(Vector3.Cross(up, ahead));
        var basis = new Matrix4x4(right.X, right.Y, right.Z, 0, up.X, up.Y, up.Z, 0, ahead.X, ahead.Y, ahead.Z, 0, 0, 0, 0, 1);
        return (middle + up * ride, Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(basis)));
    }

    /// <summary>
    /// The plane a vehicle's wheels lie on: its height under the vehicle's middle and its rise a unit across and ahead. Springs share the load, so
    /// it is the one that comes nearest to the ground under all the wheels (least squares), not the one through the body's corners: on uneven
    /// ground the two lean differently, and high up at the ramp's hinge a little lean is a long way. By the corners for a vehicle whose wheels
    /// do not span a plane. Null where the ground under one is not known.
    /// </summary>
    static (float Height, float Across, float Ahead)? Lie(VehicleDefinition d, Func<float, float, Vector3?> under)
    {
        float x = d.Size.X / 2, z = d.Size.Z / 2;
        return Fit([.. d.Wheels.Select(w => new Vector2(w.Mount.X, w.Mount.Z))], under, out bool spanned)
            ?? (spanned ? null : Fit([new(-x, -z), new(x, -z), new(-x, z), new(x, z)], under, out _));
    }

    /// <summary>
    /// The plane nearest to the ground under <paramref name="feet"/>; null where that is not known, or where they do not span one (then
    /// <paramref name="spanned"/> is false).
    /// </summary>
    static (float Height, float Across, float Ahead)? Fit(Vector2[] feet, Func<float, float, Vector3?> under, out bool spanned)
    {
        var middle = feet.Length > 0 ? feet.Aggregate(Vector2.Zero, (sum, p) => sum + p) / feet.Length : default;
        float xx = 0, zz = 0, xz = 0;
        foreach (var p in feet)
        {
            var off = p - middle;
            (xx, zz, xz) = (xx + off.X * off.X, zz + off.Y * off.Y, xz + off.X * off.Y);
        }

        float span = xx * zz - xz * xz;
        spanned = span > 1;
        if (!spanned) return null;

        float mean = 0, xy = 0, zy = 0;
        foreach (var p in feet)
        {
            if (under(p.X, p.Y) is not { } at) return null;

            var off = p - middle;
            (mean, xy, zy) = (mean + at.Y / feet.Length, xy + off.X * at.Y, zy + off.Y * at.Y);
        }

        float across = (xy * zz - zy * xz) / span, ahead = (zy * xx - xy * xz) / span;
        return (mean - across * middle.X - ahead * middle.Y, across, ahead);
    }

    /// <summary>
    /// Whether nothing reaches into the body's front up to the hinge as it stands there: on ground rising to the wall it leans over it.
    /// </summary>
    static bool Clears(VehicleDefinition d, RampDefinition ramp, float front, Vector3 position, Quaternion rotation, DockGround ground)
    {
        for (float up = Clear - d.Size.Y / 2; up <= ramp.Hinge.Y; up += Clear)
        {
            foreach (float side in (ReadOnlySpan<float>)[-0.5f, 0, 0.5f])
            {
                var p = position + Vector3.Transform(new Vector3(side * d.Size.X, up, front * ramp.Out), rotation);
                if (ground.Top(p.X, p.Z) is { } y && y > p.Y + Clear) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// How a vehicle with braces, standing at <paramref name="position"/> turned <paramref name="rotation"/> on its wheels, stands on them
    /// (<see cref="VehicleBraces.Level"/>, faced <paramref name="yaw"/>), and what becomes of its ramp then: as low as it can, and while something
    /// stands in the plate's way higher and higher, as far as they reach.
    /// </summary>
    internal static ((Vector3 Position, Quaternion Rotation) Stance, Landing Landing, float Run, float Room) Braced(VehicleDefinition d, RampDefinition ramp,
        float front, Vector3 position, Quaternion rotation, DockGround ground, float? yaw = null, bool tried = false)
    {
        if (VehicleBraces.Level(d, position, rotation, ground.Top, yaw) is not { } lowest || !Clears(d, ramp, front, lowest.Position, lowest.Rotation, ground))
            return ((position, rotation), Landing.Astray, 0, 0);

        for (float lift = 0; ; lift += LiftStep)
        {
            var stance = (Position: lowest.Position + new Vector3(0, lift, 0), lowest.Rotation);
            var landing = Lands(ramp, stance.Position, stance.Rotation, ground, out float run, out float room, tried);
            if (landing != Landing.Blocked || lift >= MostLift || !VehicleBraces.Reach(d.Braces!, (stance.Position + new Vector3(0, LiftStep, 0), stance.Rotation), ground.Top))
                return (stance, landing, run, room);
        }
    }

    /// <summary>
    /// Whether the ramp still lies on the wall's top with the vehicle standing <see cref="Sway"/> to either side.
    /// </summary>
    static bool Sways(RampDefinition ramp, Vector3 position, Quaternion rotation, DockGround ground)
    {
        var side = Vector3.Transform(Vector3.UnitX, rotation) * Sway;
        return Lands(ramp, position + side, rotation, ground, out _, out _, tried: true) == Landing.Lies
            && Lands(ramp, position - side, rotation, ground, out _, out _, tried: true) == Landing.Lies;
    }

    /// <summary>
    /// What becomes of a ramp lowered somewhere.
    /// </summary>
    internal enum Landing
    {
        /// <summary>
        /// It lies on a wall's top people walk on.
        /// </summary>
        Lies,
        /// <summary>
        /// Something stands in the plate's way.
        /// </summary>
        Blocked,
        /// <summary>
        /// It comes down where nobody walks on, or on the ground.
        /// </summary>
        Astray,
    }

    /// <summary>
    /// What becomes of the ramp of a vehicle standing at <paramref name="position"/> turned <paramref name="rotation"/>, and the plate's length
    /// (<paramref name="run"/>): from each end of the hinge down its slope to the first floor, as <see cref="VehicleRamps"/> fits it; and the
    /// room past its edge people walk on (<paramref name="room"/>, no more than <see cref="Roomy"/>). Planned with <see cref="Margin"/> to spare,
    /// which one that stands there already, or finds no better place, does without (<paramref name="tried"/>).
    /// </summary>
    internal static Landing Lands(RampDefinition ramp, Vector3 position, Quaternion rotation, DockGround ground, out float run, out float room,
        bool tried = false)
    {
        var slope = Vector3.Transform(new Vector3(0, 0, -1), ramp.Plate(1, 1).Turn);
        Vector3 On(float across, float along) =>
            position + Vector3.Transform(ramp.FromRamp(new Vector3(across * ramp.Width, 0, 0)) + slope * along, rotation);

        float longest = ramp.Length * VehicleRamps.MaxStretch;
        (run, room) = (0, Roomy);
        float spare = tried ? Margin : 0;
        foreach (float side in (ReadOnlySpan<float>)[-0.5f, 0.5f])
        {
            float t = ramp.Length * VehicleRamps.MinStretch;
            for (; t <= longest; t += PlateStep)
            {
                var p = On(side, t);
                if (ground.Top(p.X, p.Z) >= p.Y - Step && ground.Floor(p.X, p.Z, p.Y) is { } y && p.Y <= y) break;
            }

            if (t > longest) return Landing.Astray;

            run = MathF.Max(run, t);
        }

        foreach (float side in (ReadOnlySpan<float>)[-0.5f, -0.25f, 0, 0.25f, 0.5f])
        {
            bool down = false;
            for (float t = PlateStep; t <= run; t += PlateStep)
            {
                var p = On(side, t);
                if (ground.Top(p.X, p.Z) is not { } y) continue;

                // A side come down before the other runs on under the floor there; what it came down on and then hangs over again was a battlement.
                if (y > p.Y + (down ? Dug : PlateClear) + spare || down && y < p.Y - Step) return Landing.Blocked;

                down = down || y >= p.Y && ground.Floor(p.X, p.Z, p.Y) >= p.Y;
            }
        }

        // Down on the wall, not past it on the ground, and walked on from its edge.
        var level = Vector3.Normalize((On(0, 1) - On(0, 0)) with { Y = 0 });
        foreach (float side in (ReadOnlySpan<float>)[-0.25f, 0, 0.25f])
        {
            var edge = On(side, run);
            for (float past = 0; past <= room; past += PlateStep)
            {
                var p = edge + level * past;
                if (ground.Floor(p.X, p.Z, edge.Y + Step) is not { } y || MathF.Abs(y - edge.Y) > Step + past / 2) room = past - PlateStep;
            }
        }

        if (room < Beyond - spare) return Landing.Astray;

        var foot = position + level * Vector3.Distance(position with { Y = 0 }, On(0, 0) with { Y = 0 });
        return On(0, run).Y - foot.Y >= LeastRise ? Landing.Lies : Landing.Astray;
    }

    #endregion
}
