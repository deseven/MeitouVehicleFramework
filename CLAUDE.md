# VehicleFramework

- Every Harmony patch on the engine is described in `PATCHES.md` (what, why, how it fails safe, how the engine could offer it instead). Add
  the entry with the patch, and keep it in sync when the patch changes or goes.
- A patch must fail safe: check what it relies on before patching, catch its own faults, and leave the game working (the feature just off) when
  the engine changed under it. Log why.
