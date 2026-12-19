# Vire 103 — Control Flow, Loops & Pattern/Error Handling

This lesson covers `if`, `while`, `for`, `skip`, `stop`, and `try` / `miss`.

Vire has no `match` or `switch` keyword. Branch with `if` / `else if` / `else`. Catch a Vire error with `try` / `miss`.

## Decisions

```vire
define main
  let n be 0
  if n < 0
    say "negative"
  else if n == 0
    say "zero"
  else
    say "positive"
  end
end
```

That prints `zero`. Every `if` ends with `end`.

`and`, `or`, and `not` combine tests:

```vire
if n >= 0 and n < 10
  say "digit"
end
```

## `while`

```vire
define main
  let n be 1
  while n <= 5
    say n
    let n be n + 1
  end
end
```

A `while` stops when its passes exceed the step cap. The default is 1,000,000. `samples/limits.vire` runs `while true` and prints `while ran too long`.

The person who starts Vire may set `VIRE_BUDGET` from 1 to 5,000,000. `VIRE_BUDGET=0` fails with `VIRE_BUDGET must be from 1 to 5000000`.

## `for`, `skip`, and `stop`

```vire
define main
  for n in [1, 2, 3, 4]
    if n == 2
      skip
    end
    if n == 4
      stop
    end
    say n
  end
end
```

That prints `1` then `3`. `skip` goes to the next pass. `stop` leaves the loop. Both are valid only inside `while` or `for`. `stop` at the top of `main` fails with `stop is only valid inside while or for`.

`for name in map` walks the keys. `for name in text` walks characters.

```vire
define main
  let person be {"name": "ada", "year": 1815}
  for k in person
    say k
  end
  for ch in "vire"
    say ch
  end
end
```

Map key order is the host dictionary order. Do not depend on a sorted key order unless you `sort` a list of keys yourself. `sort` sorts numbers.

## Errors: `try` and `miss`

```vire
define main
  try
    say number with "nope"
  miss problem
    say problem
  end
end
```

`miss` runs when a Vire error happens inside `try`. The name after `miss` receives the message. For this program the message is `that text is not a number`.

`samples/everything.vire` uses the same pattern.

`try` does not catch a host crash. Unexpected host exceptions become `vire: internal error (…)` and exit 3 unless `VIRE_DEBUG=1`.

## `halt`

`halt with 7` ends the process with exit code 7. Use it when a proof program must fail. Use `try` / `miss` when the program should keep going.

## Hands-on

Run `samples/greet.vire`:

```text
dotnet exec bin/Release/net10.0/vire.dll samples/greet.vire
```

Stdout:

```text
hello vire
42
it ran
```

Then run this scratch file:

```vire
define main
  let total be 0
  for n in [1, 2, 3, 4]
    if n == 2
      skip
    end
    let total be total + n
  end
  say total
  try
    say 1 / 0
  miss problem
    say problem
  end
end
```

Expected: `8`, then `division by zero`.

## Exercise

Write `classify.vire` that:

1. Walks `[3, -1, 0, 8]` with `for`.
2. Prints `negative`, `zero`, or `positive` for each item.
3. Wraps `number with "x"` in `try` / `miss` and prints the error message.

## Check

- The loop prints `positive`, `negative`, `zero`, `positive`.
- The last line is `that text is not a number`.

## Next

[Vire 104 — Functions, Structs/Records, Collections & Strings](vire-104.md)
