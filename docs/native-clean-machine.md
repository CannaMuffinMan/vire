# Clean-machine gen1

How to compile with gen1 when `dotnet`, `python`, and `python3` are not on `PATH`.

The host SDK produces gen1 once. After that, the gen1 binary compiles Vire programs and rebuilds itself. It writes a raw Linux ELF or a raw Windows PE. A path that ends in `.hex` still writes hex text. This recipe does not decode hex and does not call Python.

## What you need

- Linux: `data/gen1` or `data/gen1.elf` from `tools/native-elf-selfhost.sh`.
- Windows: `data/gen1.exe` from `tools/native-selfhost-handoff.ps1`.
- Staged compiler files under `data/src`, plus `src/` when gen1 rebuilds `compile-native.vire`. The scripts copy them.
- `data/guest-hello.vire`.

Caps stay arena 33554432, list 100000, steps 5000000, compiler `itemCap` 1000000, gen1 image `<= 999424`. This recipe does not change them. The measured gen1 on this tree is 880640 bytes for ELF and 872448 bytes for PE.

Native `read` and `write` stay inside `data/` and `site/`. Compile inputs and outputs for gen1 belong under those folders.

## Linux

```bash
bash tools/native-elf-selfhost.sh
bash tools/native-clean-machine.sh
bash tools/native-standalone-polyglot.sh
```

`tools/native-elf-selfhost.sh` writes raw `data/gen1.elf` and `data/gen1.pe`. gen1 then writes gen2. The script requires `cmp` equality, and the same SHA-256, three times for ELF. It also requires the PE gen1 emitted to match the PE gen2 emitted.

`tools/native-clean-machine.sh` copies gen1, `data/src`, `src/`, `data/compile-native.vire`, and `data/guest-hello.vire` into a temp directory that has no `vire.dll`. It puts only the shell tools that proof needs on `PATH`, so `dotnet`, `python`, and `python3` are absent. Then it runs:

```text
./data/gen1 data/guest-hello.vire data/clean-hello.elf
./data/gen1 data/compile-native.vire data/clean-gen2.elf
```

Hello stdout is `hello from stage`. Exit 0. `clean-gen2.elf` must match gen1 byte for byte.

`tools/native-standalone-polyglot.sh` uses the same `PATH` strip. gen1 compiles `data/poly/prog.vire`, which `use`s `math.ts` and `format.js`. The native program prints:

```text
n=42
hi ada
7
```

## Windows

Run on a Windows machine. Linux does not execute gen1 PE.

```powershell
pwsh -File tools/native-selfhost-handoff.ps1
pwsh -File tools/native-clean-machine.ps1
```

The handoff writes raw `data/gen1.pe` and copies it to `data/gen1.exe`. gen2 is `data/gen2.pe`. The script requires those two PE files to have the same SHA-256.

The clean-machine script strips `PATH` entries that contain `dotnet`, `python`, or `python3`. gen1 writes `data/clean-hello.pe`, the script copies that file to `.exe`, and stdout is `hello from stage`. gen1 then writes `data/clean-gen2.pe`, which must match `data/gen1.exe`.

`.exe` remains a blocked write extension. The runnable copy is made outside the compiler.

## What the isolated directory holds

- Linux: `data/gen1`, `data/guest-hello.vire`, `data/compile-native.vire`, `data/src/*`, and `src/*`.
- Windows: `data/gen1.exe`, `data/guest-hello.vire`, `data/compile-native.vire`, `data/src/*`, and `src/*`.
- No `dotnet`, no `python`, no `vire.dll`, no `bin/`.

## Compiler CLI

```text
compile-native program.vire [out] [elf|pe|hex]
compile-native program.vire -o out [--elf|--pe|--hex]
compile-native --help
```

The default output is a raw image next to the program: `.elf` on Linux, `.pe` on Windows. `--help` prints that usage and exits 0.
