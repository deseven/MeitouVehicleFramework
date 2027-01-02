using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a body balanced on its wheels gives to what its tyres push across: pushed all to one side it mostly rolls over them (its weight
/// stands high over the line they touch on), pushed against each other they turn it. <paramref name="Slip"/> is the wheels' slide
/// across in the middle, and each tyre takes out <paramref name="Slide"/> of that and <paramref name="Turn"/> of its own difference
/// from it. Taken for the whole mass's, their hold overshot the slip about three times over in every step: the tyres shook from side
/// to side on all their grip, with none left to brake or steer on, and a motorcycle on rough ground fell every kilometre.
/// </summary>
internal readonly record struct SideGive(float Slip, float Slide, float Turn)
{
    /// <summary>
    /// A body its wheels hold upright: each tyre takes its own slip.
    /// </summary>
    public static readonly SideGive None = new(0, 1, 1);

    /// <summary>
    /// The slip a tyre sliding <paramref name="sideways"/> across takes for its hold.
    /// </summary>
    public float Held(float sideways) => Slip * Slide + (sideways - Slip) * Turn;

    /// <summary>
    /// The give of <paramref name="v"/>'s body on the <paramref name="contacts"/> its wheels have now.
    /// </summary>
    public static SideGive Of(Vehicle v, in BodyFrame frame, in BodyInertia inertia, ReadOnlySpan<WheelContact?> contacts)
    {
        float parts = 0, slip = 0, middle = 0, spread = 0, arm = 0;
        for (int i = 0; i < contacts.Length; i++)
        {
            if (contacts[i] is not { } contact) continue;

            float part = v.Definition.Wheels[i].Share;
            var along = Vector3.Transform(frame.Forward, Quaternion.CreateFromAxisAngle(frame.Up, v.Wheels[i].Steer));
            var across = Vector3.Normalize(Vector3.Cross(contact.Normal, along));
            var at = frame.Local(contact.Point) - v.Definition.CentreOfMass;
            parts += part;
            slip += part * Vector3.Dot(frame.At(contact.Point) - contact.Moving, across);
            (middle, spread, arm) = (middle + part * at.Z, spread + part * at.Z * at.Z, arm - part * at.Y);
        }

        if (parts <= 0) return None;

        (slip, middle, spread, arm) = (slip / parts, middle / parts, spread / parts, arm / parts);
        spread -= middle * middle;
        float roll = v.Mass * inertia.InverseInertiaTensor.ZZ, yaw = v.Mass * inertia.InverseInertiaTensor.YY;
        return new(slip, 1 / (1 + arm * arm * roll + middle * middle * yaw), 1 / MathF.Max(1, spread * yaw));
    }
}
