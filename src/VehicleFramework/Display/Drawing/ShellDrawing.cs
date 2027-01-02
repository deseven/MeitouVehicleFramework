using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The shells in flight (<see cref="VehicleSnapshots"/>' <c>Shells</c>), drawn: each its parts (<see cref="ShellDefinition.Parts"/>) where it is
/// between the last two snapshots, +z along its flight, and its trail's effect kept on it while it flies (<see cref="ShellDefinition.Trail"/>,
/// on a tracked anchor of its own that the effect follows). Display only, by the frame.
/// </summary>
sealed class ShellDrawing(ModContext mod)
{
    /// <summary>
    /// The seconds a trail is kept up for at each renewal: it lapses by itself soon after its shell is gone.
    /// </summary>
    const float TrailHold = 0.2f;

    readonly List<ModMesh> _meshes = [];
    readonly Dictionary<int, ShellView> _before = [];

    internal void Draw(ModFrame frame)
    {
        _before.Clear();
        foreach (var s in frame.PreviousSnapshot.Shells) _before[s.Id] = s;

        _meshes.Clear();
        foreach (var shell in frame.Snapshot.Shells)
        {
            var then = _before.GetValueOrDefault(shell.Id);
            var at = then is null ? shell.Position : Vector3.Lerp(then.Position, shell.Position, frame.Alpha);
            var velocity = then is null ? shell.Velocity : Vector3.Lerp(then.Velocity, shell.Velocity, frame.Alpha);
            var pose = Along(velocity) * Matrix4x4.CreateTranslation(at);
            foreach (var part in shell.Definition.Parts)
                _meshes.Add(new ModMesh(part.Mesh, Matrix4x4.CreateScale(part.Scale) * Matrix4x4.CreateFromQuaternion(part.Rotation)
                    * Matrix4x4.CreateTranslation(part.Offset) * pose));

            if (shell.Definition.Trail is { } trail)
                mod.KeepEffect(trail, EffectAnchor.Tracked("shell " + shell.Id.ToString(CultureInfo.InvariantCulture), Vector3.Transform(shell.Definition.TrailFrom, pose)), TrailHold);
        }

        if (_meshes.Count > 0) mod.Meshes.Draw("shells", _meshes);
    }

    /// <summary>
    /// The turn that lays +z along <paramref name="velocity"/> (no turn for none).
    /// </summary>
    static Matrix4x4 Along(Vector3 velocity)
    {
        if (velocity.LengthSquared() < 1e-6f) return Matrix4x4.Identity;

        var forward = Vector3.Normalize(velocity);
        var up = MathF.Abs(forward.Y) > 0.99f ? Vector3.UnitX : Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(up, forward));
        up = Vector3.Cross(forward, right);
        return new Matrix4x4(right.X, right.Y, right.Z, 0, up.X, up.Y, up.Z, 0, forward.X, forward.Y, forward.Z, 0, 0, 0, 0, 1);
    }
}
