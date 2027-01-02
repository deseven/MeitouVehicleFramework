using Meitou.Game.Host.Input;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The test keys (Z and X by default), which act only with Shift held so that nobody presses them by accident: the vehicle
/// <paramref name="selected"/>, else each vehicle a selected character rides or stands on the deck of, is broken (damaged down to
/// <see cref="VehicleDefinition.BrokenAt"/>; nothing for one broken already) or destroyed; with Ctrl held too, 5 s of game time
/// later. Nothing while <see cref="VehicleDebug"/> is off.
/// </summary>
sealed class TestKeys(Func<VehicleId?> selected)
{
    /// <summary>
    /// The game seconds after which a vehicle is hit with Ctrl held.
    /// </summary>
    const float FuseSeconds = 5;

    /// <summary>
    /// The health, as a share of the vehicle's full health, a test break takes it under the breaking line by.
    /// </summary>
    const float BreakMargin = 0.01f;

    /// <summary>
    /// The vehicles a test key lit with Ctrl and Shift: the game seconds each has left and what happens then.
    /// </summary>
    readonly Dictionary<VehicleId, (float Left, bool Destroy)> _fuses = [];
    int _world;

    internal void Register(ModContext mod)
    {
        mod.AddKeyAction("test-break", "Break vehicle (test, Shift; +Ctrl: in 5 s)", context => Press(context, destroy: false), Key.Z);
        mod.AddKeyAction("test-destroy", "Destroy vehicle (test, Shift; +Ctrl: in 5 s)", context => Press(context, destroy: true), Key.X);
    }

    void Press(ModKeyContext context, bool destroy)
    {
        if (!VehicleDebug.On || !context.Shift) return;

        foreach (var v in context.Snapshot.Vehicles)
        {
            bool picked = selected() is { } id ? v.Id == id : context.Selected.Any(c => v.Riders.Contains(c) || v.Aboard.Contains(c));
            if (!picked || v.Destroyed) continue;

            if (context.Ctrl) _fuses[v.Id] = (FuseSeconds, destroy);
            else if (Hit(v, destroy, context.Tick) is { } hit) context.Enqueue(hit);
        }
    }

    /// <summary>
    /// The damage that breaks or destroys <paramref name="v"/>; null for none to deal; for <paramref name="tick"/>.
    /// </summary>
    internal static DamageVehicle? Hit(VehicleSnapshot v, bool destroy, long tick)
    {
        float health = v.Definition.Health, damage = destroy ? health : (v.Health - (1 - v.Definition.BrokenAt)) * health + BreakMargin * health;
        return v.Destroyed || !destroy && v.Broken || damage <= 0 ? null : new DamageVehicle(v.Id, damage) { Tick = tick };
    }

    /// <summary>
    /// Once a frame: the fuses burn by the game's seconds, and hit when they are through.
    /// </summary>
    internal void Update(ModFrame frame, ModContext mod)
    {
        // Ids start over in another world: a fuse lit in the last one goes out.
        if (_world != frame.WorldNumber)
        {
            _fuses.Clear();
            _world = frame.WorldNumber;
        }

        if (_fuses.Count == 0 || frame.Paused) return;

        foreach (var (id, (left, destroy)) in _fuses.ToArray())
        {
            float now = left - (float)(frame.Seconds * frame.Speed);
            if (now > 0)
            {
                _fuses[id] = (now, destroy);
                continue;
            }

            _fuses.Remove(id);
            if (frame.Snapshot.Vehicles.FirstOrDefault(v => v.Id == id) is { } v && Hit(v, destroy, mod.Tick) is { } hit) mod.Enqueue(hit);
        }
    }
}
