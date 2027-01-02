namespace VehicleFramework.Vehicles;

/// <summary>
/// The casualty counter's rule, apart from the world (<see cref="CasualtyWatch"/> decides which downs and deaths are the player's enemies' near
/// the fight): a fight starts the count from 0, each counted knockout adds one (one who gets up and goes down again counts again), and a
/// counted death adds one unless that character was already down, counted or not. Not precise on purpose: it reports, it decides nothing.
/// </summary>
internal sealed class CasualtyTally
{
    /// <summary>
    /// Who is down now, counted or not: their death is not a new casualty.
    /// </summary>
    readonly HashSet<CharacterId> _down = [];

    /// <summary>
    /// The fights started so far (0: none yet), whether one is on and its casualties (the last fight's once it is over).
    /// </summary>
    public int Fight { get; private set; }
    public bool Fighting { get; private set; }
    public int Count { get; private set; }

    /// <summary>
    /// Whether a fight is on now: one that was not starts a new fight at 0.
    /// </summary>
    public void Fights(bool on)
    {
        if (on && !Fighting) (Fight, Count) = (Fight + 1, 0);
        Fighting = on;
    }

    /// <summary>
    /// <paramref name="who"/> went down; <paramref name="counted"/>: one of the casualties a fight counts.
    /// </summary>
    public void KnockedOut(CharacterId who, bool counted)
    {
        if (_down.Add(who) && counted && Fighting) Count++;
    }

    /// <summary>
    /// <paramref name="who"/> got up.
    /// </summary>
    public void WokeUp(CharacterId who) => _down.Remove(who);

    /// <summary>
    /// <paramref name="who"/> died; <paramref name="counted"/> as for <see cref="KnockedOut"/>.
    /// </summary>
    public void Died(CharacterId who, bool counted)
    {
        if (!_down.Remove(who) && counted && Fighting) Count++;
    }
}
