# Vire 201 — File I/O, JSON & Data Processing

This lesson reads and writes files under `data/` and `site/`, and turns values into JSON.

## File builtins

These calls go through the `data/` / `site/` gate. A path such as `README.md` fails with `files stay in data or site`.

| Call | Role |
| --- | --- |
| `read with path` | text of a file in `data/` or `site/` |
| `write with path, text` | replace that file |
| `append with path, text` | add text at the end |
| `exists with path` | `true` when that `data/` or `site/` path exists |
| `files with path` | file names in that folder |
| `folders with path` | folder names in that folder |
| `copy with from, to` | copy inside the sandbox |
| `erase with path` | delete a file |

A single file read or write cannot exceed 1,000,000 characters.

```vire
define main
  write with "data/note.txt", "hello"
  append with "data/note.txt", " vire"
  say read with "data/note.txt"
  say exists with "data/note.txt"
  say files with "data"
end
```

`checks/core.vire` writes `data/log.txt`, appends `two`, and expects `onetwo`.

`samples/everything.vire` writes `data/note.txt` from the `samples/` program folder.

## JSON

`json with value` turns a Vire value into text. `parse with text` turns that text back into a value.

```vire
define main
  let tasks be [{"title": "Write Vire", "done": true}]
  write with "data/tasks.json", json with tasks
  let loaded be parse with read with "data/tasks.json"
  say (loaded at 0) at "title"
end
```

Host `parse` is the interpreter JSON reader. Depth is capped. `json-prove.vire` at the repository root `use`s `src/rt-json.vire` and `src/rt-schema.vire` for the guest JSON helpers used by native images. Those helpers are stricter: guest JSON depth is 16.

`samples/stdlib-demo.vire` `need`s `jsonkit`, `filekit`, and `numkit` from `samples/deps/`:

```text
dotnet exec bin/Release/net10.0/vire.dll samples/stdlib-demo.vire
```

That prints `[1,2,3] stdlib 2 3 8 15`. `jsonkit` wraps `json` and `parse`. `from_json` expects a map.

## Time

`now` is local time. `ticks` is a clock tick count. `clock_unix` is UTC Unix seconds as a whole number.

```vire
define main
  say now
  say clock_unix
end
```

## Hands-on: a tiny task list

Save `tasks.vire` in a scratch folder and run it:

```vire
define main
  let tasks be []
  push with tasks, {"title": "read", "done": false}
  push with tasks, {"title": "write", "done": true}
  write with "data/tasks.json", json with tasks
  let loaded be parse with read with "data/tasks.json"
  let n be 0
  for task in loaded
    if task at "done"
      skip
    end
    say task at "title"
    let n be n + 1
  end
  say n
end
```

Expected: `read`, then `1`.

## Site files

`samples/site-pages.vire` writes `samples/site/index.html` and `samples/site/other.html`, then prints `wrote site/index.html and site/other.html`. `site/` is the other writable folder. Lesson 202 serves it.

## Exercise

1. Write `scores.vire` that stores `[10, 7, 10, 3]` as JSON in `data/scores.json`.
2. Read the file back.
3. Print the sum of the scores.
4. Print how many scores are at least 10.

## Check

- The sum is `30`.
- The count of scores `>= 10` is `2`.
- `data/scores.json` exists in the program folder.

## Next

[Vire 202 — Building HTTP/Web Services in Vire](vire-202.md)
