using System.Globalization;
using System.Numerics;
using System.Text;
using Meitou.Simulation.Combat;
using static VehicleFramework.Vehicles.CombatBook;
using static VehicleFramework.Vehicles.CombatLog;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What <see cref="CombatTrace"/> logs every <see cref="Ticks"/>, whatever happened: each crewed vehicle with its AI's view of the fight
/// (<c>sample</c>), the enemies after it (<c>chase</c>, <c>enemy</c>) and the damage that comes a little a tick (<c>vdamage</c> with a <c>span</c>).
/// </summary>
internal static class CombatSamples
{
    /// <summary>
    /// Ticks between samples.
    /// </summary>
    public const int Ticks = 30;

    /// <summary>
    /// The most enemies listed a vehicle a sample.
    /// </summary>
    const int EnemiesShown = 40;

    /// <summary>
    /// The rings the hostile characters round a vehicle are counted in, in metres outside its footprint.
    /// </summary>
    const float CloseMetres = 10, MidMetres = 30, FarMetres = 100;

    /// <summary>
    /// A crewed vehicle once a second: where and how it goes, its riders, and the hostile characters round it.
    /// </summary>
    public static void Sample(World world, VehicleSystem vehicles, Vehicle v)
    {
        var table = world.Characters;
        var (riders, aboard, down, gunners, fighting) = Riders(world, v);
        int reference = Reference(world, v, out var mine);
        int close = 0, mid = 0, far = 0, besieging = 0;
        float nearest = -1;
        for (int s = 0; s < table.HighWater && reference >= 0; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Medical.Incapacitated: false } cold || cold.Riding is not null || cold.Deck is not null) continue;

            float d = Gap(v, hot.Position);
            if (d > FarMetres || !CombatPicture.Enemies(world, vehicles, reference, mine!, s, cold)) continue;

            far++;
            if (d <= MidMetres) mid++;
            if (d <= CloseMetres) close++;
            if (cold.Besieging == v.Id) besieging++;
            if (nearest < 0 || d < nearest) nearest = d;
        }

        var line = Begin(world.Tick, "sample").I("v", v.Id.Value).S("def", v.Definition.Id).X("x", v.Position.X).X("y", v.Position.Y).X("z", v.Position.Z)
            .N("speed", v.GroundSpeed / Unit).N("fwd", v.Speed / Unit).N("heading", v.Yaw * 180 / MathF.PI).N("hp", Health(v))
            .B("broken", v.Broken).B("destroyed", v.Destroyed).B("held", v.Held).B("steer", v.Route.Steering)
            .X("gx", v.Route.Goal?.X ?? float.NaN).X("gz", v.Route.Goal?.Z ?? float.NaN).N("stuck", v.Route.Stuck).I("retries", v.Route.Retries)
            .I("aboard", aboard).I("deck", v.Aboard.Count).I("ridersdown", down).I("gunners", gunners).I("fighting", fighting).S("riders", riders)
            .I("h10", close).I("h30", mid).I("h100", far).I("besiege", besieging).N("nearest", nearest)
            .I("convoy", v.Convoy).S("role", vehicles.Columns.Role(v)).S("col", vehicles.Columns.Describe(v)).B("touch", v.Touching).I("touchv", v.TouchingVehicle);
        if (v.Combat is { Engaged: true } fight)
            line.S("ai", CombatSetting.Name(fight.Mode)).S("intent", Name(fight.Intent)).I("threats", fight.Picture.Threats)
                .N("aiv", fight.Plan?.Speed / Unit ?? 0).B("aiback", fight.Plan?.Reverse == true)
                .N("aifree", fight.Notes.Free / Unit).N("airough", fight.Notes.Roughest);
        // An air vehicle's: the height asked, how far the picture's middle is, and its turrets' reach from that height (metres).
        if (v.Combat is { Engaged: true, Plan: { Height: > 0 } air } aloft)
            line.N("aih", air.Height / Unit).N("aicrowd", Vector2.Distance(aloft.Picture.Centre, new Vector2(v.Position.X, v.Position.Z)) / Unit)
                .N("aireach", AirTactics.Reach(world, v, air.Height) / Unit).X("aicx", aloft.Hold.X).X("aicz", aloft.Hold.Y)
                .X("aiax", aloft.Anchor.X).X("aiaz", aloft.Anchor.Y);
        if (v.Walk is not null && v.Combat is { Engaged: true } held)
        {
            var seen = held.Notes.Sight;
            line.B("onopen", held.Notes.OnOpen).N("openahead", held.Notes.OpenAhead / Unit).B("armed", seen.Armed).S("unarmed", seen.Why).I("inarc", seen.InArcs)
                .I("behind30", seen.Behind).I("ring40", seen.Ringed).N("ringopen", seen.Open * 180 / MathF.PI).N("chasegap", seen.ChaseGap / Unit)
                .N("chasev", seen.Closing / Unit).N("backroom", seen.BackRoom / Unit).I("watched", held.Picture.Watched).I("others", held.Picture.Others).I("pursuers", seen.Pursuers).N("pursuitgap", seen.PursuitGap / Unit).B("pursued", held.Pursued)
                .N("pace", held.Notes.Pace / Unit).N("closing", held.Closing / Unit).N("anchor", Vector2.Distance(new Vector2(v.Position.X, v.Position.Z), new Vector2(held.Home.X, held.Home.Z)) / Unit);
        }
        if (v.Walk is { } walk) line.N("balance", walk.Balance).S("walk", walk.Fallen ? "fallen" : walk.Toppling ? "toppling" : walk.Rise > 0 ? "rising" : "up");
        if (v.Flight is { } flight) line.S("phase", flight.Phase.ToString()).N("above", flight.Above / Unit);
        line.End();
    }

    /// <summary>
    /// The riders of <paramref name="v"/> as the sample lists them (seat=id/up or down/fight/turret), and their counts.
    /// </summary>
    static (string List, int Aboard, int Down, int Gunners, int Fighting) Riders(World world, Vehicle v)
    {
        var table = world.Characters;
        var riders = new StringBuilder();
        int aboard = 0, down = 0, gunners = 0, fighting = 0;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (!table.TryResolveNext(v.Riders[s], out int slot) || table.Cold(slot) is not { } cold) continue;

            bool out_ = cold.Medical is { Incapacitated: true }, gun = v.Mans(s);
            aboard++;
            if (out_) down++;
            if (gun) gunners++;
            if (cold.InCombat) fighting++;
            riders.Append(riders.Length > 0 ? " " : "").Append(s.ToString(CultureInfo.InvariantCulture)).Append('=').Append(Id(v.Riders[s]))
                .Append(out_ ? "/down" : "/up").Append(cold.InCombat ? "/fight" : "").Append(gun ? "/turret" : "");
        }

        return (riders.ToString(), aboard, down, gunners, fighting);
    }

    /// <summary>
    /// The hostile characters whose fight target rides <paramref name="v"/> (or stands on its deck), nearest first, at most
    /// <see cref="EnemiesShown"/>: how they come at it.
    /// </summary>
    public static void Enemies(World world, CombatSystem combat, Vehicle v)
    {
        var table = world.Characters;
        var found = new List<(float D, int Slot)>();
        int chasers = 0, besiegers = 0;
        float farthest = 0;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Medical.Incapacitated: false } attacker) continue;

            int t = Target(world, combat, s);
            if (t < 0 || VehicleOf(table.Cold(t)) != v.Id.Value) continue;

            float d = Gap(v, hot.Position);
            chasers++;
            if (attacker.Besieging == v.Id) besiegers++;
            farthest = MathF.Max(farthest, d);
            if (d <= NearMetres) found.Add((d, s));
        }

        // Everyone whose fight is with it, however far: whether pursuers drop off.
        if (chasers > 0) Begin(world.Tick, "chase").I("v", v.Id.Value).I("n", chasers).I("besiege", besiegers).N("far", farthest).End();

        found.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : a.Slot.CompareTo(b.Slot));
        for (int k = 0; k < found.Count && k < EnemiesShown; k++)
        {
            var (d, s) = found[k];
            var hot = table.Next[s];
            var cold = table.Cold(s)!;
            var line = Begin(world.Tick, "enemy").I("v", v.Id.Value);
            Who(world, line, "id", table.IdOf(s), cold).N("d", d).N("rise", Rise(v, hot.Position)).N("speed", new Vector2(hot.Velocity.X, hot.Velocity.Z).Length() / Unit)
                .I("mode", hot.Mode).I("runspeed", cold.RunSpeed).B("crun", cold.CombatRunning).B("paused", cold.PursuitPaused)
                .B("siege", cold.Besieging == v.Id).S("task", ((Meitou.Simulation.Movement.CharacterTask)hot.Task).ToString())
                .B("path", (hot.Flags & (ushort)Meitou.Simulation.Movement.MoveFlags.AnyPath) != 0).X("gx", hot.Goal.X).X("gz", hot.Goal.Y)
                .N("goald", Gap(v, new Vector3(hot.Goal.X, hot.Position.Y, hot.Goal.Y))).B("ranged", CombatSystem.RangedCombatMode(cold)).End();
        }
    }

    /// <summary>
    /// The damage of the lasting causes since the last sample, a line each vehicle and cause.
    /// </summary>
    public static void Lasted(World world, VehicleSystem vehicles)
    {
        var lasting = Of(world).Lasting;
        foreach (var ((id, cause), amount) in lasting)
        {
            if (vehicles.Find(new VehicleId(id)) is not { } v) continue;

            Begin(world.Tick, "vdamage").I("v", id).S("cause", Name(cause)).N("amount", amount).N("hp", Health(v)).N("health", v.Definition.Health - v.Damage)
                .C("by", CharacterId.None).I("span", Ticks).End();
        }

        lasting.Clear();
    }
}
