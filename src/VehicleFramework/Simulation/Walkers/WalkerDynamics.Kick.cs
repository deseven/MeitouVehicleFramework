using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A kick: one leg of a walker that stands still on four or more strikes at a point while the others hold it up.
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// A kick: how long it lasts (seconds), its shares (drawn up, the blow, back down), how still it must stand to kick (units a second,
    /// radians a second; its balance lost), how high over the ground it strikes (units: a man's middle), how far up toward its hip the
    /// foot is drawn and lifted (shares of its leg's reach), and how far out of its leg's reach it strikes (a share).
    /// </summary>
    const float StrikeSeconds = 0.9f, StrikeWind = 0.45f, StrikeBlow = 0.15f, StrikeStill = 10, StrikeTurn = 0.2f, StrikeSteady = 0.3f,
        StrikeHeight = 8, StrikeDraw = 0.3f, StrikeRaise = 0.35f, StrikeOut = 0.95f;

    /// <summary>
    /// Whether a walker kicks: on four legs or more, one leg striking while the others keep it standing.
    /// </summary>
    public static bool Kicks(WalkerDefinition walker) => walker.Legs.Count >= 4;

    /// <summary>
    /// Asks <paramref name="v"/> to kick at <paramref name="at"/> (world x, z) in this tick: one leg strikes there and comes back to where it
    /// stood, if it stands still on all its feet, steady, and a leg reaches there with the others holding it up; else nothing happens.
    /// </summary>
    public static void Strike(Vehicle v, Vector2 at)
    {
        if (v.Walk is { Fallen: false, Toppling: false } walk && v.Definition.Walker is { } walker && Kicks(walker)) walk.StrikeAsk = at;
    }

    /// <summary>
    /// Whether a leg of <paramref name="v"/> standing as it stands now reaches <paramref name="at"/> (world x, z) to kick it.
    /// </summary>
    public static bool Reaches(Vehicle v, Vector2 at)
    {
        if (v.Definition.Walker is not { } walker || !Kicks(walker)) return false;

        foreach (var leg in walker.Legs)
        {
            var hip = v.Position + Vector3.Transform(leg.Hip, v.Rotation);
            if (Vector2.Distance(new Vector2(hip.X, hip.Z), at) <= walker.Reach(leg)) return true;
        }

        return false;
    }

    readonly partial struct Gait
    {
        /// <summary>
        /// Starts a kick at <paramref name="target"/> (world x, z) with the leg whose hip is nearest it, if it stands still and steady on all
        /// its feet, that leg reaches it, and its body stays over the others' feet without it.
        /// </summary>
        void Strike(Vector2 target)
        {
            if (!Kicks(walker) || MathF.Abs(walk.Speed) > StrikeStill || MathF.Abs(walk.Turn) > StrikeTurn || walk.Balance > StrikeSteady) return;
            foreach (var l in walk.Legs)
                if (!l.Planted || l.Swings) return;

            int best = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                var hip = Hip(i);
                float far = Vector2.Distance(new Vector2(hip.X, hip.Z), target);
                if (far < nearest && far <= walker.Reach(walker.Legs[i])) (best, nearest) = (i, far);
            }

            if (best < 0) return;

            ref var state = ref walk.Legs[best];
            state.Planted = false;
            Soles(walker, walk);
            var centre = _frame.Pose.Position;
            if (Support.Count < 3 || Support.Outside(new Vector2(centre.X, centre.Z)) > 0)
            {
                state.Planted = true;
                Soles(walker, walk);
                return;
            }

            var top = Hip(best);
            var at = new Vector3(target.X, 0, target.Y);
            at.Y = (GroundAt(at, top.Y)?.Y ?? state.Foot.Y) + StrikeHeight;
            float reach = StrikeOut * walker.Reach(walker.Legs[best]), far2 = Vector3.Distance(at, top);
            if (far2 > reach) at = top + (at - top) * (reach / far2);

            (state.From, state.FromYaw, state.Rests, state.Swings, state.Swung, state.Lasts, state.Push) = (state.Foot, state.Yaw, 0, true, 0, StrikeSeconds, 0);
            (walk.Striking, walk.StrikeAt) = (best, at);
        }

        /// <summary>
        /// A kicking foot at <paramref name="progress"/> of its kick: drawn up toward its hip, struck out at its point, and brought back down
        /// where it stood, where it lands at the end; never into the ground nor out of its leg's reach.
        /// </summary>
        void Striking(int i, float progress)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            var hip = Hip(i);
            float reach = walker.Reach(leg);
            var raised = state.From + (hip - state.From) * StrikeDraw + _frame.Up * (StrikeRaise * reach);
            Vector3 at;
            if (progress < StrikeWind) at = Vector3.Lerp(state.From, raised, Smooth(progress / StrikeWind));
            else if (progress < StrikeWind + StrikeBlow) at = Vector3.Lerp(raised, walk.StrikeAt, (progress - StrikeWind) / StrikeBlow);
            else
            {
                float back = Smooth((progress - StrikeWind - StrikeBlow) / (1 - StrikeWind - StrikeBlow));
                at = Vector3.Lerp(walk.StrikeAt, state.From, back) + _frame.Up * (StrikeRaise * reach * MathF.Sin(MathF.PI * back) / 2);
            }

            float far = Vector3.Distance(at, hip);
            if (far > StrikeOut * reach) at = hip + (at - hip) * (StrikeOut * reach / far);
            if (progress < 1 && GroundAt(at, hip.Y) is { } under && under.Y > at.Y) at.Y = under.Y;
            (state.Foot, state.Yaw, state.Normal) = (at, state.FromYaw, _frame.Up);
            if (progress >= 1) Land(i, state.From, state.FromYaw);
        }
    }
}
