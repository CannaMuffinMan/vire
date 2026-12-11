# Vire

Vire is a programming language. A program is one or more `.vire` files. The .NET 10 interpreter runs those files. A separate native compiler emits a Windows x64 PE or a Linux x64 ELF. Those images are not `dotnet` programs, and git does not store them.

The language manual is [GUIDE.md](GUIDE.md). Reporting and the guarantee list are in [SECURITY.md](SECURITY.md).

## Runtimes

These four names are not aliases.

| Runtime | What it is | Proof |
| --- | --- | --- |
| Interpreter | .NET 10 host. `dotnet run` and a published `vire` or `vire.exe` execute `.vire` on the .NET runtime. | `dotnet test` in `.github/workflows/check.yml` job `test`. |
| VC bytecode | Sealed `.vc` stages from `compiler.vire`. Magic `VIRE-VC2`. Not a PE and not an ELF. | Job `selfhost` runs `tools/selfhost-check.sh`. Windows twin is job `selfhost-windows` and `tools/selfhost-check.ps1`. |
| Native Windows x64 PE | gen1 PE at `data/gen1.exe`, emitted by `compile-native.vire`. | Job `native-selfhost-windows` runs `tools/native-selfhost-handoff.ps1`. That script compares SHA-256 of `data/gen1.hex` and `data/gen2.hex`. |
| Native Linux x64 ELF | gen1 ELF at `data/gen1.elf`, emitted by `compile-native.vire`. | `.github/workflows/native-elf.yml` job `native-elf-linux` runs `tools/native-elf-selfhost.sh`. That script requires the gen1 and gen2 hex SHA-256 to match three times. |

Linux does not run the PE. Job `native-elf-windows-hello` has Windows gen1 emit a Linux ELF hello. Job `native-elf-cross` runs that hello on Linux. It does not execute a PE.

Current self-host status is [NATIVE-COMPILER.md](NATIVE-COMPILER.md).

## What the tree can do

Each row is something this tree runs in a test, a sample, or a workflow. A feature with no row is not a promise.

| Capability | Limit that matters | Proof |
| --- | --- | --- |
| `listen` on `127.0.0.1` | Public bind needs `VIRE_BIND=public` and `VIRE_API_TOKEN` of at least 16 characters (`VireListen.cs`). | `tests/Vire.Tests/ListenTests.cs`, `tests/Vire.Tests/ListenSecurityTests.cs`. Native ELF fixture `tools/listen-reply-411.sh` in `native-elf.yml`. Health diff `tools/rebuild-health-diff.sh`. Sample `serve.vire`. |
| Static GET and HEAD of `site/` | No directory listing. Symlinks, `..`, and `.vire` sources are refused. | [GUIDE.md](GUIDE.md) section 12. `vault.vire` writes the sample site. |
| PostgreSQL 16 client | Linux proof is loopback `127.0.0.1` only. The guest is `src/rt-pg.vire`. | `check.yml` job `native-pg16-linux` runs `tools/pg-prove-pg16.sh` against the `postgres:16` service. `pg-scram-plus-prove.vire` is part of that script. |
| Postgres on Windows PE | The Windows jobs do not install PostgreSQL. They talk to the in-tree `VireProof` stub. | `tools/pg-prove-windows.ps1` (job `native-pg-windows`). TLS stub `tools/pg-tls-prove-windows.ps1` (job `native-pg-tls-windows`). Combined PE TLS ping `tools/pg-redis-tls-windows.ps1`. |
| Redis RESP2 client | Windows plaintext proof needs a live `redis-server`. Skip is a failure. Guest `src/rt-redis.vire`. | Job `native-redis-windows` runs `tools/redis-prove-windows.ps1`. |
| Redis over TLS | Loopback. Windows CI uses a stub, not a requirement that TLS Redis is installed. | Job `native-redis-tls-windows` runs `tools/redis-tls-prove-windows.ps1`. `tools/redis-tls-prove-linux.sh` exists and no workflow calls it. |
| OS DNS resolver | A and AAAA. Compressed-name hops cap at 16 (`src/rt-dns.vire`). Native `connect` stays on `127.0.0.1` (`src/rt-net.vire`). A resolved address is not a TCP target. | `tools/native-elf-dns-public.sh` in `native-elf.yml`. `tools/native-dns-public-windows.ps1` in `native-net.yml`. Notes in [docs/native-dns.md](docs/native-dns.md). |
| SHA-256 | `hash` and guest `sha256_bytes`. This is not a signature, a CSPRNG, or a content id. | `crypto.yml` runs `tools/crypto-prove.sh` and `crypto-mb.vire`. `tests/Vire.Tests/CryptoKatTests.cs` checks `crypto-abc.vire` against the FIPS 180-4 `abc` vector. |
| Outbound and listener TLS | Certificate checks stay on. TLS 1.2 minimum. No skip-verify flag. Native `tls_connect` is loopback. PE `tls_listen` is still marked in flight in `docs/FINISH-LIST.md`. | [docs/native-tls.md](docs/native-tls.md). Host tests `tests/Vire.Tests/TlsTests.cs` and `tests/Vire.Tests/TlsServerTests.cs`. Linux script `tools/native-elf-tls.sh`. |

Interpreter `fetch` and `post` can leave the machine. A real host must use `https`. `http` fails with `fetch allows https only` unless the host is a test origin (`VireNet.DemandPublic` in `VireNet.cs`). Userinfo is refused. Each redirect is checked again. Native TCP does not leave the machine. See [SECURITY.md](SECURITY.md).

## Quick start

You need the .NET 10 SDK, or Docker. The Docker image is the interpreter.

### Linux

```text
dotnet build vire.csproj -c Release
dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release
dotnet run -c Release -- tests.vire
```

`tests.vire` prints `pass` when every check it runs returns pass.

### Windows

Use the same three commands in a shell where `dotnet` is the .NET 10 SDK. `open` and `show` in that build do not draw a desktop window.

The desktop host is a separate project. It is still the interpreter.

```text
dotnet build windows/vire.windows.csproj -c Release
dotnet run --project windows/vire.windows.csproj -c Release -- work.vire
```

`work.vire` is the window sample. `board.vire` draws on a sheet. `term.vire` is the same window words in the terminal.

### Docker

```text
docker build -t vire .
docker run --rm vire tests.vire
```

`tests.vire` is in the image. Mount a folder to run your own program.

```text
docker run --rm -v "$PWD":/work vire my.vire
```

On Windows PowerShell, if Docker cannot mount the drive, copy the program onto `C:` or use a file already in the image. The image contains `tests.vire`, `count.vire`, `term.vire`, and `vault.vire`.

`compose.yaml` builds the same image and runs `tests.vire`.

### Publish the interpreter

CI job `publish` uploads single-file `linux-x64` and `win-x64` builds. Those files are the interpreter.

```text
dotnet publish vire.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o dist/linux-x64
dotnet publish vire.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/win-x64
```

This tree's `publish` job does not upload macOS or ARM builds. Job `test-linux-arm64` runs the link-count and hard-link tests on `ubuntu-24.04-arm`. It does not publish an ARM interpreter.

## Build a native binary

The host compiler writes hex. The proof scripts decode it. Run them on the OS that will execute the image. A Linux machine does not execute `data/gen1.exe`.

Linux, from this repository, with the .NET 10 SDK:

```text
dotnet build vire.csproj -c Release
bash tools/native-elf-selfhost.sh
```

The script writes `data/gen1.elf`, runs it on `guest-hello.vire`, and checks that stdout is `hello from stage`. It then has gen1 compile gen2 and requires the hex SHA-256 to match three times. The gen1 ELF and the PE file written in that script must each be at most 999424 bytes. The script does not execute the PE.

Windows PowerShell:

```text
dotnet build vire.csproj -c Release
pwsh -File tools/native-selfhost-handoff.ps1
```

That script writes `data/gen1.exe` and compares SHA-256 of the gen1 and gen2 hex. Details for a machine that no longer has `dotnet` on `PATH` are in [docs/native-clean-machine.md](docs/native-clean-machine.md).

## Security model

The interpreter does not give a program the whole disk.

- `read`, `write`, and the other file builtins go through `VirePaths.DataOrSite`. The path must stay under `data/` or `site/`. The error is `files stay in data or site`. `tests/Vire.Tests/PathSsrfTests.cs` covers that gate.
- Rooted paths, `..`, device names, trailing dots and spaces, and reparse points are refused. `run` and `use` stay out of `data/` and `site/`.
- Writes cannot use an extension in `BlockedWriteExt` in `VirePaths.cs`. That list includes executables, scripts, and `.vire`. `.vc` is not on it. `.vc` bytes are sealed when the extension is `.vc` (`Vire.cs` write path).
- `listen` binds `127.0.0.1` unless you set a public bind and a long token. `POST /block` needs a Bearer secret. Caps do not make a listener safe on the open internet.
- A `.vc` file is an AES-256-GCM `VC2` seal. You need `VIRE_SEAL_KEY` or `--seal-key-file`. Anyone who has the interpreter and the key can read the program. The seal is not the PE and not the ELF.

Native images add their own gates. ELF and PE `connect` stay on `127.0.0.1`. DNS is a separate UDP query. Section characteristics, crash logs, and the native TLS rules are in [SECURITY.md](SECURITY.md) and [docs/native-tls.md](docs/native-tls.md). Live findings are in [FINDINGS-LEDGER.md](FINDINGS-LEDGER.md).

## Caps

Host defaults are in `Budget` and `Machine` in `Vire.cs`. `tests/Vire.Tests/CrashTests.cs` method `WhilePassLimitFollowsStepBudget` shows that a 120000-pass loop is allowed when `VIRE_BUDGET` is 5000000.

| Cap | Value |
| --- | --- |
| Steps | 1000000 by default. `VIRE_BUDGET` may be from 1 to 5000000 (`Program.ProgramStepCap`). |
| `while` passes | The same number as the step cap. `ApplyStepLimit` sets both. |
| Calls | 64. Compiler mode sets 256 (`UseCompilerLimits`). |
| Nested `run` | 8. |
| `use` files | 32. |
| Text | 1000000 characters. Compiler mode uses 2000000. |
| List and map items | 100000. Compiler mode uses 1000000. |
| `listen` | Fresh budget per request, 5 second deadline, at most 64 in flight, body at most 1000000 bytes. |
| Native arena | 33554432 bytes (`src/rt.vire`). |
| gen1 image | At most 999424 bytes in the self-host scripts. |

The host compiler's own step ceiling is 50000000 (`CompilerStepCap`). `VIRE_BUDGET` cannot raise a guest program to that number. Other native numbers are in [docs/native-limits.md](docs/native-limits.md). Do not raise the guarded caps listed there.

## Status

The gen1 and gen2 hex match is closed on this tree. [NATIVE-COMPILER.md](NATIVE-COMPILER.md) records that, and the two self-host scripts above are the check.

The supported interpreter line is this repository on .NET 10. Older XOR `VIRE1` seals are refused.

These are not finished. Do not write programs that depend on them yet.

- WebSocket over TLS, and a one-line JSON log with a timestamp, a level, a message, and fields. That work is pull request 222. It is open. No workflow on this tree runs that proof. `src/rt-log.vire` on this tree is an earlier helper. Its comment says it is not linked into gen1, and its line has `level` and `msg` only.
- A CSPRNG and content identifiers are not in `Machine.Builtins`. An in-flight security audit is adding those, plus hashing and signature calls that are not the SHA-256 and HMAC-SHA256 already on this tree. `hmac` is a builtin (`Program.HmacSha256`). `crypto-prove.vire` checks an HS256 JWT vector, and `crypto.yml` runs that file. Do not treat the audit's new calls as available.

## CI

| Workflow | When | What a green run executes |
| --- | --- | --- |
| `check.yml` | push, pull request | Interpreter build and `dotnet test`, VC self-host, Windows PE self-host, the Postgres and Redis jobs named above, and single-file `linux-x64` and `win-x64` artifacts. |
| `native-elf.yml` | push, pull request | ELF hello, files, loopback TCP, public DNS, the listen header fixture, the health diff, and gen1 equals gen2. |
| `native-net.yml` | push, pull request | `tools/native-net-windows.ps1` and `tools/native-dns-public-windows.ps1`. |
| `native-security.yml` | push, pull request | `tools/native-security-linux.sh`, `tools/native-sec-emu-check.sh`, and the Windows security scripts in that file. |
| `crypto.yml` | push, pull request | Ubuntu runs `tools/crypto-prove.sh` and `crypto-mb.vire`. Windows runs `tools/crypto-prove-windows.ps1`. |
| `native-json.yml` | push, pull request | `tools/json-prove.sh` and `tools/json-prove-windows.ps1`. |
| `native-limits.yml` | push, pull request | `tools/native-limits-check.sh` and `tools/native-limits-windows.ps1`. |
| `native-at.yml` | push, pull request | `tools/at-map-check.sh` and `tools/at-map-windows.ps1`. |
| `native-gen2-heap.yml` | push, pull request | `tools/gen2-heap-check.sh` and `tools/gen2-heap-windows.ps1`. |
| `fuzz.yml` | nightly schedule, or manual | In-process fuzz. It does not run on every pull request. See [FUZZ-CAMPAIGN.md](FUZZ-CAMPAIGN.md). |

## More docs

- [GUIDE.md](GUIDE.md) is the language manual.
- [SECURITY.md](SECURITY.md) is the guarantee list and how to report a vulnerability.
- [docs/LANGUAGE.md](docs/LANGUAGE.md) is a short grammar note.
- [docs/native-tls.md](docs/native-tls.md), [docs/native-dns.md](docs/native-dns.md), [docs/native-limits.md](docs/native-limits.md), and [docs/native-clean-machine.md](docs/native-clean-machine.md) are the native notes.
- [CHANGELOG.md](CHANGELOG.md) is the change log.
- [LICENSE](LICENSE) is MIT.
