# Vire 304 — VM & Runtime Internals, Memory Model & Performance

This lesson covers the interpreter machine, the compiled machine, the native arena, and the caps that bound a run.

## Interpreter machine

`Machine` in `Vire.cs` holds definitions, the program folder, a `Budget`, window state, threads, and TCP handles.

`Run` calls `main`. Each call:

- checks call depth (`MaxCalls` 64 for a guest)
- charges steps
- evaluates the body in a new `Env`

`Budget` defaults:

| Field | Default |
| --- | --- |
| `MaxSteps` | 1000000 |
| `MaxWhilePasses` | 1000000 |
| `MaxCalls` | 64 |
| `MaxRuns` | 8 |
| `MaxOutput` | 1000000 |
| `StepBatch` | 64 |

Source statements are charged in batches of 64. Builtins are not charged the same way. While passes stay 1:1 so an empty loop still stops.

`VIRE_BUDGET` from 1 to 5000000 replaces both the step cap and the while-pass cap on a normal interpreter run. `--compiler` starts at 50000000 and can only be lowered by `VIRE_BUDGET`, and `VIRE_BUDGET` still cannot exceed 5000000.

When steps exceed the cap, the error is `program ran too long and was stopped`. When while passes exceed the cap, the error is `while ran too long`. A `listen` request that hits its deadline fails with `request ran too long`.

The interpreter runs `main` on a 64 MB stack thread.

## Values in memory

Host values are .NET objects: `int` or `double`, `string`, `List<object>`, `Dictionary<string, object>`, `bool`, and `null` for `none`.

Whole-number `+`, `-`, and `*` widen to decimal when the result does not fit in 32 bits. They do not wrap.

Lists and maps refuse growth past 100,000 items (`list is too large`, `map is too large`). Compiler mode raises the item cap to 1,000,000 so a PE image can be built.

Text refuses growth past 1,000,000 characters.

`say` of a cyclic list or map does not hang. JSON depth is capped.

## Compiled machine

`CompiledProgram.Run` opens the `VC2` seal, reads JSON `funcs`, and runs `CompiledMachine`. The compiled machine uses the same guest budget as a source run of a normal program (`BudgetOf("")`).

Ops match the interpreter statements. Builtins are the same names. Dual-mode tests run a program in the interpreter and as `.vc` and require matching stdout.

## Native runtime

A native image allocates a 33554432-byte arena (`src/rt.vire` `emitU32` of 33554432). Values live in that arena. Call frames stop at 64. A tight loop calls `rt_loop_tick` and stops at 2000000 trips. A wait resets that counter.

Native faults print `crash code=`, `crash rip=`, and `crash off=` on Windows PE after crash prepare. Linux ELF hello images are small static executables. TLS images add OpenSSL.

`tools/native-arena-check.sh` and `tools/native-limits-check.sh` are the native cap checks. Do not raise the arena, list cap, or step cap.

## Performance notes

`--compiler` prints `vire: total_steps=N` on stderr. `N` counts step batches. [docs/COMPILE-PERF.md](../COMPILE-PERF.md) records host compile steps for `compile-native.vire`. `tools/s7-steps.sh` is that recipe.

A hello compile on this tree is cheap (`total_steps` around 10780 for `guest-hello`). Compiling the native compiler itself is the expensive step.

`pick`, JSON, and crypto guests have their own proofs. They do not change the caps.

## Hands-on

1. Run `samples/limits.vire` and confirm `while ran too long`.
2. Compile hello with `--compiler` and read `total_steps` on stderr.
3. Run `samples/guest-expr.vire` on the interpreter, then as ELF from lesson 301, and compare stdout.
4. Read the cap table in [README.md](../../README.md).

## Exercise

1. Write a `while true` program that increments a counter.
2. Run it with `VIRE_BUDGET=100` and record the error.
3. Run `samples/hello.vire` with the same budget and confirm hello still prints.

## Check

- The tight loop stops. The message is `while ran too long` or `program ran too long and was stopped`.
- Hello still prints under `VIRE_BUDGET=100`.

## Next

[Vire 305 — Production Deployment, Tooling & Contributing to Vire](vire-305.md)
