using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The buildings stowed on a vehicle's closed deck, drawn with the vehicle: the engine leaves a stowed building out of
/// the static world, so each is drawn as its building's look (<see cref="ModMeshes.DrawBuilding"/>) where it stands on the deck, moved with the
/// vehicle's pose of the frame; not those on the levels above the viewed one (<see cref="DeckCutaway.ShowsCargo"/>).
/// </summary>
sealed class CargoDrawing(ModContext mod)
{
    internal void Draw(WorldSnapshot snapshot, VehicleSnapshot v, Vector3 position, Quaternion rotation, int? viewed)
    {
        var vehicle = Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        foreach (var site in snapshot.Buildings)
        {
            if (!site.Stowed || site.Carrier is not { } carrier || VehicleState.Vehicle(carrier) != v.Id) continue;
            if (!DeckCutaway.ShowsCargo(VehicleState.Level(carrier), viewed)) continue;

            var onDeck = Matrix4x4.CreateFromQuaternion(site.CarriedTurn) * Matrix4x4.CreateTranslation(site.CarriedAt);
            mod.Meshes.DrawBuilding("cargo " + site.Id, site.Record, onDeck * vehicle);
        }
    }
}
