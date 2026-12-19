# Vire 105 — Modules (`use`), File Layout & the Folder Sandbox

This lesson covers `use`, `need`, the program folder, and the `data/` / `site/` sandbox.

## The program folder

The program folder is the directory of the `.vire` file you pass on the command line.

```text
dotnet exec bin/Release/net10.0/vire.dll samples/app.vire
```

That run's program folder is `samples/`. `data/` for that run is `samples/data/`. `site/` is `samples/site/`.

The repository root is a different program folder. `tests.vire` uses `checks/` and `systems/` from the root.

## `use`

`use "math.vire"` loads another `.vire` file from the program folder. `use "math.ts"` and `use "math.js"` load TypeScript or JavaScript that the compiler lowers itself. See [POLYGLOT.md](../POLYGLOT.md).

`samples/app.vire`:

```vire
use "math.vire"

define main
  say clamp with 12, 0, 10
  say span with 1, 3
  say split with "a,b,c", ","
  say lower with "VIRE"
  say sort with [4, 1, 3]
  say abs with -8
end
```

Rules, from `VirePaths.UseFile` and `Program.Load`:

- The path is resolved from the program folder.
- The file must end in `.vire`, `.ts`, or `.js`. The program you run still ends in `.vire`.
- `..` is refused.
- `use` stays out of `data/` and `site/`. The error is `use stays out of data and site`.
- A loop of files fails with `use went in a circle at …`.
- At most 32 files are loaded.

`samples/baduse.vire` is `use "note.txt"`. Running it prints:

```text
vire: line 1 col 1: use stays inside the program folder and only opens .vire files
```

This is why proof programs that `use "src/rt-json.vire"` stay at the repository root. From `samples/`, that `use` would look for `samples/src/rt-json.vire`.

## `need` and `deps/`

A package is a folder under `deps`. Its code lives in `lib.vire`. The package name is letters, digits, and underscores.

`need "textkit"` loads `deps/textkit/lib.vire` and checks `deps.lock`.

From `samples/`:

```text
dotnet exec bin/Release/net10.0/vire.dll samples/deps-demo.vire
```

That prints `alpha beta hi 3 y`. The sample `need`s `textkit` and `listkit` from `samples/deps/`.

From the repository root, `web.vire` `need`s `ui` from the root `deps/ui/`.

A missing lock name fails with `deps.lock does not name missingkit`. `samples/deps-missing.vire` is that check.

A hash mismatch fails with `deps.lock does not match` plus the package name.

## File layout of this repository

| Path | Why it sits there |
| --- | --- |
| `samples/*.vire` | Demos that do not import `src/` |
| `samples/deps/` | Sample packages |
| Root `*-prove.vire`, `compiler.vire`, `compile-native.vire` | Programs that `use "src/…"` or compile from the root |
| `guest-health-tls.vire` | Stays at the root so `data/tls-health-*.pem` resolves |
| `src/` | Native compiler runtime and guest helpers |
| `checks/core.vire` | Checks loaded by `tests.vire` |
| `systems/` | Small programs that `tests.vire` runs |

## The folder sandbox

`read` and `write` must land in `data/` or `site/`. A path such as `note.txt` at the program root fails with `files stay in data or site`.

`samples/guard.vire` tries `../secret.txt` and `C:/Windows/win.ini`. Both print `files stay inside the program folder`.

`samples/limits.vire` tries `write with "bad.exe"` and prints `files stay in data or site`, then hits the while-pass cap.

On Linux, `write with "data/note.txt", "hello"` creates `data/` when it is missing, and creates nested folders such as `data/sub/` when needed. The open uses `openat` and `mkdirat` and refuses a symlink (`O_NOFOLLOW`).

`run with "child.vire"` loads another program in the same folder, prints its stdout, and returns the last non-empty line. Nested `run` stops at 8. `run` stays out of `data/` and `site/`. The error is `run stays out of data and site`.

## Hands-on

```text
dotnet exec bin/Release/net10.0/vire.dll samples/app.vire
dotnet exec bin/Release/net10.0/vire.dll samples/baduse.vire
dotnet exec bin/Release/net10.0/vire.dll samples/guard.vire
dotnet exec bin/Release/net10.0/vire.dll samples/deps-demo.vire
```

Then write a two-file program in a scratch folder:

`lib.vire`:

```vire
define shout with text
  return (upper with text) + "!"
end
```

`main.vire`:

```vire
use "lib.vire"

define main
  say shout with "vire"
end
```

Run `main.vire`. Stdout is `VIRE!`. Running `lib.vire` fails because it has no `main`.

## Exercise

1. Add `use "math.vire"` to a copy of a scratch `main` that prints `clamp with 12, 0, 10`. You can copy `samples/math.vire` next to your file.
2. Try `use "../math.vire"` and record the error.
3. Write `data/note.txt` from that program with `write with "data/note.txt", "ok"` and read it back.

## Check

- `clamp` prints `10`.
- The `..` use fails and does not print `10`.
- The note round-trip prints `ok`.

## Next

[Vire 201 — File I/O, JSON & Data Processing](vire-201.md)
