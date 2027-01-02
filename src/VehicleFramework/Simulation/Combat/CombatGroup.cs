using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles that fight together (<see cref="CombatState.Group"/>: one order's convoy), as of this tick's looks: its members in the order of
/// the vehicles, the last tick any of them saw a threat (the group is in a fight while any member is, and calm only when all are), and its
/// shape: the middle of its members, the middle of the threats they see and the axis from the one to the other (<see cref="GroundTactics"/>:
/// assault vehicles go in along it, range vehicles hold an arc on the group's side, avoiding ones hold behind it), and its anchor, where its
/// members belong (the soft leash's). Found again every tick.
/// </summary>
internal sealed class CombatGroup
{
    public readonly List<Vehicle> Members = [];
    /// <summary>
    /// Every vehicle of the group on the ground, fighting or not (one out of the AI's hands: tipped, broken, without a driver, a wreck): what
    /// its members keep their ways off (<see cref="GroundHeadings.Mates"/>). Counted among the members only, a standing one was charged through.
    /// </summary>
    public readonly List<Vehicle> Bodies = [];
    public long ThreatTick = long.MinValue;
    public Vector2 Centre, Enemy, Axis = Vector2.UnitY, Anchor;

    /// <summary>
    /// Whether any member has hostiles in its own picture, driven by the AI or the player (else <see cref="Enemy"/> and <see cref="Axis"/>
    /// mean nothing): a member with none of its own goes back to its place in the group's fight.
    /// </summary>
    public bool Facing;

    public void Clear()
    {
        Members.Clear();
        Bodies.Clear();
        (ThreatTick, Facing) = (long.MinValue, false);
    }

    public void Add(Vehicle v) => Members.Add(v);

    /// <summary>
    /// The pooled threat and the shape, once every member has looked.
    /// </summary>
    public void Settle()
    {
        if (Members.Count == 0) return;

        // The middle is of the members the AI drives or that stand: one driven by the player's order or by a mod is no part of the group's shape.
        Vector2 all = Vector2.Zero, live = Vector2.Zero, enemy = Vector2.Zero, anchor = Vector2.Zero;
        int lives = 0, seen = 0, anchored = 0;
        foreach (var v in Members)
        {
            var at = new Vector2(v.Position.X, v.Position.Z);
            all += at;
            if (v.Combat is not { } state)
            {
                (live, lives) = (live + at, lives + 1);
                continue;
            }

            if (!(state.Engaged ? state.PlayerDrives || v.Claim is not null : VehicleCombat.Ordered(v))) (live, lives) = (live + at, lives + 1);
            if (state.HasHome) (anchor, anchored) = (anchor + new Vector2(state.Home.X, state.Home.Z), anchored + 1);
            ThreatTick = Math.Max(ThreatTick, state.ThreatTick);
            if (state.Picture.Count == 0) continue;

            enemy += state.Picture.Centre;
            seen++;
        }

        Centre = lives > 0 ? live / lives : all / Members.Count;
        Anchor = anchored > 0 ? anchor / anchored : Centre;
        Facing = seen > 0;
        if (!Facing) return;

        Enemy = enemy / seen;
        var axis = Enemy - Centre;
        Axis = axis.LengthSquared() > 1 ? Vector2.Normalize(axis) : Vector2.UnitY;
    }
}
