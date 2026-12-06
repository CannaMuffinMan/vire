# FCG readiness gaps (Vire)

This branch includes `cursor/vire-4h-rollup` tip `3c06d01c`. Caps stay arena **33554432**, list **100000**, steps **5000000**, compiler `itemCap` **1000000**, gen1 ELF and PE **<= 999424**. Do not raise any of them. `tools/gen1-size-cap.sh` enforces the file cap.

GitHub Actions on that SHA (measured): `native-elf`, `native-net`, `native-json`, `crypto`, and `native-security` succeeded. Check run `47492047999` succeeded for `test`, `native-windows`, `native-pg-windows`, `native-pg-tls-windows`, `native-redis-tls-windows`, and `native-pg-redis-tls-windows`. `selfhost` was still running when those logs were read.

**Verdict:** Vire is **not** ready for Canna to start building the Forever Couch Gang (FCG) stack as native Vire services. Loopback HTTP, JSON, hashes, HMAC/JWT, AES-GCM primitive, Linux Postgres SCRAM, ELF TLS, and PE `tls_wrap` against a loopback stub exist. PE `tls_listen` is still outside CI. Gen1 size/itemCap headroom, guest `getenv`, process signals, S6 packaging, live PostgreSQL 16, and most private-repo routes do not.

Private `CannaMuffinMan/fcgcpa-prod` **was readable** on this token (`AGENTS.md`, `api/prisma/schema.prisma`). Prisma `datasource` is PostgreSQL via `DATABASE_URL`. Node `api/` is the write path. `api-go/` is a non-deployed sidecar. Do not copy secrets, dist HTML, or live handler bodies into this public repo.

In flight (do not duplicate): [PR #178](https://github.com/CannaMuffinMan/vire/pull/178) (269 files: `src/rt-net.vire`, `src/rt-ws.vire`, `src/rt-more.vire`, `data/src/` copies, `VireTls.cs`, `IlCov.cs`, `tools/win-probe-w.ps1`, fuzz corpus), [PR #176](https://github.com/CannaMuffinMan/vire/pull/176) (`tests/Vire.Tests/NativeChainAuthTests.cs` only), [PR #158](https://github.com/CannaMuffinMan/vire/pull/158) (this rollup into `cursor/vire-cleanup-integration`, 759 files), draft [PR #142](https://github.com/CannaMuffinMan/vire/pull/142) (152 files onto `windows-pe-proof-fixes`), draft [PR #135](https://github.com/CannaMuffinMan/vire/pull/135) (331 files onto `native-compiler`). Plan [PR #43](https://github.com/CannaMuffinMan/vire/pull/43) is `docs/finish-line-plan.md` and `docs/finish-line-dispatch.md` only.

Status keys:

- **PROVEN.** Named test or CI job on this tree (or a cited job id) shows the behavior.
- **PARTIAL.** Code exists, but ELF-only, stub, fixture secret, or CouchStation PE still fail-closed.
- **MISSING.** No guest path, or the only path is host .NET.

## 1. Ready-to-build definition

A SHA is ready to start FCG stack work in Vire when **every** row below is **PROVEN**. Interpreter-only health goldens are not that bar.

| Gate | Testable check | Status | Evidence |
|---|---|---|---|
| Native HTTP listen/route | Guest `listen` on 127.0.0.1. GET `/health` matches `tests/rebuild/contracts`. Fail-before guest mismatches. | **PROVEN** loopback ELF and PE | `src/rt-net.vire:290` `txt_listen` is `127.0.0.1`. `:307-308` park `"status":405` and `"status":502`. `:530` `land_st_405`. CI `native-elf.yml` `tools/rebuild-health-diff.sh` and `native-net.yml` `tools/native-net-windows.ps1` green on `53381573`. `docs/REBUILD-MY-STACK.md:247` still says 405/502 needles are absent. That sentence is stale. Host public bind is `VireListen.cs` plus `VIRE_BIND=public` and a 16-character token. |
| TLS client `tls_connect` / `tls_wrap` | Handshake TLS 1.2+, verify-full, empty CA fail-closed, loopback only. | **PROVEN** ELF. **PROVEN** PE wrap vs stub | `src/rt-tls.vire` OpenSSL PLT (`stub_*` names are trampolines). PE SChannel `src/rt-tls-pe.vire`. `check.yml` `native-pg-redis-tls-windows` on `53381573` ran `tools/pg-redis-tls-windows.ps1` and succeeded, so the throw at line 150 (`PE tls_wrap ping missing PONG`) did not fire. Line 1 `TODO(VIRE-FINISH-NOW)` is a stale comment. `tools/native-elf-tls.sh` is not a workflow step. |
| TLS server `tls_listen` | GET `/health` over TLS. TLS 1.0 and plaintext fail. | **PROVEN** host. **PARTIAL** PE | Host `TlsServerTests` ride `check.yml` `test`. `tools/tls-schannel-windows.ps1` is **not** a workflow step. Line 1 TODO and the throw if the process exits before the port line (`:109`) still stand. ELF listen TLS is local `tools/native-elf-tls.sh`, not CI. |
| Postgres client + SCRAM | Loopback Startup + SCRAM-SHA-256. `sslmode=verify-full` via `tls_wrap`. | **PARTIAL** | Real frontend `src/rt-pg.vire:2-4`, `pg_scram_select` `:520-536`, `pg_open_ssl` `:792-825`. Windows CI peers are **VireProof stubs**, not PostgreSQL 16 (`tools/pg-prove-windows.ps1:1-2`). `tools/pg-prove-linux.sh` is not a workflow. PLUS residual live `tls-unique`. No SQL fixtures. `tools/pg-prove-windows.ps1:18` still prints `pg_residual no TLS` while `pg_open_ssl` calls `tls_wrap`. |
| JSON encode/parse | `json` / `parse` host == native. | **PROVEN** | Guest `src/rt-json.vire` `json_decode` / `json_encode`. CI `native-json.yml` `tools/json-prove.sh` is **host** (`PASS_AFTER host`). Native listen bodies are proven by `rebuild-health-diff.sh` on ELF. Packed listen JSON has no charset (`src/rt-net.vire:87-95`). |
| Crypto / hashing | SHA-256 FIPS 1MB, HMAC-SHA256 RFC 4231, PBKDF2, JWT HS256, AES-256-GCM KAT. | **PROVEN** primitive. **PARTIAL** product vault | `src/rt-crypto.vire`, `src/rt-aes.vire` `aes_gcm_seal`/`open`. CI `crypto.yml`. `tools/aes-gcm-linux.sh`. rpc-portal vault routes still blocked (`docs/fcg-contracts-missing.md`). |
| Env / secrets | Guest reads `FCG_API_TOKEN` without printing it. Missing/short secret fail-closed. | **PARTIAL** | Native listen uses `GetEnvironmentVariableA` (`src/rt-net.vire` ~101, `src/rt-linux.vire` ~616). Guests have **no** `getenv`. `guest-worker.vire` lines 1-16 parse argv `KEY=VALUE`. Token never logged. |
| File I/O | `read`/`write` only under `data/` / `site/`. Linux `openat` `O_NOFOLLOW`. | **PROVEN** | `native-elf.yml` `tools/native-elf-files.sh`, `tools/native-elf-nofollow.sh`. Host `SafePath`. |
| Process / signals | SIGTERM/SIGINT drain listen then exit 0. | **MISSING** | No `sigaction` / console-ctrl guest path under `src/`. Listen is single-threaded. |
| Logging | Structured logs without secrets. | **PARTIAL** | `say` is stdout. Worker contract notes stderr vs stdout (`tests/rebuild/FCGBDS-WORKER.md`). F6 crash log is stdout RIP (`docs/history.md`). No JSON log builtin. |
| S6 clean-machine gen1 | Directory with only gen1 + staged `data/src` + guest. No `dotnet` on PATH. Hello compiles. | **PROVEN** recipe | `docs/native-clean-machine.md`, `tools/native-clean-machine.sh`, `tools/native-clean-machine.ps1`. CI still uses .NET to *produce* gen1. |
| S7 host compile perf | Host compile of `compile-native.vire` finishes under 5e6 steps on GrokBuild without raising timeout. | **PARTIAL** | Plan S7 failed on `7c7c8ea` (420s at 25363 steps). Later CI Windows jobs complete. No current GrokBuild number on this SHA. |
| S8 docs split | README/GUIDE name interpreter = .NET, native = PE/ELF, Linux PE = unsupported. | **PROVEN** | `README.md` runtime table. Linux PE is unsupported. |
| S1-S5 self-host | Host emits gen1, gen1 hello, gen1 rebuilds compiler, SHA match, caps unchanged. | **PROVEN** | `native-elf.yml` `bash tools/native-elf-selfhost.sh`. `check.yml` `native-selfhost-windows`. Caps: `src/rt.vire:21` `33554432`, `Vire.cs:336` list 100000, `Vire.cs:408` itemCap 1000000, `Vire.cs:3210` `ProgramStepCap = 5000000`. |
| F4 intern / W^X | Copy-before-NUL. PE `.text` RX. | **PARTIAL** | `FINDINGS-LEDGER.md` F4. Windows job `129796755075` cited in `docs/history.md`. Residual intern may sit in RW `.data`. |
| F5 nlink replace | Dest nlink==1 then tmp+MoveFileEx. Two-process race 0 hits. | **PARTIAL** | `tools/native-sec-windows.ps1` F5 widen recipe. Residual directory `openat` then leaf `openat` TOCTOU (`docs/history.md`). |
| F6 crash log | VEH write only bound `crash_abs`. No `CREATE_ALWAYS` hijack. | **PARTIAL** | `F6_CrashLogAndRipMatchOnWindowsPe` in `check.yml` `native-windows`. Residual skip if prepare fails. |
| DNS | Resolve names then connect. | **PARTIAL** | `src/rt-dns.vire`, `docs/native-dns.md`. PE uses `data/vire-dns` fixture. No `GetAdaptersAddresses`. Native `connect` still numeric/loopback (`docs/REBUILD-MY-STACK.md`). |
| Public bind | Native `0.0.0.0` with token. | **MISSING** (by design until waived) | Native listen prints `127.0.0.1`. Host `VIRE_BIND=public` + 16+ char token. FCG Go uses `PORT`. Do not open native public bind to “start FCG”. |
| Extra HTTP headers | `X-Frame-Options`, charset on JSON, per-route Cache-Control. | **MISSING** | Native set is nosniff + `no-store` + allowlisted Set-Cookie/Location/WWW-Authenticate/Cache-Control (`docs/fcg-contracts-missing.md`). |
| FCG SQL/RESP contracts | Recorded queries from `fcgcpa-prod`, not invented. | **MISSING** | Prisma models exist privately. No `tests/rebuild/contracts` SQL fixtures. |
| Remaining FCG routes | Goldens for holdings, HTTPS upstream, admin password, Shopify, real dist. | **MISSING** | `docs/fcg-contracts-missing.md`. In-tree goldens cover health/unauth slices only. |

**Start FCG in Vire** after L1 compaction, L2 PE `tls_listen` in CI, S6, and recorded contracts. PE `tls_wrap` ping is already green on GHA for this SHA. Until then, new FCG product code in this public repo would either stub or overflow gen1.

PR #43 L5 is the FCG-in-tree inventory lane. This file's L5/L5a/L5b is the S8 README/GUIDE split. They are different jobs.

## 2. Gen1 PE size headroom

Policy cap is **999424** bytes. `tools/gen1-size-cap.sh` sets `CAP=999424` and `check.yml` job `selfhost-build` runs it. `src/pe.vire` still stores page-rounded `imageSize`. A file over the cap fails that job.

Sizes on rollup `3c06d01c`, Actions run [47620470886](https://github.com/CannaMuffinMan/vire/actions/runs/47620470886) and native-elf run [47620470877](https://github.com/CannaMuffinMan/vire/actions/runs/47620470877). This merge does not change compiler sources, so the same bytes apply here.

| File | Bytes | Headroom vs 999424 | How |
|---|---|---|---|
| gen1 ELF | 970752 | 28672 | `native-elf-linux` `gen1_exe_bytes 970752`. `selfhost-build` `gen1_elf_bytes 970752 cap 999424`. SHA-256 `2c399699ecaf211a21daff7b296b34e4cb902b5f1e331bf2e502dd18e308dc7e`. |
| gen1 PE | 962048 | 37376 | `selfhost-build` `gen1_pe_bytes 962048 cap 999424`. |
| Two-statement listen drain | still blocked | itemCap, not file size | `src/rt-net.vire:147-148`. Two extra `emit*` statements still `list is too large` at r4 `emitHex`. |

**File size is under the cap.** The image list during `emitHex` is still the drain blocker. Do not raise `itemCap`.

`docs/native-limits.md:11-13` points at arena and step lines that have moved. Live arena mapping is `src/rt.vire:21`. Alloc and GC ends also use 33554432 in `src/rt-more.vire` (`:166`, `:398`, `:412`, `:582`, `:660`). Guest step cap is `Vire.cs:3210` `ProgramStepCap = 5000000`. `Vire.cs:3211` `CompilerStepCap = 50000000` is the host compiler budget. Do not treat it as a guest raise.

Byte estimates if a feature is added **after** compaction (inferred, not measured):

| Feature | Est. gen1 bytes | Why |
|---|---|---|
| Same-length packed blob fix (tls_listen / tls_wrap / catch restore) | ~0 | Overlay, not new emit. #178 is this class. |
| Heartbeat `shutdown`+bounded `recv` drain | about 512 to 2048 plus 2 compiler stmts | Already overflowed itemCap at cap. Needs compaction first. |
| Guest `getenv` IAT already present | about 200 to 800 | Wire `iat_ev` to a builtin. Small if packed. |
| DNS `GetAdaptersAddresses` | about 2000 to 8000 | New DLL + IAT + parse. Hits `src/pe.vire`. |
| SIGTERM handler | about 1000 to 4000 | New IAT (`SetConsoleCtrlHandler` / `rt_signal`). |
| Extra reply header table | packed overlay about 0 or 1 to 2 KiB | Collides with `src/rt-net.vire` (serialize after #178). |
| AES-GCM / HMAC / JSON | 0 more for primitive | Already in tree. Product vault is guest code, not gen1 growth if `use`d. |
| Prisma-shaped SQL | guest program, not gen1 | Needs contract + `rt-pg` query path. Do not grow compiler for it. |

Do not treat 6656 bytes on #178 as license to add DNS+signals+headers in one PE.

## 3. Lane map

Base for every new lane is **`cursor/vire-4h-rollup`** unless the row says it serializes. Lanes do not share writable files. Until #178 lands it owns `src/rt-net.vire`, `src/rt-ws.vire`, `src/rt-more.vire`, matching `data/src/` copies, `VireTls.cs`, `IlCov.cs`, and `tools/win-probe-w.ps1`. Until #176 lands it owns `tests/Vire.Tests/NativeChainAuthTests.cs`.

Rank is critical-path order. **S** = serialize. **P** = parallel.

| # | Rank | Title | Writes | Must not touch | Windows PE | Acceptance |
|---|---|---|---|---|---|---|
| L1 | 1 S | Compact gen1 under 999424 and itemCap | `compile-native.vire`, `src/asm.vire`, `src/pe.vire`, `data/src/pe.vire`, `data/src/asm.vire` if staged | #178 files (`rt-net`, `rt-ws`, `rt-more`, `VireTls.cs`), packed r4 blobs, `Vire.cs` | yes | Fail-before: HEAD gen1 **999424** and `list is too large` on a 2-stmt emit (repro from `ROLLUP.md`). Pass-after: `tools/native-elf-selfhost.sh` gen1=gen2 ×3 and `gen1_exe_bytes` **<= 983040** (leave >=16KiB). Caps grep unchanged. |
| L2 | 2 S after L1+#178 | PE `tls_listen` execute | `src/rt-tls-pe.vire`, `tools/tls-schannel-windows.ps1` (drop TODO) | #178 files, `src/pe.vire` unless L1 landed | **yes** | Fail-before: script exit 1 (CouchStation 50f01259). Pass-after: `tools/tls-schannel-windows.ps1` GET `/health` TLS 1.2, TLS 1.0 fail, plaintext fail. Linux ELF already green. |
| L3 | 3 P | Drop stale wrap TODO | `tools/pg-redis-tls-windows.ps1` line 1, `docs/FINISH-LIST.md` wrap row | `src/rt-tls-pe.vire`, `src/rt-pg.vire`, L2 files | no | Fail-before: line 1 still claims missing PONG. Pass-after: comment names GHA `native-pg-redis-tls-windows` on `53381573`. Do not re-open wrap codegen. |
| L4 | 3 P | S6 clean-machine recipe | `tools/native-clean-machine.sh`, `tools/native-clean-machine.ps1`, `docs/native-clean-machine.md` | README until L5, any `src/` | no (script can invoke PE on Windows) | Fail-before: no script, `command -v dotnet` still required after gen1 exists. Pass-after: PATH without dotnet, `./data/gen1` (ELF) compiles hello. Windows sibling uses `gen1.exe`. |
| L5 | 3 P | S8 docs split | `GUIDE.md` § runtime table only if L4 owns new doc; this lane `README.md` | `GUIDE.md` if split: **serialize README vs GUIDE** as L5a README, L5b GUIDE | no | Fail-before: README implies `dotnet` is native. Pass-after: names interpreter vs gen1 PE vs ELF vs VC bytecode. |
| L5a | 3 P | README runtime names | `README.md` | `GUIDE.md` | no | Same check as L5 for README only. |
| L5b | 3 P | GUIDE runtime names | `GUIDE.md` | `README.md` | no | Same for GUIDE. |
| L6 | 4 P | S7 steps/s probe (no cap raise) | `COMPILE-PERF.md`, `probe-host-compile.vire`, `tools/s7-steps.sh` | `compile-native.vire` until L1 freeze | no | Fail-before: no steps/s log on this SHA. Pass-after: printed steps/s vs CI, RCA environmental or a **later** emit PR after L1. |
| L7 | 4 P after L1 | Guest `getenv` builtin | `Vire.cs` env builtin, `Compiled.cs`, `src/rt-linux.vire` already has scan, new `src/rt-env.vire` | `compile-native.vire` until L1 done. `guest-worker.vire` in L8 | yes | Fail-before: `guest-worker.vire` cannot see real env. Pass-after: guest prints length of `FCG_API_TOKEN` fixture (not the value). Missing key empty. |
| L8 | 4 P | Worker env uses getenv once L7 lands | `guest-worker.vire`, `tests/rebuild/contracts/worker-go.json` | `src/` | no | Fail-before: argv-only. Pass-after: `PAYMENTS_ENABLED=true` as env (not argv) exits 1 with the Go line. |
| L9 | 5 P | DNS PE adapters (after L1) | `src/rt-dns.vire`, `docs/native-dns.md` | `src/pe.vire` **serialize with L1**. If L1 open, this lane waits. | **yes** | Fail-before: PE only `data/vire-dns`. Pass-after: `tools/native-dns-windows.ps1` without fixture file still hits loopback stub via 127.0.0.1:53 **or** documents adapters still blocked. Do not add non-loopback connect. |
| L10 | 5 P | SIGTERM listen drain | new `src/rt-signal.vire`, `tests/rebuild/guests/signal-listen.vire`, `tools/signal-listen-linux.sh` | `src/pe.vire` (IAT) serialize L1. #178 `rt-net`/`rt-ws`/`rt-more` | yes later | Fail-before: kill -TERM leaves process or RST. Pass-after: 10 GETs then TERM, last response complete, exit 0. |
| L11 | 5 P | Structured log helper | new `src/rt-log.vire`, `tests/native/log-redact.vire` | #178 files | no | Fail-before: token in stdout. Pass-after: JSON line `level`/`msg`, env token redacted. |
| L12 | 5 P | Portal PE twins (stub today) | `tools/rebuild-portal-windows.ps1` only | guests, contracts | **yes** | Fail-before: script `exit 1` (`docs/FINISH-LIST.md`). Pass-after: host vs PE on existing portal JSON. |
| L13 | 5 P | FCGBDS worker PE | `tools/rebuild-fcgbds-worker-windows.ps1`, `tools/rebuild-fcgbds-heartbeat-windows.ps1` | `guest-fcgbds.vire` unless header terminator needs a **new** guest file | **yes** | Fail-before: PE unproven (`tests/rebuild/FCGBDS-WORKER.md`). Pass-after: heartbeat `sessionId` host==PE. |
| L14 | 6 P | rpc-portal missing fixtures | `tests/rebuild/contracts/rpc-portal-go/*.json` **new files only**, `tests/rebuild/contracts/rpc-portal-go/BLOCKED.md` | `src/`, other services' contracts | no | Copy from private `docs/vire-contracts/rpc-portal-go.md`. No secrets. Fail-before: holdings/rpc/dev vault rows missing. Pass-after: JSON exists and harness lists them. Implementation is a later guest lane. |
| L15 | 6 P | edge-go missing fixtures | `tests/rebuild/contracts/edge-go/` new JSON only, `BLOCKED.md` | other contract dirs | no | Same method. No `PAYMENTS_ENABLED` on, no real IPs. |
| L16 | 6 P | dev-portal missing fixtures | `tests/rebuild/contracts/dev-portal-go/` new JSON only, `BLOCKED.md` | other contract dirs | no | Dist bytes stay sandbox HTML, not private Next output. |
| L17 | 6 P | dashboard missing fixtures | `tests/rebuild/contracts/fcgbds-dashboard-go/` new JSON only, `BLOCKED.md` | other contract dirs | no | No Stripe, no live upstream. |
| L18 | 6 P | Record public SQL contracts | new `tests/rebuild/contracts/pg/` from queries already in this public repo | `src/rt-pg.vire` | no | Fail-before: no SQL fixtures. Pass-after: `SELECT 1` only. Do not copy private Prisma model or table names into this repo. |
| L19 | 7 P after L1+#178 | Extra listen headers | `src/rt-net.vire` packed overlay **after #178 merges**, `VireListen.cs` | compaction files | yes | Fail-before: capabilities Cache-Control is `no-store`. Pass-after: allowlisted extra names from a **new** contract file only. |
| L20 | 7 P | Guest clock for `ts` | new `src/rt-clock.vire`, sidecar health guest **copy** `tests/rebuild/guests/fcgbds-go-clock.vire` | existing `guest-fcgbds.vire` if #153 owns it. Use a new guest file. | no | Fail-before: `"now"` / omitted `ts`. Pass-after: RFC3339 parses, not compared equal to Go. |
| L21 | 8 P | F5 residual TOCTOU document or widen | `FINDINGS-LEDGER.md`, `tools/native-sec-linux-toctou.sh` | `src/rt-more.vire` (#178). Code fix waits for #178. | yes if code | Fail-before: documented window. Pass-after: recipe 0 outside hits or an explicit residual sentence. No cap raise. |
| L22 | 8 P | F4 intern in `.data` | `FINDINGS-LEDGER.md` plus test in `tests/Vire.Tests/` new file | `src/pe.vire` serialize L1 | yes | Fail-before: intern in RW. Pass-after: copy-before-NUL still holds; W^X probe. |
| L23 | 8 P | F6 prepare-fail skip | `tests/Vire.Tests/` new file, `tools/native-sec-windows.ps1` **if #178 not using it** | VEH in `src/rt.vire` serialize | yes | Fail-before: junctioned `data\` skips log. Pass-after: named skip or bind success. |
| L24 | 9 P | AES vault **guest** against fixture JSON | `tests/rebuild/guests/rpc-vault.vire`, `tools/rebuild-vault-diff.sh` | `src/rt-aes.vire` | no | Fail-before: no vault guest. Pass-after: seal/open roundtrip on fixture key. Admin password stays out of this public repo. |
| L25 | 9 P | Do-not-build list (docs only) | this file updates on a follow-up. **This PR already states it.** | nothing else | no | Shopify, media-lab, Railway internal, Stripe, Chromium, public bind, payments on. |

**Serialize clusters**

1. L1 (`compile-native` / `asm` / `pe`) then L9/L10 IAT then stop.
2. #178 then L19 `rt-net`. Do not edit `src/rt-more.vire` or `src/rt-ws.vire` while #178 is open.
3. L2 owns `src/rt-tls-pe.vire`. L3 is comment-only and may run in parallel.
4. L7 then L8.
5. Do not start L24 product vault until L14 fixtures exist.

**Parallel now (no src/pe, no rt-net):** L3, L4, L5a, L5b, L6, L12 (harness only), L14 through L18, L20 (new guest file), L24 after L14.

## 4. Loose ends (`TODO` / `FIXME` / `XXX` / `HACK`)

Grep of `src/`, `tools/`, `tests/` on this SHA found **26** pattern hits. There is no `FIXME`. Seven lines are live `TODO(VIRE-FINISH-NOW)` markers. The rest are `mktemp` `XXXXXX` templates, JSON `\uXXXX` comments, the fixture string `HACKED`, or tests that require the marker to stay absent. A case-insensitive extra hit is the Python list `todo` in `tools/patch-rt-net-r4-dns.py` (about lines 218-234). That is a variable, not a marker.

| File:line | Text | Class |
|---|---|---|
| `tools/tls-schannel-windows.ps1:1` | `TODO(VIRE-FINISH-NOW)` PE tls_listen exit 1 | **fix-now** (L2) |
| `tools/pg-redis-tls-windows.ps1:1` | `TODO(VIRE-FINISH-NOW)` PE tls_wrap ping missing PONG | **obsolete** as a product gap. GHA wrap job on `53381573` succeeded. L3 deletes the comment. |
| `tools/pg-scram-plus-prove.sh:15,34,35` | `mktemp` `XXXXXX` plus FAIL_BEFORE pin of PLUS TODO at `6693e0e` | **obsolete** as product TODO. Keep the pin. |
| `tools/pg-prove-linux.sh:16` | `mktemp` `XXXXXX` | **obsolete** |
| `tools/pg-tls-prove-linux.sh:17` | `mktemp` `XXXXXX` | **obsolete** |
| `tools/redis-tls-prove-linux.sh:17` | `mktemp` `XXXXXX` | **obsolete** |
| `src/rt-json.vire:10` | comment `\uXXXX` | **obsolete** |
| `tests/rebuild/contracts/rpc-portal-go/BLOCKED.md:3` | remaining routes | **issue** (L14). FINISH-LIST calls the in-tree goldens **done**. |
| `tests/rebuild/contracts/edge-go/BLOCKED.md:3` | Host-map / maintenance / payments | **issue** (L15) |
| `tests/rebuild/contracts/dev-portal-go/BLOCKED.md:3` | cookie/JWT/proxy/static remainder | **issue** (L16) |
| `tests/rebuild/contracts/fcgbds-dashboard-go/BLOCKED.md:3` | dist/headers/WS/TLS/DB | **issue** (L17) |
| `tests/rebuild/FCGBDS-WORKER.md:15` | worker TTL, bind, PE, getenv | **fix-now** PE (L13). **issue** TTL/clock. Bind stays missing. |
| `tests/Vire.Tests/NativeFormsTests.cs:17` | asserts TODO absent in ps1 | **obsolete** as work item (gate) |
| `tests/Vire.Tests/PgTests.cs:17` | asserts TODO absent in `rt-pg` | **obsolete** as work item (PLUS done on HEAD) |
| `tests/Vire.Tests/WindowsHostCompileTests.cs:44` | asserts TODO absent in csproj | **obsolete** as work item |
| `tools/native-elf-nofollow.sh:45,105,109,124` | write `"HACKED"` | **obsolete** (probe payload) |
| `tests/Vire.Tests/PathSsrfTests.cs:282,308` | `"HACKED"` | **obsolete** (probe) |
| `tools/native-sec-windows.ps1:570,667-668` | `"HACKED"` F5 widen | **obsolete** (probe) |

`docs/FINISH-LIST.md` still lists PE `tls_listen` and pg-redis-tls as in-flight. Keep L2 for `tls_listen`. Treat wrap as done on this SHA, comment stale.

## 5. Linux selfhost CI on WSL2 Ubuntu

`check.yml` splits Linux selfhost into `selfhost-build`, eight `selfhost-shard` jobs, and a gate job named `selfhost`. Native ELF gen1=gen2 is still `native-elf.yml` job `native-elf-linux`. VC bytecode does not replace the ELF job.

GitHub `runs-on: ubuntu-latest` on 5 Dec 2026 for `native-elf-linux` logged `Image: ubuntu-26.04` (`ubuntu26/20261129.15`). WSL2 Ubuntu 26.04 matches that runner. The ELF job does not install Wine, QEMU, or Unicorn. TLS guests later need distro `libssl.so.3` (`docs/native-tls.md`). Hello and selfhost ELFs are static syscalls. The VC `selfhost` job does `python3 -m pip install --user -q unicorn` inside `tools/native-sec-emu-check.sh` and `tools/native-gc-kind-check.sh`.

### Native ELF job (mirror `native-elf.yml` `native-elf-linux`)

Expected wall time: up to **90 minutes** (workflow `timeout-minutes: 90`). Selfhost alone is usually several minutes after `dotnet build`.

```bash
# WSL2 Ubuntu 26.04 to match GHA ubuntu-latest on 2026-12-05, repo root
sudo apt-get update
sudo apt-get install -y python3 git
# .NET 10 SDK (same major as actions/setup-dotnet 10.0.x)
# https://learn.microsoft.com/dotnet/core/install/linux-ubuntu
export VIRE_HEADLESS=1
unset VIRE_BUDGET
git fetch origin cursor/vire-4h-rollup
git checkout cursor/vire-4h-rollup   # or your lane SHA
dotnet build vire.csproj -c Release --nologo

# workflow steps in order
bash tools/native-elf-hello.sh
bash tools/native-elf-files.sh
bash tools/native-elf-nofollow.sh
bash tools/native-elf-tcp.sh
bash tools/rebuild-health-diff.sh
bash tools/native-elf-selfhost.sh
```

Drivers: Linux ELF loader only. `tools/native-elf-selfhost.sh` prints `gen1_exe_bytes`, `gen1_elf_ok`, `hello from stage`, then `sha256(gen1)==sha256(gen2)` three times.

### Selfhost jobs (mirror `check.yml`)

`selfhost-build` (timeout 40 minutes) then eight shards (`VIRE_GC_SHARD` 0 through 7, `VIRE_GC_SHARDS=8`, timeout 90 minutes each) then `selfhost` runs `tools/selfhost-coverage-diff.sh` on the shard `ran.txt` files.

```bash
python3 -m pip install --user -q unicorn
bash tools/selfhost-coverage-diff.sh
dotnet build vire.csproj -c Release
bash tools/selfhost-compiler-build.sh
bash tools/selfhost-compiler-verify.sh
bash tools/gen1-size-cap.sh
bash tools/selfhost-check.sh
bash tools/native-arena-check.sh
bash tools/native-sec-emu-check.sh
bash tools/l1-residuals-check.sh
bash tools/gen2-emitfix-if-check.sh
for shard in 0 1 2 3 4 5 6 7; do
  VIRE_GC_SHARD=$shard VIRE_GC_SHARDS=8 VIRE_GC_RAN_FILE=ran-$shard.txt \
    bash tools/native-gc-kind-check.sh
done
mkdir -p selfhost-ran
for shard in 0 1 2 3 4 5 6 7; do mv ran-$shard.txt selfhost-ran/; done
bash tools/selfhost-coverage-diff.sh selfhost-ran
```

`tools/gen2-emitfix-if-check.sh` reads the pin blob with `git show` into a variable. Do not pipe `git show` into `grep -q`. That SIGPIPE false-failed as `SOURCE_PIN_ONLY missing 33554432` on the pre-merge head.

`selfhost-check.sh` sets a throwaway `VIRE_SEAL_KEY`. It is **not** native PE/ELF.

### Windows PE (not WSL)

WSL2 cannot execute gen1 PE as the Windows gate. CouchStation stays `pwsh -File tools/native-selfhost-handoff.ps1` and `tools/couchstation-windows-all.ps1`. Linux ELF is not PE proof.

## 6. FCG private inventory (this token)

| Path | Role vs Vire |
|---|---|
| `api/` Node + Prisma PostgreSQL | Target behavior. Writes stay Node until a recorded contract exists. |
| `api-go/` | Non-deployed sidecar. Healthz golden already in Vire. Rest blocked. |
| `fcgbds-core/` | Bot defense. Health + some JSON in Vire. Worker PE/TTL open. |
| `landing-page/`, `couch-potato-app/`, `dev-portal/`, `rpc-portal/` | Next apps. Dist HTML not in public Vire. Sandbox `data/rebuild-dist` only. |
| Hard rules | No payments, no `prisma migrate deploy`, no ports 7099/8778, no child accounts, no secrets in PRs. |

## 7. What “start building FCG” may mean instead

If Canna means **interpreter** `.vire` guests with recorded JSON, that work already started (`docs/REBUILD-MY-STACK.md` ranks 1-8d). The remaining work is contracts (L14 through L18) and PE proofs (L2, L3, L12, L13), not a greenfield HTTP stack.

If Canna means **native PE services replacing Node/Go in production**, PE `tls_listen` is still outside CI, and a two-statement listen drain still hits `itemCap` (`src/rt-net.vire:147-148`). File size on this tree is under 999424.
