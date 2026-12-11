# Vire guide

This is the manual for Vire. A person or a coding agent can follow it from a blank folder to a working program.

Vire is one language. Source files use the extension `.vire`. You run this guide's programs on the .NET interpreter. Definitions, data, packages, and windows are all written in Vire.

## Runtimes

Vire has four runtimes.

| Runtime | Fact |
| --- | --- |
| Interpreter | .NET. Not native. `dotnet build` builds this interpreter. `dotnet run` runs it. CI job `publish` in `.github/workflows/check.yml` publishes `vire` and `vire.exe`. |
| Native Windows x64 PE | Native gen1 from `src/pe.vire`. The file is `data/gen1.exe`. Job `native-selfhost-windows` in `.github/workflows/check.yml` runs `tools/native-selfhost-handoff.ps1`. |
| Native Linux ELF | Native gen1 from `src/elf.vire`. The file is `data/gen1.elf`. Job `native-elf-linux` in `.github/workflows/native-elf.yml` runs `tools/native-elf-selfhost.sh`. |
| VC bytecode | Sealed `VC2` file with magic `VIRE-VC2`. Not a PE or an ELF. Section 14 describes the seal. Job `selfhost` in `.github/workflows/check.yml` runs `tools/selfhost-check.sh`. That script checks sealed `.vc` stages. |

Linux does not execute the PE. `tools/native-elf-selfhost.sh` still writes `data/gen1.pe`, checks the `MZ` header, and enforces the 999424-byte cap. Job `native-selfhost-windows` in `.github/workflows/check.yml` runs on `windows-latest` and is the job that executes a PE.

`tools/native-selfhost-handoff.ps1` and `tools/native-elf-selfhost.sh` call `dotnet exec` on the interpreter to write `data/gen1.hex`. `tools/native-selfhost-handoff.ps1` then writes `data/gen1.exe`. `tools/native-elf-selfhost.sh` then writes `data/gen1.elf`.

## 1. What a program is

A program is one or more definitions. A run starts at `define main` and stops at the matching `end`. `~` starts a comment that lasts until the end of the line.

```vire
~ prints 1 through 5
define main
  let n be 1
  while n <= 5
    say n
    let n be n + 1
  end
end
```

Run the interpreter from the program folder:

```text
dotnet run -c Release -- count.vire
```

Or use a published interpreter from GitHub Actions artifacts. On Linux, run `vire count.vire`. On Windows, run `vire.exe count.vire`.

If `main` is missing, Vire stops before running anything.

## 2. Step by step: first program

1. Install the .NET 10 SDK, or download a published interpreter from GitHub Actions artifacts.
2. Create `hello.vire` in the folder you will run from.
3. Put this in the file:

```vire
define main
  say "hello from vire"
end
```

4. Open a terminal in that folder.
5. Run the interpreter with `dotnet run -c Release -- hello.vire`. When you have the published interpreter, run `vire.exe hello.vire`.
6. The terminal prints `hello from vire`.

To rebuild the interpreter from source with the .NET 10 SDK:

```text
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/win-x64
```

A desktop window uses `windows/vire.windows.csproj`. That project is the .NET interpreter with a window, not a native Windows x64 PE. `dotnet publish -r win-x64` writes `dist/win-x64`. It does not write `data/gen1.exe`. Build the window project with these commands.

```text
dotnet build windows/vire.windows.csproj -c Release
dotnet publish windows/vire.windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/win-x64-windows
```

## 3. Names and values

Create a name with `let` and `be`.

```vire
let n be 3
let who be "ada"
let ready be true
let empty be none
```

Values are numbers (whole or decimal), text in double quotes, `true`, `false`, and `none`.

Text escapes: `\"` `\\` `\n` `\t`.

Arithmetic: `+ - * / %`. `/` is ordinary division, so `5 / 2` is `2.5`. Comparisons: `== != < > <= >=`. Logic: `and`, `or`, `not`. Parentheses group expressions: `(1 + 2) * 3`.

`+`, `-`, and `*` on whole numbers that do not fit in a whole result become decimals instead of wrapping. The remainder when dividing by `-1` is `0`, including the smallest whole number. Remainder or division by zero is an error. `abs` of the smallest whole number is a decimal, not a negative whole number. Parsed expressions may nest 256 levels. Compiled evaluation uses the same 256 cap, measured per evaluation (not as a lifetime total).

`+` joins text, and also joins two lists. A call argument stops before `+`, so this prints `Vire</p>`:

```vire
say escape with "Vire" + "</p>"
```

Use parentheses when a single argument itself contains `+`: `area with (1 + 2), 4`.

`say` prints a line. `ask with "Name? "` reads one line from the terminal.

## 4. Decisions and loops

```vire
if n < 0
  say "negative"
else if n == 0
  say "zero"
else
  say "positive"
end

while n < 3
  say n
  let n be n + 1
end

for item in [1, 2, 3]
  if item == 2
    skip
  end
  say item
end
```

`skip` goes to the next pass of `while` or `for`. `stop` leaves the loop. Both are valid only inside a loop. The default step cap is 1,000,000. The `while` pass cap is that same number. `VIRE_BUDGET` may set both from 1 to 5,000,000. A loop of 120,000 passes is allowed when `VIRE_BUDGET` is 5,000,000 (`WhilePassLimitFollowsStepBudget` in `tests/Vire.Tests/CrashTests.cs`). Each `listen` request gets a fresh copy of that budget and a 5 second wall-clock deadline. Section 14 is the full cap list.

## 5. Definitions

```vire
define area with w, h
  return w * h
end

define main
  say area with 3, 4
end
```

Call a definition with `with`. Separate arguments with commas. `return` hands a value back. Without `return`, a definition yields `0`. Calls cannot nest more than 64 deep. Each definition has its own names.

## 6. Lists and maps

```vire
let nums be [9, 2, 3]
push with nums, 4
put 1 into nums at 0
say nums at 0
say length with nums

let person be {"name": "ada", "year": 1815}
say person at "name"
say has with person, "year"
```

`at` reads a list, a text character, or a map entry. `put ... into name at index` writes into a list or a map. Lists and maps cannot grow past 100,000 items.

Useful operations:

| Call | Result |
| --- | --- |
| `length with value` | size of text, a list, or a map |
| `push with list, item` | appends and returns the list |
| `drop with list` | removes and returns the last item |
| `slice with value, start, end` | a copy of that range |
| `keys with map` | a list of keys |
| `has with map, key` | `true` when the key exists |
| `join with list, "-"` | text joined by the separator |
| `split with text, ","` | a list of pieces |
| `find with text, "a"` | index, or `-1` |
| `lower with text` / `upper with text` | letter case |
| `sort with list` | a new list of numbers, low to high |
| `span with 1, 3` | `[1, 2, 3]` |
| `abs with n` / `min with a, b` / `max with a, b` | numbers |
| `text with value` / `number with text` | convert |
| `kind with value` | `number`, `text`, `list`, `map`, `bool`, or `none` |
| `replace with text, "a", "b"` | text with each `a` changed to `b` |
| `begins with text, "vi"` / `ends with text, "re"` | `true` or `false` |
| `round with 2.5` | nearest whole number |
| `pick with 4` | a whole number from 0 through 3 |
| `exists with "data/log.txt"` | `true` when that file or folder is in the program folder |
| `folders with "."` | folder names in a directory |
| `append with "data/log.txt", "two"` | adds text to the end of a file |
| `copy with "a.txt", "b.txt"` | copies inside the program folder |
| `erase with "data/log.txt"` | deletes a file in the program folder |
| `clear` | removes every mark on the current sheet |

`for name in map` walks the keys. `for name in text` walks characters.

## 7. Failures

```vire
try
  say number with "nope"
miss problem
  say problem
end
```

`miss` runs when a Vire error happens inside `try`. The name after `miss` receives the message.

## 8. Files

`read` and `write` stay in `data/` or `site/` under the program folder. The check is `VirePaths.DataOrSite`. A path outside those two folders fails with `files stay in data or site` (`tests/Vire.Tests/PathSsrfTests.cs`). Absolute paths and `..` are refused. Vire will not write `.exe`, `.dll`, `.bat`, `.cmd`, `.ps1`, `.com`, `.scr`, `.vbs`, `.msi`, `.vire`, `.cs`, `.sh`, `.psm1`, `.lnk`, `.reg`, `.hta`, or `.jar`. A single file it reads or writes cannot exceed 1,000,000 characters. `write` creates missing folders on Windows. On Linux the parent folder must already exist (`VirePaths.WriteAllTextInside`).

```vire
write with "data/note.txt", "hello"
say read with "data/note.txt"
say files with "data"
```

`files with "data"` returns the file names in that folder, not a tree of the whole disk.

## 9. Data, time, and the network

```vire
let tasks be [{"title": "Write Vire", "done": true}]
write with "data/tasks.json", json with tasks
let loaded be parse with read with "data/tasks.json"
say now
```

`json` turns a Vire value into text. `parse` turns that text back into a value. `now` is the local time as `yyyy-MM-dd HH:mm:ss`, and it is a word of the language, so you can write `say now`. A definition that ends without `return` yields `none`. A definition with no parameters can be used by its bare name.

`fetch with "https://example.com"` performs one HTTPS GET. A real host must be `https`. `http` fails with `fetch allows https only` unless the host is a test origin (`VireNet.DemandPublic`). The wait is at most 5 seconds, and the body is at most 1,000,000 bytes.

In this section, native means the Native Windows x64 PE runtime or the Native Linux ELF runtime. That word does not mean the .NET interpreter.

Native compiled programs use `tls_connect`, `tls_wrap`, `tls_send`, `tls_recv`, and `tls_close` for outbound TLS, and `tls_listen` with a cert and key under `data/` or `site/` to terminate TLS on the HTTP listener. See [docs/native-tls.md](docs/native-tls.md). Certificate checks stay on. There is no flag that turns them off. On the host and on Linux ELF, an empty CA uses the system store. A Windows PE empty CA fails closed (`docs/native-tls.md`). Native `tls_connect` and `connect` stay on `127.0.0.1`.

The Postgres guest is `src/rt-pg.vire`. Linux CI job `native-pg16-linux` runs `tools/pg-prove-pg16.sh` against PostgreSQL 16 on `127.0.0.1`. Windows jobs `native-pg-windows` and `native-pg-tls-windows` use the in-tree stub. They do not install PostgreSQL.

The Redis guest is `src/rt-redis.vire`. Job `native-redis-windows` runs `tools/redis-prove-windows.ps1` against a live `redis-server`. Job `native-redis-tls-windows` runs `tools/redis-tls-prove-windows.ps1` against a loopback TLS stub. `tools/redis-tls-prove-linux.sh` is not a workflow step.

Native DNS is a UDP query to the operating-system resolver. It does not open TCP to the address it finds. See [docs/native-dns.md](docs/native-dns.md) and `tools/native-elf-dns-public.sh`.

## 10. Packages

A package is a folder under `deps`. Its code lives in `lib.vire`. The package name is a word of letters, digits, and underscores.

`deps/ui/lib.vire`:

```vire
define page with title, body
  return "<p>" + (escape with title) + "</p>" + body
end
```

Program:

```vire
need "ui"

define main
  say page with "Hello", "<p>Body</p>"
end
```

`use "math.vire"` loads another file in the program folder. `use` only opens `.vire` files, refuses `..`, and refuses a loop of files. At most 32 files are loaded.

## 11. Step by step: a window

`work.vire` is the sample application. It does not use another programming language.

```vire
define save_note
  write with "data/note.txt", value with "note"
  line with "Saved"
end

define main
  open with "Vire tasks"
  line with "Write Vire — done"
  line with "Open the site — open"
  field with "note"
  button with "Save", "save_note"
  show
end
```

1. `open` creates the window and sets its title.
2. `line` adds a line of text.
3. `field` adds an editable box. The name is how you read it later.
4. `button` adds a button. The second argument is the definition to call when it is clicked.
5. `value with "note"` reads that box.
6. `show` displays the window and waits until it is closed.
7. `place with 16, 80` sets where the next line, field, or button goes.
8. `sheet with 420, 260` adds a white drawing surface.
9. `ink with 176, 98, 58` chooses the color for later drawing. The numbers run from 0 to 255.
10. `fill` paints a rectangle. `stroke` paints a line. `dot with x, y, 6` paints a circle.
11. `watch with "tapped"` calls that definition with the click's x and y. The definition draws by calling `ink` and `dot` again. `board.vire` is that program.

Start a window program with `term` when it should run in the terminal instead of a desktop window. The same `open`, `line`, `field`, `button`, `sheet`, `ink`, `fill`, `stroke`, `dot`, and `show` words apply. Without `term`, Windows opens a desktop window. `term.vire` is the terminal sample. `screen` returns the lines added so far.

`marks` returns the sheet's drawings as a list of maps, without `show`. `picture` in `checks/core.vire` checks that list. A build of the interpreter without a desktop window still runs that check.

Run the published interpreter with `vire.exe work.vire`. Type in the box, press Save, and look at `data/note.txt`.

## 12. Step by step: a local site

Vire writes the browser files into `site/`. Browsers read HTML, CSS, and JavaScript, so those files are the output. The program that creates them is Vire. HTTP serving is `listen`. There is no `serve` builtin.

`vault.vire` is the one-shot local experiment:

1. Run the interpreter with `dotnet run -c Release -- vault.vire`.
2. It lists `site/videos` with `files`, keeps names that end in `.mp4`, `.webm`, or `.ogv`, and writes `site/catalog.json`.
3. It writes `site/index.html`, `site/vault.css`, and `site/vault.js`. The page has a player, a playlist, and a search box. The script loads the catalog and points the player at `videos/` plus the file name.
4. It also writes a branching story (`site/story.html`, `site/story.json`) that remembers the last room in the browser, and a dashboard (`site/dash.html`, `site/data.json`) that loads its numbers with `fetch`.
5. Run the interpreter with `dotnet run -c Release -- serve.vire`. That file calls `listen`, which binds `127.0.0.1` on an OS-assigned port and serves GET and HEAD of `site/`. Or put any static server in front of `site/` behind a reverse proxy.
6. Press Ctrl+C to stop the listener.

Put real clips in `site/videos`, run `vault.vire` again, and the playlist matches the folder. `listen` allows `.html`, `.css`, `.js`, `.svg`, `.json`, `.txt`, `.mp4`, `.webm`, and `.ogv`. Video files may be up to 512 MB and are read from disk in pieces. A valid `Range` on video returns 206; an invalid range returns 416. Other files stay at 1 MB. There is no directory listing. A symlink, a `..` path, or a `.vire` source request returns 404. Responses include `X-Content-Type-Options: nosniff` and `Content-Security-Policy: default-src 'self'`. The listener is `127.0.0.1` only. There is no access key in the URL, no cookie gate, and no `/inbox` write. `fetch` and `post` refuse localhost and private network addresses. `read`, `write`, `append`, `copy`, `erase`, `files`, and `folders` work only in `data` and `site`. A link or junction in the folder is refused. `..` is refused. The port must be from 1024 through 65535, or `0` so the OS assigns one.

The window in section 11 stays inside Vire. The site path is for a browser.

## 13. Use cases

1. Print a sequence or a total, as `count.vire` does.
2. Convert units in a definition that takes a number and returns a number.
3. Ask a question in the terminal and branch with `if`.
4. Keep records in a map and look them up with `at`.
5. Walk a list of scores, `skip` the blanks, and add the rest.
6. Clean text with `split`, `lower`, `join`, and `sort`.
7. Save a note with `write` and load it with `read`.
8. Share helpers through `need` and `deps/<name>/lib.vire`.
9. Catch a bad conversion with `try` and `miss`.
10. Open a small desktop tool with `open`, `field`, `button`, and `show`, as `work.vire` does.
11. Save a list of records as JSON, then build a page from those records.
12. Write that page into `site/`, then open it with `listen` (see `serve.vire`) or any static server behind a reverse proxy.
13. Build a private media vault, a branching story, and a dashboard in one run with `vault.vire`, then open `site/` through `listen`.
14. Run the small systems under `systems/`. `tests.vire` runs every `.vire` file in that folder, so a new file there is part of the suite. `optional/live.vire` reads a public block and a public page, and it is not part of that scan.

## 14. Security

A program cannot grant itself more steps. The default cap is 1,000,000. While-loop passes share that same cap. The person who starts Vire may set `VIRE_BUDGET` from 1 to 5,000,000; that value raises both the step limit and the while-pass limit. A line such as `~ budget` in a source file does not raise the cap. `vire run` uses that same cap. `listen` does not share leftover steps across requests: each request gets a fresh budget and a 5 second deadline checked inside `Step`.

`listen` binds `127.0.0.1` only. It binds all interfaces solely when `VIRE_BIND` is `public` and `VIRE_API_TOKEN` is at least 16 characters. Tokens are never printed. `POST /block` always needs `Authorization: Bearer` matching `VIRE_AUTH_TOKEN` or, if that is unset, `VIRE_API_TOKEN`; both must be at least 16 characters, and a missing or short write secret is 401 with no append. `GET`/`HEAD` `/health`, `/info`, and `/chain` do not need a token. Other paths need `X-Api-Token` when `VIRE_API_TOKEN` is set. The compare does not stop at the first differing character. A token sitting in the body does not count. Headers must finish within 5 seconds (16 KB block, 8 KB request line). Bodies need `Content-Length`, at most 1 MB, and 10 seconds to arrive. Chunked encoding is refused. At most 64 requests run at once; extra connections get 503. Responses include `Content-Length`, `Connection: close`, and `X-Content-Type-Options: nosniff`. GET and HEAD of `site/` use the static rules in section 12. A path that contains `..` is refused.

`fetch` and `post` refuse userinfo. A real host must be `https`. `http` fails with `fetch allows https only` unless the host is a test origin (`VireNet.DemandPublic`). Redirects are followed at most three times, and every hop is checked again. Localhost, private ranges, link-local, shared carrier space `100.64.0.0/10`, `198.18.0.0/15`, documentation prefixes, NAT64, 6to4, and IPv4 addresses hidden inside IPv6 are refused. The connect uses the address that was just checked. The body is capped at 1 MB while it streams.

Paths go through `VirePaths.CheckName` (`SafePath`, `run`, `use`, `need`, writes, compiled file builtins). The test name is `SafeNameRefusesTraversalAdsDevicesAndTrailingDots` in `tests/Vire.Tests/PathSsrfTests.cs`. Refused: rooted paths, `..` segments, a segment ending in `.` or space, `:`, control characters, `<>"|?*`, Windows device names on every OS, and reparse points. Writes cannot use an extension in `BlockedWriteExt` (`VirePaths.cs`). That list includes `.vire` and the executable and script extensions named in section 8. `.js` in `site/` is still allowed. `.vc` is not on the blocked list. A write whose path ends in `.vc` is sealed. `run` and `use` stay out of `data/` and `site/`.

A compiled program is a `VC2` file: magic `VIRE-VC2`, version 2, a random 12-byte nonce, AES-256-GCM ciphertext, and a 16-byte tag. The `VC2` file is VC bytecode, not a native Windows x64 PE or a native Linux ELF. A seal key is required: environment `VIRE_SEAL_KEY` (base64 of exactly 32 bytes) or `--seal-key-file` pointing at 32 raw bytes or that same base64, outside the program folder. Missing or invalid key: exit 2, message `vire: a seal key is required (set VIRE_SEAL_KEY or --seal-key-file)`. The key is never printed. Allowed output: `seal key fingerprint` plus the first 8 hex characters of SHA-256 of the key. `vire keygen --out <path>` writes a new key file with owner-only permissions. An old XOR `.vc` is refused with `this .vc uses the old seal; recompile it`. A person who has your interpreter and your seal key can still study the program. The seal stops casual reading and casual patches. It does not stop every attack.

## 15. Rules an agent should follow

- Put every program in the folder you run from, or pass a path to a `.vire` file. The file's folder is the sandbox root.
- Start every runnable file with definitions, and include `define main` in the file you pass on the command line. Packages must not require their own `main`.
- Call definitions as `name with arg`. A bare name with no parameters, and the words `now` and `show`, run with no `with`.
- A call argument stops before `+`. Parenthesize an argument that itself uses `+`.
- Keep paths relative. Do not invent `..` or drive letters.
- Do not ask Vire to write an executable or a script. That is refused.
- Prefer the window operations for an application. Write browser files into `site/` and open them with `listen` or a static server.
- After changing `Vire.cs`, rebuild the interpreter with `dotnet build -c Release` before running samples. Section 2 lists the commands.

## 16. Limits

Vire is a general-purpose language for programs, files, packages, windows, and a local site. It does not ship a public package index, a phone store, or device-driver tooling. File builtins stay in `data/` or `site/`. `use` and `run` stay in the program folder, and they stay out of `data/` and `site/`.

Build the interpreter with the .NET 10 SDK. `dotnet build -c Release`, `dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release`, and `dotnet run -c Release -- tests.vire`. The Windows desktop build is still the interpreter. `dotnet build windows/vire.windows.csproj -c Release`. Native PE and ELF builds are the scripts in the Runtimes section. [README.md](README.md) lists them.
