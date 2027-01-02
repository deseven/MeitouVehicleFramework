using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a leg's foot is: its place under the body, its ankle and its sole as it stands, steps or pushes off, what of the soles rests on the ground
/// (<see cref="Soles"/>) and what the display draws of it.
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The sole's corners, in the sole's halves (x across, y along).
    /// </summary>
    internal static readonly Vector2[] Corners = [new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)];
    /// <summary>
    /// A sole that rests on all its points (<see cref="LegState.Rests"/>).
    /// </summary>
    const byte AllRests = 0b11111;
    /// <summary>
    /// How fast an ankle turns a sole onto the ground it comes down on, and how fast a foot's heel comes up as its walk pushes off (radians per second, for legs of five metres; slower on
    /// longer ones, <see cref="RunGait.Slow"/>): laid down or tipped up at once, a foot seemed to twitch.
    /// </summary>
    const float AnkleSettles = 6, PushTurns = 6;
    /// <summary>
    /// How deep a foot is drawn in the ground it digs into, on level ground and on the steepest it holds on (shares of its ankle's height), and the
    /// share of a step it comes out of it and goes into it in.
    /// </summary>
    const float SunkLevel = 0.15f, SunkSteep = 0.4f, SunkIn = 0.15f;

    /// <summary>
    /// Where the sole of <paramref name="leg"/> stands on level ground (vehicle space): under its hip, out by its
    /// <see cref="LegDefinition.Splay"/>, its middle ahead of the ankle the way its toes point.
    /// </summary>
    internal static Vector3 Stood(WalkerDefinition walker, LegDefinition leg) => new(
        leg.Hip.X + leg.Splay.X + MathF.Sin(leg.Toes) * leg.SoleAhead, leg.Hip.Y - walker.HipHeight(leg),
        leg.Hip.Z + leg.Splay.Y + MathF.Cos(leg.Toes) * leg.SoleAhead);

    /// <summary>
    /// Where a foot of leg <paramref name="i"/> stands under its hip with the body's centre of mass at <paramref name="centre"/> heading
    /// <paramref name="yaw"/> (the height the centre's).
    /// </summary>
    static Vector3 Place(VehicleDefinition d, WalkerDefinition walker, int i, Vector3 centre, float yaw)
    {
        var leg = walker.Legs[i];
        var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        var mass = Vector3.Transform(d.CentreOfMass with { Y = 0 }, heading);
        return centre - mass + Vector3.Transform(Stood(walker, leg) with { Y = 0 }, heading);
    }

    /// <summary>
    /// Where a foot of leg <paramref name="i"/> of one that stands by itself has its place on the slope it lies along (as <see cref="Place"/>).
    /// </summary>
    static Vector3 Placed(VehicleDefinition d, WalkerDefinition walker, int i, WalkState walk, Vector3 centre, float yaw)
    {
        var place = Place(d, walker, i, centre, yaw);
        var put = WalkerStance.Put(walk.Stance, walk.Lies, new Vector2(place.X - centre.X, place.Z - centre.Z));
        return new Vector3(centre.X + put.X, centre.Y, centre.Z + put.Y);
    }

    /// <summary>
    /// The way the knee of <paramref name="leg"/> bends on a body turned by <paramref name="rotation"/> (world, before it is squared
    /// to the leg's line): the body's front or back, or its up for a knee that bends outward (in a splayed leg's plane that is up
    /// and out).
    /// </summary>
    internal static Vector3 KneeWay(LegDefinition leg, Quaternion rotation) => Vector3.Transform(leg.Knee switch
    {
        KneeBend.Outward => Vector3.UnitY,
        KneeBend.Backward => -Vector3.UnitZ,
        _ => Vector3.UnitZ,
    }, rotation);

    /// <summary>
    /// A foot's ankle: over its sole's middle by the ankle's height along the sole's up, behind it by how far the sole reaches ahead.
    /// </summary>
    internal static Vector3 Ankle(LegDefinition leg, in LegState state)
    {
        var (foot, normal) = Sole(leg, state);
        var toes = state.Toes != Vector3.Zero ? state.Toes : Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, state.Yaw));
        return foot + normal * leg.Ankle - toes * leg.SoleAhead;
    }

    /// <summary>
    /// The same as it is drawn: behind the sole's middle along the sole, however that is turned.
    /// </summary>
    internal static Vector3 Drawn(LegDefinition leg, in LegState state)
    {
        var (foot, up) = Sole(leg, state);
        var ahead = new Vector3(MathF.Sin(state.Yaw), 0, MathF.Cos(state.Yaw));
        return foot + up * leg.Ankle - Vector3.Normalize(ahead - up * Vector3.Dot(ahead, up)) * leg.SoleAhead;
    }

    /// <summary>
    /// A foot's sole as it is: a standing one pushing off turned about its toes by its <see cref="LegState.Push"/>, its middle lifted.
    /// </summary>
    internal static (Vector3 Foot, Vector3 Normal) Sole(LegDefinition leg, in LegState state)
    {
        if (!state.Planted || !(state.Push > 0)) return (state.Foot, state.Normal);

        var normal = state.Normal.LengthSquared() > 1e-6f ? Vector3.Normalize(state.Normal) : Vector3.UnitY;
        var toes = new Vector3(MathF.Sin(state.Yaw), 0, MathF.Cos(state.Yaw));
        toes = Vector3.Normalize(toes - normal * Vector3.Dot(toes, normal));
        var tip = state.Foot + toes * (leg.Sole.Y / 2);
        float cos = MathF.Cos(state.Push), sin = MathF.Sin(state.Push);
        return (tip - (toes * cos - normal * sin) * (leg.Sole.Y / 2), normal * cos + toes * sin);
    }

    static float Slow(WalkerDefinition walker) => MathF.Sqrt(RunGait.SizeOf(walker));

    /// <summary>
    /// A sole's up on its way from <paramref name="from"/> to <paramref name="to"/>, turned by <paramref name="most"/> radians at most.
    /// </summary>
    static Vector3 Tilted(Vector3 from, Vector3 to, float most)
    {
        if (from.LengthSquared() < 1e-6f || to.LengthSquared() < 1e-6f) return to;

        (from, to) = (Vector3.Normalize(from), Vector3.Normalize(to));
        float angle = MathF.Acos(Math.Clamp(Vector3.Dot(from, to), -1, 1));
        if (angle <= most || angle > 3) return to;

        var side = Vector3.Normalize(to - from * Vector3.Dot(to, from));
        return Vector3.Normalize(from * MathF.Cos(most) + side * MathF.Sin(most));
    }

    /// <summary>
    /// A sole that has come down goes on lying down on the ground it found under it, as far as its ankle tilts.
    /// </summary>
    static void Settle(WalkerDefinition walker, ref LegState state, float dt)
    {
        float slope = state.Slope.Length(), most = MathF.Tan(walker.AnkleTilt);
        var tilt = slope > most ? state.Slope * (most / slope) : state.Slope;
        state.Normal = Tilted(state.Normal, new Vector3(-tilt.X, 1, -tilt.Y), AnkleSettles / Slow(walker) * dt);
    }

    /// <summary>
    /// What the display draws of a leg's foot: its sole as it is (<see cref="Sole"/>), <paramref name="sunk"/> units into the ground's slope
    /// (<see cref="Sunk"/>).
    /// </summary>
    public static LegView View(LegDefinition leg, in LegState state, float sunk = 0)
    {
        var (foot, normal) = Sole(leg, state);
        if (sunk > 0) foot -= Vector3.Normalize(new Vector3(-state.Slope.X, 1, -state.Slope.Y)) * sunk;
        return new LegView(foot, state.Yaw, normal, state.Planted, state.Bend, state.Ground) { Toes = state.Toes };
    }

    /// <summary>
    /// How deep the foot of <paramref name="leg"/> is drawn in the ground (units). Only drawn: under the ground, its foot would be caught by it as it
    /// steps.
    /// </summary>
    public static float Sunk(VehicleDefinition d, LegDefinition leg, in LegState state)
    {
        if (!(d.Walker!.Dig > 0) || !state.Planted && !state.Swings) return 0;

        float gone = state.Planted ? 0 : Math.Clamp(state.Swung / MathF.Max(state.Lasts, ShortestSwing), 0, 1);
        float into = Smooth(MathF.Max(0, 1 - MathF.Min(gone, 1 - gone) / SunkIn));
        return into * Soft(state.Ground) * leg.Ankle * float.Lerp(SunkLevel, SunkSteep, MathF.Min(1, state.Slope.Length() / Hold(d, state.Ground)));
    }

    /// <summary>
    /// The soles' points that rest on the ground, built afresh from a walker's own feet before each use (one per thread: the tests step
    /// worlds side by side).
    /// </summary>
    [ThreadStatic] static SupportPolygon? t_support;

    static SupportPolygon Support => t_support ??= new SupportPolygon();

    /// <summary>
    /// Builds <see cref="Support"/> of the points of <paramref name="walk"/>'s planted soles that rest on the ground, and given its
    /// <paramref name="body"/> of the soles in the air: each where that will have it as it comes down (counted where that is on the
    /// ground, a runner's feet were always far ahead of it).
    /// </summary>
    static void Soles(WalkerDefinition walker, WalkState walk, BodyFrame? body = null)
    {
        var support = Support;
        support.Clear();
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var state = walk.Legs[i];
            var foot = state.Foot;
            if (!state.Planted)
            {
                if (body is not { } frame || walk.Aims[i] is not { } aim) continue;

                // Its stagger dies away until then.
                float left = MathF.Max(0, state.Lasts - state.Swung), fades = left - (1 - MathF.Exp(-StaggerFade * left)) / StaggerFade;
                foot = aim - Onward(walk, frame, left).Way + new Vector3(walk.Stagger.X, 0, walk.Stagger.Y) * fades;
            }

            var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, state.Yaw);
            for (int k = 0; k < 5; k++)
            {
                if (state.Planted && (state.Rests & (1 << k)) == 0) continue;

                var place = k < 4 ? Corners[k] * walker.Legs[i].Sole / 2 : Vector2.Zero;
                var rest = foot + Vector3.Transform(new Vector3(place.X, 0, place.Y), heading);
                support.Add(new Vector2(rest.X, rest.Z));
            }
        }

        support.Build();
    }
}
