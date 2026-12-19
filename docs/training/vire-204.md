# Vire 204 — Testing, Verification & Debugging Vire Programs

This lesson runs the repository checks, writes a small Vire check, and uses the debugger files.

## The xUnit suite

```text
dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release
```

That is the interpreter test project. On Linux, Windows PE execute tests are skipped. CI job `test` runs this command on Ubuntu.

## `tests.vire`

```text
dotnet run -c Release -- tests.vire
```

`tests.vire` `use`s `checks/core.vire`. It checks numbers, records, errors, the path guard, pictures, and tools. Then it `run`s every `.vire` file in `systems/`. A passing suite prints `pass`.

`checks/core.vire` is a good model for a Vire check: `check with fails, got, want` returns the fail count.

## Brand and binary checks

```text
bash tools/check-no-private-brand.sh
bash tools/check-tracked-binaries.sh
```

The brand check fails if a private brand string appears in tracked files. The binary check fails if git tracks `.exe`, `.dll`, `.pdb`, `.hex`, or a non-fixture `.vc`.

## Sample runner

`tools/samples-check.ps1` runs selected samples and checks stdout. It skips `samples/work.vire` and `samples/board.vire` because `show` waits, and it skips `samples/serve.vire` because `listen` does not exit.

## Write a Vire check

Save `check-add.vire` next to a helper if you want, or as one file:

```vire
define add with a, b
  return a + b
end

define main
  let fails be 0
  if (add with 2, 3) != 5
    let fails be fails + 1
  end
  if (add with 0, 0) != 0
    let fails be fails + 1
  end
  if fails == 0
    say "pass"
  else
    say fails
    halt with 1
  end
end
```

A passing run prints `pass` and exits 0.

## Read an error

Vire errors look like:

```text
vire: line 2 col 7: that text is not a number
```

The line and column point at the source. Exit code 1 means a Vire error. Exit code 2 means usage or a missing seal key. Exit code 3 means an unexpected host exception.

Set `VIRE_DEBUG=1` to print the host stack for exit 3.

## Debugger files

When `VIRE_DEBUGGER=1`, the interpreter looks at `data/break.txt` in the program folder. Each line is a definition name. On a matching call it appends a line to `data/inspect.txt`:

```text
stop main line 1 …
```

`data/inspect.txt` stops growing at 100 lines. This is a file breakpoint, not an interactive stepper.

`VireInspect.Record` also records calls when inspect is active.

## Native proofs

Interpreter tests are not native proof. After a compiler change, Linux uses `tools/native-elf-selfhost.sh`. Windows uses `tools/native-selfhost-handoff.ps1`. [NATIVE-COMPILER.md](../../NATIVE-COMPILER.md) is the self-host status.

## Hands-on

1. Run the xUnit suite.
2. Run `tests.vire`.
3. Run the two bash checks.
4. Run your `check-add.vire`.
5. Break `add` so it returns `a - b`, rerun, and confirm the check prints `1` and exits 1. Then restore `add`.

## Exercise

Write `check-clamp.vire` that `use`s a local `math.vire` with `clamp`, then checks:

- `clamp with 12, 0, 10` is `10`
- `clamp with -3, 0, 10` is `0`
- `clamp with 4, 0, 10` is `4`

Print `pass` or halt with 1.

## Check

- The good clamp prints `pass`.
- A wrong clamp fails the check.

## Next

[Vire 205 — Bytecode (`VC2`), Packaging & Distributing Vire Programs](vire-205.md)
