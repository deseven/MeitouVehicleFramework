using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What the display shows of a weapon (<see cref="StationView.Looks"/>, from <see cref="IVehicleWeapon.Look"/>): its spin (0 at rest to 1 at
/// full speed) and the shots a second it fires now (0: it does not fire).
/// </summary>
public readonly record struct WeaponLook(float Spin, float Rate)
{
    /// <summary>
    /// A number of its own for its <see cref="WeaponDefinition.Pose"/> (what it means is the weapon's: how far it is put away, say).
    /// </summary>
    public float Pose { get; init; }
    /// <summary>
    /// How many rounds it holds loaded, already taken from its ammunition: as it rises, its <see cref="WeaponDefinition.Mechanism"/> is heard
    /// loading one, and with any it is not out of ammunition though none is left to take (<see cref="WeaponStatus.NoAmmo"/>).
    /// </summary>
    public int Loads { get; init; }
    /// <summary>
    /// Whether it is being loaded and can't fire until it is (<see cref="WeaponStatus.Reloading"/>).
    /// </summary>
    public bool Loading { get; init; }

    public bool Firing => Rate > 0;
}

/// <summary>
/// A weapon's own way of being drawn (<see cref="WeaponDefinition.Pose"/>): display code of the mod's, run on the host thread for every
/// frame the weapon's station is drawn in. It only reads what it is given and decides nothing of the simulation.
/// </summary>
public interface IWeaponPose
{
    void Apply(ref WeaponPosing posing);
}

/// <summary>
/// What an <see cref="IWeaponPose"/> gets and may change of its station's carriage for a frame.
/// </summary>
public ref struct WeaponPosing
{
    readonly List<Meitou.Modding.ModMesh> _meshes;
    readonly Matrix4x4 _station;

    internal WeaponPosing(List<Meitou.Modding.ModMesh> meshes, in Matrix4x4 station, float value, float yaw, float pitch)
    {
        (_meshes, _station, Value, Yaw, Pitch, Moving) = (meshes, station, value, yaw, pitch, Matrix4x4.Identity);
    }

    /// <summary>
    /// The weapon's own number (<see cref="WeaponLook.Pose"/>), between the last tick's and this one's.
    /// </summary>
    public float Value { get; }
    /// <summary>
    /// The carriage's turn and tilt as they are drawn (radians): the station's, to change.
    /// </summary>
    public float Yaw, Pitch;
    /// <summary>
    /// Where everything of the carriage that moves (its turning and tilting parts, its weapons) is drawn, in the station's space: the
    /// identity, to change.
    /// </summary>
    public Matrix4x4 Moving;

    /// <summary>
    /// Draws <paramref name="part"/> as well, <paramref name="placed"/> in the station's space (after the part's own offset, turn and scale).
    /// </summary>
    public readonly void Draw(VehiclePart part, in Matrix4x4 placed)
    {
        var own = Matrix4x4.CreateScale(part.Scale) * Matrix4x4.CreateFromQuaternion(part.Rotation) * Matrix4x4.CreateTranslation(part.Offset);
        _meshes.Add(new Meitou.Modding.ModMesh(part.Mesh, own * placed * _station));
    }
}
