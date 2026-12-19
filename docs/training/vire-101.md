# Vire 101 — Getting Started & Building Vire

This lesson gets a working interpreter on your machine and runs a first `.vire` program.

## Prerequisites

- A Linux or Windows machine
- Git
- The .NET 10 SDK (`dotnet --version` should print a 10.0.x version)

`global.json` pins SDK `10.0.403` and rolls forward on the 10.0 feature band.

Optional: Docker, if you want the interpreter image instead of a local SDK.

## Clone and build

```text
git clone https://github.com/CannaMuffinMan/vire.git
cd vire
git checkout native-compiler
dotnet build -c Release
```

The build writes `bin/Release/net10.0/vire.dll`. That file is the interpreter. It is not a native ELF or PE.

Run the smoke program:

```text
dotnet run -c Release -- tests.vire
```

`tests.vire` loads `checks/core.vire`, runs every `.vire` file in `systems/`, and prints `pass` when the checks succeed. You will also see lines such as `tiny pass`.

## Run your first program

`samples/hello.vire` is:

```vire
define main
  say "hello from vire"
end
```

Run it:

```text
dotnet run -c Release -- samples/hello.vire
```

or, after the Release build:

```text
dotnet exec bin/Release/net10.0/vire.dll samples/hello.vire
```

Stdout is `hello from vire`.

A Vire file is only definitions. The run starts at `define main` and stops at the matching `end`. `say` prints one line. `~` starts a comment.

## What a missing program looks like

With no arguments, the interpreter prints usage and exits 2:

```text
usage: vire program.vire [args...]
       vire run file.vc [args...]
       vire keygen --out <path>
```

## Write a program of your own

Create a folder outside the samples if you like. The folder that holds the file is the program folder.

`hello-you.vire`:

```vire
define main
  say "hello from my first program"
end
```

```text
dotnet exec bin/Release/net10.0/vire.dll hello-you.vire
```

If the file has no `define main`, Vire stops with `a vire program needs define main`. If the file starts with `say`, Vire stops with `expected define, found say`. Statements belong inside a definition.

## Publish a single-file interpreter

```text
dotnet publish -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o dist/linux-x64
```

On Windows use `-r win-x64` and `-o dist/win-x64`. The published `vire` or `vire.exe` still needs the .NET runtime bits that the self-contained publish includes. It is still the interpreter.

A Windows desktop window is a different project:

```text
dotnet build windows/vire.windows.csproj -c Release
```

That host is not a native PE. Native images come later, in lessons 205 and 301.

## Docker

```text
docker build -t vire .
docker run --rm vire tests.vire
```

The image copies `tests.vire` and a few samples into `/work` and sets `ENTRYPOINT ["vire"]`.

## Layout you will use in later lessons

| Path | Role |
| --- | --- |
| `samples/` | Demos that do not `use "src/…"` |
| `compiler.vire` | Bytecode compiler, stays at the repo root |
| `compile-native.vire` | Native compiler, stays at the repo root |
| `src/` | Native runtime and helpers |
| `data/` | Writable sandbox folder, and the compile staging folder |
| `docs/training/` | This curriculum |
| `GUIDE.md` | Language manual |

Proof programs that `use "src/…"` stay at the repository root. `use` is resolved from the program folder, and `..` is refused.

## Exercise

1. Build the interpreter.
2. Run `samples/hello.vire` and `samples/count.vire`.
3. Write `count-three.vire` that prints `1`, then `2`, then `3`, each on its own line. Use the same `while` shape as `samples/count.vire`.
4. Run your file and confirm the three lines.

`samples/count.vire`:

```vire
define main
  let n be 1
  while n <= 5
    say n
    let n be n + 1
  end
end
```

## Check

- `samples/hello.vire` prints `hello from vire`.
- `samples/count.vire` prints `1` through `5`.
- Your `count-three.vire` prints `1`, `2`, and `3`.

## Next

[Vire 102 — Core Syntax, Types, Variables & Expressions](vire-102.md)
