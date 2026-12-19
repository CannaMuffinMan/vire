# Host compile steps/s (S7)

Lane L6. Host compile of `compile-native.vire` under `ProgramStepCap` 5000000. Caps stay arena 33554432, list 100000, steps 5000000, compiler `itemCap` 1000000, gen1 PE policy 999424. This lane does not edit `compile-native.vire`.

Recipe: `bash tools/s7-steps.sh`. Fail-before pin is rollup SHA `53381573e16a94f4387cd46adfba3f29a73778c1`, which has no `COMPILE-PERF.md`, no `probe-host-compile.vire`, and no `tools/s7-steps.sh`.

## What the number is

`--compiler` prints `vire: total_steps=N` on stderr. `N` is `budget.Steps`, one count per 64 interpreter `Step` calls (`Budget.StepBatch`). Heartbeats every 2 s wall print `still running steps=`. `tools/s7-steps.sh` divides `N` by process wall seconds. It does not raise a timeout and does not change `CompilerStepCap`. `VIRE_BUDGET` stays unset. The step gate is `0 < N <= 5000000`. `N == 0` fails.

## Image gate

`s7gate.reject` is the only accept function. `PASS_AFTER` runs only after it accepts the compiler image.

| Check | Rule |
|---|---|
| Magic | `image[:4] == b"\x7fELF"` or `image[:2] == b"MZ"` |
| Steps | `0 < total_steps <= 5000000` |
| Probe size | `4096 <= bytes <= 999424` |
| S7 size | `900000 <= bytes <= 999424` |

Probe floor 4096 is one page. The measured probe image is 53248 bytes, so a 2-byte `MZ` or a 4-byte ELF header fails. S7 floor 900000 is the compiler-image floor. The measured compiler image on this SHA is 999424. The gaps note names a historical PE band starting at 983040. 900000 is above a hello-sized image and 99424 bytes under the 999424 cap, so a later L1 shrink inside that gap still passes. A compiler image under 900000 is not a pass. Change the floor in `tools/s7-steps.sh` and in this table together.

The script's first Python block feeds `total_steps` 0, `total_steps` 5000001, a 4-byte ELF, a 2-byte `MZ`, a non-ELF buffer, and an image of 999428 bytes. Each must be rejected before `dotnet` runs.

## Fail-before

On `53381573` (this tree before L6 files):

- `git cat-file -e 53381573:COMPILE-PERF.md` fails.
- Same for `probe-host-compile.vire` and `tools/s7-steps.sh`.
- `git grep steps/s` on that SHA is empty.

Plan S7 at `7c7c8ea` on local GrokBuild: `gen1_host` hit 420 s at `total_steps=25363` (60.388 steps/s) and died on the harness timeout. That run did not hit the step cap. CI Windows on the same era finished about 170656 steps in 332 to 362 s (471 to 514 steps/s).

## Pass-after (this Linux GrokBuild VM)

Measured 2026-12-05 at `36598e222e95f66ec0e6db120b5f762182b15595`. Release `vire.dll`, SDK 10.0.404, `VIRE_HEADLESS=1`, `VIRE_DEBUGGER` unset, 4 cores. Load average 0.30 to 0.40. `break_probes=0` on every run.

Probe is host `--compiler` compile of `samples/probe-host-compile.vire` (tiny guest, no net). `tools/s7-steps.sh` copies it to `data/probe-host-compile.vire` before compile. Five runs at the commit SHA:

Median 6170.404 steps/s (range 5841.720 to 7186.282). `total_steps` 4330 on every run. Median wall 0.702 s. The spread is wall noise on a sub-second job.

S7 job is host `--compiler` compile of `data/compile-native.vire` (gen1 image). Two runs, same `total_steps`:

| When | Wall s | total_steps | steps/s |
|---|---|---|---|
| Pre-commit working tree | 20.532 | 362526 | 17656.957 |
| `36598e22` | 20.394 | 362526 | 17776.198 |

Primary number: **17776.198 steps/s** at `36598e22` (one run at that commit, second run of the same job). Step count matches. Image 999424 bytes (ELF on Linux), 0 bytes under the 999424 policy cap. stdout contains `compiled`, exit 0. Heartbeats 10. `total_pending` 23201673. `step_batch` 64.

Gate re-run on the same tree after `s7gate.reject` (negatives first, then the real compiles). `total_steps` still 362526. Wall 20.731 s, **17486.813 steps/s**. Probe median 7005.723 steps/s (range 6195.034 to 7319.531, 4330 steps, median wall 0.618 s). Image 999424, floor 900000, magic ELF. The three S7 walls (20.394, 20.532, 20.731) sit inside about 0.4 s. Same step count, so the spread is wall noise.

Heartbeats at the commit advanced every 2 s (`32132`, `68296`, `103148`, … `357185`). That is a live interpreter, not a stuck wait.

Limiter (profiled by counters, not `perf`): single-thread host interpreter. After the first 2 s (JIT plus load), heartbeat deltas sit near 18000 steps/s. Why not double: one core walks `compile-native.vire`. The load generator is `dotnet exec` itself. Disk is not the bound. Hex write is one file at the end. `break_probes=0` rules out the old `VireDebug.Break` I/O tax (`docs/history.md`, job `129755174034`).

The work happened: `compiled` on stdout, `data/s7-gen1.hex` decodes to 999424 bytes.

## RCA

The `7c7c8ea` 420 s kill was **environmental**, not a 5e6 step miss.

Evidence:

1. Charged steps on that kill were 25363, about 0.5% of 5000000. The step cap was not the wall.
2. Progress was 60.388 steps/s. CI Windows on that era was about 8 times faster at the same step counter.
3. This SHA’s compiler is larger (ELF, net, tls `use`s). It needs 362526 steps, more than 170656, and still finishes in 20.394 s here at 17776.198 steps/s.
4. `break_probes=0`. A debugger walk is not the tax on this run.
5. Caps in source still match the table above.

Do not raise the 420 s harness, `ProgramStepCap`, or `VIRE_BUDGET`. Windows CI already completes host gen1. A later emit shrink is L1 (`compile-native.vire`), not this lane. Size sits at 999424. Throughput is not the block.

Linux steps/s here is not a Windows CI speedup claim. Different OS, different compiler size, one S7 run. The claim is: host compile of this `compile-native.vire` finishes under 5e6 steps on this GrokBuild without a timeout raise.

## Caps (unchanged)

| Cap | Value |
|---|---|
| Native arena | 33554432 |
| Host list | 100000 |
| Compiler `itemCap` | 1000000 |
| `ProgramStepCap` | 5000000 |
| Gen1 PE policy | 999424 |
