using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// One kept effect whose particles move with its vehicle or are left beside it, carried on after it stops throwing. An effect that is simply ended
/// leaves its particles hanging in the world where it last was: the engine moves a kept effect only while it emits, and cannot stop only the
/// emission. So a layer that stops is kept for as long as its particles live (<see cref="Coast"/>), at a size too small to see
/// (<see cref="Quiet"/>): what it still emits is invisible and what it threw lives out as it was (but that it stops growing: the size scales the
/// growth too).
/// It plays on one of two tracked points (generations): a kept effect whose tint changes is restarted by the engine, which would leave the
/// particles it threw behind, so a new tint starts on the other point while the old one is carried on in its own tint until its particles are gone.
/// </summary>
sealed class CarriedLayer
{
    /// <summary>
    /// How long a layer that stopped throwing is carried on (seconds): past its systems' longest particle life (1 s), so nothing it threw is left
    /// when it ends. The size it is carried at, too small for what it still emits to be seen.
    /// </summary>
    internal const float Coast = 1.25f, Quiet = 1e-3f;

    /// <summary>
    /// A layer's effect this frame: kept up throwing, carried on quietly, or ended.
    /// </summary>
    internal enum Act { Throw, Carry, End }

    /// <summary>
    /// Each generation's tint and how long it is still carried (infinite while it throws); null: none plays there.
    /// </summary>
    readonly (Vector3 Tint, float Left)?[] _plays = new (Vector3, float)?[2];
    int _current;

    /// <summary>
    /// Whether nothing plays on either point.
    /// </summary>
    internal bool Idle => _plays[0] is null && _plays[1] is null;

    /// <summary>
    /// The frame's step, <paramref name="seconds"/> of game time after the last: what each generation does, into <paramref name="acts"/>
    /// (cleared first) with the tint it plays in.
    /// </summary>
    internal void Step(bool throws, Vector3 tint, float seconds, List<(int Generation, Act Act, Vector3 Tint)> acts)
    {
        acts.Clear();
        if (throws && _plays[_current] is { } playing && playing.Tint != tint)
        {
            _plays[_current] = playing with { Left = MathF.Min(playing.Left, Coast + seconds) };
            _current ^= 1;
            // Two changes of tint within a carry: the oldest goes.
            if (_plays[_current] is { } oldest) acts.Add((_current, Act.End, oldest.Tint));
            _plays[_current] = null;
        }

        for (int g = 0; g < 2; g++)
        {
            if (g == _current && throws)
            {
                _plays[g] = (tint, float.PositiveInfinity);
                acts.Add((g, Act.Throw, tint));
                continue;
            }
            if (_plays[g] is not { } play) continue;

            float left = float.IsPositiveInfinity(play.Left) ? Coast : play.Left - seconds;
            if (left > 0)
            {
                _plays[g] = play with { Left = left };
                acts.Add((g, Act.Carry, play.Tint));
            }
            else
            {
                _plays[g] = null;
                acts.Add((g, Act.End, play.Tint));
            }
        }
    }

    /// <summary>
    /// Ends whatever plays (its vehicle is gone).
    /// </summary>
    internal void End(List<(int Generation, Act Act, Vector3 Tint)> acts)
    {
        acts.Clear();
        for (int g = 0; g < 2; g++)
            if (_plays[g] is { } play) acts.Add((g, Act.End, play.Tint));
        _plays[0] = _plays[1] = null;
    }
}

/// <summary>
/// An effect's layers on all vehicles, each by its key: stepped every frame by whoever keeps them, let go of once their particles are gone.
/// <paramref name="vehicle"/> says whose a key is, <paramref name="play"/> how it plays (its system and tracked point).
/// </summary>
sealed class CarriedLayers<TKey>(Func<TKey, VehicleId> vehicle, CarriedLayers<TKey>.Player play) where TKey : notnull
{
    /// <summary>
    /// Keeps the layer's effect on its tracked point of this generation at <paramref name="size"/>, or ends it there (null).
    /// </summary>
    internal delegate void Player(TKey key, int generation, Vector3 point, Quaternion turn, float? size, Vector3 tint);

    readonly Dictionary<TKey, CarriedLayer> _layers = [];
    readonly List<(int Generation, CarriedLayer.Act Act, Vector3 Tint)> _acts = [];

    /// <summary>
    /// Whether any vehicle has a layer throwing or carried on.
    /// </summary>
    internal bool Any => _layers.Count > 0;

    internal bool Has(VehicleId id) => _layers.Keys.Any(k => vehicle(k) == id);

    /// <summary>
    /// A layer's frame, <paramref name="seconds"/> of game time after the last: thrown at <paramref name="size"/>, else carried on where its vehicle
    /// has taken it until its particles are gone.
    /// </summary>
    internal void Step(TKey key, bool throws, Vector3 point, Quaternion turn, float size, Vector3 tint, float seconds)
    {
        if (!_layers.TryGetValue(key, out var layer))
        {
            if (!throws) return;
            _layers[key] = layer = new CarriedLayer();
        }

        layer.Step(throws, tint, seconds, _acts);
        Play(key, point, turn, size);
        if (layer.Idle) _layers.Remove(key);
    }

    /// <summary>
    /// Ends the layers of the vehicles not <paramref name="present"/>.
    /// </summary>
    internal void EndGone(IReadOnlySet<VehicleId> present)
    {
        foreach (var key in _layers.Keys.Where(k => !present.Contains(vehicle(k))).ToArray())
        {
            _layers[key].End(_acts);
            Play(key, default, default, 1);
            _layers.Remove(key);
        }
    }

    void Play(TKey key, Vector3 point, Quaternion turn, float size)
    {
        foreach (var (generation, act, tint) in _acts)
            play(key, generation, point, turn, act switch { CarriedLayer.Act.Throw => size, CarriedLayer.Act.Carry => CarriedLayer.Quiet, _ => null }, tint);
    }
}
