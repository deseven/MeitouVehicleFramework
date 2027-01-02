using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The weapons' recoil as drawn (<see cref="RecoilDefinition"/>): each new shot a snapshot shows (a station's shot count rising) kicks its
/// station's drawn aim and the vehicle's drawn body, each kick a critically damped swing that comes to its full size after its seconds and
/// settles again; the kicks add up. It reads the snapshots only: nothing of it reaches the simulation. Display only.
/// </summary>
sealed class WeaponRecoil
{
    /// <summary>
    /// A critically damped swing about rest: where it is (<see cref="X"/>) and how fast it moves.
    /// </summary>
    internal struct Swing
    {
        public Vector3 X, V;
        public float Rate;

        /// <summary>
        /// A kick that brings it <paramref name="by"/> further at its fullest, after 1 / <paramref name="rate"/> seconds from rest.
        /// </summary>
        public void Kick(Vector3 by, float rate)
        {
            Rate = MathF.Max(Rate, rate);
            V += by * (MathF.E * Rate);
        }

        /// <summary>
        /// <paramref name="seconds"/> on, exactly (x = (x0 + (v0 + w x0) t) e^-wt).
        /// </summary>
        public void Step(float seconds)
        {
            if (seconds <= 0 || Rate <= 0) return;

            float w = Rate, fade = MathF.Exp(-w * seconds);
            var lead = V + X * w;
            (X, V) = ((X + lead * seconds) * fade, (V - lead * (w * seconds)) * fade);
            if (X.LengthSquared() < 1e-12f && V.LengthSquared() < 1e-10f) (X, V, Rate) = (Vector3.Zero, Vector3.Zero, 0);
        }
    }

    sealed class Shaken
    {
        public int[][] Shots = [];
        /// <summary>
        /// The body pushed (its space, units) and tipped (a turn as its axis times its angle), and each station's aim (turn, tilt).
        /// </summary>
        public Swing Push, Tip;
        public Swing[] Aims = [];
    }

    /// <summary>
    /// The most shots of one weapon one frame kicks for (a snapshot after a pause or a load).
    /// </summary>
    const int MostShots = 30;

    readonly Dictionary<VehicleId, Shaken> _vehicles = [];
    readonly Random _random = new();

    /// <summary>
    /// Once a frame: the shots since the last frame kick, and every swing goes on by <paramref name="seconds"/> of game time.
    /// </summary>
    internal void Step(IReadOnlyList<VehicleSnapshot> now, float seconds)
    {
        foreach (var v in now)
        {
            if (v.Destroyed || v.Stations.Length != v.Definition.Stations.Count)
            {
                _vehicles.Remove(v.Id);
                continue;
            }

            if (!_vehicles.TryGetValue(v.Id, out var shaken)) _vehicles[v.Id] = shaken = new Shaken();
            Kick(v, shaken);
            shaken.Push.Step(seconds);
            shaken.Tip.Step(seconds);
            for (int i = 0; i < shaken.Aims.Length; i++) shaken.Aims[i].Step(seconds);
        }
    }

    internal void Forget(IReadOnlySet<int> present) => _vehicles.KeepOnly(present, static k => k.Value);

    /// <summary>
    /// How the vehicle's body is drawn off its pose now: moved by <c>Offset</c> and turned by <c>Turn</c>, both in its own space.
    /// </summary>
    internal (Vector3 Offset, Quaternion Turn) Body(VehicleId id)
    {
        if (!_vehicles.TryGetValue(id, out var shaken)) return (Vector3.Zero, Quaternion.Identity);

        var tip = shaken.Tip.X;
        float angle = tip.Length();
        return (shaken.Push.X, angle > 1e-7f ? Quaternion.CreateFromAxisAngle(tip / angle, angle) : Quaternion.Identity);
    }

    /// <summary>
    /// Where the body of a vehicle at <paramref name="pose"/> is drawn: the recoil moves only that, its legs' feet stay where they stand.
    /// </summary>
    internal (Vector3 Position, Quaternion Rotation) Moved(VehicleId id, (Vector3 Position, Quaternion Rotation) pose)
    {
        var (pushed, tipped) = Body(id);
        return (pose.Position + Vector3.Transform(pushed, pose.Rotation), pose.Rotation * tipped);
    }

    /// <summary>
    /// How far station <paramref name="index"/>'s aim is drawn off its angles now (turn, tilt; radians).
    /// </summary>
    internal (float Yaw, float Pitch) Aim(VehicleId id, int index) =>
        _vehicles.TryGetValue(id, out var shaken) && index < shaken.Aims.Length ? (shaken.Aims[index].X.X, shaken.Aims[index].X.Y) : (0, 0);

    void Kick(VehicleSnapshot v, Shaken shaken)
    {
        var stations = v.Definition.Stations;
        if (!Fits(shaken, v))
        {
            shaken.Shots = [.. v.Stations.Select(s => s.Shots.ToArray())];
            shaken.Aims = new Swing[stations.Count];
            return;
        }

        for (int i = 0; i < stations.Count; i++)
        {
            var shots = v.Stations[i].Shots;
            for (int k = 0; k < shots.Length; k++)
            {
                int fired = shots[k] - shaken.Shots[i][k];
                shaken.Shots[i][k] = shots[k];
                if (fired <= 0 || k >= stations[i].Weapons.Count || stations[i].Weapons[k].Weapon.Recoil is not { } recoil) continue;

                fired = Math.Min(fired, MostShots);
                if (recoil.Kick > 0)
                {
                    var aim = Vector3.Zero;
                    for (int n = 0; n < fired; n++)
                        aim += new Vector3(recoil.Shake * Roll(), 1 + recoil.Shake * Roll(), 0) * recoil.Kick;
                    shaken.Aims[i].Kick(aim, 1 / recoil.KickSeconds);
                }

                if (recoil.Push > 0 || recoil.Tip > 0) Body(v, i, k, recoil, fired, shaken);
            }
        }
    }

    /// <summary>
    /// <paramref name="fired"/> shots of weapon <paramref name="k"/> of station <paramref name="index"/> push the body back along its barrel
    /// and tip it as a push at its place would.
    /// </summary>
    static void Body(VehicleSnapshot v, int index, int k, RecoilDefinition recoil, int fired, Shaken shaken)
    {
        var station = v.Definition.Stations[index];
        var frame = WeaponAiming.Weapon(station, k, v.Stations[index].Angles, WeaponAiming.Station(station.Definition));
        var back = -Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, frame));
        float rate = 1 / recoil.BodySeconds;
        shaken.Push.Kick(back * (recoil.Push * fired), rate);
        var axis = Vector3.Cross(frame.Translation, back);
        if (axis.LengthSquared() > 1e-6f) shaken.Tip.Kick(Vector3.Normalize(axis) * (recoil.Tip * fired), rate);
    }

    static bool Fits(Shaken shaken, VehicleSnapshot v)
    {
        if (shaken.Shots.Length != v.Stations.Length || shaken.Aims.Length != v.Stations.Length) return false;

        for (int i = 0; i < v.Stations.Length; i++)
            if (shaken.Shots[i].Length != v.Stations[i].Shots.Length) return false;

        return true;
    }

    float Roll() => _random.NextSingle() * 2 - 1;
}
