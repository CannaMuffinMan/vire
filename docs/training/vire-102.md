# Vire 102 — Core Syntax, Types, Variables & Expressions

This lesson covers values, names, operators, and printing.

Build the interpreter as in [Vire 101](vire-101.md). Run files with:

```text
dotnet exec bin/Release/net10.0/vire.dll path/to/file.vire
```

## Values

Vire values are:

| Kind | Examples |
| --- | --- |
| number | `3`, `2.5`, `-8` |
| text | `"ada"` |
| bool | `true`, `false` |
| none | `none` |
| list | `[1, 2, 3]` |
| map | `{"name": "ada"}` |

`kind with value` returns `number`, `text`, `list`, `map`, `bool`, or `none`.

Text escapes: `\"`, `\\`, `\n`, `\t`.

There is no separate integer type name in source. Whole numbers and decimals are both numbers. `5 / 2` is `2.5`. `4 / 2` is `2`. `idiv with 5, 2` is `2`.

## Names

Create or replace a name with `let` and `be`:

```vire
define main
  let n be 3
  let who be "ada"
  let ready be true
  let empty be none
  say n
  say who
  say ready
  say empty
end
```

`let n be n + 1` reads the current `n` and stores the new value. Each definition has its own names.

A name that was never given a value fails with `name has no value`.

## Operators

Arithmetic: `+ - * / %`.

- `/` is ordinary division.
- `%` is remainder. Remainder or division by zero is an error: `division by zero`.
- The remainder when dividing a whole number by `-1` is `0`.
- `+`, `-`, and `*` on whole numbers that do not fit in a whole result become decimals. They do not wrap.

Comparisons: `== != < > <= >=`.

Logic: `and`, `or`, `not`.

Parentheses group expressions: `(1 + 2) * 3`.

`+` joins text, and also joins two lists:

```vire
define main
  say "hello " + "vire"
  say ([1, 2] + [3])
end
```

A call argument stops before `+`. This is valid:

```vire
say escape with "Vire" + "</p>"
```

That prints `Vire</p>`. Parenthesize an argument that itself uses `+`: `area with (1 + 2), 4`.

## Printing and asking

`say` prints one line. `ask with "Name? "` writes the prompt and reads one line from the terminal.

```vire
define main
  let name be ask with "Name? "
  say "hello " + name
end
```

`text with value` converts a value to text. `number with text` parses a number. `number with "nope"` fails with `that text is not a number`.

## `now`

`now` is a word of the language. It is the local time as `yyyy-MM-dd HH:mm:ss`.

```vire
define main
  say now
end
```

## Hands-on

Save this as `expr.vire` in a scratch folder and run it:

```vire
define main
  say 5 / 2
  say 4 / 2
  say 10 % 3
  say kind with 3
  say kind with "ada"
  say kind with true
  say kind with none
  say "ab" at 0
  say ("hello " + "vire")
end
```

Expected lines include `2.5`, `2`, `1`, `number`, `text`, `bool`, `none`, `a`, and `hello vire`.

`at` on text reads one character. The index is an atom: a name, a number, a call, or a parenthesized expression. `say t at (0 - 1)` reads the last character of `t`. A bare `-1` after `at` is not an atom, and the parser reports `expected a value`.

## Exercise

Write `convert.vire` that:

1. Sets `let c be 20`.
2. Computes Fahrenheit as `c * 9 / 5 + 32`.
3. Prints the Fahrenheit number.
4. Prints `kind with` that number.

Then change the program so a failed `number with "nope"` is not required yet. Lesson 103 adds `try`.

## Check

- `5 / 2` prints `2.5`.
- `"ab" at 0` prints `a`.
- Your converter prints `68` for `20`.

## Next

[Vire 103 — Control Flow, Loops & Pattern/Error Handling](vire-103.md)
