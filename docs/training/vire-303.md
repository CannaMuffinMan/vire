# Vire 303 — Compiler Architecture — Lexer, Parser, Type/Semantic Pass & IR

This lesson follows how Vire source becomes a tree, then bytecode or native code. Vire is dynamically typed. There is no separate static type checker. Semantic checks happen while loading and while evaluating: unknown names, call arity, path gates, and caps.

## Two compilers, one language

| Piece | File | Output |
| --- | --- | --- |
| Host bootstrap | `Vire.cs` lexer and parser | interpreter tree |
| Bytecode compiler | `compiler.vire` | sealed `VC2` JSON of `funcs` |
| Native compiler | `compile-native.vire` | hex of ELF or PE |
| Compiled runner | `Compiled.cs` | executes `VC2` ops |

The host interpreter is the bootstrap. `compiler.vire` and `compile-native.vire` are Vire programs. `--compiler` runs them with a higher step cap (`CompilerStepCap` 50000000) and compiler progress on stderr.

## Lexer

`Lexer.Tokenize` in `Vire.cs` skips spaces, tabs, and `\r`. Newline ends a statement line. `~` starts a comment that lasts until the end of the line.

Host lexer keywords:

```text
define with end let be say while if else return
and or not true false for in at put into
try miss stop skip none now use need
```

`compiler.vire` `keyword` recognizes the statement words, including `use` and `need`. It tokenizes `now` as a name. The compiled runner then treats that name as the clock builtin. Names start with a letter or `_`. Text uses double quotes and the escapes from lesson 102.

On the interpreter, `now` is both a keyword and a value.

## Parser

The host parser builds a `Unit`: `Uses`, `Needs`, and `Funcs`.

Top level accepts only `use`, `need`, and `define`. Anything else is `expected define, found …`.

A definition is `define name` or `define name with p1, p2`. The body is statements until `end`.

Expressions use precedence climbing:

1. `or`
2. `and`
3. comparisons
4. `+` `-`
5. `* `/ `%`
6. unary `not` and `-`
7. primary, then `at`

`at` takes an atom on the right: a number, name, string, call, list, map, or parenthesized expression. That is why `t at (0 - 1)` works and `t at -1` does not.

A call is `name with arg, arg`. Arguments stop before `+`.

`compiler.vire` tokenizes with `tokenize` and parses with `parseDefine`, `parseStmt`, `parseIf`, `parseBlock`, and `parseExpr`. `compile-native.vire` uses `parseClimb` so native parse does not spend 64 VM frames on a deep expression. Host `--compiler` sets `MaxCalls` to 256.

## Load, `use`, and `need`

`Program.Load` reads the file, refuses a path outside the program folder, and merges `use` and `need` units. Duplicate definition names fail with `name is already defined`. Missing `main` fails with `a vire program needs define main`.

`need` checks `deps.lock` with `hash with` the package body.

## Semantic checks at run time

Examples you have already seen:

| Check | Message |
| --- | --- |
| unknown name | `name has no value` |
| builtin arity | `name takes N values, got M` |
| `at` on a bad type | `at needs a list, text, or map` |
| map key | `map keys must be text or numbers` |
| call depth | `definitions called too deeply` |
| path | `files stay in data or site` |

`kind with value` is a runtime query, not a declaration.

## IR

The host tree uses tags such as `let`, `say`, `if`, `while`, `for`, `try`, `call`, `put`, `at`, `bin`, `num`, `text`, `bool`, `none`, `list`, and `map`.

`compiler.vire` emits those definitions as JSON. A hello payload looks like `{"funcs":[{"name":"main","params":[],"body":[...]}]}`. `Compiled.cs` `LoadFuncs` opens the seal, parses that JSON, and requires a `funcs` field. `CompiledMachine` then runs ops: `let`, `say`, `return`, `stop`, `skip`, `if`, `while`, `for`, `try`, `call`, `put`.

Native compile walks the same definitions and emits x86-64. `src/rt.vire` and `src/rt-more.vire` are the runtime that those images call. Relocations are patched from the `fixes` and `labels` lists.

## Hands-on

1. Read `Lexer` keywords in `Vire.cs`.
2. Read `compiler.vire` `define main`. It takes `args`, compiles `files at 0`, and writes `files at 1`.
3. Compile `data/hello-train.vire` as in lesson 205.
4. With the seal key set, run `payload-write` and look at the JSON. You should see `funcs` and `main`.

```text
dotnet exec bin/Release/net10.0/vire.dll payload-write data/hello-train.vc data/hello-train.bin
python3 -c 'print(open("data/hello-train.bin").read()[:200])'
```

Do not commit the `.bin` or `.vc`.

## Exercise

1. Write a program that uses `else if`, `for`, and `try`.
2. Compile it to `VC2`.
3. Confirm the payload JSON contains `funcs` and a `main` entry.
4. Run the `.vc` and match the source stdout.

## Check

- Source and bytecode stdout match.
- The payload is JSON with a `funcs` list.

## Next

[Vire 304 — VM & Runtime Internals, Memory Model & Performance](vire-304.md)
