using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The turrets of a vehicle's turret seats, drawn with the vehicle: each seat's turret building as it is built
/// (<see cref="ModMeshes.DrawBuilding"/>) at its place on the vehicle, its barrel turned as its gunner aims it (the turret's key is the seat's,
/// <see cref="TurretSeat.Key"/>); not those on the deck levels above the viewed one (<see cref="DeckCutaway"/>).
/// </summary>
sealed class TurretSeatDrawing(ModContext mod)
{
    internal void Draw(VehicleSnapshot v, Vector3 position, Quaternion rotation, int? viewed)
    {
        var seats = v.Definition.Seats;
        var vehicle = Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        for (int seat = 0; seat < seats.Count; seat++)
        {
            if (seats[seat].Turret is not { } turret || !DeckCutaway.Shows(v.Definition, seats[seat], viewed)) continue;

            var place = Matrix4x4.CreateRotationY(turret.Yaw) * Matrix4x4.CreateTranslation(turret.Position);
            string key = "turret " + v.Id.Value.ToString(CultureInfo.InvariantCulture) + " " + seat.ToString(CultureInfo.InvariantCulture);
            mod.Meshes.DrawBuilding(key, turret.Building, place * vehicle, TurretSeat.Key(v.Id, seat));
        }
    }
}
