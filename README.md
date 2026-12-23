# Vire

Vire is a small programming language. The program you run ends in `.vire`. A program is a set of `define` blocks. A run starts at `define main`. That program can `use` `.ts` and `.js` modules. The native compiler lowers those in Vire, with no Node, `tsc`, or other toolchain. The interpreter lowers the same subset in the host frontend. [docs/POLYGLOT.md](docs/POLYGLOT.md) is the contract.

Four runtimes exist, and they are not aliases:

| Runtime | What it is |
| --- | --- |
| Interpreter | .NET 10. `dotnet run` and a published `vire` binary execute source. They are not native images. |
| Sealed `VC2` bytecode | `compiler.vire` writes an AES-256-GCM `.vc` file. A `VC2` file is not an ELF and not a PE. |
| Linux x64 ELF | `compile-native.vire` emits a native Linux image. |
| Windows x64 PE | `compile-native.vire` emits a native Windows image. |

Start here:

- [Quick start](#quick-start)
- [Training guides](docs/training/README.md) — 15 hands-on lessons, from first program to compiler internals
- [FAQ](docs/FAQ.md)
- [Language manual](GUIDE.md)
- [Security](SECURITY.md)

Demos that do not import `src/` live under [`samples/`](samples/). Proof programs that `use "src/…"` stay at the repository root, because `use` is resolved from the program folder and `..` is refused.

## Quick start

You need the .NET 10 SDK. `global.json` pins SDK `10.0.403` and rolls forward on the 10.0 feature band. CI installs `10.0.x`.

```text
dotnet build -c Release
dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release
dotnet run -c Release -- tests.vire
dotnet run -c Release -- samples/hello.vire
```

`tests.vire` prints `pass`. `samples/hello.vire` prints `hello from vire`.

The interpreter command after a Release build is:

```text
dotnet exec bin/Release/net10.0/vire.dll samples/count.vire
```

`open` and `show` do not draw a desktop window on this Linux host. Use `term` or `VIRE_HEADLESS=1` for a terminal UI. A Windows desktop window uses `windows/vire.windows.csproj`.

Programs that `use "src/…"`, `use "checks/…"`, or `need` a root `deps/` package stay in the repository root. `guest-health-tls.vire` also stays here so its `data/tls-health-*.pem` paths stay on the repository `data/` folder.

Publish a single-file interpreter. The output still runs on .NET, not as gen1 ELF or PE.

```text
dotnet publish -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o dist/linux-x64
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/win-x64
```

Job `publish` in `.github/workflows/check.yml` publishes `linux-x64` and `win-x64`. This tree has no native ARM image and no native macOS image.

### Windows interpreter

Use the same `dotnet build`, `dotnet test`, and `dotnet run` commands. A desktop window uses the other project.

```text
dotnet build windows/vire.windows.csproj -c Release
dotnet publish windows/vire.windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/win-x64-windows
```

Run `samples/work.vire` or `samples/board.vire` with that published `vire.exe`. `samples/term.vire` is the terminal sample.

### Docker

The image runs the interpreter.

```text
docker build -t vire .
docker run --rm vire tests.vire
```

`tests.vire` is in the image. It prints `pass`.

Mount a folder when you want your own program.

```text
docker run --rm -v "$PWD":/work vire my.vire
```

`compose.yaml` builds the same image and runs `tests.vire`.

## Build a native binary

On Linux, from the repo root:

```text
dotnet build vire.csproj -c Release
bash tools/native-elf-selfhost.sh
```

The script writes raw `data/gen1.elf` and `data/gen1.pe`. It runs the hello guest, then checks that gen1 and gen2 are byte-identical for both images. On this tree the ELF is 880640 bytes and the PE is 872448 bytes. The cap stays 999424. A path that ends in `.hex` still writes hex text.

After gen1 exists, compile without the host:

```text
./data/gen1.elf --help
./data/gen1.elf data/guest-hello.vire data/guest-hello.elf
chmod +x data/guest-hello.elf
./data/guest-hello.elf
```

On Windows:

```text
dotnet build vire.csproj -c Release
pwsh -File tools/native-selfhost-handoff.ps1
```

That writes `data/gen1.exe` from a raw PE. Run it on Windows. Linux does not execute this PE. The compiler writes `.pe` because `.exe` stays a blocked write extension. Copy the `.pe` to `.exe` to run it.

A machine that already has `data/gen1.elf` or `data/gen1.exe` can compile hello and rebuild the compiler with `dotnet`, `python`, and `python3` removed from `PATH`. The recipe is [docs/native-clean-machine.md](docs/native-clean-machine.md). `bash tools/native-standalone-polyglot.sh` has gen1 compile a `.vire` program that `use`s `.ts` and `.js`, with those runtimes off `PATH`.

## What the tree proves

| Behavior | Proof |
| --- | --- |
| Interpreter runs `.vire` | `dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release`. Workflow `check`, job `test`. |
| Docker image runs the interpreter | `Dockerfile` publishes `vire` and sets `ENTRYPOINT ["vire"]`. `tests.vire` prints `pass` when its checks pass. |
| Sealed `VC2` stages match | `tools/selfhost-check.sh`. Job `selfhost`. Windows twin `tools/selfhost-check.ps1`, job `selfhost-windows`. |
| Linux x64 ELF, gen1 equals gen2 | `tools/native-elf-selfhost.sh`. Job `native-elf-linux`. Hello stdout is `hello from stage`. The ELF and PE must each be at most 999424 bytes. The same job runs the clean-machine rebuild and the standalone polyglot compile. |
| Windows x64 PE self-host | `tools/native-selfhost-handoff.ps1`. Job `native-selfhost-windows`. gen1 and gen2 PE bytes must match. |
| Windows gen1 emits a Linux ELF hello, and Linux runs it | `tools/native-elf-win-hello.ps1`, then `tools/native-elf-cross.sh`. Jobs `native-elf-windows-hello` and `native-elf-cross`. |
| Loopback HTTP `listen` | `samples/serve.vire` calls `listen with 0`. `tools/rebuild-health-diff.sh` checks `GET /health` on native ELF. `tests/Vire.Tests/ListenTests.cs` covers the host. |
| PostgreSQL 16 on loopback, with SCRAM and TLS | `tools/pg-prove-pg16.sh` against the `postgres:16` service in job `native-pg16-linux`. Host stdout must match the ELF. |
| PostgreSQL TLS and Redis TLS on Windows PE | `tools/pg-tls-prove-windows.ps1` and `tools/redis-tls-prove-windows.ps1` talk to loopback stubs. They do not install PostgreSQL 16 or `redis-server`. Jobs `native-pg-tls-windows` and `native-redis-tls-windows`. |
| Redis RESP2 over TLS on Linux | `tools/redis-tls-prove-linux.sh`. Throwaway CA. `127.0.0.1` only. |
| DNS query to the OS nameserver list | Guest `resolve` does not call `getaddrinfo`. `tests/Vire.Tests/NativeNetTests.cs` asserts that string is absent from the PE. Linux reads `/etc/resolv.conf` (`src/rt-dns.vire`). Windows calls `GetNetworkParams` (`src/pe.vire`, `src/rt-net.vire`). `tools/native-elf-dns-public.sh` and `tools/native-dns-public-windows.ps1` require an address for `one.one.one.one` and `no such name` for `no-such-name-vire-dns.invalid`. |
| SHA-256, HMAC-SHA256, JWT HS256 | `tools/crypto-prove.sh` and `samples/crypto-mb.vire`. Workflow `crypto`. `tests/Vire.Tests/CryptoKatTests.cs`. |
| SHA-512, HMAC-SHA512, Ed25519, replay guard, CIDv1 | Host guests `sec-sha-prove.vire`, `sec-ed-prove.vire`, `sec-guard-prove.vire`, and `sec-cid-prove.vire` in `tests/Vire.Tests/SecKatTests.cs`. Job `test`. `tools/sec-linux.sh` compiles those four to ELF. No workflow calls that script. |
| Host `os_random` | `samples/sec-os-prove.vire` in `SecKatTests.OsRandomReturnsDistinctBytes`. Job `test`. `Vire.cs` fills 1 to 256 bytes from `RandomNumberGenerator`. Native images do not call `getrandom` or `BCryptGenRandom`. |
| Listen `ed_verify`, HTTP 429, HTTP 204, allowlisted CORS | Linux ELF in `tests/Vire.Tests/NativeEdListenTests.cs`, job `test`. The same tests compile a PE and do not run it. `tools/ed-listen-windows.ps1` runs the PE and is not a workflow step. Host contract: `ListenTests.ReplyContractEmits429AndPreflight204WithAllowlistedCors`. The allowlisted origin is `https://app.example`. A foreign `Origin` is not echoed, and `*` is absent. |
| WebSocket and `wss` frames | `tools/ws-proto-linux.sh` in job `native-elf-linux`. `tools/ws-proto-windows.ps1` in job `native-windows`. `wss` is `tls_listen` on `127.0.0.1` (`src/rt-ws.vire`). `tools/rebuild-listen-wss-diff.sh` is not a workflow step. |
| One-line JSON log | `src/rt-log.vire` through `tools/log-json-linux.sh` (job `native-elf-linux`) and `tools/ws-proto-windows.ps1` (job `native-windows`). A guest `use`s the helper. It is not part of the compiler image. `log_redact` masks `_token`, `_secret`, `_password`, `_passwd`, and `_auth`. It does not mask `_key` or `_nonce`. |
| PBKDF2 | `tests/Vire.Tests/KdfKatTests.cs` runs `pbkdf2-prove.vire` on the host and as an ELF. |
| Path sandbox | File builtins must land in `data/` or `site/`. `tests/Vire.Tests/PathSsrfTests.cs`. |
| Windows desktop window | Interpreter project `windows/vire.windows.csproj` with `samples/work.vire`. This host is not a native PE. |

Native TCP `connect` and `tls_connect` stay on `127.0.0.1` ([docs/native-tls.md](docs/native-tls.md)). Host `fetch` and `post` call `Dns.GetHostAddresses` (`VireNet.cs`), require `https`, and refuse private addresses.

## Security model

Guest paths go through one gate, `VirePaths.CheckName`. [SECURITY.md](SECURITY.md) calls that gate `SafeName`. It refuses a rooted path, `..`, an NTFS alternate data stream, a Windows device name, a trailing dot or space, and a reparse point. `read` and `write` must then sit under `data/` or `site/`. The error is `files stay in data or site`. `run` and `use` stay out of those two folders.

Caps from `Vire.cs` and `src/rt.vire`:

| Cap | Value |
| --- | --- |
| Steps, default | 1000000 |
| `VIRE_BUDGET` on the interpreter | 1 through 5000000. That value is both the step cap and the while-pass cap. |
| Compiler host budget | 50000000 (`CompilerStepCap`) |
| Call depth | 64 |
| Nested `run` | 8 |
| List and map items | 100000. Compiler mode uses 1000000. |
| Text | 1000000 characters |
| Native arena | 33554432 bytes |
| Native tight loop | `rt_loop_tick` stops at 2000000 trips. A wait resets that counter (`src/rt-more-emit.vire`). `VIRE_BUDGET` does not change it. |
| `listen` | 64 in flight. Headers wait 5 seconds. Bodies wait 10 seconds and must be at most 1 MB. |
| `fetch` | Body at most 1000000 bytes. Wait 8 seconds. At most 3 redirects, and each hop is checked again. |

`listen` binds `127.0.0.1` unless `VIRE_BIND` is `public` and `VIRE_API_TOKEN` is at least 16 characters. `POST /block` needs `Authorization: Bearer` of at least 16 characters. These caps stop a runaway program. They do not make a program safe to expose on the internet.

The `VC2` seal stops casual reading and casual patches. A person who has the interpreter and the seal key can still read the program.

`tls_connect` and `tls_wrap` keep certificate checks on. Linux ELF treats an empty CA as the system store (`SSL_CTX_set_default_verify_paths` in `src/rt-tls.vire`). A Windows PE empty CA skips `tls_loadca`. `tls_verify` then fails because `tls_store` is null (`src/rt-tls-pe.vire`). Run the PE TLS proofs on Windows (`tools/tls-schannel-windows.ps1`).

The host calls `RandomNumberGenerator` for the seal key, the seal nonce (`VireSeal.cs`), and host DNS query ids (`VireDns.NewId`).

## CLI

```text
vire program.vire [args...]
vire run file.vc [args...]
vire keygen --out <path>
```

`--compiler` raises host compiler limits and prints progress. `--seal-key-file` loads a 32-byte seal key from a file outside the program folder. `VIRE_SEAL_KEY` is the base64 form of that key. `payload-sha256` and `payload-write` inspect a sealed `.vc` after the key is loaded.

## CI proof matrix

| Workflow | What the jobs prove |
| --- | --- |
| `check` | Interpreter tests (including Ed25519 listen, CIDv1, host `os_random`, and the 429/204 CORS ELF), VC self-host, Windows PE self-host, `wss` frames and the JSON log on Windows, PostgreSQL 16 on Linux, PostgreSQL and Redis TLS on Windows, single-file interpreter publish. |
| `native-elf` | ELF hello, files, `O_NOFOLLOW`, loopback TCP, public DNS, `GET /health`, one-line JSON log, `ws` and `wss` frames, gen1 equals gen2, and a Windows-emitted ELF hello that Linux runs. |
| `native-net` | Windows PE network handoff and public DNS. |
| `native-security` | `tools/native-security-linux.sh`, `tools/native-sec-emu-check.sh`, and the Windows pair. |
| `native-limits` | `tools/native-limits-check.sh` and `tools/native-limits-windows.ps1`. |
| `native-json` | `tools/json-prove.sh` and `tools/json-prove-windows.ps1`. |
| `native-at` | `tools/at-map-check.sh` and `tools/at-map-windows.ps1`. |
| `native-gen2-heap` | `tools/gen2-heap-check.sh` and `tools/gen2-heap-windows.ps1`. |
| `crypto` | `tools/crypto-prove.sh`, the 1 MB SHA-256 vector, and `tools/crypto-prove-windows.ps1`. |
| `fuzz` | Nightly in-process campaign and a short native PE run under Unicorn. Not a pull-request check. |

## More documents

- [docs/training/README.md](docs/training/README.md) is the training curriculum.
- [docs/FAQ.md](docs/FAQ.md) answers common questions.
- [GUIDE.md](GUIDE.md) is the language manual.
- [SECURITY.md](SECURITY.md) is how to report a vulnerability, and what is guaranteed.
- [CONTRIBUTING.md](CONTRIBUTING.md) is how to open a pull request.
- [NATIVE-COMPILER.md](NATIVE-COMPILER.md) is the self-host status.
- [docs/native-clean-machine.md](docs/native-clean-machine.md) compiles hello and rebuilds the compiler with gen1, and with no `dotnet` or `python` on `PATH`.
- [docs/native-dns.md](docs/native-dns.md) is the DNS query rules.
- [docs/native-tls.md](docs/native-tls.md) is the TLS guest API.
- [docs/native-limits.md](docs/native-limits.md) is the native numeric caps.
- [docs/LANGUAGE.md](docs/LANGUAGE.md) is the `at` grammar.
- [docs/POLYGLOT.md](docs/POLYGLOT.md) is the polyglot frontend contract and the TypeScript/JavaScript subset.
- [CHANGELOG.md](CHANGELOG.md) records what landed on this line.
- [docs/FINDINGS-LEDGER.md](docs/FINDINGS-LEDGER.md) and [docs/FUZZ-CAMPAIGN.md](docs/FUZZ-CAMPAIGN.md) are the security evidence.
- [docs/COMPILE-PERF.md](docs/COMPILE-PERF.md) is the host compile steps record.
- [docs/SECURITY-AUDIT.md](docs/SECURITY-AUDIT.md) is the security audit.

## License

MIT. See [LICENSE](LICENSE).
