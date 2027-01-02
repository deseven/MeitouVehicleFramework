using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a mode's planner sees: the world, the vehicle, its combat state and picture, the ground map of what it gets over (null: none) and the
/// group it fights with (null: alone) and the one whose vehicles it keeps its ways off (null: no other, <see cref="GroundHeadings.Mates"/>).
/// </summary>
internal readonly record struct TacticContext(World World, Vehicle Vehicle, CombatState State, CombatPicture Picture, GroundMap? Map,
    CombatGroup? Group = null, CombatGroup? Kin = null)
{
    public Vector2 At => new(Vehicle.Position.X, Vehicle.Position.Z);
    public Vector2 Forward => Vector2.Normalize(new Vector2(Vehicle.Forward.X, Vehicle.Forward.Z) + new Vector2(0, 1e-6f));
    /// <summary>
    /// The direction from it to <paramref name="to"/>; zero where it is there.
    /// </summary>
    public Vector2 Toward(Vector2 to) => (to - At).LengthSquared() > 1 ? Vector2.Normalize(to - At) : Vector2.Zero;
    public long Ticks(float seconds) => (long)MathF.Round(seconds / World.TickSeconds);
    /// <summary>
    /// The heading it holds to now (<see cref="Hold"/>; zero: none), for a planner to score headings by how well they keep it.
    /// </summary>
    public Vector2 Held => World.Tick < State.HoldUntil ? State.Hold : Vector2.Zero;
    /// <summary>
    /// Takes <paramref name="dir"/> as the heading held for <paramref name="seconds"/>, once the last one's time is over or it is another heading;
    /// the same one (<see cref="GroundHeadings.SameHeading"/>) leaves the time running, so that a better way is looked for again at its end.
    /// </summary>
    public void Hold(Vector2 dir, float seconds)
    {
        if (World.Tick >= State.HoldUntil || Vector2.Dot(dir, State.Hold) < GroundHeadings.SameHeading) (State.Hold, State.HoldUntil) = (dir, World.Tick + Ticks(seconds));
    }

    /// <summary>
    /// Where the vehicle belongs: its group's anchor, else its own (<see cref="CombatState.Home"/>).
    /// </summary>
    public Vector2 Anchor => Group is { } g ? g.Anchor : new Vector2(State.Home.X, State.Home.Z);
    public bool Anchored => Group is not null || State.HasHome;
    /// <summary>
    /// Whether it has no hostile of its own in sight while its group's others have: it goes back to its place in the group's fight.
    /// </summary>
    public bool Idle => Picture.Count == 0 && Group is { Facing: true };
}
