# Vire 301 — Native Compilation — Linux x86-64 ELF & Windows x64 PE

This lesson emits a native image with `compile-native.vire`. The result is machine code. It is not `VC2` bytecode.

## What the compiler writes

`compile-native.vire` `use`s `src/pe.vire`, `src/elf.vire`, `src/rt-net.vire`, `src/rt-ws.vire`, and `src/rt-tls.vire`. It prints progress lines `go`, `loaded`, `needs-ok`, `emitted`, and `compiled`.

The output file is hex text. Decode the hex to get the ELF or PE bytes. Git does not store those binaries.

Usage from the compiler itself:

```text
usage: compile-native source.vire out.hex
```

`args` are the source path, the hex path, and an optional third argument `elf` or `pe`. On Linux, `linux` is true, so the default image is ELF. On Windows the default is PE. Pass `elf` or `pe` to override.

Like `compiler.vire`, the native compiler reads the guest with `read`. Copy the guest into `data/` first.

## Linux hello

From the repository root, after `dotnet build -c Release`:

```text
mkdir -p data
cp samples/guest-hello.vire data/guest-hello.vire
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/guest-hello.vire data/guest-hello.hex
python3 -c 'from pathlib import Path; Path("data/guest-hello.elf").write_bytes(bytes.fromhex(Path("data/guest-hello.hex").read_text().strip()))'
chmod +x data/guest-hello.elf
./data/guest-hello.elf
```

Stdout is `hello from stage`. The file starts with ELF magic `7f 45 4c 46`.

`tools/native-elf-hello.sh` is the CI recipe for that hello. Compiling `samples/guest-hello.vire` without the copy fails with `could not read guest-hello.vire`.

## Windows PE

On Windows:

```text
dotnet build vire.csproj -c Release
pwsh -File tools/native-selfhost-handoff.ps1
```

That writes `data/gen1.exe`. Run it on Windows. Linux does not execute this PE. To emit a PE hex from a Linux host for later Windows execute, pass `pe` as the third argument. Execute proof still belongs on Windows.

`tools/native-pe-emu-check.sh` runs a short Unicorn check. That is not a substitute for a Windows execute proof when the change touches native Windows behavior.

## Self-host

Linux:

```text
bash tools/native-elf-selfhost.sh
```

The script writes `data/gen1.elf`, runs hello, compiles `compile-native.vire` again, and requires the two hex images to have the same SHA-256. The ELF must be at most 999424 bytes.

Windows: `tools/native-selfhost-handoff.ps1`.

A machine that already has gen1 can compile hello with `dotnet` removed from `PATH`. See [docs/native-clean-machine.md](../native-clean-machine.md).

## What changes in a native guest

Native images include only the runtime the guest needs. A hello guest stays a small static image. A guest that `listen`s, speaks TLS, or uses JSON pulls in the matching `src/rt-*.vire` emitters.

Native caps that stay fixed:

| Cap | Value |
| --- | --- |
| Arena | 33554432 bytes |
| Call frames | 64 |
| Tight loop | 2000000 trips in `rt_loop_tick` |
| gen1 PE / compiler image policy | 999424 bytes |

`VIRE_BUDGET` does not change the native tight-loop counter. [docs/native-limits.md](../native-limits.md) lists the rest.

Native `connect` and `tls_connect` stay on `127.0.0.1`. Native `os_random` is not the host builtin. Host `os_random` is `samples/sec-os-prove.vire`.

## Hands-on

1. Compile and run the ELF hello.
2. Confirm `file data/guest-hello.elf` reports an ELF 64-bit LSB executable, or check the magic bytes.
3. Read the first 20 lines of `compile-native.vire` and find the `use "src/…"` lines.

## Exercise

Copy `samples/guest-expr.vire` to `data/guest-expr.vire`, compile it to ELF, and run it. First run the source on the interpreter and record stdout. The native image must print the same line.

## Check

- Interpreter and ELF print the same `guest-expr` result.
- Hello prints `hello from stage`.

## Next

[Vire 302 — Security Model, TLS, Cryptography & Sandboxing Deep Dive](vire-302.md)
