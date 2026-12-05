# Vire

Vire is a small programming language. Programs are `.vire` files. Anyone with Docker, or the .NET 10 SDK, can run the interpreter. A Windows desktop build can also open a window. Native execution is a separate Windows x64 PE or Linux x64 ELF image, not `dotnet`. Binaries are not stored in git. GitHub Actions uploads single-file interpreter builds as workflow artifacts.

The manual is [GUIDE.md](GUIDE.md).

## Runtimes

These four names are not aliases.

| Runtime | Meaning | Proof on this tree |
|---|---|---|
| Interpreter | .NET 10 host. `dotnet run` and a published `vire` or `vire.exe` execute `.vire` on the .NET runtime. This is not native. | Commands in this file. Host tests in `.github/workflows/check.yml`. |
| VC bytecode | Sealed `.vc` stages from `compiler.vire`. Example: `dotnet exec vire.dll run data/stage1.vc`. Not a PE image and not an ELF image. | `check.yml` job `selfhost` runs `tools/selfhost-check.sh`. Windows twin: job `selfhost-windows` and `tools/selfhost-check.ps1`. |
| Native Windows x64 PE | gen1 PE at `data/gen1.exe`, emitted by `compile-native.vire`. | `check.yml` job `native-selfhost-windows` runs `tools/native-selfhost-handoff.ps1`. |
| Native Linux x64 ELF | gen1 ELF at `data/gen1.elf`, emitted by `compile-native.vire`. | `.github/workflows/native-elf.yml` job `native-elf-linux` last step `tools/native-elf-selfhost.sh`. |

Linux PE is unsupported. `native-elf.yml` job `native-elf-windows-hello` has Windows gen1 emit a Linux ELF hello. That job does not execute a PE on Linux.

Docker and `dotnet publish` in the sections below still start the interpreter.

## Run with Docker

This does not depend on a Windows PC. The image runs the interpreter.

```text
docker build -t vire .
docker run --rm vire tests.vire
```

`tests.vire` is inside the image. It should print `pass`.

To run your own program, mount the folder that contains it:

```text
docker run --rm -v "$PWD":/work vire my.vire
```

On Windows PowerShell, if Docker cannot mount the drive, copy the program into a folder on `C:` or keep using the files already in the image: `tests.vire`, `count.vire`, `term.vire`, and `vault.vire`.

## Interpreter (.NET 10)

```text
dotnet build -c Release
dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release
dotnet run -c Release -- tests.vire
```

That runner uses the terminal. `open` and `show` do not draw a desktop window.

Publish a single-file interpreter for another machine:

```text
dotnet publish -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o dist/linux-x64
dotnet publish -c Release -r linux-arm64 --self-contained true -p:PublishSingleFile=true -o dist/linux-arm64
dotnet publish -c Release -r osx-x64 --self-contained true -p:PublishSingleFile=true -o dist/osx-x64
dotnet publish -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=true -o dist/osx-arm64
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/win-x64
```

Those outputs are still the interpreter. They are not gen1 PE and not gen1 ELF.

## Windows desktop window

`vire.windows.csproj` opens a real window for `work.vire` and `board.vire`. Build it with:

```text
dotnet build windows/vire.windows.csproj -c Release
dotnet publish windows/vire.windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/win-x64-windows
```

This is the interpreter with a desktop host, not native PE.

## License

MIT. See [LICENSE](LICENSE).
