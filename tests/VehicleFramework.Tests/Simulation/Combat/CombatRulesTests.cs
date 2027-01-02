using System.Numerics;
using VehicleFramework.Tests.Paths;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Rules of the combat AI that hold whatever the fight: who of two mates goes first (<see cref="VehicleCombat.Outranks"/>), what it forgets
/// between two fights (<see cref="CombatState"/>), and where a pass through a crowd may end (<see cref="GroundAssault"/>).
/// </summary>
public class CombatRulesTests
{
    [Fact]
    public void AnAssaultingMateGoesFirstThenTheHeavierThenTheLowerId()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car, 0, 0));
        var other = sim.Get(sim.Spawn(TestVehicles.Car, 100, 0));
        var bike = sim.Get(sim.Spawn(TestVehicles.Bike, 200, 0));

        Assert.True(VehicleCombat.Outranks(car, bike) && !VehicleCombat.Outranks(bike, car));
        Assert.True(VehicleCombat.Outranks(car, other) && !VehicleCombat.Outranks(other, car));

        (bike.Combat, car.Combat) = (new CombatState { Mode = CombatMode.GroundAssault }, new CombatState { Mode = CombatMode.GroundRange });
        Assert.True(VehicleCombat.Outranks(bike, car) && !VehicleCombat.Outranks(car, bike));
    }

    /// <summary>
    /// A vehicle taken into a fight again starts as one that never fought, but for what is named here: a field added to the state is let go in
    /// <see cref="CombatState.Begin"/>, <see cref="CombatState.End"/> or <see cref="CombatState.Switch"/>, or belongs on this list with why not.
    /// </summary>
    [Fact]
    public void ANewFightKnowsNothingOfTheLast()
    {
        string[] lasting =
        [
            // The vehicle's, whatever it fights: looked up, ordered or told from outside the fight.
            nameof(CombatState.Setting), nameof(CombatState.Fighting), nameof(CombatState.ThreatTick), nameof(CombatState.HurtTick), nameof(CombatState.AimTick),
            nameof(CombatState.OrderTick), nameof(CombatState.Group), nameof(CombatState.GaveUp), nameof(CombatState.Home), nameof(CombatState.HasHome),
            // Read only behind a field that is let go (a tick, a count, a phase) or set at each look.
            nameof(CombatState.PinAt), nameof(CombatState.Anchor), nameof(CombatState.UnstickTo), nameof(CombatState.BlockedHeading), nameof(CombatState.Leg),
            nameof(CombatState.TrailHead), nameof(CombatState.Closing), nameof(CombatState.Hold), nameof(CombatState.PhaseTick), nameof(CombatState.Reverse),
            nameof(CombatState.Rough), nameof(CombatState.Seeking),
            // Kept though the fight is over: at worst a leg not asked again for a second, a side turned to first, an easier pace to steady at.
            nameof(CombatState.DroppedLeg), nameof(CombatState.DroppedUntil), nameof(CombatState.Side), nameof(CombatState.TurnSide), nameof(CombatState.Steadying),
            nameof(CombatState.QuietTick),
        ];
        var fields = typeof(CombatState).GetFields().Where(f => !f.IsInitOnly).ToArray();
        CombatState fresh = new(), fought = new();
        foreach (var f in fields) f.SetValue(fought, Other(f.FieldType, f.GetValue(fresh)));
        fought.End();
        foreach (var state in new[] { fresh, fought })
        {
            state.Begin();
            state.Switch(5, CombatMode.GroundAvoid);
        }

        Assert.Equal(lasting.Order(), fields.Where(f => !Equals(f.GetValue(fresh), f.GetValue(fought))).Select(f => f.Name).Order());

        static object Other(Type type, object? value) => (Nullable.GetUnderlyingType(type) ?? type) switch
        {
            var t when t == typeof(bool) => !(bool)value!,
            var t when t == typeof(int) => 7,
            var t when t == typeof(long) => 1234L,
            var t when t == typeof(float) => 3.5f,
            var t when t == typeof(Vector2) => new Vector2(3, 4),
            var t when t == typeof(Vector3) => new Vector3(3, 4, 5),
            var t when t == typeof(CombatPlan) => new CombatPlan(new Vector2(3, 4), 5, true, CombatIntent.Charge),
            var t when t == typeof(CombatSetting) => new CombatSetting(true, CombatMode.None),
            var t when t.IsEnum => Enum.GetValues(t).GetValue(3)!,
            var t => throw new NotSupportedException($"what else a {t} can be"),
        };
    }

    /// <summary>
    /// A vehicle <paramref name="length"/> long before a crowd <paramref name="distance"/> off with a ledge behind it, nearer and farther: a
    /// pass it takes ends with its nose, both corners, short of the ledge, and with room behind them for its nose and 25 m more it takes one.
    /// </summary>
    [Theory]
    [InlineData(78, 450)]
    [InlineData(300, 300)]
    public void APassEndsWithTheNoseShortOfALedgeAndIsTakenWithRoomBehindTheCrowd(float length, float distance)
    {
        const string id = "test-hauler";
        var hauler = TestVehicles.CarDefinition with
        {
            Id = id, Size = new Vector3(24, 8, length), Mass = 5000, Power = VehiclePower.Engine(150000), Slots = [],
            Wheels = [.. TestVehicles.Wheels().Select(w => w with { Mount = w.Mount with { X = w.Mount.X * 1.6f, Z = MathF.Sign(w.Mount.Z) * length / 3 } })],
        };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [id] = hauler });
        var v = sim.Get(sim.Spawn(id));
        sim.RunSeconds(1);

        float half = length / 2;
        for (float ledge = distance + 50; ledge <= distance + half + 400; ledge += 10)
        {
            var map = new GroundMap(SyntheticWorld.Terrain((_, z) => z > ledge ? SimWorld.Ground - 100 : SimWorld.Ground), null);
            var state = new CombatState { Mode = CombatMode.GroundAssault, Phase = CombatIntent.ComeRound, PhaseTick = sim.World.Tick };
            var crowd = state.Picture;
            for (int k = 0; k < 5; k++) crowd.Hostiles[k] = new Hostile(k, new Vector2(15 * (k - 2), distance - 10 * (k % 2)), distance - half, true, false, false);
            (crowd.Count, crowd.Centre, crowd.Nearest) = (5, new Vector2(0, distance), distance - half);

            var c = new TacticContext(sim.World, v, state, crowd, map);
            var plan = GroundAssault.Plan(c);
            if (plan.Intent != CombatIntent.Charge)
            {
                Assert.True(ledge < distance + half + 250, $"no pass with the ledge {ledge - distance} behind them");
                continue;
            }

            var dir = Vector2.Normalize(plan.Point - c.At);
            var across = new Vector2(dir.Y, -dir.X) * hauler.HalfWidth;
            float nose = (plan.Point + dir * half).Y + MathF.Abs(across.Y);
            Assert.True(nose < ledge, $"its nose ends {nose - ledge} over the ledge {ledge - distance} behind them");
        }
    }
}
