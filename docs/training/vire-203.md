# Vire 203 — Writing CLI Tools & Working with Arguments/Environment

This lesson reads command-line arguments and environment variables, and exits with a status code.

## `args`

`args` is a list of extra command-line strings after the program path.

```vire
define main
  say args
  say length with args
end
```

```text
dotnet exec bin/Release/net10.0/vire.dll argsdemo.vire one two
```

Stdout starts with `[one, two]`. On Windows the interpreter reads the raw command line so quoted arguments stay intact.

`compiler.vire` and `compile-native.vire` both start with `let files be args`. The first argument is the source path. The second is the output path.

## `getenv`

`getenv with "HOME"` returns the environment value, or `""` when the name is missing.

```vire
define main
  say getenv with "HOME"
  say "[" + (getenv with "NO_SUCH_VIRE_VAR") + "]"
  say linux
end
```

`linux` is `true` on Linux and `false` elsewhere.

Native guests also have `getenv` through `src/rt-env.vire`. `src/rt-log.vire` notes that some native log helpers read secrets from argv `KEY=VALUE` pairs instead of the process environment. For interpreter CLIs, `getenv` is the direct tool.

## `ask`

`ask with "Name? "` prints the prompt and reads one line. Use it for an interactive tool. Use `args` for a scriptable tool.

## Exit status

A normal run exits 0. A Vire error exits 1. `halt with code` exits with that code.

```vire
define main
  let items be args
  if (length with items) < 1
    say "usage: greet.vire NAME"
    halt with 2
  end
  say "hello " + (items at 0)
end
```

```text
dotnet exec bin/Release/net10.0/vire.dll greet-cli.vire ada
echo $?
```

Missing `NAME` prints the usage line and exits 2.

## A small CLI

Save `wc-lines.vire`:

```vire
define main
  let items be args
  if (length with items) < 1
    say "usage: wc-lines.vire data/file.txt"
    halt with 2
  end
  let path be items at 0
  try
    let body be read with path
  miss problem
    say problem
    halt with 1
  end
  let n be 1
  if body == ""
    let n be 0
  end
  if body != ""
    let parts be split with body, "\n"
    let n be length with parts
    if (body at ((length with body) - 1)) == "\n"
      let n be n - 1
    end
  end
  say n
end
```

The last-character test uses a parenthesized index because `at` takes an atom. Prepare a file first:

```text
mkdir -p data
printf 'a\nb\n' > data/two.txt
dotnet exec bin/Release/net10.0/vire.dll wc-lines.vire data/two.txt
```

Keep the program in a folder whose `data/` you control. If you run a file from `/tmp/scratch/wc-lines.vire`, write ` /tmp/scratch/data/two.txt` through the Vire path `data/two.txt`.

## Hands-on

```text
dotnet exec bin/Release/net10.0/vire.dll samples/hello.vire extra
```

`samples/hello.vire` ignores `args`. Extra arguments are allowed.

Then run a scratch `args` printer with `one two` and confirm the list.

## Exercise

Write `calc.vire` that:

1. Requires two arguments.
2. Prints usage and `halt with 2` otherwise.
3. Prints `(number with (args at 0)) + (number with (args at 1))`.
4. Catches a bad number, prints the error, and `halt with 1`.

## Check

- `calc.vire 2 3` prints `5` and exits 0.
- `calc.vire` prints usage and exits 2.
- `calc.vire 2 x` prints `that text is not a number` and exits 1.

## Next

[Vire 204 — Testing, Verification & Debugging Vire Programs](vire-204.md)
