using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// An air vehicle's rotors and propellers as drawn: how far each has turned, kept from frame to frame.
/// </summary>
sealed class RotorTurns
{
    /// <summary>
    /// The most a rotor is drawn turning in one frame, as a share of the angle between two of its blades: past half of it the blades
    /// seem to stand or turn backwards.
    /// </summary>
    internal const float RotorStep = 0.38f;

    /// <summary>
    /// A propeller's speed by what is asked of it (<see cref="RotorDrive.Thrust"/>, <see cref="RotorDrive.Turn"/>): it stands
    /// while less than <see cref="PropellerFrom"/> of its most is asked, turns at <see cref="PropellerLeast"/> of its speed at
    /// least once it runs, and takes <see cref="PropellerSeconds"/> to run up, down or over to the other way.
    /// </summary>
    internal const float PropellerFrom = 0.08f, PropellerLeast = 0.35f, PropellerSeconds = 1.2f;

    /// <summary>
    /// How far each drawn rotor has turned (radians), by vehicle and rotor.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Rotor), float> _turned = [];
    readonly Dictionary<(int Vehicle, int Rotor), float> _propellers = [];

    /// <summary>
    /// An air vehicle's rotors: each turned on about its axis by this frame's share of its speed.
    /// </summary>
    internal void Draw(VehicleSnapshot now, VehicleSnapshot? before, float alpha, float seconds, Vector3 position, Quaternion rotation, List<VehiclePiece> into)
    {
        if (now.Definition.Flight is not { Rotors.Count: > 0 } flight || now.Flight is not { } state) return;

        float Mixed(Func<FlightView, float> of) => before?.Flight is { } was ? float.Lerp(of(was), of(state), alpha) : of(state);
        for (int r = 0; r < flight.Rotors.Count; r++)
        {
            var rotor = flight.Rotors[r];
            float speed = rotor.Drive == RotorDrive.Lift ? Mixed(f => f.Rotor) : Propeller(now.Id.Value, r, Mixed(f => rotor.Drive == RotorDrive.Thrust ? f.Thrust : f.Turn), seconds);
            float most = RotorStep * MathF.Tau / Math.Max(1, rotor.Blades);
            float step = Math.Clamp(rotor.Rpm / 60 * MathF.Tau * speed * seconds, -most, most);
            float angle = (_turned.GetValueOrDefault((now.Id.Value, r)) + step) % MathF.Tau;
            _turned[(now.Id.Value, r)] = angle;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(rotor.Axis), angle);
            into.Add(new VehiclePiece(rotor.Mesh, 1, rotation * turn, position + Vector3.Transform(rotor.Position, rotation)));
        }
    }

    float Propeller(int vehicle, int rotor, float asked, float seconds)
    {
        float size = MathF.Abs(asked);
        float target = size < PropellerFrom ? 0 : MathF.Sign(asked) * (PropellerLeast + (1 - PropellerLeast) * MathF.Min(1, size));
        float has = _propellers.GetValueOrDefault((vehicle, rotor));
        has += Math.Clamp(target - has, -seconds / PropellerSeconds, seconds / PropellerSeconds);
        return _propellers[(vehicle, rotor)] = has;
    }

    internal void Forget(IReadOnlySet<int> present)
    {
        _turned.KeepOnly(present, static k => k.Vehicle);
        _propellers.KeepOnly(present, static k => k.Vehicle);
    }
}
