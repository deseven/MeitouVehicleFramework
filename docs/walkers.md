# Walkers
Machines on legs, experimental. A walker is a ground vehicle with a `Walker` instead of wheels: the framework steps its legs, balances it and lets it fall when it is hit too hard.

```csharp
static VehicleDefinition Strider()
{
    const float hipX = 11, hipY = -16;
    var leg = new LegDefinition(new Vector3(hipX, hipY, 0))
    {
        Thigh = 24, Shin = 26, Ankle = 4, Sole = new Vector2(11, 20), SoleAhead = 3,
        ThighMesh = "mycars_strider_thigh.mesh", ShinMesh = "mycars_strider_shin.mesh", FootMesh = "mycars_strider_foot.mesh",
    };
    return new VehicleDefinition("mycars-strider")
    {
        Name = "Strider",
        Size = new Vector3(36, 24, 30),                             // the body alone, without its legs
        MassSize = new Vector3(36, 50, 30),
        Mass = 10000,
        DesignLoad = 100,
        CentreOfMass = new Vector3(0, -6, 0),
        Power = VehiclePower.Engine(400000),
        Drag = 0.6f,
        Resistance = 4.7f,
        Health = 6000,
        Impacts = new CharacterImpacts { Blunt = 160 },
        Parts = [new VehiclePart("mycars_strider_body.mesh")],
        Walker = new WalkerDefinition
        {
            Legs = [leg, leg with { Hip = new Vector3(-hipX, hipY, 0), Group = 1 }],
            StepHeight = 8,
        },
        Seats = [new SeatDefinition(new Vector3(0, -4, 7)) { Name = "Pilot", Driver = true }],
        EngineSound = new EngineSoundDefinition(600, 2500) { Kind = EngineKind.DieselV12 },
    };
}
```

## Legs
| Field of `LegDefinition` | What it does |
|---|---|
| `Hip` | Where the leg is hinged to the body. |
| `Thigh`, `Shin`, `Ankle` | The lengths of its parts, down to the ground. |
| `Sole`, `SoleAhead` | The foot's width and length, and how far ahead of the ankle its middle is. |
| `Group` | Which legs step together. |
| `Knee` | Bends `Forward`, `Backward` or `Outward`. |
| `Splay`, `Toes` | Puts the foot out from under the hip and turns it: a spider's stance. |
| `ThighMesh`, `ShinMesh`, `FootMesh` | The parts, drawn by the framework between hip and ground. |

Groups are numbered from 0 without gaps, and there must be at least two:
- **Two legs:** one group each.
- **Four legs that trot or pace:** two groups, each a front leg and the hind leg diagonal to it, or the two legs of one side.
- **Four legs that crawl:** four groups, one foot at a time. Slower and steadier.

## The walk
| Field of `WalkerDefinition` | What it does |
|---|---|
| `Stand` | How straight the legs are when it stands, as a share of their length. |
| `StepHeight` | How high a foot is lifted: what it can step over. |
| `TurnRate`, `Acceleration` | How fast it turns and gathers speed. |
| `AnkleTilt`, `Dig` | How steep a slope its feet hold on (see below). |
| `RunFrom` | The speed its steps start to quicken into a run at. An infinite one never runs. |
| `Flight` | The share of a running step with no foot on the ground, from 0 (one foot is always down) to under 1. The more, the faster its legs can carry it: `Paced(speed)`, called last, caps that. |
| `KnockSpeed`, `Recovery` | How hard a blow must be to upset it, and how soon it steadies again. |
| `FallTilt`, `RiseSeconds` | When it is down, and how long it takes to stand up from its belly by itself (0: never). From another side it rolls onto it first. |
| `Collapses` | For a low, wide machine: its legs give way under it instead of it falling over. |
| `Lean` | How much the body leans and nods with its steps. |

Leave the step times and running speeds unset at first. They follow from the length of the legs, and figures set by hand easily look twice too quick for a big machine.

**Running**, a machine on two legs, or on four in two groups, is heaved from leg to leg: its body sinks on the foot that comes down and is pushed off again, each foot finds its own ground, and it keeps the speed it has over steps, crests and edges. That needs legs of one length with their hips at one height, knees that bend `Forward` or `Backward` and no `Splay`; such a machine leaves the ground only for a moment, whatever its `Flight`. Any other quickens its walk and leaps as far as `Flight` says. A machine on two legs lands on its feet from about the height of its legs, one on four from about twice that.

## Slopes and rough ground
A foot holds on a slope as far as its ankle tilts (`AnkleTilt`) and its sole grips (the vehicle's `Ground`, as tyres), and beyond that by digging in: `Dig` is how much steeper, as rise over run. All of it counts on earth, grass and mud, half on sand and ash, none on concrete, wood and metal. On anything steeper the machine slides, slowly at first. After a fall it gets up by itself on slopes up to about half as steep.

- **Two legs** balance: a trip, a slide or a step down deeper than the knees bend costs them balance, and they fall. With the default ankles and `Dig` they hold on about 38° of earth.
- **Four legs or more** stand by themselves: the feet look for good ground near where they step, the body lies along the slope and crouches as it steepens, and the machine falls only when its weight comes out from between its feet. A low body on wide legs climbs best: a six-legged spider with ankles of 45° and a `Dig` of 0.9 walks on 60° of earth, while a tall machine on four legs tips over near 47° whatever its feet hold.

An order to a place is planned over ground the feet hold with a margin (for the example's two legs up to 27° of earth, for such a spider up to 51°) and round anything steeper; the nearer the ground comes to that, the slower it is taken. Under direct control nothing slows the machine or keeps it off ground it falls on.

## Pitfalls
- **The physics box is the body only.** The origin stands high over the ground: with the example's legs about 6 m.
- **No wheels**, `Drivetrain`, `Skid` or `Balance` beside a `Walker`.
- **Leave room between the feet.** Legs behind one another in different groups shorten each other's steps, so a cramped machine walks and turns slowly.
- **`MassSize` counts the legs.** Without it the machine is as easy to turn over as its body alone.
- **Legs as a [component](components.md):** give their slot `Draws = false` and add the `Walker` in its `Fit`. With the slot empty the machine is no walker and lies on its body.
- **Two legs fall more easily.** On rough ground prefer four or more.
