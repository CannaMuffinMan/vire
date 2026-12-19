# S6 clean-machine gen1

How to compile hello with gen1 when `dotnet` is not on `PATH`.

Interpreter `.NET` and host `dotnet exec` are out of this recipe. Produce gen1 once on a machine that has the SDK, then copy that binary.

## What you need

- Linux: `data/gen1` or `data/gen1.elf` from `tools/native-elf-selfhost.sh`.
- Windows: `data/gen1.exe` from `tools/native-selfhost-handoff.ps1`.
- Staged compiler files under `data/src` (the scripts copy them).
- `data/guest-hello.vire`.

Caps stay arena 33554432, list 100000, steps 5000000, compiler `itemCap` 1000000, gen1 PE `<= 999424`. This recipe does not change them.

## Fail-before

On `cursor/vire-4h-rollup` before this lane, `tools/native-clean-machine.sh` and `tools/native-clean-machine.ps1` do not exist. After a gen1 file is present, `command -v dotnet` is still required for every compile because there is no recipe that strips `PATH` and invokes `./data/gen1`.

```bash
test -f tools/native-clean-machine.sh && echo present || echo missing
command -v dotnet
```

## Linux

```bash
bash tools/native-elf-selfhost.sh
bash tools/native-clean-machine.sh
```

The second script copies gen1, `data/src`, and `data/guest-hello.vire` into a temp directory that has no `vire.dll`. It removes every `PATH` entry that contains a `dotnet` binary, then runs `./data/gen1 data/guest-hello.vire data/clean-hello.hex`. Decode the hex and run the ELF. Stdout is `hello from stage`. Exit 0.

## Windows

Run on Windows proof PC. WSL2 Ubuntu cannot execute gen1 PE.

```powershell
pwsh -File tools/native-selfhost-handoff.ps1
pwsh -File tools/native-clean-machine.ps1
```

Pass-after uses `data\gen1.exe` with the same `PATH` strip. Stdout is `hello from stage`. Exit 0.

## Compiler rebuild (optional)

Set `VIRE_CLEAN_MACHINE_REBUILD=1` to also compile `data/compile-native.vire` with gen1 in the same stripped `PATH`. That step is slower than hello. Hello is the L4 gate.

## What the isolated directory holds

- Linux: `data/gen1`, `data/guest-hello.vire`, `data/src/*`.
- Windows: `data/gen1.exe`, `data/guest-hello.vire`, `data/src/*`.
- No `dotnet`, no `vire.dll`, no `bin/`.
