# Vire 305 — Production Deployment, Tooling & Contributing to Vire

This lesson covers how to ship a Vire program, which tools prove a change, and how to contribute.

## Choose a runtime

| Goal | Ship |
| --- | --- |
| Develop and debug | Interpreter: `dotnet exec bin/Release/net10.0/vire.dll program.vire` |
| Hand someone bytecode | `.vc` plus the interpreter and the seal key, out of band |
| Linux service or tool with no .NET | ELF from `compile-native.vire` |
| Windows native image | PE from `compile-native.vire`, proven on Windows |
| Repeatable interpreter host | Docker image from the repository `Dockerfile` |

Do not call a published `vire` binary a native image. Do not call a `.vc` an ELF.

## Interpreter publish

```text
dotnet publish -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o dist/linux-x64
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/win-x64
```

CI job `publish` does the same. Keep `data/` and `site/` next to the program folder you deploy.

## Docker

```text
docker build -t vire .
docker run --rm -v "$PWD":/work vire my.vire
```

The image runs as user `vire`. Mount a folder when the program must write `data/` or `site/`.

## Native deploy

1. Build gen1 with the self-host script for that OS.
2. Compile the guest to hex.
3. Decode hex to ELF or PE.
4. Run the image on the matching OS.
5. Keep TLS guests on a machine that has the TLS stack that image needs. Linux TLS ELFs need OpenSSL 3.

A clean machine with gen1 and no `dotnet` can still compile hello. [docs/native-clean-machine.md](../native-clean-machine.md).

`listen` in production still defaults to loopback. A public bind needs the token rules in lesson 202. Caps do not replace a reverse proxy, TLS at the edge, or an auth review.

## Tooling map

| Tool | Role |
| --- | --- |
| `dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release` | Interpreter and dual-mode tests |
| `tools/selfhost-check.sh` | `VC2` stage payloads match |
| `tools/native-elf-selfhost.sh` | Linux gen1 hex equals gen2 hex |
| `tools/native-selfhost-handoff.ps1` | Windows PE self-host |
| `tools/crypto-prove.sh` | SHA-256 / HMAC / JWT vectors |
| `tools/check-no-private-brand.sh` | No private brand strings |
| `tools/check-tracked-binaries.sh` | No tracked build binaries |
| `tools/samples-check.ps1` | Selected sample stdout |

Workflows are listed in [README.md](../../README.md). Nightly `fuzz` is not a pull-request check.

## Contributing

Read [CONTRIBUTING.md](../../CONTRIBUTING.md).

- Branch off `native-compiler`.
- One pull request per issue.
- Do not merge your own pull request.
- Fail-before / pass-after when you fix a bug or tighten a check.
- Do not skip, delete, or weaken tests.
- Do not raise caps.
- Do not weaken the sandbox.
- Linux or emulator results are not a substitute for Windows PE proof when the change touches native Windows behavior.

A typical local check:

```text
dotnet build -c Release
dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release
bash tools/check-no-private-brand.sh
bash tools/check-tracked-binaries.sh
```

Report a vulnerability through GitHub private vulnerability reporting, as [SECURITY.md](../../SECURITY.md) describes. Do not open a public issue for a security report.

Keep the repository free of private brand strings. The brand check must pass.

## Hands-on

1. Run the typical local check.
2. Publish a linux-x64 interpreter into `dist/linux-x64` if you are on Linux.
3. Run `dist/linux-x64/vire samples/hello.vire`.
4. Read `CONTRIBUTING.md` merge bar.

## Exercise

Write a short deploy note for one program you built in this course. Include:

- which runtime you chose and why
- the exact build and run commands
- where `data/` and `site/` live
- which check you ran

Then run those commands once and paste the stdout into your notes.

## Check

- The note names a real runtime from this tree.
- The commands match [README.md](../../README.md) or this lesson.
- `samples/hello.vire` still prints `hello from vire` on the runtime you chose, or the native hello prints `hello from stage`.

## Course complete

Return to the [curriculum index](README.md), the [FAQ](../FAQ.md), or [GUIDE.md](../../GUIDE.md).
