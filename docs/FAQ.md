# Vire FAQ

This FAQ matches the `native-compiler` tree after the public-root cleanup. Commands assume a Release build from the repository root.

## What is Vire?

Vire is a small programming language. The program you run ends in `.vire`. A file is a list of `define` blocks. A run starts at `define main`. Comments start with `~` and run to the end of the line. That program can `use` `.ts` and `.js` modules; Vire lowers them in its own compiler. See [POLYGLOT.md](POLYGLOT.md).

Vire exists so a program, its packages, its window, and its local site can be written in one language, with a folder sandbox around files. The same source can run on the .NET interpreter, as sealed `VC2` bytecode, or as a native Linux ELF or Windows PE.

## Why does Vire exist?

The project wants a language that is small enough to read, with a self-hosting compiler written in Vire, and with file access limited to `data/` and `site/` under the program folder. Native images are a separate proof: gen1 compiles the compiler, gen2 compiles it again, and the two hex images must match.

## How does Vire compare to other languages?

Vire is dynamically typed. Values are numbers, text, lists, maps, `true`, `false`, and `none`. There is no `struct` or `class` keyword. A map is the record type: `{"name": "ada", "year": 1815}`.

Calls use `with`: `area with 3, 4`. Names are created with `let n be 1`. Blocks end with `end`. That syntax is the language, not a thin layer over another language.

Vire is not a general replacement for Python, Go, or C#. It has no public package index, no native macOS image, and no native ARM image. Host `fetch` requires `https` and refuses private addresses. Native `connect` stays on `127.0.0.1`.

## What are the four runtimes?

They are not aliases.

1. **Interpreter.** `dotnet run` or a published `vire` binary. Needs .NET 10. Not a native image.
2. **`VC2` bytecode.** `compiler.vire` writes a `.vc` file with magic `VIRE-VC2`, AES-256-GCM, a random nonce, and a tag. Run it with `vire run file.vc`.
3. **Linux x64 ELF.** `compile-native.vire` writes hex. Decode the hex to run the image.
4. **Windows x64 PE.** The same compiler writes a PE when the host is Windows, or when the third argument is `pe`.

Linux does not execute a PE. This tree has no native ARM or macOS image.

## VM / VC2 versus native ELF / PE

| Question | `VC2` | Native ELF / PE |
| --- | --- | --- |
| Who compiles | `compiler.vire` | `compile-native.vire` |
| Output | sealed `.vc` | hex of an ELF or PE |
| Who runs it | the .NET interpreter, `vire run` | the OS, no interpreter |
| Seal key | required (`VIRE_SEAL_KEY` or `--seal-key-file`) | not used |
| Self-host check | `tools/selfhost-check.sh` compares unsealed payloads | `tools/native-elf-selfhost.sh` or `tools/native-selfhost-handoff.ps1` compares hex |

A `VC2` file is bytecode for the compiled machine in `Compiled.cs`. An ELF or PE is machine code plus the Vire runtime emitted from `src/`.

## How does the folder sandbox work?

The program folder is the directory of the `.vire` file you run. For `samples/hello.vire`, that folder is `samples/`.

`read`, `write`, `append`, `copy`, `erase`, `files`, `folders`, and `exists` go through `VirePaths.CheckName`. Rooted paths, `..`, device names, trailing dots or spaces, and reparse points fail with `files stay inside the program folder`. After that gate, `read` and `write` must sit under `data/` or `site/`. Otherwise the error is `files stay in data or site`.

`use` and `run` stay inside the program folder and stay out of `data/` and `site/`. `use` opens `.vire`, `.ts`, and `.js` files. A `.ts` or `.js` module is lowered by Vire's own compiler. The contract is [POLYGLOT.md](POLYGLOT.md).

On Linux, `write` creates missing parent folders under `data/` or `site/`. On Windows, `write` creates the parent directory when it is missing.

Vire will not write `.exe`, `.dll`, `.bat`, `.cmd`, `.ps1`, `.vire`, `.vc` as a guest program file, or other blocked extensions. The error is `vire will not write a program file` or a related refuse from `samples/limits.vire` (`files stay in data or site` for `bad.exe` at the program root).

## How does `use` resolution work?

`use "math.vire"` is resolved from the program folder, not from the current working directory and not from the repository root.

That is why `samples/app.vire` can `use "math.vire"`: both files sit in `samples/`. A proof program that `use "src/rt-json.vire"` must stay at the repository root. If that program moved into `samples/`, `use "src/…"` would look for `samples/src/…`, and `use "../src/…"` is refused.

`use` refuses a loop of files. At most 32 files are loaded. The command-line entry stays `.vire`. A path that is not `.vire`, `.ts`, or `.js` fails with `use stays inside the program folder and only opens .vire files`.

`need "ui"` loads `deps/ui/lib.vire` from the program folder and checks `deps.lock`. A missing lock name fails with `deps.lock does not name …`. A hash mismatch fails with `deps.lock does not match …`.

When you run a `.vc` that sits directly in `data/` or `site/`, the interpreter hops one folder up so `data/` still means the parent `data/`. Nested paths such as `data/conformance/…/prog.vc` stay nested.

## Which platforms and toolchains are supported?

| Piece | Support |
| --- | --- |
| Interpreter | .NET 10. `global.json` pins `10.0.403` with `latestFeature` roll-forward. CI uses `10.0.x`. |
| Interpreter publish | `linux-x64` and `win-x64` single-file. |
| Windows desktop window | `windows/vire.windows.csproj`, `net10.0-windows`. Not a native PE. |
| Native Linux | x86-64 ELF from `compile-native.vire`. |
| Native Windows | x64 PE from `compile-native.vire`. |
| Docker | Interpreter image. `ENTRYPOINT ["vire"]`. |
| TLS guests on Linux ELF | OpenSSL 3 (`libssl.so.3`, `libcrypto.so.3`). Hello and TCP-only images stay static. |

You need the .NET 10 SDK to build the interpreter. Native self-host scripts call that interpreter to write gen1.

## What are the current limitations?

- No `struct`, `class`, or static types.
- Call depth is 64. Nested `run` is 8. Default steps are 1,000,000. `VIRE_BUDGET` may raise the interpreter cap to 5,000,000.
- Lists and maps stop at 100,000 items. Text stops at 1,000,000 characters.
- `compiler.vire` and `compile-native.vire` read guest source with `read`, so the source and the output must sit under `data/` or `site/` of the compiler's program folder. Copy a guest to `data/` before you compile it.
- `compiler.vire` `read` cannot open `samples/hello.vire`. That path is outside `data/` and `site/`.
- Host `fetch` and `post` require `https` after the scheme check, and refuse private addresses.
- Native `connect` and `tls_connect` stay on `127.0.0.1`.
- Native images do not provide host `os_random`.
- A Windows PE empty TLS CA fails closed. Linux ELF treats an empty CA as the system store.
- `listen` binds loopback unless `VIRE_BIND=public` and `VIRE_API_TOKEN` is at least 16 characters.
- Caps stop runaway programs. They do not make a service safe to expose on the internet.
- The `VC2` seal stops casual reading. Anyone with the interpreter and the seal key can still read the program.
- There is no public package index.

Roadmap notes that are still open live in [docs/FINISH-LIST.md](FINISH-LIST.md) and [CHANGELOG.md](../CHANGELOG.md). Caps listed in [CONTRIBUTING.md](../CONTRIBUTING.md) are not raised.

## How do I run a program?

```text
dotnet build -c Release
dotnet exec bin/Release/net10.0/vire.dll samples/hello.vire
dotnet run -c Release -- samples/count.vire
```

A file with no `define main` fails with `a vire program needs define main`. A file that starts with `say` fails with `expected define, found say`.

## How do I compile and run bytecode?

```text
export VIRE_SEAL_KEY="$(python3 -c 'import os,base64; print(base64.b64encode(os.urandom(32)).decode())')"
mkdir -p data
cp samples/hello.vire data/hello-train.vire
dotnet exec bin/Release/net10.0/vire.dll --compiler compiler.vire data/hello-train.vire data/hello-train.vc
dotnet exec bin/Release/net10.0/vire.dll run data/hello-train.vc
```

Without a key, `vire run` exits 2 and prints `vire: a seal key is required (set VIRE_SEAL_KEY or --seal-key-file)`.

`vire keygen --out /tmp/vire.seal` writes 32 raw bytes with owner-only permissions and prints `seal key fingerprint` plus 8 hex characters.

## How do I compile a native hello?

```text
mkdir -p data
cp samples/guest-hello.vire data/guest-hello.vire
dotnet exec bin/Release/net10.0/vire.dll --compiler compile-native.vire data/guest-hello.vire data/guest-hello.hex
python3 -c 'from pathlib import Path; Path("data/guest-hello.elf").write_bytes(bytes.fromhex(Path("data/guest-hello.hex").read_text().strip()))'
chmod +x data/guest-hello.elf
./data/guest-hello.elf
```

Stdout is `hello from stage`. The optional third argument is `elf` or `pe`. On Linux the default is ELF. On Windows the default is PE.

## Troubleshooting

| What you see | What it means | What to do |
| --- | --- | --- |
| `usage: vire program.vire [args...]` | No program path | Pass a `.vire` file, `run file.vc`, or `keygen --out`. |
| `a vire program needs define main` | No `main` | Add `define main` … `end`. |
| `expected define, found say` | Top-level statements | Put statements inside `define`. |
| `name has no value` | Unknown name | Define it, or pass the right builtin arguments. |
| `that text is not a number` | `number with "nope"` | Catch it with `try` / `miss`, or pass numeric text. |
| `files stay in data or site` | Path outside those folders | Write `data/…` or `site/…`. |
| `files stay inside the program folder` | `..`, rooted path, or device name | Keep paths relative and inside the program folder. |
| `use stays inside the program folder and only opens .vire files` | `use` of a file that is not `.vire`, `.ts`, or `.js` | See `samples/baduse.vire`. |
| `while ran too long` | Loop hit the while-pass cap | See `samples/limits.vire`. Raise `VIRE_BUDGET` only within 1..5000000. |
| `VIRE_BUDGET must be from 1 to 5000000` | Budget 0 or too large | Unset it or pick a legal value. |
| `fetch allows https only` | `http://` URL | Use `https://`, and not a private address. |
| `stop is only valid inside while or for` | `stop` at the top of `main` | Use `stop` only in a loop. `halt with 1` ends the process. |
| `a seal key is required …` | `run` without a key | Set `VIRE_SEAL_KEY` or `--seal-key-file`. |
| `could not read that file` after `vire run` | Missing `.vc` or wrong folder | Compile first. Run from the repo root for `data/hello-train.vc`. |
| `files stay in data or site` while compiling | Source path not under `data/` or `site/` | Copy the guest into `data/` and compile `data/guest.vire`. |
| `compile failed` / `could not read guest-hello.vire` | Native compile of `samples/guest-hello.vire` | Copy it to `data/guest-hello.vire` first. |
| `dotnet: command not found` | SDK missing | Install .NET 10. |
| Window does not appear on Linux | Headless interpreter | Call `term` first, or set `VIRE_HEADLESS=1`. |

Errors print as `vire: line N col M: message` and exit 1. A missing seal key exits 2. An unexpected host exception exits 3. Set `VIRE_DEBUG=1` to print that host stack.

## How do I contribute?

Read [CONTRIBUTING.md](../CONTRIBUTING.md). Branch off `native-compiler`. Open one pull request per issue. Do not merge your own pull request.

A typical check:

```text
dotnet build -c Release
dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release
bash tools/check-no-private-brand.sh
bash tools/check-tracked-binaries.sh
```

Do not raise the native arena, list cap, step cap, compiler item cap, or gen1 PE size cap. Do not weaken the sandbox. Report a vulnerability privately as [SECURITY.md](../SECURITY.md) describes.

## Where should I go next?

- First program: [docs/training/vire-101.md](training/vire-101.md)
- Full curriculum: [docs/training/README.md](training/README.md)
- Language manual: [GUIDE.md](../GUIDE.md)
- Samples: [samples/](../samples/)
