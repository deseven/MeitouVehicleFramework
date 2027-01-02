# Looks and sound
What makes a vehicle look and sound alive. Nothing here changes how it drives.

```csharp
static VehicleDefinition Dressed(VehicleDefinition buggy) => buggy with
{
    Parts =
    [
        .. buggy.Parts,
        // The steering wheel turns with the front wheels, about its own tilted column.
        new VehiclePart("mycars_buggy_steeringwheel.mesh") { Motion = new PartMotion(PartInput.Steer) { Pivot = new Vector3(-3, 3, 4), Axis = Vector3.Normalize(new Vector3(0, 1, -1)), Turn = 2.5f } },
        // The accelerator goes down.
        new VehiclePart("mycars_buggy_pedal.mesh") { Motion = new PartMotion(PartInput.Throttle) { Slide = new Vector3(0, -0.4f, 0.2f) } },
        // The fan goes round once for each turn of the engine.
        new VehiclePart("mycars_buggy_fan.mesh") { Motion = new PartMotion(PartInput.Engine) { Pivot = new Vector3(0, 0, -12), Axis = Vector3.UnitZ, Turn = MathF.Tau, Blades = 5 } },
    ],
    Lights =
    [
        new VehicleLight(new Vector3(5, 1, 12), new Vector3(0, -0.1f, 1)),
        new VehicleLight(new Vector3(-5, 1, 12), new Vector3(0, -0.1f, 1)),
    ],
    Exhausts = [new ExhaustPipe(new Vector3(4, -1, -12), new Vector3(0, 0.2f, -1))],
    WreckFire = new Vector3(0, 2, -9),
    EngineSound = new EngineSoundDefinition(900, 6500) { Kind = EngineKind.Flat4 },
    Horn = new HornDefinition { Pitch = 500 },
};
```

## Moving parts
A `VehiclePart` with a `Motion` moves with one input: `Steer`, `Throttle`, `Brake`, `Ramp`, `Travel` (the way driven), `Engine`, `Screw` or `Rudder`. A trailer's drawbar and jack have [inputs of their own](trailers.md#the-fields).

| Field of `PartMotion` | What it does |
|---|---|
| `Pivot`, `Axis`, `Turn` | Turns about that line: `Turn` radians at the full input. The inputs that go round are counted in turns (`Engine`, `Screw`) or in units of way (`Travel`). |
| `Slide` | Moves by that much at the full input. |
| `Blades` | For a part that goes round fast: how many it has, so that it doesn't seem to stand still. |
| `Rpm` | How fast a `Screw` turns at full ahead. |
| `Rate` | Follows slowly, as a heavy rudder does. |
| `Ramp`, `Screw` | Which ramp or screw, when there are several. |
| `Then` | A second motion on top: a screw on an outboard that also swings. |

- **Model the mesh where it sits.** `Pivot` is a point in the vehicle's space, and the mesh turns round it from the place it was modelled at.
- **Wheels, tracks, axles, rotors and legs move by themselves.** See `Wheels`, `Drivetrain`, `Flight.Rotors` and `Walker`.

## Lights, smoke and fire
- `Lights` are lamps lit at night while somebody drives. Give them a `Draw` when they are electric ([Fuel, steam and electricity](fuel-steam-and-electricity.md#electricity-aboard)).
- `NavigationLights` are the coloured lights of ships and aircraft: `NavigationLight.PortSide(at)`, `StarboardSide`, `Masthead` and `Stern`. They glow, but light nothing round them.
- `Exhausts` are the pipes' ends. The smoke follows the engine's kind, and `Smoke` changes it. A pipe with `Steam` lets out a steam engine's steam instead.
- `WreckFire` is where the engine burns while the vehicle is broken, `WreckFireSize` how wide that is.

## Sound
The framework makes its sounds itself, so a mod needs no recordings:
- **Engine:** `EngineSoundDefinition(idleRpm, maxRpm)` with a `Kind` (its cylinders) and `Turbo`. Tune it further with `Tone = EngineTone.For(kind) with { ... }`.
- **Horn:** `Pitch` is the lower of its two notes, `Interval` the upper one's ratio to it, `Harmonics` how brassy it is. `Horn = null` is silent.
- **Others** have fields of their own: `Flight.Sound` for rotors, `ShotSoundDefinition` for guns, `Walker.StepVoice` for feet.

The framework's `tools/EngineSound` writes these sounds to WAV files, so you can tune them without starting the game.

### Steam engines and motors
These have no gears and no idle: they turn with the wheels or the rotor they drive, and stand when those do. `new EngineSoundDefinition(0, 300) { Direct = 1, Voice = rate => new SteamVoice(rate) }` is a steam engine.

- **`Direct`** is how often its crank or its shaft turns for one turn of the wheels or the rotor. What is heard, the puffs of steam and the parts that move by `PartInput.Engine` all go by that one crank, backwards too: a flywheel with `Turn = MathF.Tau` stays in step.
- **`SteamVoice`** sounds like a steam engine with its boiler, **`MotorVoice`** like an electric motor. A `SteamTone` or a `MotorTone` makes one bigger or changes its sound.
- **A chimney** is two `Exhausts` in one place: one for the smoke of the fire, one with `Steam`.
- **`Beats`** is how many puffs a turn of the crank gives. Change it in the `SteamPlant` and the `SteamTone` alike, or what is seen and what is heard fall out of step.

### Your own sounds
Every one of them also takes a `Voice` that replaces it. Recordings are the simple case, WAV files in your mod's folder:

```csharp
static VehicleDefinition Recorded(VehicleDefinition buggy, string modFolder)
{
    EngineRecording At(float rpm, string file)
    {
        var (pcm, rate) = Samples.ReadWav(Path.Combine(modFolder, file));
        return new EngineRecording(pcm, rate, rpm);
    }

    var (horn, hornRate) = Samples.ReadWav(Path.Combine(modFolder, "horn.wav"));
    return buggy with
    {
        // Loops recorded at steady engine speeds, blended between.
        EngineSound = new EngineSoundDefinition(800, 6000) { Voice = SampledEngine.Of(At(900, "idle.wav"), At(3000, "mid.wav"), At(5500, "high.wav")) },
        Horn = new HornDefinition { Voice = Samples.Once(horn, hornRate) },
    };
}
```

For a sound made by code, implement `IEngineVoice`, `IRotorVoice`, `ISpinVoice` or `IOneShot`. An engine's is told its `Rpm` and `Load`, and if it asks for them where its `Crank` stands, the `Heat` of its boiler and how hard the `Fire` burns.

## Pitfalls
- **A voice runs on the audio thread**: don't load files or allocate there. One that throws goes silent, and the log says why.
- **A particle effect emits for as long as it is played.** For one burst, give the emitter a `duration`. What it has thrown lives out its time after the end, but no longer moves with the vehicle.
- **Record engine loops without gaps**, a whole number of cycles long, or every loop clicks.
