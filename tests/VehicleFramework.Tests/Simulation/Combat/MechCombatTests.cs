using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A walker's combat AI with weapons: what it reads of its arcs and the hostiles round it (<see cref="MechSight"/>), and its mode by whether it
/// is armed (<see cref="CombatChoice"/>), held through a short spell without a weapon.
/// </summary>
public class MechCombatTests
{
    const float Degree = MathF.PI / 180;

    /// <summary>
    /// Two arms as the MWP1 has them: each 85 degrees out to its own side and 28 across the nose, 80 m.
    /// </summary>
    static readonly FireArc[] Arms = [new(-85 * Degree, 28 * Degree, 800), new(-28 * Degree, 85 * Degree, 800)];

    static Hostile Melee(float x, float z, float gap, Vector2 velocity = default, bool ranged = false) =>
        new(0, new Vector2(x, z), gap, true, false, ranged, velocity);

    [Fact]
    public void BothArmsBearAcrossTheNoseOneOutToItsSideNoneBehind()
    {
        Assert.Equal(2, MechSight.Covering(Arms, 0, 100));
        Assert.Equal(1, MechSight.Covering(Arms, 60 * Degree, 100));
        Assert.Equal(1, MechSight.Covering(Arms, -60 * Degree, 100));
        Assert.Equal(0, MechSight.Covering(Arms, 120 * Degree, 100));
        Assert.Equal(0, MechSight.Covering(Arms, MathF.PI, 100));
        Assert.Equal(0, MechSight.Covering(Arms, 0, 900));
        Assert.True(new FireArc(-MathF.PI, MathF.PI, 100).Holds(MathF.PI - 0.01f, 50));
    }

    [Fact]
    public void OnlyMeleeHostilesNearAndOutsideEveryArcAreAtItsBack()
    {
        Hostile[] round = [Melee(0, -100, 80), Melee(0, 100, 80), Melee(0, -100, 80, ranged: true), Melee(0, -500, 480)];
        Assert.Equal(1, MechSight.Behind(Arms, round, Vector2.Zero, 0, MechSight.BehindReach));
        Assert.Equal(3, MechSight.InArcs(Arms, round, Vector2.Zero, MathF.PI));
    }

    [Fact]
    public void TheRingsWidestOpenSectorIsBetweenItsNeighbours()
    {
        Hostile[] half = [Melee(100, 0, 90), Melee(0, 100, 90), Melee(-100, 0, 90)];
        var (count, open) = MechSight.Ring(half, Vector2.Zero, MechSight.RingReach);
        Assert.Equal(3, count);
        Assert.Equal(MathF.PI, open, 3);

        Hostile[] round = [.. Enumerable.Range(0, 8).Select(k => Melee(100 * MathF.Sin(k * MathF.PI / 4), 100 * MathF.Cos(k * MathF.PI / 4), 90))];
        Assert.Equal(MathF.PI / 4, MechSight.Ring(round, Vector2.Zero, MechSight.RingReach).Open, 3);
        Assert.Equal(MathF.Tau, MechSight.Ring([Melee(100, 0, 90)], Vector2.Zero, MechSight.RingReach).Open, 3);
    }

    [Fact]
    public void AWalkerFightsArmedAndAvoidsOnlyAfterAWhileWithoutAWeapon()
    {
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        float dwell = CombatChoice.DwellSeconds + 1;

        Assert.Equal(CombatMode.MechArmed, CombatChoice.Choose(walker, CombatMode.None, 0, unarmed: 0).Mode);
        Assert.Equal(CombatMode.MechAvoid, CombatChoice.Choose(walker, CombatMode.None, 0, unarmed: 0.3f).Mode);
        Assert.Equal(CombatMode.MechArmed, CombatChoice.Choose(walker, CombatMode.MechArmed, dwell, CombatChoice.UnarmedSeconds - 1).Mode);
        var (mode, why) = CombatChoice.Choose(walker, CombatMode.MechArmed, dwell, CombatChoice.UnarmedSeconds + 1, MechSight.Unarmed(sim.World, walker));
        Assert.Equal(CombatMode.MechAvoid, mode);
        Assert.Equal("no weapon", why);
        Assert.Equal(CombatMode.MechArmed, CombatChoice.Choose(walker, CombatMode.MechAvoid, dwell, 0).Mode);
    }

    static readonly MechForecast.Mover Walker = new(0.8f, 40, 0);

    /// <summary>
    /// <paramref name="count"/> pursuers in a row across <paramref name="bearing"/> (radians, world: atan2 of x over z) at
    /// <paramref name="distance"/> (units) from the origin, running at it at 7.8 m/s.
    /// </summary>
    static Hostile[] Pack(float bearing, float distance, int count = 5)
    {
        var way = new Vector2(MathF.Sin(bearing), MathF.Cos(bearing));
        var across = new Vector2(way.Y, -way.X);
        return [.. Enumerable.Range(0, count).Select(k =>
        {
            var at = way * distance + across * ((k - (count - 1) / 2f) * 30);
            return Melee(at.X, at.Y, at.Length() - 20, -Vector2.Normalize(at) * 78);
        })];
    }

    [Fact]
    public void APursuerIsAMeleeHostileComingAtItWithinReachOrAtItsBody()
    {
        Assert.Equal(1, MechSight.Pursuit([Melee(0, 300, 280, new Vector2(0, -60))], Vector2.Zero).Count);
        Assert.Equal(0, MechSight.Pursuit([Melee(0, 300, 280, new Vector2(0, 60))], Vector2.Zero).Count);
        Assert.Equal(0, MechSight.Pursuit([Melee(0, 300, 280, new Vector2(60, 0))], Vector2.Zero).Count);
        Assert.Equal(0, MechSight.Pursuit([Melee(0, 300, 280, new Vector2(0, -60), ranged: true)], Vector2.Zero).Count);
        Assert.Equal(0, MechSight.Pursuit([Melee(0, 700, 680, new Vector2(0, -60))], Vector2.Zero).Count);
        Assert.Equal(1, MechSight.Pursuit([Melee(0, 700, 680, new Vector2(0, -60))], Vector2.Zero, 700).Count);
        var (count, gap) = MechSight.Pursuit([Melee(0, 40, 20), Melee(0, -300, 280, new Vector2(0, 60))], Vector2.Zero);
        Assert.Equal(2, count);
        Assert.Equal(20, gap);
    }

    [Fact]
    public void BackingFromAPackAheadFasterThanItRunsKeepsItInItsArcsAndOffItsBody()
    {
        var pack = Pack(0, 300);
        var standing = MechForecast.Predict(pack, Arms, Vector2.Zero, 0, Walker, 78, 0, 0);
        var backing = MechForecast.Predict(pack, Arms, Vector2.Zero, 0, Walker, 78, 0, -117);
        var turning = MechForecast.Predict(pack, Arms, Vector2.Zero, 0, Walker, 78, MathF.PI, 130);
        Assert.True(standing.Contact > 0);
        Assert.Equal(0, backing.Contact);
        Assert.Equal(MechForecast.Horizon, backing.Fire, 3);
        Assert.True(backing.EndGap > standing.EndGap);
        Assert.True(MechForecast.FaceScore(backing) > MechForecast.FaceScore(standing));
        Assert.True(MechForecast.FaceScore(backing) > MechForecast.FaceScore(turning), "turning its back to run fires less");
    }

    [Fact]
    public void ItBacksALittleFasterThanItsPursuersComeAllOutWithThemNearAndSlowerOnceTheyFallBack()
    {
        const float full = 119, they = 80;
        float last = full;
        for (float gap = 0; gap <= 2 * MechSight.PursuitReach; gap += 10)
        {
            float pace = MechFight.BackPace(they, gap, full);
            Assert.InRange(pace, MechFight.PaceLeast, last);
            last = pace;
        }

        Assert.Equal(full, MechFight.BackPace(they, 0, full));
        Assert.InRange(MechFight.BackPace(they, MechFight.PaceOpen, full), they * 1.1f, they * 1.2f);
        // Under their speed at its pursuit's reach: the gap holds short of it.
        Assert.True(MechFight.BackPace(they, MechSight.PursuitReach, full) < they);
    }

    [Fact]
    public void ItsPursuersCloseAtTheLeadingPacksSpeedTowardIt()
    {
        Hostile[] lead = [.. Enumerable.Range(0, 4).Select(k => Melee(0, -250 - 10 * k, 230 + 10 * k, new Vector2(0, 80)))];
        Assert.Equal(80, MechFight.Closing(lead, Vector2.Zero, MechSight.PursuitReach), 3);
        Hostile[] withStragglers = [.. lead, Melee(0, -430, 410, new Vector2(0, 30)), Melee(0, -440, 420, new Vector2(0, 30))];
        Assert.Equal(80, MechFight.Closing(withStragglers, Vector2.Zero, MechSight.PursuitReach), 3);
        Hostile[] notComing = [Melee(0, -250, 230, new Vector2(80, 0)), Melee(0, -250, 230, new Vector2(0, -80)),
            Melee(0, -250, 230, new Vector2(0, 80), ranged: true)];
        Assert.Equal(0, MechFight.Closing(notComing, Vector2.Zero, MechSight.PursuitReach));
        Assert.Equal(60, MechFight.Closing([Melee(-200, -200, 260, new Vector2(60, 60) / MathF.Sqrt(2))], Vector2.Zero, MechSight.PursuitReach), 2);
    }

    [Fact]
    public void TooSlowToOutrunThemItWalksOverThoseAtItsFeetAndFastEnoughItBacks()
    {
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        sim.RunSeconds(2);
        var state = new CombatState { Mode = CombatMode.MechArmed };
        var c = new TacticContext(sim.World, walker, state, state.Picture, null);
        var (at, forward) = (c.At, c.Forward);
        float half = walker.Definition.Size.Z / 2, turn = 50 * Degree;
        var way = new Vector2(forward.X * MathF.Cos(turn) + forward.Y * MathF.Sin(turn), -forward.X * MathF.Sin(turn) + forward.Y * MathF.Cos(turn));
        var across = new Vector2(way.Y, -way.X);
        for (int k = 0; k < 4; k++)
        {
            var p = at + way * (half + 40 + 15 * k) + across * (k % 2 == 0 ? 10 : -10);
            state.Picture.Hostiles[k] = new Hostile(k, p, 40 + 15 * k, true, false, false, -Vector2.Normalize(p - at) * 80);
        }
        state.Picture.Count = 4;

        float full = VehicleDriver.Backing(walker.Definition);
        (state.Closing, state.ClosingTick) = (full * 1.2f, sim.World.Tick);
        var plan = MechFight.Plan(c);
        Assert.Equal(CombatIntent.Trample, plan.Intent);
        Assert.False(plan.Reverse);
        Assert.True(plan.Speed > GroundFeel.Least);
        Assert.True(Vector2.Dot(Vector2.Normalize(plan.Point - at), way) > 0.9f, "it walks at them");

        (state.Closing, state.ClosingTick, state.Phase) = (full * 0.5f, sim.World.Tick, CombatIntent.None);
        Assert.NotEqual(CombatIntent.Trample, MechFight.Plan(c).Intent);
    }

    [Fact]
    public void AmongAFewAtItsSidesAndNoneAheadAWalkerOnFourLegsStandsAndKicksAmongManyItWalksOn()
    {
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = WalkerTests.FourLegged(true) });
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        sim.RunSeconds(2);
        var state = new CombatState { Mode = CombatMode.MechArmed };
        var c = new TacticContext(sim.World, walker, state, state.Picture, null);
        var (at, forward) = (c.At, c.Forward);
        var side = new Vector2(forward.Y, -forward.X);
        var hind = walker.Walk!.Legs[0].Foot;
        var beside = new Vector2(hind.X, hind.Z) + side * 5 * MathF.Sign(Vector2.Dot(new Vector2(hind.X, hind.Z) - at, side));
        Assert.True(WalkerDynamics.Reaches(walker, beside));
        void Put(int n)
        {
            for (int k = 0; k < n; k++)
            {
                var p = beside - forward * (12 * k);
                state.Picture.Hostiles[k] = new Hostile(k, p, k == 0 ? 10 : 40, true, false, false, -Vector2.Normalize(p - at) * 80);
            }
            state.Picture.Count = n;
        }

        float full = VehicleDriver.Backing(walker.Definition);
        Put(2);
        (state.Closing, state.ClosingTick, state.Phase) = (full * 1.2f, sim.World.Tick, CombatIntent.None);
        var plan = MechFight.Plan(c);
        Assert.Equal(CombatIntent.Kick, plan.Intent);
        Assert.True(plan.Speed < GroundFeel.Least, "it stands to kick");
        Assert.NotNull(walker.Walk.StrikeAsk);

        walker.Walk.StrikeAsk = null;
        Put(6);
        (state.ClosingTick, state.Phase) = (sim.World.Tick, CombatIntent.None);
        Assert.Equal(CombatIntent.Trample, MechFight.Plan(c).Intent);
        Assert.Null(walker.Walk.StrikeAsk);
    }

    [Fact]
    public void OncePursuedItStillCountsARunnerJustPastItsPursuitsReach()
    {
        // Its guns downed the leading runner, the next was just past the reach: it stopped and backed again with every one.
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        sim.RunSeconds(2);
        var state = new CombatState { Mode = CombatMode.MechArmed };
        var c = new TacticContext(sim.World, walker, state, state.Picture, null);
        var (at, forward) = (c.At, c.Forward);
        var p = at + forward * (walker.Definition.Size.Z / 2 + MechSight.PursuitReach * 1.2f);
        state.Picture.Hostiles[0] = new Hostile(0, p, MechSight.PursuitReach * 1.2f, true, false, false, -forward * 80);
        state.Picture.Count = 1;

        Assert.NotEqual(CombatIntent.Back, MechFight.Plan(c).Intent);
        Assert.False(state.Pursued);

        (state.Pursued, state.QuietTick, state.Phase) = (true, sim.World.Tick - c.Ticks(10), CombatIntent.None);
        MechFight.Plan(c);
        Assert.True(state.Pursued);
        Assert.Equal(80, state.Closing, 3);
        (state.Pursued, state.QuietTick) = (true, sim.World.Tick - c.Ticks(10));
        state.Picture.Hostiles[0] = state.Picture.Hostiles[0] with { At = at + forward * (walker.Definition.Size.Z / 2 + MechSight.PursuitReach * 1.6f),
            Gap = MechSight.PursuitReach * 1.6f };
        MechFight.Plan(c);
        Assert.False(state.Pursued, "further off still, it is let go");
    }

    [Fact]
    public void ItsBestFacingOnAPackBehindBringsItIntoBothArmsAndTurningIsNoReasonToStandBackToThem()
    {
        var pack = Pack(MathF.PI, 700);
        float best = float.MinValue, facing = 0;
        for (int k = 0; k < 24; k++)
        {
            float heading = GroundFeel.Angle(k * MathF.Tau / 24);
            float score = MechForecast.FaceScore(MechForecast.Predict(pack, Arms, Vector2.Zero, 0, Walker, 78, heading, 0));
            if (score > best) (best, facing) = (score, heading);
        }

        Assert.True(MathF.Abs(GroundFeel.Angle(facing - MathF.PI)) <= 28 * Degree, $"faces {facing / Degree} degrees");
        Assert.True(best > MechForecast.FaceScore(MechForecast.Predict(pack, Arms, Vector2.Zero, 0, Walker, 78, 0, 0)));
    }

    [Fact]
    public void RunningFromAPackAheadItGoesAwayOrAcrossNeverAtThem()
    {
        var pack = Pack(0, 400);
        float Run(float heading) => MechForecast.RunScore(MechForecast.Predict(pack, Arms, Vector2.Zero, 0, Walker, 78, heading, 130));
        Assert.True(Run(MathF.PI) > Run(0));
        Assert.True(Run(MathF.PI / 2) > Run(0));
        Assert.True(Run(-MathF.PI / 2) > Run(0));
        var toward = MechForecast.Predict(pack, Arms, Vector2.Zero, 0, Walker, 78, 0, 130);
        Assert.True(toward.Contact > 0);
    }

    [Fact]
    public void ItsLeashTakesItBackOnlyAfterAWhileWithNoPursuer()
    {
        // Taken back as soon as it was not pursued, it walked back into the pursuit and backed off again, to and fro.
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        sim.RunSeconds(10);
        var state = new CombatState();
        var c = new TacticContext(sim.World, walker, state, state.Picture, null);

        state.QuietTick = sim.World.Tick - c.Ticks(2);
        Assert.False(MechFight.Settled(c));
        state.QuietTick = sim.World.Tick - c.Ticks(9);
        Assert.True(MechFight.Settled(c));
        state.Pursued = true;
        Assert.False(MechFight.Settled(c));
    }

    [Fact]
    public void RegainingOpenGroundItGoesOnToItsSpotUntilItGetsThereOrItsTimeIsUp()
    {
        // Back to its plan the moment it stood on open ground, it turned to and fro on the edge of closed ground.
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        sim.RunSeconds(2);
        var state = new CombatState { Intent = CombatIntent.Regain };
        var c = new TacticContext(sim.World, walker, state, state.Picture, null);
        var at = new Vector2(walker.Position.X, walker.Position.Z);

        (state.RegainTo, state.RegainUntil) = (at + new Vector2(0, 200), sim.World.Tick + c.Ticks(1));
        Assert.True(WalkerGround.Regaining(c));
        state.RegainTo = at + new Vector2(0, 5);
        Assert.False(WalkerGround.Regaining(c));
        (state.RegainTo, state.RegainUntil) = (at + new Vector2(0, 200), sim.World.Tick);
        Assert.False(WalkerGround.Regaining(c));
        (state.RegainUntil, state.Intent) = (sim.World.Tick + c.Ticks(1), CombatIntent.Back);
        Assert.False(WalkerGround.Regaining(c));
    }

    [Theory]
    [InlineData(0.05f)]
    [InlineData(1.5f)]
    public void StandingToFireItTurnsToItsFacingThenStaysPutWithItsFeetAtRest(float off)
    {
        // Asked for a crawl to turn while it stood (the speed a facing asks), it crept on by small steps, and its feet never came to rest.
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        var start = new Vector2(walker.Position.X, walker.Position.Z);
        float facing = walker.Yaw + off;
        var to = walker.Position + new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing)) * 2000;
        int lifts = 0;
        for (int tick = 0; tick < (int)(30 / sim.World.TickSeconds); tick++)
        {
            bool[] was = [.. walker.Walk!.Legs.Select(leg => leg.Planted)];
            sim.InTick(_ => walker.Route.Steer(to, new TacticalSteer(1, false)));
            sim.Run(1);
            if (tick * sim.World.TickSeconds > 10)
                for (int k = 0; k < was.Length; k++) lifts += was[k] && !walker.Walk.Legs[k].Planted ? 1 : 0;
        }

        float moved = Vector2.Distance(start, new Vector2(walker.Position.X, walker.Position.Z));
        Assert.True(moved < 20, $"moved {moved}");
        Assert.True(MathF.Abs(GroundFeel.Angle(walker.Yaw - facing)) < 0.15f, $"off its facing by {GroundFeel.Angle(walker.Yaw - facing)}");
        Assert.Equal(0, lifts);
        Assert.Equal(0, walker.Walk!.Speed, 3);
    }

    [Fact]
    public void ForAWayBehindItItKeepsTurningToTheSideItChoseFirstUntilTheWayIsAheadOfIt()
    {
        // Its way swung across its back from one look to the next, it turned left, then right, on the spot.
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        sim.RunSeconds(2);
        var state = new CombatState();
        var c = new TacticContext(sim.World, walker, state, state.Picture, null);
        float nose = MathF.Atan2(c.Forward.X, c.Forward.Y);
        CombatPlan Way(float off) => new(c.At + new Vector2(MathF.Sin(nose + off), MathF.Cos(nose + off)) * 300, 400, false, CombatIntent.Run);
        float Off(CombatPlan plan) => GroundFeel.Angle(MathF.Atan2(plan.Point.X - c.At.X, plan.Point.Y - c.At.Y) - nose);

        Assert.Equal(3.0f, Off(WalkerPlan.Turn(c, Way(3.0f))), 3);
        Assert.True(Off(WalkerPlan.Turn(c, Way(-3.0f))) > 0);
        Assert.Equal(-2.0f, Off(WalkerPlan.Turn(c, Way(-2.0f))), 3);
        Assert.Equal(-1.0f, Off(WalkerPlan.Turn(c, Way(-1.0f))), 3);
        Assert.Equal(-3.0f, Off(WalkerPlan.Turn(c, Way(-3.0f))), 3);
        Assert.Equal(-3.0f, Off(WalkerPlan.Turn(c, Way(-3.0f) with { Reverse = true })), 3);
    }

    [Fact]
    public void RingedItsBreakOutWayIsThroughTheThinnestOfTheRingAndTheNearestWeighMost()
    {
        // A ring of 24 at 20 m, three deep but on its east, where one stands.
        var ring = new List<Hostile>();
        for (int k = 0; k < 24; k++)
        {
            float bearing = k * MathF.Tau / 24;
            int deep = MathF.Abs(GroundFeel.Angle(bearing - MathF.PI / 2)) < 0.2f ? 1 : 3;
            for (int d = 0; d < deep; d++)
            {
                var at = new Vector2(MathF.Sin(bearing), MathF.Cos(bearing)) * (200 + 40 * d);
                ring.Add(Melee(at.X, at.Y, at.Length() - 20));
            }
        }

        Hostile[] all = [.. ring];
        float thinnest = float.MaxValue, way = 0;
        for (int k = 0; k < 16; k++)
        {
            float heading = k * MathF.Tau / 16;
            float crowd = MechFight.Crowd(all, Vector2.Zero, new Vector2(MathF.Sin(heading), MathF.Cos(heading)), 400, 50);
            if (crowd < thinnest) (thinnest, way) = (crowd, heading);
        }

        Assert.InRange(way, MathF.PI / 2 - 0.01f, MathF.PI / 2 + 0.01f);
        Assert.True(MechFight.Crowd([Melee(0, 50, 30)], Vector2.Zero, Vector2.UnitY, 400, 50) > MechFight.Crowd([Melee(0, 350, 330)], Vector2.Zero, Vector2.UnitY, 400, 50));
    }
}
