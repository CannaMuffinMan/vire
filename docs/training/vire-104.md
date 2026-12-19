# Vire 104 — Functions, Structs/Records, Collections & Strings

This lesson covers `define`, calls, lists, maps, and text.

Vire has no `struct` or `record` keyword. A map is the record type. GUIDE and `docs/LANGUAGE.md` call a map a record when the keys are field names.

## Definitions

```vire
define area with w, h
  return w * h
end

define greet with name
  say "hello " + name
  return name
end

define main
  say area with 3, 4
  let who be greet with "vire"
  say who
end
```

Call a definition with `with`. Separate arguments with commas. `return` hands a value back. Without `return`, a definition yields `none`. `checks/core.vire` checks that a definition named `blank` with an empty body returns `none`.

A definition with no parameters can be used by its bare name.

Calls cannot nest more than 64 deep. The error is `definitions called too deeply`.

`samples/greet.vire` and `samples/math.vire` are the small samples for this lesson. `samples/math.vire` defines `clamp`. It has no `main`, so run it through `samples/app.vire`, which `use`s that file.

## Lists

```vire
define main
  let nums be [9, 2, 3]
  push with nums, 4
  put 1 into nums at 0
  say nums at 0
  say length with nums
  say drop with nums
end
```

`at` reads a list slot. The index must be a whole number. A negative index wraps from the end: `say (xs at (0 - 1))`. An index that is not a whole number fails with `an index must be a whole number`. An index outside the value fails with `index is outside the value`.

`put value into name at index` writes a list slot.

Useful list calls:

| Call | Result |
| --- | --- |
| `length with value` | size of text, a list, or a map |
| `push with list, item` | appends and returns the list |
| `drop with list` | removes and returns the last item |
| `slice with value, start, end` | a copy of that range |
| `join with list, "-"` | text joined by the separator |
| `sort with list` | a new list of numbers, low to high |
| `span with 1, 3` | `[1, 2, 3]` |
| `extend with list, extra` | appends every item from `extra` |

Lists cannot grow past 100,000 items.

## Maps as records

```vire
define main
  let person be {"name": "ada", "year": 1815}
  say person at "name"
  say has with person, "year"
  put 1816 into person at "year"
  say keys with person
end
```

A missing key fails with `map has no key ` plus the key. Catch that with `try` / `miss` when the key is optional, or test `has` first.

Map keys must be text or numbers. `docs/LANGUAGE.md` is the `at` grammar.

`for name in map` walks keys. Lesson 103 showed that loop.

## Strings

```vire
define main
  say split with "a,b,c", ","
  say join with ["a", "b", "c"], "-"
  say find with "vire", "re"
  say lower with "VIRE"
  say upper with "vire"
  say replace with "a-b-a", "a", "c"
  say begins with "vire", "vi"
  say ends with "vire", "re"
  say slice with "vire", 1, 3
  say length with "vire"
end
```

`find` returns the index, or `-1`. `slice` on text copies that character range.

`escape with text` prepares text for HTML. `chr with 65` is `A`.

## Numbers

`abs`, `min`, `max`, and `round` work on numbers. `round with 2.5` is `3`. `pick with 4` returns a whole number from 0 through 3.

## Hands-on

Run:

```text
dotnet exec bin/Release/net10.0/vire.dll samples/app.vire
dotnet exec bin/Release/net10.0/vire.dll samples/everything.vire
```

`samples/app.vire` prints `10` and then the results of `span`, `split`, `lower`, `sort`, and `abs`.

`samples/everything.vire` writes `samples/data/note.txt` because the program folder is `samples/`. That folder is gitignored.

## Exercise

Write `records.vire` that:

1. Defines `full_name with person` and returns `(person at "first") + " " + (person at "last")`.
2. Builds a list of two maps, each with `first` and `last`.
3. Prints both full names.
4. Prints `join with (split with "one,two,three", ","), " | "`.

## Check

- Two name lines print.
- The join line is `one | two | three`.

## Next

[Vire 105 — Modules (`use`), File Layout & the Folder Sandbox](vire-105.md)
