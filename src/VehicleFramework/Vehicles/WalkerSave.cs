using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A walker's legs and gait as numbers for the save: whether it is down, the group that stepped last, the time since and the next group, its speed, its
/// stagger, the velocity last set, its balance lost, the way it was thrown, whether it is falling, its own turn, its surge and how its legs tip it, its getting up, then each leg's
/// foot, heading, sole's up, whether it stands, the points that rest, its ground, and its step's start and heading there, whether it is in a step and how long, how far its heel is lifted, and a locked leg's foot's place from the body, its knee's way and whether it is locked, and a jointed leg's thigh and shin (place, turn, motion), its joints' locked turns, whether it is jointed and whether its step was blocked.
/// </summary>
internal static class WalkerSave
{
    const int Head = 34, PerLeg = 55;

    public static float[] Write(WalkState walk)
    {
        var numbers = new float[Head + PerLeg * walk.Legs.Length];
        float[] head = [walk.Fallen ? 1 : 0, walk.Swinging, walk.Phase, walk.Next, walk.Speed, walk.Stagger.X, walk.Stagger.Y, walk.Set.X, walk.Set.Y,
            walk.Set.Z, walk.Balance, walk.Toward.X, walk.Toward.Y, walk.Toppling ? 1 : 0, walk.Turn, walk.Surge, walk.Rocking.X, walk.Rocking.Y, walk.Rocking.Z, walk.Lift,
            walk.Rise, walk.RiseFrom.X, walk.RiseFrom.Y, walk.RiseFrom.Z, walk.RiseTurn.X, walk.RiseTurn.Y, walk.RiseTurn.Z, walk.RiseTurn.W,
            walk.RiseTo.X, walk.RiseTo.Y, walk.RiseTo.Z, walk.RiseYaw, walk.Lain, walk.Rises ? 1 : 0];
        head.CopyTo(numbers, 0);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var l = walk.Legs[i];
            float[] leg = [l.Foot.X, l.Foot.Y, l.Foot.Z, l.Yaw, l.Normal.X, l.Normal.Y, l.Normal.Z, l.Planted ? 1 : 0, l.Rests, (float)l.Ground,
                l.From.X, l.From.Y, l.From.Z, l.FromYaw, l.Swings ? 1 : 0, l.Swung, l.Push, l.Lasts,
                l.Rest.X, l.Rest.Y, l.Rest.Z, l.Bend.X, l.Bend.Y, l.Bend.Z, l.Locked ? 1 : 0,
                .. Bone(l.Upper, l.UpperMotion), .. Bone(l.Lower, l.LowerMotion), l.Lock.X, l.Lock.Y, l.Jointed ? 1 : 0, l.Blocked ? 1 : 0];
            leg.CopyTo(numbers, Head + PerLeg * i);
        }

        return numbers;

        static float[] Bone(BepuPhysics.RigidPose p, BepuPhysics.BodyVelocity m) => [p.Position.X, p.Position.Y, p.Position.Z,
            p.Orientation.X, p.Orientation.Y, p.Orientation.Z, p.Orientation.W, m.Linear.X, m.Linear.Y, m.Linear.Z, m.Angular.X, m.Angular.Y, m.Angular.Z];
    }

    /// <summary>
    /// The state <paramref name="numbers"/> hold for a walker of <paramref name="legs"/> legs, or null when they are not one's (it stands
    /// anew).
    /// </summary>
    public static WalkState? Read(float[] numbers, int legs)
    {
        if (numbers.Length != Head + PerLeg * legs || !numbers.All(float.IsFinite)) return null;

        var walk = new WalkState(legs)
        {
            Fallen = numbers[0] != 0, Swinging = (int)numbers[1], Phase = numbers[2], Next = (int)numbers[3], Speed = numbers[4],
            Stagger = new Vector2(numbers[5], numbers[6]), Set = new Vector3(numbers[7], numbers[8], numbers[9]), Balance = numbers[10],
            Toward = new Vector2(numbers[11], numbers[12]), Toppling = numbers[13] != 0, Turn = numbers[14], Surge = numbers[15],
            Rocking = new Vector3(numbers[16], numbers[17], numbers[18]), Lift = numbers[19],
            Rise = numbers[20], RiseFrom = new Vector3(numbers[21], numbers[22], numbers[23]),
            RiseTurn = new Quaternion(numbers[24], numbers[25], numbers[26], numbers[27]), RiseTo = new Vector3(numbers[28], numbers[29], numbers[30]),
            RiseYaw = numbers[31], Lain = numbers[32], Rises = numbers[33] != 0,
        };
        for (int i = 0; i < legs; i++)
        {
            var n = numbers.AsSpan(Head + PerLeg * i, PerLeg);
            walk.Legs[i] = new LegState
            {
                Foot = new Vector3(n[0], n[1], n[2]), Yaw = n[3], Normal = new Vector3(n[4], n[5], n[6]), Planted = n[7] != 0, Rests = (byte)n[8],
                Ground = (GroundType)(byte)n[9], From = new Vector3(n[10], n[11], n[12]), FromYaw = n[13], Swings = n[14] != 0, Swung = n[15], Push = n[16], Lasts = n[17],
                Rest = new Vector3(n[18], n[19], n[20]), Bend = new Vector3(n[21], n[22], n[23]), Locked = n[24] != 0,
                Upper = Pose(n[25..]), UpperMotion = Motion(n[32..]), Lower = Pose(n[38..]), LowerMotion = Motion(n[45..]),
                Lock = new Vector2(n[51], n[52]), Blocked = n[54] != 0,
            };
            // A bone with no turn is none: the leg locks anew.
            walk.Legs[i].Jointed = n[53] != 0 && walk.Legs[i].Upper.Orientation.LengthSquared() > 0.5f && walk.Legs[i].Lower.Orientation.LengthSquared() > 0.5f;
        }

        return walk;

        static BepuPhysics.RigidPose Pose(ReadOnlySpan<float> n) => new(new Vector3(n[0], n[1], n[2]), new Quaternion(n[3], n[4], n[5], n[6]));
        static BepuPhysics.BodyVelocity Motion(ReadOnlySpan<float> n) => new(new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5]));
    }
}
