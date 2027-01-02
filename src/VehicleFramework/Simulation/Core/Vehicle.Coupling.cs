namespace VehicleFramework.Vehicles;

/// <summary>
/// What tows a vehicle and what it tows (<see cref="VehicleCouplings"/>).
/// </summary>
internal sealed partial class Vehicle
{
    /// <summary>
    /// Its link to the vehicle that tows it (null: none does).
    /// </summary>
    internal Coupling? Coupling { get; set; }
    /// <summary>
    /// The vehicle it tows (null: none): the other side of that one's <see cref="Coupling"/>, which a save has.
    /// </summary>
    internal Vehicle? Towing { get; set; }
    /// <summary>
    /// Whether another vehicle tows it: it goes where that one does, whoever sits at its wheel.
    /// </summary>
    internal bool Towed => Coupling is not null;
    /// <summary>
    /// The vehicle that pulls the train it is in: itself when nothing tows it.
    /// </summary>
    internal Vehicle Head
    {
        get
        {
            var v = this;
            while (v.Coupling is { } coupling) v = coupling.Ahead;
            return v;
        }
    }
    /// <summary>
    /// The train it is in, of it alone when it is coupled to nothing.
    /// </summary>
    internal Train Train => new(Head);
    /// <summary>
    /// The one of it and those it tows that is plugged in (<see cref="VehicleCharging"/>; null: none).
    /// </summary>
    internal Vehicle? PluggedIn
    {
        get
        {
            var v = this;
            while (v is { Plug: null }) v = v.Towing;
            return v;
        }
    }
    /// <summary>
    /// Whether it is coupled to another vehicle, ahead of it or behind.
    /// </summary>
    internal bool InTrain => Coupling is not null || Towing is not null;
    /// <summary>
    /// Where a drawbar that steers (<see cref="DrawbarDefinition.Steers"/>) points, and the axle with it (radians about its up, positive toward +x): at
    /// the hitch, or where it was left. Always 0 for any other. Saved and hashed where it isn't 0.
    /// </summary>
    internal float DrawbarTurn;
    /// <summary>
    /// How far its drawbar is raised from where it is modelled (radians): shown only, so a loaded one's is found again.
    /// </summary>
    internal float DrawbarTilt;
}
