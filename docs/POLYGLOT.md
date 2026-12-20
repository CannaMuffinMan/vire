# Polyglot frontends

Vire remains the package base. The file you run is `.vire`. It owns `define main`, `use` / `need`, the `data/` and `site/` sandbox, sealed `VC2` bytecode, and the native Linux x64 ELF and Windows x64 PE emitters. Other languages are modules next to that file. The compiler lexes, parses, checks, and lowers them. It does not shell out to Node, `tsc`, `esbuild`, `clang`, `rustc`, `go`, or `python`.

## Pipeline

```
.vire / .ts / .js
        |
        v
IVireLanguageFrontend.Lower  ->  Vire source
        |
        v
existing parser  ->  functions
        |
        +--> .NET interpreter
        +--> compiler.vire  ->  sealed VC2
        +--> compile-native.vire  ->  ELF or PE
```

`VireFrontends` is the registry (`Polyglot.cs`). A frontend implements `IVireLanguageFrontend`:

| Member | Contract |
| --- | --- |
| `Name` | Stable language id, unique in the registry. |
| `Matches(path)` | True only for extensions this frontend owns. |
| `Lower(source, path)` | Vire source, or a `VireError` whose message starts with `path:line:column: `. |

`VireFrontends.Register` adds a frontend. The TypeScript/JavaScript frontend is registered at startup (`TsJsFrontend`, name `typescript`, extensions `.ts` and `.js`). `.tsx`, `.jsx`, `.mjs`, `.cjs`, and `.d.ts` are not matched. A `.py`, `.go`, `.rs`, or `.c` file is refused by `use` until a frontend for that extension is registered. Do not register a frontend that returns a stub or ignores a construct. If a construct is outside the language subset, `Lower` throws.

The host interpreter lowers a foreign `use` before the Vire parser sees it. `compiler.vire` and `compile-native.vire` `read` the module while they are the host program; that read returns the lowered Vire source, then their existing parsers run. Syntax and type errors from the frontend propagate with the foreign file, line, and column. A missing file still reports `could not read`.

`use` accepts `.vire`, `.ts`, and `.js`. It still refuses `..`, a rooted path, `data/`, `site/`, and a cycle. The cap stays 32 files. The command-line entry stays `.vire`. Packages stay `deps/<name>/lib.vire`; that file may `use` a sibling `.ts` or `.js` module. Foreign code calls Vire definitions by name after `use` merges them. Vire calls an `export function` or `export const` by that name.

## Adding Python, C, C++, Go, or Rust

1. Implement `IVireLanguageFrontend` in the host compiler. Match only that language's extensions.
2. Lex, parse, and check in that frontend. Lower to the Vire subset below: `define`, `let`/`be`, `if`/`else`, `while`, `for`/`in`, `return`, `try`/`miss`, calls with `with`, lists, maps, and `at`.
3. Throw `VireError` with `file:line:column: reason` for anything you do not lower. Do not emit a placeholder definition.
4. Call `VireFrontends.Register` from the registry's startup path.
5. Reuse `use`. Do not add a second package format or a process spawn.
6. Keep the sandbox in the existing builtins. A lowered `read` is still `read`, so `data/` and `site/` rules do not get a side door.
7. Add a dual-mode test: interpreter stdout equals sealed `VC2` stdout, and the native ELF (Linux) or PE (Windows) stdout equals both. Unsupported syntax must fail on every pipeline with the same reason.

The native gen1 image parses Vire. It does not embed this frontend. Host `compile-native.vire` lowers foreign modules before that parser runs, which is how the ELF and PE of a mixed package are produced.

## TypeScript and JavaScript subset

Semicolons are optional when a newline can end the statement. `return`, `break`, and `continue` do not continue onto the next line.

Accepted at the top level:

- `export function name(params): type { body }` and the same without `export` (a private function is prefixed so it does not collide across files)
- `export const name = value` and `export const name = (params) => expr` or a block arrow
- `export let` is accepted and is not reassignable (there is no module cell). Reassign `let` inside a function.
- `import { a, b as c } from "./other.ts"` and side-effect `import "./other.ts"`. `import type` is erased and does not load the file. Paths must be relative `.ts`, `.js`, or `.vire`, with no `..` and no `data/` or `site/` segment.
- `export { a as b }`
- `type Name = ...` and `interface Name { field: type }` are erased after they are recorded for checking
- `//` line comments, `/* */` block comments, and a leading `#!` on a script

Accepted inside a function:

- `const` and `let`, including a type annotation
- `if` / `else` / `else if`, `while`, `for (let i = 0; i < n; i++)`, `for (const item of list)`
- `break`, `continue` (`continue` in a C-style `for` that has an update is rejected, because Vire `skip` does not run the update)
- `return` and `return expr`
- `try { } catch (e) { }` lowered to `try` / `miss`
- calls `name(args)`, including Vire builtins listed below
- `say(value)` as a statement, lowered to Vire `say`
- assignment `name = expr`, `obj.field = expr`, `list[i] = expr`
- `name++`, `name--`, `++name`, `--name`, and `+=` `-=` `*=` `/=` `%=` on a plain name
- arrays, objects, member read `obj.field`, index `list[i]` and `text[i]`
- strings (`'`, `"`, `` `template ${expr}` ``), numbers, `true`, `false`, `null`, `undefined`
- `+ - * / %`, comparisons, `==` `!=` `===` `!==`, `!`, `&&` `||` in a condition, unary `+` (lowered with `number`)

Types that are checked, then erased: `number`, `string`, `boolean`, `any`, `unknown`, `void`, `null`, `undefined`, `object`, `T[]`, `Array<T>`, `{ field: type, optional?: type }`, and `T | null` / `T | undefined`. A wrong annotation is a compile error. Calls to functions declared in the same file check arity. Builtin calls check arity.

Builtins the subset calls, with Vire's arity: `args`, `bytes`, `ticks`, `linux`, `clock_unix`, `screen`, `marks`, `show`, `clear`, `term`, `now`, `length`, `text`, `number`, `read`, `keys`, `kind`, `abs`, `lower`, `upper`, `drop`, `sort`, `escape`, `files`, `folders`, `exists`, `erase`, `json`, `parse`, `round`, `pick`, `halt`, `hash`, `digest`, `hex`, `chr`, `shl8`, `getenv`, `fetch`, `fetch_bytes`, `os_random`, `push`, `has`, `join`, `min`, `max`, `split`, `find`, `span`, `write`, `begins`, `ends`, `copy`, `append`, `idiv`, `extend`, `hmac`, `slice`, `replace`. Other builtins are rejected so they are not called with a guessed shape. Call those from `.vire`.

## Semantics that differ from JavaScript

These are defined, not guessed:

- `&&` and `||` are only legal in conditions (`if`, `while`, `for` test, and under `!`). They lower to Vire `and` / `or` and yield booleans. Use `if` / `else` when you need one of the operands.
- `==` and `===` both lower to Vire `==`. There is no coercion. `1 == "1"` is false.
- Conditions may be boolean, number, string, or `null`. A list or a map is rejected: Vire treats an empty list as false, and JavaScript does not.
- `+` on two lists concatenates them, matching Vire.
- Calls, indexes, and operators are parenthesized where Vire's grammar would otherwise split them. `f(a + b)` lowers as `f with (a + b)`, and `items[i + 1]` lowers as `items at (i + 1)`.
- A top-level `const` lowers to a zero-argument definition. Each use runs the initializer again. It is not a mutable cell, and mutating the returned list does not change the next use.
- There are no nested functions, no function values, and no closures. A name from an outer function is not visible inside another function.
- `let` bindings are renamed when a block would shadow them, so an inner `let` does not overwrite the outer Vire binding.
- Names reserved by Vire (`define`, `end`, `let`, `be`, …) cannot be exported. A local with one of those names is renamed.

## Rejected

The frontend reports a reason and does not emit code. This includes classes, enums, namespaces, generics (except `Array<T>`), `await`, generators, `throw`, `switch`, `do`/`while`, ternary `?:`, `??`, `?.`, exponentiation, bitwise operators, `eval`, `Function`, `require`, `new`, JSX, regex literals, bigint, hex/binary/octal literals, numeric separators, default and namespace imports, `export default`, rest and default parameters, nested functions, and `continue` inside a C-style `for` that updates the index.

A string is emitted as a Vire string. Quotes, backslashes, and newlines are escaped, so text cannot close the string and inject Vire.
