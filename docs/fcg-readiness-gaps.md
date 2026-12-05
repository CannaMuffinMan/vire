# FCG stack readiness gaps (Vire)

Goal. Decide what Vire still lacks before Canna starts building the FCG stack in this public repo, and map that work into parallel lanes.

Tree. `cursor/vire-4h-rollup` `53381573` (measured, `git rev-parse HEAD`). Caps stay arena 33554432, list 100000, steps 5000000, itemCap 1e6, gen1 PE at most 999424.

Private FCG source. This token **can** read `https://github.com/CannaMuffinMan/fcgcpa-prod` (GitHub `get_repository` + `get_file_contents` on `AGENTS.md` and `api/prisma/schema.prisma`). It does **not** clone that repo onto this box. No secrets, no children's names.

Verdict. **Not ready.** Native loopback HTTP, sandboxed files, and host or PE crypto exist. JSON and crypto ELF jobs are not in `native-elf.yml`. PE TLS execute, gen1 size headroom, S6 zip-without-dotnet, native public bind, guest getenv, Prisma-class Postgres, and remaining private contracts do not. Compaction is the critical path. Do not grow packed `rt-net` until a shrink lane lands.

In flight. Do not duplicate these PRs.

| PR | Base | Owns |
| --- | --- | --- |
| #178 | `cursor/vire-4h-rollup` | `pr_route_wrap` frame leak, IL smoke P/Invoke skip, WS 500 soak |
| #176 | `cursor/vire-4h-rollup` | behavioral chain auth tests |
| #158 | `cursor/vire-cleanup-integration` | this rollup |
| #142 draft | `windows-pe-proof-fixes` | PE proof harness |
| #135 draft | `native-compiler` | native compiler leftovers |
| #43 draft | `native-compiler` | `docs/finish-line-plan.md` S1–S8 / F4–F6 / L5 (unread FCG at that date) |

# Ready to build FCG stack

A SHA is ready when every gate below is **PROVEN**. PARTIAL and MISSING block a native FCG port. Host-interpreter ports of unauth health JSON may continue without that SHA. Wrapping Node/Go fails the goal in `docs/REBUILD-MY-STACK.md`.

Status keys. **PROVEN** means a named test or CI job on this tree (or a cited SHA) fails before and passes after on the real artifact. **PARTIAL** means code exists and some platform or case is unproven. **MISSING** means no guest builtin or no recipe.

## Gate table

| Gate | Status | Evidence |
| --- | --- | --- |
| Native HTTP listen and route | PARTIAL | `src/rt-net.vire` `rt_listen` / `rt_net_statusof`. Linux `tools/native-elf-tcp.sh`, `tools/rebuild-health-diff.sh` (CI job `native-elf-linux` in `.github/workflows/native-elf.yml:16-29`). xUnit `NativeListenRecv0Tests` host==ELF health after empty connect. Loopback only. Native print is `127.0.0.1` (`src/rt-net.vire:290`). Packed POST body park empty on 3-param site. Heartbeat 400 RST when unread POST plus `closesocket` (`ROLLUP.md:365`). #178 soaks WS 500 frame leak. Do not retouch `src/rt-net.vire` until #178 lands or serializes. |
| TLS posture | PARTIAL | Guest `tls_connect` / `tls_wrap` / `tls_listen` in `src/rt-tls.vire:3-8`. ELF OpenSSL 3 `libssl.so.3` (`docs/native-tls.md`). Host `SslStream`. PE SChannel in `src/rt-tls-pe.vire`. `tools/tls-schannel-windows.ps1:1` TODO PE `tls_listen` exited 1 at CouchStation `50f01259`. `tools/pg-redis-tls-windows.ps1:1` TODO PE `tls_wrap` ping missing PONG. `tls_connect` is 127.0.0.1 only (`docs/native-tls.md` Guest API). Public TLS stays Railway (`docs/REBUILD-MY-STACK.md` rank 12). |
| Postgres client with SCRAM | PARTIAL | `src/rt-pg.vire:3-4` SCRAM-SHA-256 and SCRAM-SHA-256-PLUS. `pg_open` `src/rt-pg.vire:788`. Linux `tools/pg-prove-linux.sh`, `tools/pg-scram-plus-prove.sh`, tests `PgScramPlusTests.cs`. PR #148 `tls_end_point` RFC 5929 leaf export (`docs/FINISH-LIST.md` rt-pg row). Residual live `tls-unique` when `conn.cbind_name` already set. FCG Node uses Prisma + `postgresql` (`fcgcpa-prod` `api/prisma/schema.prisma` `datasource db`). No connection pool, migrations, or schema client in Vire. Loopback. |
| JSON | PARTIAL | `src/rt-json.vire`. CI `.github/workflows/native-json.yml` `json-ubuntu` is **host** `tools/json-prove.sh`. Windows job is host==PE. `native-elf.yml` does not compile standalone JSON. Packed listen JSON rides `tools/rebuild-health-diff.sh`. Local ELF `tools/json-map-parse-array-check.sh` is not in YAML. Residual. Native JSON Content-Type has no charset (`docs/fcg-contracts-missing.md` dashboard row). |
| Crypto and hashing | PARTIAL | SHA-256 `src/rt-crypto.vire:187`. HMAC `hmac_sha256` `:585`. JWT HS256 `:1195-1216`. PBKDF2 `:1660`. AES-256-GCM `src/rt-aes.vire:589-605`. CI `.github/workflows/crypto.yml` host on Ubuntu, host==PE on Windows. `native-elf.yml` has no crypto job. ELF PBKDF2 is `tools/pbkdf2-linux.sh`, not in YAML. Residual. Not TVLA. AES-GCM **vault product** still blocked (`docs/fcg-contracts-missing.md` rpc-portal). |
| Env and secrets | PARTIAL | Native `GetEnvironmentVariableA` IAT `src/pe.vire:197`. ELF envp scan `src/rt-linux.vire:616`. Listen token `FCG_API_TOKEN` via `iat_ev` (`src/rt-net.vire:101`). Guests have **no** `getenv` builtin. Worker env is argv `KEY=VALUE` (`guest-worker.vire:1-16`, `tests/rebuild/FCGBDS-WORKER.md:22`). Portal JWT secrets are process args (`src/portal-jwt.vire:2`). |
| File IO | PROVEN | `rt_read` / `rt_write`, Linux `openat` `O_NOFOLLOW` (`tools/native-elf-nofollow.sh`, CI `native-elf-linux`). Sandbox `data/` and `site/`. Hardlink tests in `check.yml` `test`. |
| Process and signals | PARTIAL | Host listen `Console.CancelKeyPress` (`VireListen.cs:23-32`). Guest `halt` to `ExitProcess` (`src/rt-more.vire:2120-2126`). PE VEH/filter IAT (`src/pe.vire:197`). No `sigaction` / SIGTERM in `src/*.vire`. Native listen has no Ctrl+C analog in the packed blob. Single-threaded (`docs/REBUILD-MY-STACK.md` Rank 4 remainder). |
| Logging | PARTIAL | `say` and crash filter stdout (`src/rt.vire` `crash_filter`, `CopilotFindingsTests.F6_CrashFilterDoesNotCreateCrashRipFile`). FCG Node writes `ActivityLog` / `SecurityAuditLog` in Prisma. No structured log builtin, no syslog. |
| S1–S5 native self-host | PROVEN | Plan in PR #43 `docs/finish-line-plan.md`. Linux `tools/native-elf-selfhost.sh` (CI `native-elf-linux` step `selfhost gen1=gen2`). Windows `tools/native-selfhost-handoff.ps1` (CI `native-selfhost-windows` in `.github/workflows/check.yml:93-102`). ROLLUP tip gen1=gen2 x3 `06cc9930e100bc3a113ff3dccfb5b509cd6e5cfbfa12a3c106fd97d7882bba7d`. |
| S6 clean-machine gen1 recipe | MISSING | PR #43 S6 is a zip of only `gen1.exe` + `data/compile-native.vire` + `data/src/*.vire` + guest, PATH without `dotnet`. No `tools/native-clean-machine.*` (`rg` empty). Job `native-elf-linux` is S1–S5 gen1=gen2, not that zip. CI still installs .NET to **produce** gen1. |
| S7 host compile perf | PARTIAL | PR #43 S7 (local 25363 steps / 420s on `7c7c8ea`) not remeasured on `53381573`. Live walls. `crypto.yml:20-28` `sha256_1mb_sec`. `tools/crypto-prove.sh` `crypto_host_sec`. `tools/json-prove.sh` `json_host_sec`. `PerfBreakMissCostTests.BreakMissPathReportsNanosecondsPerCall`. `COMPILE-PERF.md` folded into `docs/history.md` (`CHANGELOG.md:11-14`). Do not raise 5e6. |
| S8 docs split | PARTIAL | `README.md` is still Docker and .NET first (`README.md:1-44`). Native PE vs ELF vs interpreter is in `docs/REBUILD-MY-STACK.md` and `docs/native-tls.md`, not the README lead. |
| F4 path copy vs RX `.text` | PARTIAL | Source pin `CopilotFindingsTests.F4_PathWalkCopiesBeforeNul` (`tests/Vire.Tests/CopilotFindingsTests.cs:47-54`). Recipe `f4_double_read` in `tools/native-sec-windows.ps1`. CI `native-security-windows` (`native-security.yml:32-34`). `FINDINGS-LEDGER.md:18`. Intern may sit in RW `.data`. Property is copy-before-NUL, not intern RX. |
| F5 two-process replace | PARTIAL | Source pin `F5_WriteTruncatesTheValidatedHandle` (`CopilotFindingsTests.cs:57-66`). Recipe `f5_two_process_race`. `FINDINGS-LEDGER.md:19`. Walk-then-open is a separate gate (`f_walk`). |
| F6 crash PE log | PARTIAL | Source pin `F6_CrashFilterDoesNotCreateCrashRipFile` (`CopilotFindingsTests.cs:69-96`). Execute `F6_CrashLogAndRipMatchOnWindowsPe` on `native-windows` (`check.yml:85`). `FINDINGS-LEDGER.md:20`. Log skipped if prepare fails (junctioned `data\\`) or `CREATE_NEW` exists. |
| DNS | PARTIAL | `src/rt-dns.vire`, `docs/native-dns.md`. ELF `/etc/resolv.conf`. PE uses `data/vire-dns` or 127.0.0.1:53. No `GetAdaptersAddresses`. |
| Reverse proxy and WS | PARTIAL | `src/http-client.vire` loopback. WS hijack proven ELF (`docs/REBUILD-MY-STACK.md`). PE WS soak is #178. Tunnel cap 65536. |
| Public bind | MISSING native | Host `VIRE_BIND=public` plus 16+ char token. Native guests print 127.0.0.1. FCG Go `PORT` binds 0.0.0.0 (`tests/rebuild/FCGBDS-WORKER.md:20`). Do not open native 0.0.0.0 in this public repo. |
| Clock | MISSING | Native has no wall clock. Rate-limit `retryAfterMs` is fixture `1` (`docs/fcgbc-native.md`). Reviewer TTL blocked (`tests/rebuild/FCGBDS-WORKER.md:19`). |
| Prisma / Node API | MISSING as Vire | `fcgcpa-prod` `api/` is Node + Prisma PostgreSQL. In-tree `api/fcgcpa.vire` is a small health/chain guest, not Prisma. |
| Go sidecars | PARTIAL guests | Health and some JSON goldens under `tests/rebuild/`. Residuals in `docs/fcg-contracts-missing.md`. Sources live in private `api-go/`, `rpc-portal/`, `dev-portal/`, `fcgbds-*`, `landing-page/`, `couch-potato-app/` (`fcgcpa-prod` `AGENTS.md` Repo map). |

# Gen1 PE size headroom

Cap. 999424 bytes. Never raise it. Compiler `itemCap` stays 1000000 (`Vire.cs:408`). Guest list stays 100000.

Measured on this tree (`c1b72923` docs on `53381573` runtime). Host `.NET 10.0.404`. `VIRE_HEADLESS=1`. Two PE compiles, hex matched, `total_steps=415677`. Method. `bash tools/stage-compiler-src.sh` then `dotnet exec … compile-native.vire data/compile-native.vire data/gen1-pe.hex pe` and the same with `elf`. Artifacts stayed local. Not git-tracked.

| Sample | Bytes | Kind | Label |
| --- | ---: | --- | --- |
| This SHA host compile | 994816 | PE file | measured, 2 identical runs. Top of 983040–994816 band |
| Same PE | 999424 | PE SizeOfImage | measured, optional header +56 |
| This SHA host compile | 999424 | ELF file | measured. Freeze headroom **0**. itemCap headroom **576** |
| Guest hello PE | 41984 | PE file | measured. Not gen1 |
| ROLLUP #164 | 966656 | ELF file | documented |
| PR #178 CouchStation | 992768 PE, 987136 ELF | other SHA | documented |

Limiter. ELF is 4096-aligned. `.text` raw size 868352 (212 pages). One extra `.text` byte rounds the ELF file up 4096 to 1003520, past itemCap. Two new Vire statements in compiler source fail closed on Linux selfhost (`src/rt-net.vire:147`, `ROLLUP.md:365`). PE file is 4608 under the freeze (9 × 512 FileAlignment). One extra `.text` byte would set SizeOfImage to 1003520 and the PE file to 995328. The PE **file** still has slack. The ELF selfhost proof does not.

Packed blobs are `read` at guest-compile time. They do not copy into gen1 `.text`. Growing a blob grows the **guest** image.

| File | Packed bytes |
| --- | ---: |
| `src/rt-net-blob.txt` | 11865 |
| `src/rt-net-json-blob.txt` | 10518 |
| `src/rt-net-r4-blob.txt` | 19267 |
| `src/rt-tls-pe-blob.txt` | 11422 |
| `src/rt-tls-elf-blob.txt` | 2396 |

| Gate | Gen1 bytes | Guest bytes | Label |
| --- | --- | --- | --- |
| Packed listen drain | blocked on ELF | about 33 overlay | inferred. Unpacked emit overflows |
| Packed POST body park | 0 if in-place blob | about 24 | inferred |
| Guest `getenv` | 0 if packed or helper. KiB if new emit* | about 40–80 | inferred. `iat_ev` already exists |
| Structured log / SIGINT | 0 if guest or host only | n/a | guess. Hits ELF wall if unpacked |
| `tls-unique` cbind | 0 if TLS blob overlay | packed TLS | inferred |
| `GetAdaptersAddresses` | tens of bytes IAT | 1–3 KiB | inferred. ELF cannot take a `.text` page |
| Prisma-class PG | tens of KiB. keep out | n/a | guess |
| S6/S7/S8, F4–F6 recipes | 0 | 0 | measured |

**Packing compiler emit is the critical path.** GC mark-compact is a correctness bug when HMAC parks are wrong. It is not why two statements overflow `emitHex`. Unpacked `emitHeaderGates` is about 535 Vire statements. That graph must stay packed. Overlay drain after C0 shrinks gen1 ELF under about 980000. Do not raise 999424.

# Lane map

Rules. Each lane is one PR. Writable files do not overlap. Base is `cursor/vire-4h-rollup` unless noted. Acceptance tests are behavioral (fail-before/pass-after). Linux ELF is not Windows PE proof.

Serialize groups.

1. **Pack** (lane C0). Shrink gen1 **ELF file** under about 980000. Must land or explicitly yield before C1–C3, N1, T1, P1. PE file slack is not enough. Linux selfhost is the wall.
2. **`src/rt-net.vire` + packed net blobs.** Wait for #178 or take a later SHA. Lanes N1–N3 serialize with each other.
3. **`src/pe.vire` IAT.** One writer (D1 or C0, not both).
4. **`compile-native.vire` emit.** C0 then S7, never together.
5. **`src/rt-pg.vire`.** P1 then P2.
6. Docs-only and contract-only lanes run in parallel.

Do not start FCG product guests until C0 is PROVEN or a named SHA shows `gen1_exe_bytes` ≤ 980000.

## Critical path first

### C0 Compact gen1 under 980000

- Title. `perf(native): shrink gen1 image list under 980k`
- Writes. `compile-native.vire` (dead emit only), packed blobs you own after measuring, `docs/native-limits.md` numbers.
- Must not touch. `src/rt-net.vire` (leave to #178), `src/pe.vire` IAT names, tests that pin exact SHA of gen1.
- Base. `cursor/vire-4h-rollup`
- Tests. `bash tools/native-elf-selfhost.sh` prints ELF `gen1_exe_bytes` under 980000 and gen1=gen2 x3. Fail-before is ELF file 999424 / `list is too large` on two extra statements. Windows. **yes** `pwsh tools/native-selfhost-handoff.ps1` prints PE **file** length. That number can stay near 994816. The wall is ELF file and PE SizeOfImage.
- Rank. 1

### C1 PE tls_listen execute

- Title. `test(tls): prove PE tls_listen on loopback`
- Writes. `tools/tls-schannel-windows.ps1` (clear the TODO once CouchStation passes), `tests/Vire.Tests/TlsServerTests.cs` only if a new behavioral case is required.
- Must not touch. packed TLS blobs unless C0 yielded space. `src/rt-tls-pe.vire` only if execute proves a real SChannel bug.
- Tests. Fail-before process exit 1 (`tools/tls-schannel-windows.ps1:1`). Pass-after HTTPS GET `/health` 200 on 127.0.0.1 with sandboxed PFX. Windows. **yes**. Linux ELF does not close this lane.
- Rank. 2 (after or with C0 if no blob growth)

### C2 PE tls_wrap Postgres/Redis

- Title. `test(tls): prove PE tls_wrap PONG and pg`
- Writes. `tools/pg-redis-tls-windows.ps1`, `tools/pg-tls-prove-windows.ps1` comments only as needed.
- Must not touch. `src/rt-pg.vire`, `src/rt-redis.vire` unless execute shows a code bug after C0.
- Tests. Fail-before missing PONG. Pass-after PONG + SCRAM over TLS. Windows. **yes**.
- Rank. 3

### C3 Packed listen drain (heartbeat RST)

- Title. `fix(rt-net): drain unread POST without growing gen1`
- Writes. packed `src/rt-net-r4-blob.txt` / `src/rt-net-r4-fixes.txt` and `data/src/` copies **after C0**.
- Must not touch. `src/rt-net.vire` unpacked until #178 merges.
- Tests. Heartbeat 400 returns headers without RST 20/20. Fail-before `ROLLUP.md:365`. Windows. **yes**.
- Rank. 4. Serial with #178.

## Runtime gaps (parallel after C0 file freeze)

### N1 Guest getenv

- Writes. new `src/rt-env.vire` plus one `use` from `compile-native.vire` **only if C0 owner agrees** (serialize). Prefer a tiny guest helper file used by workers, not compiler growth.
- Safer writes. `guest-worker.vire` already has `envGet` over argv. Product FCG guests keep argv until C0.
- Must not touch. `src/pe.vire`.
- Tests. `FCG_API_TOKEN` already proven via IAT. New test. process env `VIRE_TEST_ENV=ok` readable from a guest without argv. Fail-before empty. Windows. **yes** (GetEnvironmentVariableA). Rank. 8.

### N2 Listen extra headers (charset, Cache-Control variants)

- Writes. new contract JSON under `tests/rebuild/contracts/` plus guest files under `tests/rebuild/guests/` that only set JSON `cache-control`.
- Must not touch. `src/rt-net.vire` (native listen already maps allowlisted extra headers). If native cannot emit charset, mark BLOCKED rather than growing the blob.
- Tests. existing `tools/rebuild-header-diff.sh`. Windows. no (ELF/host first). Rank. 12.

### N3 Native clock stub

- Writes. `src/rt-clock.vire` returning fixture epoch or `GetTickCount` ms **after C0**.
- Must not touch. `src/pe.vire` if `GetTickCount` already imported (`src/pe.vire:197`).
- Tests. `retryAfterMs` still may be 1. Fail-before missing builtin. Pass-after monotonic ms increases across two calls. Windows. **yes**. Rank. 15.

### P1 tls-unique cbind residual

- Writes. `src/rt-pg.vire` only the cbind branch.
- Must not touch. TLS blobs.
- Tests. `tools/pg-scram-plus-prove.sh` fail-before PLUS TODO grep at pin SHA (`tools/pg-scram-plus-prove.sh:34`). Pass-after live PLUS with unique. Windows. optional after C2. Rank. 9.

### P2 Postgres statement helper

- Writes. `src/rt-pg-sql.vire` (simple query + RowDescription parse only).
- Must not touch. `src/rt-pg.vire` until P1 merges (serialize).
- Tests. loopback `SELECT 1` text. Not Prisma. Windows. after C2. Rank. 14.

### D1 PE DNS adapters

- Writes. `src/rt-dns.vire` comments + `tools/native-dns-windows.ps1`.
- Must not touch. `src/pe.vire` unless C0 owner adds `GetAdaptersAddresses` in the same PR (serialize). Prefer keep `data/vire-dns`.
- Tests. `tools/native-dns-windows.ps1`. Windows. **yes**. Rank. 16. Often skip. loopback fixture is enough for FCG local.

## S6 S7 S8 F4 F5 F6 (docs and security)

### S6 Clean-machine zip

- Writes. `tools/native-clean-machine.sh`, `tools/native-clean-machine.ps1`, `docs/native-clean-machine.md`.
- Must not touch. compiler sources.
- Tests. after gen1 exists, a subshell with `PATH` minus dotnet still runs hello. Fail-before missing script. Windows. **yes**. Rank. 5.

### S8 README split

- Writes. `README.md`, `GUIDE.md` lead paragraphs only.
- Must not touch. runtime.
- Tests. none. Reviewer reads that interpreter is .NET, native is PE/ELF. Windows. no. Rank. 6.

### S7 Host compile steps/s

- Writes. `docs/COMPILE-PERF.md` (live file, not `docs/history.md` archive) only if a new probe is required.
- Must not touch. `compile-native.vire` until C0 freezes.
- Tests. record steps/s vs CI. Fail if caps change. Windows. **yes** if local is Windows. Rank. 7.

### F4 OS RX

- Writes. `tools/native-sec-windows.ps1` only extra asserts, `FINDINGS-LEDGER.md` if present on this branch (it is not. skip ledger).
- Must not touch. `src/rt-more.vire`.
- Tests. `f4_double_read` / `f4_vq_text` already named. CouchStation log of RX `.text`. Windows. **yes**. Rank. 10.

### F5 two-process race execute

- Writes. comments in `tools/native-sec-windows.ps1` only if the recipe already runs (it does). Else a new `tools/f5-two-process.ps1`.
- Must not touch. `src/rt-more.vire`.
- Tests. fail-before `HACKED` on `f5-slot.txt` at pin `7c7c8ea`. Pass-after deny. Windows. **yes**. Rank. 11.

### F6 crash PE execute log

- Writes. `tools/f6-crash-pe.ps1` if not covered by `f6_crash_pe` in `native-sec-windows.ps1`.
- Must not touch. `src/rt.vire`.
- Tests. `F6_CrashLogAndRipMatchOnWindowsPe` already in `check.yml`. Windows. **yes**. Rank. 13.

## FCG contract lanes (docs and fixtures only, parallel)

Private goldens stay out of git if they contain secrets. Copy **shape** only.

| ID | Title | Writes | Must not touch | Tests | Win PE | Rank |
| --- | --- | --- | --- | --- | --- | --- |
| G1 | rpc-portal missing JSON | `tests/rebuild/contracts/rpc-portal-go/` new files, `docs/fcg-contracts-missing.md` rows you close | guests that #156 owns | `tools/rebuild-portal-diff.sh` fail-before missing file, pass-after host=native | no | 17 |
| G2 | edge-go Host map loopback | `tests/rebuild/contracts/edge-go/` new JSON, `tests/rebuild/guests/edge-go.vire` | `src/http-client.vire` | `tools/rebuild-sop-proxy-diff.sh` | no | 18 |
| G3 | dev-portal dist/cookie bytes | `tests/rebuild/contracts/dev-portal-go/` | `src/portal-jwt.vire` | `tools/rebuild-portal-diff.sh` | no | 19 |
| G4 | dashboard headers/HTML | `tests/rebuild/contracts/fcgbds-dashboard-go/` | listen core | `tools/rebuild-fcgbds-worker-diff.sh` | no | 20 |
| G5 | worker PE listen | `tools/rebuild-fcgbds-worker-windows.ps1` | `src/rt-net.vire` (#178) | fail-before no PE. pass-after heartbeat JSON | **yes** | 21 |
| G6 | AES-GCM vault **fixture** | `tests/rebuild/contracts/rpc-portal-go/` ciphertext from **fixture** key | production secrets | host `aes_gcm_open` roundtrip | no | 22 |
| G7 | landing Shopify stay 503 | `docs/fcg-contracts-missing.md` only | product code | none. keep blocked | no | 23 |
| G8 | inventory refresh from private map | this file FCG map section if `fcgcpa-prod` tree moves | runtime | none | no | 24 |
| G9 | WSL2 selfhost how-to | already this file § How to run Linux selfhost | none | operator rerun | no | 25 |

G1–G4 may run together. They write different directories.

# FCG map (private repo, 2026-12-05)

Read via GitHub. `AGENTS.md`, tree listing, Go/Node entrypoints, draft PR #147 `docs/vire-contracts` on `cursor/vire-contracts-5037` `@73804ffc`. Not cloned. No secrets.

Go processes do **not** terminate TLS. Railway does. Native listen stays loopback. Ports 7099 and 8778 refused. rpc-portal and dev-portal also refuse 15435. `PAYMENTS_ENABLED` stays off.

PR #147 `INDEX.md` ranked as if Vire lacked SHA-256, cookies, JWT, HMAC, proxy, AES-GCM, Postgres, Redis, TLS, and WS. Those **primitives** are on this HEAD. Guest **ports** of FCG routes still lag. Rank remaining product behavior, not that old gap list.

| Service | Lang | Listen default | Stores | Auth | Vire today | Blocked |
| --- | --- | --- | --- | --- | --- | --- |
| `worker-go` | Go | none | none | env job flags | `guest-worker.vire` stdout skeleton | job bodies, PE header terminator |
| `fcgbds-go` | Go | `127.0.0.1:3040`; `PORT` set → `0.0.0.0` | Query nil | none | unauth JSON + heartbeat | TTL clock, public bind, PE |
| `fcgbc-go` | Go | `0.0.0.0:$PORT` default **3011** | in-memory chain | none | pending + read/503 guest | CORS/rate exact, keys |
| `cpa-go` | Go | `PORT`→`0.0.0.0`; else `CPA_ADDR`; else **127.0.0.1:8781** | optional loopback pgx | cookie `cpa_user`; maint SHA-256 | `GET /health` `ok\n` | HTML, session, pgx, maint |
| `landing-go` | Go | `PORT`→`0.0.0.0`; else `LANDING_ADDR`; else **127.0.0.1:8088** | none | SOP HMAC cookie | unauth fixtures, SOP, loopback proxy | Shopify, HTTPS upstream |
| `edge-go` | Go | `0.0.0.0:$PORT` default **8080** | none | maint bypass SHA-256 | `/healthz`, loopback Host-arg proxy | `*.railway.internal`, public bind, maint HTML |
| `rpc-portal-go` | Go | `PORT` default **:8080** | vault file; pool never opens | JWT `dev_session`; Origin CSRF | health, capabilities, RPC 503, GET JWT, dist sandbox | holdings fan-out, AES vault, admin password |
| `dev-portal-go` | Go | `PORT` default **:8080** | none | page cookie + JWT session | dist-missing, 307, JWT GET, `/fcg-api/` loopback | real dist, HTTPS API, Set-Cookie wire |
| `fcgbds-dashboard-go` | Go | default **127.0.0.1:3000** | Upstream nil | none | health + wall fallbacks + 307 `/obs` | Dist HTML, extra headers, WS/TLS/DB |
| `api-go` | Go | **`API_GO_ADDR` default `:8080`** (not `PORT`) | optional Postgres + Redis | JWT cookie/`Bearer`; API keys | `/healthz`; WS 101 loopback | remaining natives, Node proxy, wired DB |
| `api` Node | TS | `PORT` (contract often 4001) | Prisma Postgres, Redis | JWT, cookies, OAuth | `api/fcgcpa.vire` health/info/connect/chain | Express/Prisma/OAuth/Stripe |
| Next apps | TS | 3000 / 3001 / 3002 / 3010 | none in Go sidecars | per app | via Go sidecars | Next itself |
| `fcgbds-core` | TS | `PORT` default **3040** | Prisma | HMAC bridge | via `fcgbds-go` JSON | HMAC/S3/Postgres |
| `couchy` | mixed | router **11435** | local DB | `COUCHY_API_TOKEN` name | none | LLM router |
| `fcgbds-middleware` | Go lib | none | none | HMAC | none | library only |

Edge Host map (product, not Vire). www/apex → `landing-go.railway.internal:8080`. `dev.` → `dev.railway.internal:8080`. `admin.` → `fcgbc-copy.railway.internal:8080`. `defense.` → `fcgbds-dashboard.railway.internal:8080`. `rpc.` → `fcgbc.railway.internal:3001`. `api.` → `api.railway.internal:8080`. Do not prove this as a native guest.

Suggested next ports after current goldens. `cpa-go` unauth JSON already in private `cpa-go.md`. `api-go` `GET /api/health` (not Node `fcgcpa` health). rpc-portal holdings against a **loopback** node fixture. Fixture AES vault from private `vault.go` tests. Stop. Do not invent Shopify, Stripe, OAuth, or `*.railway.internal`.

Hard rules from `AGENTS.md` still apply. Never payments, never production migrate, never ports 7099 or 8778.

# Loose ends (TODO / FIXME / XXX / HACK)

Word-boundary catalog (rerun from repo root):

```
rg -n --pcre2 '\b(TODO|FIXME|XXX|HACK)\b' src tools tests
```

Count. **12** hits in **11** files. Zero in `src/`. Zero `FIXME`. `HACKED`, `XXXXXX` mktemp, and `\uXXXX` are substring hits, not markers.

| file:line | text | class | why |
| --- | --- | --- | --- |
| `tools/tls-schannel-windows.ps1:1` | TODO(VIRE-FINISH-NOW) PE tls_listen exited 1 | **fix-now** | C1 gate |
| `tools/pg-redis-tls-windows.ps1:1` | TODO(VIRE-FINISH-NOW) PE tls_wrap ping missing PONG | **fix-now** | C2 gate |
| `tests/rebuild/FCGBDS-WORKER.md:15` | TODO remaining worker/dashboard gaps | **fix-now** | FINISH-LIST still marks the worker lane in-flight. G5. do not stub |
| `tests/rebuild/contracts/rpc-portal-go/BLOCKED.md:3` | TODO remaining rpc-portal | **issue** | G1 |
| `tests/rebuild/contracts/edge-go/BLOCKED.md:3` | TODO remaining edge-go | **issue** | G2 |
| `tests/rebuild/contracts/dev-portal-go/BLOCKED.md:3` | TODO remaining dev-portal | **issue** | G3 |
| `tests/rebuild/contracts/fcgbds-dashboard-go/BLOCKED.md:3` | TODO remaining dashboard | **issue** | G4 |
| `tools/pg-scram-plus-prove.sh:34` | grep for guest SCRAM-SHA-256-PLUS TODO at **pin** SHA | **obsolete** on HEAD | FAIL_BEFORE pin. HEAD must **not** contain that TODO in `src/rt-pg.vire` (`PgTests.cs:17` asserts absence) |
| `tests/Vire.Tests/PgTests.cs:17` | Assert.DoesNotContain TODO(VIRE-FINISH-NOW) | **obsolete** as work | guard that PLUS landed |
| `tests/Vire.Tests/WindowsHostCompileTests.cs:44` | same assert on compile text | **obsolete** as work | guard |
| `tests/Vire.Tests/NativeFormsTests.cs:17` | same on ps1 | **obsolete** as work | guard |
| `tools/pg-scram-plus-prove.sh:35` | FAIL_BEFORE expected PLUS TODO at pin | **obsolete** | error text for the same closed pin |

# How to run the Linux selfhost CI job locally (WSL2 Ubuntu)

There are two Linux selfhost jobs. **VC bytecode** is `check.yml` job `selfhost` (`.github/workflows/check.yml:49-65`). **Native ELF gen1=gen2** is `native-elf.yml` job `native-elf-linux` (`.github/workflows/native-elf.yml:8-29`). FCG native care is the second. Run both if you want CI parity.

Expected runtime drivers.

- .NET 10 SDK (workflow `dotnet-version: 10.0.x`)
- `python3` (hex→bin in `native-elf-selfhost.sh`)
- Ubuntu `libssl.so.3` / `libcrypto.so.3` for **TLS guests only** (`docs/native-tls.md`). Hello and selfhost ELFs are static syscalls and do not load OpenSSL. `tools/native-elf-tls.sh` is not in any workflow.
- Postgres and Redis Linux prove scripts install their own packages. They are not in `selfhost` or `native-elf-linux`.
- Unicorn is **not** required for ELF execute. Job `selfhost` scripts `native-sec-emu-check.sh` and `native-gc-kind-check.sh` pip-install it themselves. Job `test` also pip-installs unicorn (`check.yml:35`) and apt-installs `gcc clang mingw-w64 default-jdk-headless` (`check.yml:34`). Do not mix those into the selfhost commands.

## Native ELF job (`native-elf-linux`)

Use Ubuntu 24.04 WSL2 to match `ubuntu-latest`. SDK 10.0.x (`global.json` pins `10.0.403` with `rollForward: latestFeature`). Checkout `fetch-depth: 0` so FAIL_BEFORE pins in `native-elf-hello.sh` and friends can `git show`. Jobs `selfhost` and `native-elf-linux` install **no** apt packages.

```text
sudo apt-get update
sudo apt-get install -y python3 git
# .NET 10 SDK. Example:
#   curl -fsSL https://dot.net/v1/dotnet-install.sh | bash /dev/stdin --channel 10.0
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$HOME/.dotnet:$PATH"
export VIRE_HEADLESS=1
unset VIRE_BUDGET
unset FCG_API_TOKEN

git checkout cursor/vire-4h-rollup
git fetch --unshallow 2>/dev/null || git fetch --all --tags

dotnet --version
# native-elf.yml has no pre-build step. native-elf-selfhost.sh builds itself.
# A prior build is fine.

bash tools/native-elf-hello.sh
bash tools/native-elf-files.sh
bash tools/native-elf-nofollow.sh
bash tools/native-elf-tcp.sh
bash tools/rebuild-health-diff.sh
bash tools/native-elf-selfhost.sh
```

Expect `hello from stage`, health contract PASS_AFTER, then `gen1_exe_bytes …`, `gen1_elf_ok`, three matching SHA-256 lines, `native elf selfhost ok`. Timeout in CI is 90 minutes (`native-elf.yml:10`).

## VC job (`selfhost` in check.yml)

```text
# No extra apt. Unicorn is installed inside native-sec-emu-check.sh / native-gc-kind-check.sh.
dotnet build vire.csproj -c Release
bash tools/selfhost-check.sh
bash tools/native-arena-check.sh
bash tools/native-sec-emu-check.sh
bash tools/l1-residuals-check.sh
bash tools/gen2-emitfix-if-check.sh
bash tools/native-gc-kind-check.sh
```

`selfhost-check.sh` is `compiler.vire` → `.vc` stages, not gen1 PE/ELF. It sets a throwaway `VIRE_SEAL_KEY`. Do not print that key.

## Optional FCG-related Linux scripts (not in those two jobs)

```text
bash tools/json-prove.sh
bash tools/crypto-prove.sh
bash tools/aes-gcm-linux.sh
bash tools/pg-prove-linux.sh
bash tools/pg-scram-plus-prove.sh
```

Postgres scripts need a local server. They are not the selfhost job.

# Principles used

Laziness. One new file, no runtime edits. Guard the context window. Bulk TODO scan via `rg`, not paste of trees. Separate before serializing. Lane writable files are disjoint. Sequence verifiable units. C0 before blob growth. Prove it works. Status cites file:line or CI job names. Explain the number. 999424 is the emit list wall, not mysterious PE padding. Test behavior. Lane tests are fail-before/pass-after on HTTP/TLS/selfhost, not source pins alone. Never block. Private repo was readable. Proceeded without waiting on failed Opus workers. Build the lever. `rg` catalog is the rerunnable TODO list.
