using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A chain whose ends and hull move through the world together: let go from a hull under way, its anchor falling and trailing under the bow,
/// then landing, the hull arrested and swung round on it.
/// </summary>
public class RopeMotionTests
{
    const float Settle = 0.5f, Gravity = 98.1f, Radius = 0.5f, Hole = 1, Speed = 150, Sink = 12, Bed = -250, Leash = 80, TrailSpeed = 30;

    static readonly VehicleDefinition Ship = Simulation.TestVehicles.BoatDefinition with
    {
        Size = new Vector3(80, 50, 400), Mass = 400_000, Health = 5000, Power = VehiclePower.Engine(4_000_000),
        Hull = new WaterHull
        {
            Draft = 15,
            Form = new HullForm { Deadrise = 0.2f, Entrance = 0.5f, BowRise = 0.1f, Transom = 0.6f, Sheer = [new(-200, 25), new(140, 25), new(200, 45)] },
        },
    };

    static readonly Lazy<RopeLoft> s_hull = new(() =>
    {
        var shape = HullShape.Of(Ship);
        return RopeLoft.Of([.. shape.Vertices.Select(v => v with { Z = v.Z - shape.Shift })], shape.Triangles);
    });

    static RopeMedium Sea(RopeObstacle hull) => new(Gravity, (_, _) => 0, (_, _) => Bed) { Obstacles = [hull] };

    /// <summary>
    /// Where the hull is and how it is turned at each moment, its anchor's way down and the chain's length asked, the simulation's as
    /// <see cref="VehicleAnchors"/> has them: falling, the anchor goes along under the hawse, behind it by as far as it hangs under it times the
    /// hull's speed over its trail speed and no more than half the leash, its chain the straight way; down, the hull is arrested within a few
    /// seconds and swung round on the chain.
    /// </summary>
    sealed class Voyage(float turn)
    {
        public RopeObstacle Hull;
        public Vector3 Hawse, Anchor;
        public float Chain, Tension;
        public bool Down;

        static readonly Vector3 HawseLocal = Local();

        static Vector3 Local()
        {
            var p = new Vector3(14, 15, 170);
            s_hull.Value.Out(ref p, 0);
            return p;
        }

        Vector3 _at = Vector3.Zero, _velocity;
        float _heading, _fallen;

        public void Step(float seconds)
        {
            float speed = _velocity.Length();
            if (!Down) _velocity = Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, _heading)) * Speed;
            else
            {
                // Arrested within under half its length, then swung round on the chain as wind and sea would.
                float left = speed - Speed * Speed / (2 * 180) * seconds;
                _velocity = left > 0 ? _velocity * (left / speed) : Vector3.Zero;
                _heading += seconds * (left > 0 ? 0 : 0.2f);
            }

            _heading += seconds * (Down ? 0 : turn);
            _at += _velocity * seconds;
            var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, _heading);
            Hull = new RopeObstacle(s_hull.Value, _at, rotation);
            Hawse = _at + Vector3.Transform(HawseLocal, rotation);

            if (!Down)
            {
                _fallen += Sink * seconds;
                float y = Hawse.Y - _fallen;
                var way = new Vector2(_velocity.X, _velocity.Z);
                float behind = MathF.Min(_fallen * speed / TrailSpeed, Leash / 2);
                var back = way.LengthSquared() > 1e-6f ? -Vector2.Normalize(way) * behind : Vector2.Zero;
                Anchor = new Vector3(Hawse.X + back.X, MathF.Max(y, Bed), Hawse.Z + back.Y);
                Chain = Vector3.Distance(Hawse, Anchor);
                Tension = 0;
                if (y <= Bed) Down = true;
            }
            else
            {
                float depth = Hawse.Y - Bed;
                Chain = MathF.Sqrt(depth * depth + Leash * Leash);
                Tension = _velocity.LengthSquared() > 0 ? 1 : 0.2f;
            }
        }
    }

    /// <summary>
    /// Whether the straight way from the hawse to the anchor runs through the hull (the chain must go round it, longer than asked), the anchor
    /// outside it.
    /// </summary>
    static bool Through(RopeObstacle hull, Vector3 hawse, Vector3 anchor)
    {
        if (hull.Out(ref anchor, 0)) return false;

        for (int k = 1; k < 32; k++)
        {
            var p = Vector3.Lerp(hawse, anchor, k / 32f);
            if (hull.Out(ref p, 0)) return true;
        }

        return false;
    }

    public static TheoryData<float, float> Runs => new() { { 20, 0 }, { 60, 0.15f } };

    /// <summary>
    /// Let go at 150 units/s, straight on or turning, at 60 and 20 frames a second: the chain is drawn as long as it is asked (where the way to
    /// the anchor runs through the hull, no longer than the most a solid gives it), no node further from either end than the chain reaches,
    /// no piece doubling back on the next, and nothing in the hull once the anchor is out of it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Runs))]
    public void AChainLetGoUnderWayStaysAShortLineFromTheHawseToItsAnchor(float fps, float turn)
    {
        var voyage = new Voyage(turn);
        var rope = new Rope(24) { Radius = Radius, Clear = Hole };
        float frame = 1 / fps, worstLength = 0, worstRound = 0, worstBend = 0, clear = 0;
        var inside = new List<string>();
        string worst = "", bendAt = "";
        for (float t = 0; t < 45; t += frame)
        {
            voyage.Step(frame);
            float asked = AnchorDrawing.Taut(voyage.Hawse, voyage.Anchor, voyage.Chain, voyage.Tension);
            rope.Step(frame, voyage.Hawse, voyage.Anchor, asked, Sea(voyage.Hull));

            var nodes = rope.Nodes.ToArray();
            float drawn = 0;
            for (int i = 1; i < nodes.Length; i++) drawn += Vector3.Distance(nodes[i - 1], nodes[i]);
            // A chain only a few links long is no more than its hole's first piece.
            if (Through(voyage.Hull, voyage.Hawse, voyage.Anchor)) worstRound = MathF.Max(worstRound, drawn / asked);
            else if ((drawn - Hole) / asked > worstLength) (worstLength, worst) = ((drawn - Hole) / asked, $"{t:0.00} s, drawn {drawn:0} of {asked:0}");

            for (int i = 1; i + 1 < nodes.Length; i++)
            {
                float from = Vector3.Distance(nodes[i], voyage.Hawse), to = Vector3.Distance(nodes[i], voyage.Anchor);
                Assert.True(MathF.Max(from, to) <= asked * 1.05f + 2 * Hole, $"node {i} at {t:0.00} s is {from:0} from the hawse and {to:0} from the anchor, the chain {asked:0}");
                Vector3 a = nodes[i] - nodes[i - 1], b = nodes[i + 1] - nodes[i];
                if (a.Length() < 1e-3f || b.Length() < 1e-3f) continue;

                float bend = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * 180 / MathF.PI;
                if (bend > worstBend) (worstBend, bendAt) = (bend, $"{t:0.00} s, node {i}");
            }

            // The anchor comes down through the hull's bow while it trails (the simulation's), the chain with it: looked at only once the
            // anchor has been out of it for a moment.
            var anchor = voyage.Anchor;
            clear = voyage.Hull.Out(ref anchor, 0) ? 0 : clear + frame;
            for (int i = 1; i + 1 < nodes.Length && clear > Settle; i++)
            {
                var p = nodes[i];
                if (voyage.Hull.Out(ref p, -Radius / 10)) inside.Add($"{t:0.00} s, node {i}");
            }
        }

        Assert.True(voyage.Down);
        Assert.True(worstLength < 1.05f, $"drawn {worstLength:0.000} of the length asked at {worst}");
        Assert.True(worstRound < 1.6f, $"drawn {worstRound:0.000} of the length asked round the hull");
        Assert.True(worstBend < 120, $"a bend of {worstBend:0} degrees at {bendAt}");
        Assert.True(inside.Count == 0, "in the hull at " + string.Join("; ", inside.Take(10)));
    }
}
