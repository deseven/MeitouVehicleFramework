# Contributing to VehicleFramework
The framework is a base that other people's mods stand on, so every change is weighed against them first.

## What gets in
- **Changes should benefit the community and the mods built on the framework.** Something only one vehicle of one mod needs belongs in that mod.
- **Only add generalized features that other people can use.** If you need a sound for one specific engine, make a generator that covers that class of engines, not that single engine. The same goes for physics, seats, parts, effects and the interface: a definition's options, not special cases.
- **Don't break existing mods.** Public types that mods build on (`VehicleDefinition` and what it holds, `VehicleFrameworkMod`), saves and the behaviour of already defined vehicles stay compatible. If a change does break them, there must be a significant reason, and it should be stated with the change.

## Harmony patches
- Add a patch only when there is no good way to get what is needed through the engine's mod API.
- Make it as unintrusive as possible: patch the narrowest method that does the job, let the game's own code always run, change nothing when the feature isn't used.
- A patch must fail safe: check what it relies on before patching, catch its own faults and leave the game working with just that feature off when the engine changed under it. Log why.
- Describe every patch in [PATCHES.md](PATCHES.md) (what, why, how it fails safe, how the engine could offer it instead), and keep the entry in sync when the patch changes or goes.

## General rules
- **Docs:** no forced line breaks, one paragraph or list item per line. Keep them short: what can be read from the code doesn't need to be repeated.
- **Code:** clean and readable. Avoid magic numbers where possible (a named constant with its unit), keep one responsibility per type, follow the naming and layout of the code around.
- **Comments:** minimal, for what is difficult or a quirk. No environment-specific notes (your local saves, files, paths or machine).
- **Tests:** cover code with unit tests where applicable. Nothing too crazy, just the important things: logic that can be checked without the game (planning, physics maths, save format, sound generators, the simulation on a flat test world). `./build.sh test` runs them and must pass; a release is not built with a failing test.
