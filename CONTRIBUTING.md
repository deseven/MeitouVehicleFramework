# Contributing to VehicleFramework
The framework is a base that other people's mods stand on, so every change is weighed against them first.

## What gets in
- **Changes should benefit the community and the mods built on the framework.** Something only one vehicle of one mod needs belongs in that mod.
- **If your mod can't reach what it needs, ask for the access, not for the feature.** An event, a question it can ask or a way to take control is something every mod can use, and what you build with it stays yours. [Extending](docs/extending.md) shows what there is.
- **Only add generalized features that other people can use.** If you need a sound for one specific engine, make a generator that covers that class of engines, not that single engine. The same goes for physics, seats, parts, effects and the interface: a definition's options, not special cases.
- **Don't break existing mods.** Public types that mods build on (`VehicleDefinition` and what it holds, `VehicleFrameworkMod`), saves and the behaviour of already defined vehicles stay compatible. If a change does break them, there must be a significant reason, and it should be stated with the change.

## Harmony patches
- Add a patch only when there is no good way to get what is needed through the engine's mod API.
- Make it as unintrusive as possible: patch the narrowest method that does the job, let the game's own code always run, change nothing when the feature isn't used.
- A patch must fail safe: check what it relies on before patching, catch its own faults and leave the game working with just that feature off when the engine changed under it. Log why.
- Describe every patch in [PATCHES.md](PATCHES.md) (what, why, how it fails safe, how the engine could offer it instead), and keep the entry in sync when the patch changes or goes.

## General rules
- **Docs:** no forced line breaks, one paragraph or list item per line. A change that makes a doc wrong or adds something its reader needs updates it at once, at that doc's own level of detail (who reads which one: [AGENTS.md](AGENTS.md), "Rules"). Rewrite the section instead of adding to its end, keep a fact in one place, and leave out what the code and its comments already say.
- **Code:** clean and readable. Avoid magic numbers where possible (a named constant with its unit), keep one responsibility per type, follow the naming and layout of the code around.
- **Comments:** minimal, for what is difficult or a quirk. No environment-specific notes (your local saves, files, paths or machine).
- **Tests:** cover code with unit tests where applicable. Nothing too crazy, just the important things: logic that can be checked without the game (planning, physics maths, save format, sound generators, the simulation on a flat test world). `./build.sh test` runs them and must pass; a release is not built with a failing test.
