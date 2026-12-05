# FCG readiness gaps (Vire, 2026-12-05)

Goal. Decide what Vire still lacks before Canna can **start** building the Forever Couch Gang (FCG) stack **in Vire**, then map that work into independent pull request lanes.

This file is a reference. It is not a claim that FCG already runs on native Vire. Caps stay arena 33554432, list 100000, steps 5000000, compiler itemCap 1e6, gen1 PE at most 999424 bytes. Do not raise them.

Base SHA for this inventory is `cursor/vire-4h-rollup` `53381573` (merge of PR #172). Prior plan is PR #43 `docs/finish-line-plan.md` (draft, base `native-compiler`). Native `listen` was missing on that HEAD. It is on this tree.

Private `https://github.com/CannaMuffinMan/fcgcpa-prod` **was readable** on this token (`AGENTS.md`, `api/package.json`). Do not copy secrets, child names, or production hostnames into this public repo.

## Verdict

Canna can start **in-tree Vire guests** that already have loopback contracts (`guest-health.vire`, `guest-chain.vire`, fixture sidecars). Canna cannot start a faithful native port of Node `api/` plus Go sidecars until the PARTIAL and MISSING gates below are proven on Windows PE, and until packed-runtime growth has headroom.

Interpreter-only ports (`dotnet exec` of `.vire`) are a different product split. PR #43 S8 still requires that split to stay named. Wrapping Node, Go, or `cl.exe` fails the goal.

## Sources

| Source | Used how |
|---|---|
| `fcgcpa-prod` `AGENTS.md` | Repo map: `api/`, `api-go/`, `fcgbds-core/`, `landing-page/`, `couch-potato-app/`, `rpc-portal/`, `dev-portal/` |
| `fcgcpa-prod` `api/package.json` | START vs later primitives (Express, `pg`/`prisma`, `ioredis`, `jsonwebtoken`, `bcrypt`, `ws`, Stripe, S3, Twilio) |
| `docs/REBUILD-MY-STACK.md` | Rank 1–12 native primitives already claimed on this tree |
| `docs/fcg-contracts-missing.md` | Private Go routes with no in-tree JSON |
| `docs/FINISH-LIST.md` | Closed vs in-flight finish markers |
| `docs/finish-line-plan.md` on PR #43 | S1–S8, F4/F5/F6, L5 inventory |
| `FINDINGS-LEDGER.md` | F4/F5/F6 OS evidence |
| CI `.github/workflows/*.yml` | Job names for proofs |
| Open PRs #178, #176, #158, #142, #135 | Do not duplicate files |

## What “ready to start FCG in Vire” means

A gate is PROVEN only when host interpreter, Linux ELF (when the feature exists), and Windows PE all pass a **behavioral** fail-before / pass-after against a recorded contract. Unicorn or a comment in source is not enough.

**START** is the first Vire services that can replace a slice of FCG without wrapping:

1. Loopback HTTP listen and route (GET/POST, 404/405, headers the contracts name).
2. JSON parse and emit (`application/json` without charset unless a golden requires it).
3. Env secrets (`FCG_API_TOKEN` and similar) with no secret in stdout.
4. File IO under `data/` / `site/` sandbox.
5. SHA-256, HMAC-SHA256, JWT HS256, bcrypt or PBKDF2 password verify.
6. Postgres client on loopback with SCRAM-SHA-256 (PLUS when TLS).
7. Redis RESP on loopback (plain prove plus `rediss://` when TLS).
8. TLS client wrap and TLS listen on loopback. Public TLS stays at Railway (rank 12).
9. Process lifetime (cancel listen, clean sockets). Logging to stdout without leaking secrets.
10. S1–S5 still green. S6 clean-machine recipe. S8 names .NET vs PE. S7 host compile does not raise the 5e6 cap.
11. F4/F5/F6 OS recipes still green on `native-security-windows`.

**Later** (not START). Stripe and `PAYMENTS_ENABLED`. S3. Twilio. WebAuthn. Next.js SSR. `0.0.0.0` bind. Live Railway hosts. AES-GCM vault bytes in this public tree. Browser/WebView2. Full Prisma schema. Go Host-map to `*.railway.internal`.

---

## 1. Gate table

Status keys. PROVEN = host + native ELF (if any) + a named Windows job or CouchStation log. PARTIAL = implemented with a named hole. MISSING = no guest/native path, or no recipe.

| Gate | Status | Evidence (file:line or CI job) | Hole |
|---|---|---|---|
| S1 host emits gen1 | PROVEN | `tools/native-selfhost-handoff.ps1`; job `native-selfhost-windows` on check.yml | — |
| S2 gen1 hello | PROVEN | same handoff `guest-hello` | — |
| S3 gen1 rebuilds compiler | PROVEN | same; `NATIVE-COMPILER.md:3` | — |
| S4 gen1 SHA = gen2 SHA | PROVEN | handoff prints `gen1_sha256`; `NATIVE-COMPILER.md:7` | Reprint after packed PE changes |
| S5 caps unchanged | PROVEN | `docs/native-limits.md:9`; `Assert-VireCaps` in prove scripts | Never raise |
| S6 clean-machine gen1 recipe | MISSING | PR #43 S6. No `tools/native-clean-machine.*` on this tree | PATH without `dotnet` after gen1 exists |
| S7 host compile perf | PARTIAL | PR #43 local 420s at 25363 steps vs CI ~170k in ~6 min | Diagnose. Do not raise 5e6 |
| S8 docs split interpreter vs PE | PARTIAL | `GUIDE.md:5` still `.NET` first. `NATIVE-COMPILER.md` names PE | README/GUIDE honesty |
| Native HTTP listen/route | PARTIAL | Loopback GET `/health` is in CI: `native-net.yml` `native-net-windows` (`guest-health.vire`), ELF `rebuild-health-diff.sh` on `native-elf.yml`. Packed `rt_listen` at `src/rt-net-unpacked.vire:71`. Host public bind needs `VIRE_BIND=public` and a 16-char token (`VireListen.cs:45-52`) | Packed listen drain / WS wall. Do not duplicate PR #178 (`src/rt-net.vire`, `src/rt-ws.vire`). Native guests do not bind `0.0.0.0` |
| TLS client wrap | PARTIAL | Host and ELF stub: `PgRedisTlsStubTests` in Ubuntu `dotnet test`. PE `tools/pg-redis-tls-windows.ps1:1` TODO | CouchStation PE wrap ping. `tools/native-elf-tls.sh` is not a workflow step |
| TLS listen | PARTIAL | Host `TlsServerTests.HealthOverHttpsMatchesContract`. PE execute tests skip unless Windows (`TlsSchannelTests` ~1926). `native-windows` filter does not include that test | PE `tls_listen` exit 1 at SHA `50f01259`. `docs/native-tls.md:22` still pending CouchStation |
| Postgres + SCRAM | PARTIAL | Protocol in `src/rt-pg.vire:1-13`. PLUS vectors `PgScramPlusTests`. `pg_max_iter` returns 8192 (`src/rt-pg.vire:93-94`) | Job `native-pg-windows` is named PostgreSQL 16. The script header is VireProof `pg-stub`, no PostgreSQL install. `tools/pg-prove-linux.sh` is not in a workflow. Live `tls-unique` stay fail-closed (`docs/FINISH-LIST.md:24`) |
| JSON | PROVEN | `src/rt-json.vire` `json_decode` cap 1000000 (`:605`); workflow `native-json` | `guest-chain.vire:4-5` still says native parse of about 16KB of string payload is not valid. 64 times 512KB exceeds the 32MB arena |
| SHA-256 | PROVEN | `src/rt-crypto.vire`; workflow `crypto.yml`; `crypto-prove.vire` | 1M **byte-list** skipped (list 100000) |
| HMAC / JWT HS256 / PBKDF2 | PROVEN (host+ELF contracts) | `docs/REBUILD-MY-STACK.md:25-28`; `src/portal-jwt.vire`; `session-prove.vire`; `pbkdf2-prove.vire` | PE portal twins still in-flight (`docs/FINISH-LIST.md:19`) |
| bcrypt | PARTIAL | `src/rt-kdf.vire:4` `bcrypt_verify` | No Node `bcrypt` 6.x golden in this repo |
| Env / secrets | PARTIAL | Native `GetEnvironmentVariableA` for `FCG_API_TOKEN` (`src/rt-net.vire:101`). Host builtins list has no `env` (`Vire.cs:377-387`). Worker uses argv `KEY=VALUE` (`tests/rebuild/FCGBDS-WORKER.md:22`) | First-class guest `env`. Secret log audit |
| File IO + sandbox | PROVEN | `read`/`write` builtins; F7 sentence in `FINDINGS-LEDGER.md`; `native-security` workflow | Residual host handle-vs-path (`FINDINGS-LEDGER.md:29`) |
| Process spawn | PARTIAL | Host `start`/`wait`/`result` are in-process threads (`Vire.cs:777-779`). `run` loads another `.vire` in the same process. Native `rt_halt` is `ExitProcess` | No OS process spawn. Guest job runner for worker-go |
| Signals / listen cancel | PARTIAL | PR #172 U44 stop listener on cancel. Packed fini drain blocked by 999424 (`ROLLUP.md:365`) | No `sigaction` / `SIGTERM` under `src/`. POST 400 RST vs drain. PR #178 owns WS/net packed files |
| Logging | PARTIAL | `say` is `rt_say` stdout (`src/rt.vire:676`). Crash filter writes under `data\` | No stderr builtin. Worker Go uses stderr (`FCGBDS-WORKER.md:22`) |
| Redis | PARTIAL | `native-redis-windows` runs `redis-prove-windows.ps1` and throws if `redis-server` is missing. TLS job is the stub (`redis-tls-prove-windows.ps1`) | No Linux workflow starts `redis-server`. `rediss` PE execute is CouchStation |
| DNS | PARTIAL | `docs/native-dns.md`; `src/rt-dns.vire`; PE uses `data/vire-dns` not `GetAdaptersAddresses` | Real adapter DNS is later |
| Cookies / Set-Cookie | PARTIAL | `docs/REBUILD-MY-STACK.md:27`; `src/portal-jwt.vire` | Exact Set-Cookie bytes stay in private Go (`docs/fcg-contracts-missing.md:45`) |
| HTTP proxy / upstream | PARTIAL | Edge/dev-portal guests; HTTPS public target blocked (`docs/fcg-contracts-missing.md:44`) | Host-map, TLS upstream |
| WebSocket | PARTIAL | Host `VireWs.cs`. Native `src/rt-ws.vire`. PR #178 in flight | Do not start a WS lane until #178 lands |
| F4 RX vs copy | PARTIAL | Implemented + Windows recipes (`FINDINGS-LEDGER.md:18`; `CopilotFindingsTests.cs:47`; `tools/native-sec-windows.ps1` `f4_double_read`). Job `native-security-windows` | Intern may sit in RW `.data` |
| F5 two-process replace | PARTIAL | `FINDINGS-LEDGER.md:19`; `native-sec-windows.ps1` `f5_two_process_race`; `CopilotFindingsTests.cs:57` | Walk-then-open is a separate gate |
| F6 crash PE log | PARTIAL | `check.yml:85` `F6_CrashLogAndRipMatchOnWindowsPe`; `CopilotFindingsTests.cs:69` | Log skipped if `data\` junctioned |
| In-tree FCG API/sites | PARTIAL | `api/fcgcpa.vire`; `sites/landing/site.vire`; `sites/cpa/app.vire`; health/chain guests | HTML string emit is not Next.js. Shop/PoR/OAuth clients unread as product code |
| Portal/edge/dashboard goldens | PARTIAL | `docs/fcg-contracts-missing.md`; Linux guests. `tools/rebuild-portal-windows.ps1` no longer `exit 1` at start but FINISH-LIST still marks PE twins in-flight | Missing private routes. No dedicated CI job name for portal PE |
| FCGBDS worker | PARTIAL | `guest-fcgbds.vire`; PR #153 heartbeat. `tests/rebuild/FCGBDS-WORKER.md:15` | TTL clock, 0.0.0.0, PE proof |

CI job titles can disagree with the peer. `native-pg-windows` says PostgreSQL 16. `tools/pg-prove-windows.ps1` says `pg-stub`. `docs/REBUILD-MY-STACK.md` around ranks 8 to 11 still says Postgres/Redis have no TLS and DNS is missing. The code has `tls_wrap`, `rediss://`, and `src/rt-dns.vire`. Status in this table follows the code and the script headers.

The 13 FCG **runtime** capabilities (listen through proxy) are all implemented enough to be PROVEN or PARTIAL. None of those 13 are MISSING. S6 is a packaging recipe, not a builtin.

---

## 2. Gen1 PE size headroom

Guarded cap. gen1 PE **≤ 999424**. Never raise it. No workflow compares the file size to 999424. The compiler fails when a list hits itemCap 1000000 or hex hits textCap 2000000.

Measured at SHA `53381573`. Job `native-selfhost-windows` `145586766648` on run `47492047999` printed `gen1_exe_bytes 994816`. A local `--compiler` `pe` build matched hex SHA `06167e8d7bab5c6dbf9ba73351515a9844c882e695cea497dc705845573efeba` (415677 steps, spread 0). Local ELF of the same compiler is 999424.

| Figure | Bytes | Source |
|---|---|---|
| Product file ceiling | 999424 | 244 × 4096 |
| Windows gen1 PE file | 994816 | CI + local match |
| PE file headroom | 4608 | 9 × 512 |
| PE `SizeOfImage` | 999424 | header, already at ceiling |
| `.text` raw | 868352 | 212 × 4096, remainder 0 |
| Linux gen1 ELF file | 999424 | local `--compiler` `elf`, headroom 0 |
| Packed 3-param listen blob | 11865 | `src/rt-net-blob.txt` hex/2. Not inside gen1 |
| Packed r4 listen blob | 19267 | `src/rt-net-r4-blob.txt` |
| Packed JSON blob | 10518 | `src/rt-net-json-blob.txt` |
| Packed TLS ELF blob | 2396 | `src/rt-tls-elf-blob.txt` |
| Packed TLS PE blob | 11422 | `src/rt-tls-pe-blob.txt` |

Packed guest blobs are read only when a guest needs that runtime (`src/rt-tls.vire:301`). Same-length blob patches add **0** to gen1. New statements in files `compile-native.vire` uses grow gen1 `.text`.

`.text` has no spare byte before the next 4096 page (`frame_base` pin). One new compiler code byte infers PE file 998912 (still under 999424) and `SizeOfImage` 1003520 (over the ceiling). A second `.text` page infers file 1003008 and fails both the ceiling and itemCap. ELF next file is 1003520. Hex would be 2007040, over textCap. `.data` has about 1024 virtual slack. Code does not use it.

**Compaction is the critical path** for any new compiler statement. Guest programs compiled **by** gen1 (`guest-health.vire`) are a separate PE.

Byte **estimates** for gen1 (file, not guest PE):

| Feature | Est. gen1 file delta | Fits today? |
|---|---|---|
| Same-length packed blob patch | 0 | yes |
| One new compiler statement | +4096 file, `SizeOfImage` 1003520 | **no**. File might still fit. Virtual size does not |
| Two extra statements (listen drain) | second `.text` page | **no** |
| Extra HTTP header table in compiler | ≥ one page | **no** without compaction |
| Guest-only route in `guest-*.vire` | 0 to gen1 | yes |
| New TLS opcode packed into gen1 | 2–12 KiB class | **no**. TLS blob is not in gen1 unless the compiler calls it |
| First-class `env` IAT reuse | 0 if reuse `iat_ev` in a guest helper | yes as guest helper |

---

## 3. Lane map

Rules. One lane, one writable file set. No two lanes write the same path. `data/src/*` mirrors `src/*`. The lane that owns `src/X` also owns `data/src/X`. Base for every START lane is `cursor/vire-4h-rollup` unless a serialize note says to wait for a PR.

Do not write files owned by in-flight PRs:

| PR | Base | Owns (do not touch) |
|---|---|---|
| #178 | `cursor/vire-4h-rollup` | `src/rt-net.vire`, `src/rt-ws.vire`, `src/rt-more.vire`, `data/src` copies of those, `IlCov.cs`, `VireTls.cs`, fuzz IL tools, `NativeWsRouteFailTests.cs`, `win-probe-w.ps1` |
| #176 | `cursor/vire-4h-rollup` | `tests/Vire.Tests/NativeChainAuthTests.cs` only. Product 401 is already on the rollup |
| #158 | `cursor/vire-cleanup-integration` | Proof-only rollup. Head is this branch tip. Do not merge #158 |
| #142 | draft, under the rollup stack | PE proof harness vs `native-compiler` |
| #135 | `native-compiler` (draft) | Windows harness vs `native-compiler` |
| #188 #189 #190 | `cursor/vire-4h-rollup` | **the same new file** `docs/fcg-readiness-gaps.md`. Three parallel agents. Land one. Close the other two. Do not open a fourth |

### Rank (critical path first)

1. Compaction (G1). Blocks packed listen/TLS growth.
2. Land or wait #178, then no competing `rt-net` writers.
3. PE TLS listen + wrap CouchStation (G2, G3). Serial on TLS PE blob.
4. S6 recipe (G4). Unblocks “Vire without .NET” for FCG guests.
5. Portal PE proof (G5). Unblocks Go sidecar ports that already have goldens.
6. Everything else in parallel.

### Lanes (writable files are exclusive)

Windows-proof **yes** means CouchStation or `windows-latest` must run the named script. **no** means Linux CI or docs-only is enough.

#### G1. Compact gen1 image list

- Title. `perf(native): compact gen1 image list under 999424`
- Writes. `compile-native.vire`, `data/compile-native.vire`, `tools/pack-*.py` that only this lane uses (new script `tools/compact-gen1-check.sh` allowed)
- Must not touch. `src/rt-net*.txt`, `src/rt-tls-pe*`, `src/rt-ws.vire`, `Vire.cs`
- Base. `cursor/vire-4h-rollup`
- Serialize. **Before** any packed-runtime lane. After G1 freeze, other lanes may patch blobs at same length
- Tests. FAIL_BEFORE at `53381573` PE file 994816, `SizeOfImage` 999424, ELF file 999424. PASS_AFTER PE and ELF files print `gen1_exe_bytes`, `SizeOfImage` stays ≤ 999424, one extra compiler statement still compiles, gen1 SHA = gen2 SHA, caps unchanged. Target slack enough for one 4096 `.text` page without `SizeOfImage` 1003520
- Windows-proof. yes (`native-selfhost-windows`)

#### G2. PE tls_listen CouchStation

- Title. `fix(tls): prove packed PE tls_listen on loopback`
- Writes. `src/rt-tls-pe.vire`, `src/rt-tls-pe-blob.txt`, `src/rt-tls-pe-fixes.txt`, `src/rt-tls-pe-pins.txt`, matching `data/src/rt-tls-pe*`, `tools/tls-schannel-windows.ps1` (closes TODO line 1)
- Must not touch. `src/rt-net*`, `src/rt-ws.vire`, `compile-native.vire` unless a one-line `needWs` already required (then serialize after G1)
- Base. rollup **after G1** if blob length grows. Same-length patch may use rollup now
- Serialize. with G3 (shared TLS PE blob)
- Tests. FAIL_BEFORE SHA `50f01259` `PE tls_listen exited 1`. PASS_AFTER `tools/tls-schannel-windows.ps1` host==PE `/health` over TLS
- Windows-proof. yes

#### G3. PE tls_wrap ping

- Title. `fix(tls): prove PE tls_wrap PONG`
- Writes. `tools/pg-redis-tls-windows.ps1` (closes TODO line 1), `tools/VireProof/*` **only if** G2 did not take them. If G2 needs Proof TLS stubs, merge G2+G3 into **one** PR (shared blob + one script set)
- Must not touch. `src/rt-pg.vire` (PLUS fail-closed stays)
- Prefer. **Fold G3 into G2** so the TLS PE blob has one writer
- Tests. FAIL_BEFORE `PE tls_wrap ping missing PONG`. PASS_AFTER PONG on loopback stub
- Windows-proof. yes

#### G4. S6 clean-machine recipe

- Title. `docs(native): S6 gen1 zip without dotnet on PATH`
- Writes. `tools/native-clean-machine.sh`, `tools/native-clean-machine.ps1`, `docs/native-clean-machine.md`
- Must not touch. `src/**`, `compile-native.vire`, `GUIDE.md` (G6 owns GUIDE)
- Tests. After gen1 exists, subshell `command -v dotnet` fails and `gen1` still compiles `data/guest-hello.vire`
- Windows-proof. yes (PATH strip)

#### G5. Portal PE twins

- Title. `test(windows): rpc/dev/dashboard guests match Linux goldens`
- Writes. `tools/rebuild-portal-windows.ps1` (already non-stub), `.github/workflows/native-net.yml` **or** a new `native-portal.yml` only
- Must not touch. `tests/rebuild/contracts/**` (G8–G11 own missing JSON)
- Tests. FAIL_BEFORE stub SHA `6693e0e5` exit 1. PASS_AFTER three guests vs existing in-tree JSON
- Windows-proof. yes

#### G6. S8 product split docs

- Title. `docs: name interpreter vs native PE in GUIDE`
- Writes. `GUIDE.md`, `README.md` if it exists at repo root
- Must not touch. `NATIVE-COMPILER.md` except a one-line pointer if needed. Prefer GUIDE/README only
- Tests. `rg` that GUIDE names `gen1.exe` and says `dotnet` is bootstrap
- Windows-proof. no

#### G7. S7 host compile steps/s

- Title. `perf(host): diagnose compile-native steps per second`
- Writes. `COMPILE-PERF.md` or `docs/s7-host-compile.md`, probe guests under `tests/native/s7-*.vire`
- Must not touch. `compile-native.vire` until G1 lands and Canna accepts an emit change
- Tests. External timer vs CI steps/s. No cap raise
- Windows-proof. yes (GrokBuild vs `windows-latest`)
- Serialize. emit edits wait for G1

#### G8. rpc-portal missing fixtures

- Title. `test(contracts): rpc-portal-go fixture-only JSON`
- Writes. `tests/rebuild/contracts/rpc-portal-go/*.json` (new files only), `tests/rebuild/contracts/rpc-portal-go/BLOCKED.md`
- Must not touch. `docs/fcg-contracts-missing.md` (G12)
- Tests. Host==native on new JSON. No secrets. Auth success stays out
- Windows-proof. no (Linux first)

#### G9. edge-go missing fixtures

- Title. `test(contracts): edge-go maintenance and proxy JSON`
- Writes. `tests/rebuild/contracts/edge-go/*.json` (new files), `tests/rebuild/contracts/edge-go/BLOCKED.md`
- Must not touch. G8 files
- Tests. Same pattern. No `PAYMENTS_ENABLED` on
- Windows-proof. no

#### G10. dev-portal missing fixtures

- Title. `test(contracts): dev-portal-go session JSON`
- Writes. `tests/rebuild/contracts/dev-portal-go/*.json` (new), `BLOCKED.md`
- Must not touch. G8/G9
- Tests. Unauth 503 already in tree. Do not commit Set-Cookie secrets
- Windows-proof. no

#### G11. dashboard missing fixtures

- Title. `test(contracts): fcgbds-dashboard-go Dist/header JSON`
- Writes. `tests/rebuild/contracts/fcgbds-dashboard-go/*.json` (new), `BLOCKED.md`
- Must not touch. G8–G10
- Tests. No live upstream
- Windows-proof. no

#### G12. Contracts index

- Title. `docs: refresh fcg-contracts-missing after G8–G11`
- Writes. `docs/fcg-contracts-missing.md` only
- Must not touch. JSON files
- Serialize. **after** G8–G11 (or skip until those land)
- Windows-proof. no

#### G13. FCGBDS remaining gaps (docs+tests only)

- Title. `test(fcgbds): heartbeat TTL contract without a guest clock`
- Writes. `tests/rebuild/FCGBDS-WORKER.md`, `tests/rebuild/contracts/` **new** heartbeat files, `tests/Vire.Tests/RebuildFcgbdsTtlTests.cs` (new file)
- Must not touch. `guest-fcgbds.vire` if another lane ports routes. If guest changes are required, this lane owns `guest-fcgbds.vire` and `guest-worker.vire` and **no one else** does
- Tests. Do not bind `0.0.0.0`. Do not add `now`
- Windows-proof. no until G5-style PE script exists (`rebuild-fcgbds-*-windows.ps1` already). If this lane runs those scripts, it owns them exclusively vs G5

#### G14. bcrypt vs Node setting golden

- Title. `test(kdf): bcrypt_verify matches a committed hash string`
- Writes. `tests/Vire.Tests/BcryptKdfTests.cs` (new), `tests/native/bcrypt-prove.vire` (new)
- Must not touch. `src/rt-kdf.vire` unless a bug is proven (then this is the only kdf writer)
- Tests. FAIL_BEFORE wrong password. PASS_AFTER known `$2b$` fixture (no live user hashes)
- Windows-proof. no

#### G15. Guest env helper (no new IAT)

- Title. `feat(guest): env lookup helper using existing iat_ev`
- Writes. `src/rt-env.vire` (new), `data/src/rt-env.vire`, `tests/Vire.Tests/GuestEnvTests.cs` (new)
- Must not touch. `Vire.cs` unless host builtin is required. If host builtin is required, this lane owns `Vire.cs` **and** `Compiled.cs` and serializes against every other host C# lane (there should be none)
- Tests. `FCG_API_TOKEN` present vs missing. stdout must not contain the token
- Windows-proof. yes if native IAT path is claimed

#### G16. F4 intern RW residual

- Title. `test(sec): F4 intern section stays non-executable`
- Writes. `tests/Vire.Tests/F4InternSectionTests.cs` (new) only if not already in `CopilotFindingsTests.cs`. Prefer **docs-only skip**. If code, `FINDINGS-LEDGER.md` plus that new test
- Must not touch. `src/rt-more.vire`, `src/pe.vire`, `tools/native-sec-windows.ps1` (already proven recipes)
- Tests. Property already in ledger. This lane is **issue** unless a new failing PE is found
- Windows-proof. only if a new PE probe is added (then own a new `.ps1`)

#### G17. JSON large body / arena honesty

- Title. `docs(json): native parse size vs 32MB arena`
- Writes. `docs/native-json-limits.md` (new)
- Must not touch. packed JSON blob
- Tests. Cite `docs/REBUILD-MY-STACK.md:71`. No cap raise
- Windows-proof. no

#### G18. FINISH-LIST close-out

- Title. `docs: sync FINISH-LIST with 4h rollup`
- Writes. `docs/FINISH-LIST.md` only
- Must not touch. source
- Serialize. last docs pass
- Windows-proof. no

#### G19. Reviewer / no writes

- Title. n/a. Read-only blast radius on G1–G5
- Writes. none
- Windows-proof. n/a

Lanes **not** launched (later, or blocked on private bytes): Stripe, S3, Twilio, WebAuthn, public bind, `GetAdaptersAddresses`, Next dist HTML, AES-GCM vault fixtures, shop/PoR/Chromium.

### Parallelism

G4, G6, G8, G9, G10, G11, G14, G17 can run at once (disjoint files). G2+G3 are one writer. G1 then blob patches. G12 after G8–G11. G15 avoid `Vire.cs` if G1/G2 are in flight. Ceiling is under 25. Do not start 25 if file sets collide.

---

## 4. Loose ends (TODO / FIXME / XXX / HACK)

Sweep of `src/`, `tools/`, `tests/` on `53381573`. Excludes corpus binaries, `HACKED`/`hacked` **payloads** in sandbox tests, `XXXXXX` mktemp, `\uXXXX` JSON comments, and `todo = []` in `tools/patch-rt-net-r4-dns.py:218`.

| file:line | Text | Class |
|---|---|---|
| `tools/tls-schannel-windows.ps1:1` | `TODO(VIRE-FINISH-NOW)` PE tls_listen exited 1 | **fix-now** (G2) |
| `tools/pg-redis-tls-windows.ps1:1` | `TODO(VIRE-FINISH-NOW)` PE tls_wrap ping missing PONG | **fix-now** (G2/G3) |
| `tests/rebuild/FCGBDS-WORKER.md:15` | remaining worker gaps | **issue** (G13) |
| `tests/rebuild/contracts/rpc-portal-go/BLOCKED.md:3` | remaining rpc-portal routes | **issue** (G8) |
| `tests/rebuild/contracts/edge-go/BLOCKED.md:3` | Host-map / payments | **issue** (G9) |
| `tests/rebuild/contracts/dev-portal-go/BLOCKED.md:3` | cookie/JWT/proxy/static | **issue** (G10) |
| `tests/rebuild/contracts/fcgbds-dashboard-go/BLOCKED.md:3` | Dist/headers/WS | **issue** (G11) |
| `tools/pg-scram-plus-prove.sh:34` | expects historical PLUS TODO in **pin** source | **obsolete** on HEAD (`src/rt-pg.vire` has PLUS). Keep as FAIL_BEFORE pin |
| `tests/Vire.Tests/PgTests.cs:17` | asserts no TODO in lib | **obsolete** as a product hole. Keep as regression |
| `tests/Vire.Tests/WindowsHostCompileTests.cs:44` | asserts csproj has no TODO | **obsolete** hole. Keep |
| `tests/Vire.Tests/NativeFormsTests.cs:17` | asserts ps1 has no TODO | **obsolete** hole. Keep |
| `docs/FINISH-LIST.md` | table of markers | **issue** (G18). Not under src/tools/tests but owns the same markers |

No `FIXME` or `XXX` hits in `src/`, `tools/`, `tests/` after the exclusions.

`docs/FINISH-LIST.md` rows still **in-flight** vs this SHA:

- PE portal twins (`tools/rebuild-portal-windows.ps1`)
- PE tls_listen / tls_wrap TODOs above
- FCGBDS worker residual
- SCRAM PLUS residual (`tls-unique` when cbind already set)

---

## 5. FCG stack vs Vire primitives (from private repo)

START in Vire (needed before a first real service PR in this public tree):

| FCG need | Node/Go today | Vire now |
|---|---|---|
| HTTP server | Express 5 | `listen` host+native loopback |
| JSON | Express | `json`/`parse` + packed rt-json |
| Postgres | `pg` + Prisma | `rt-pg` SCRAM loopback |
| Redis | `ioredis` | redis prove + TLS stub |
| JWT | `jsonwebtoken` | HS256 `portal-jwt.vire` |
| Passwords | `bcrypt` | `rt-kdf.vire` unproven vs Node |
| Cookies | `cookie-parser` | cookie helpers, exact bytes private |
| Env | `dotenv` | IAT + argv, no guest `env` |
| WS | `ws` | native WS, wait #178 |
| TLS | platform / Railway | loopback only |

Later, never in this public START set: `stripe`, AWS S3, Twilio, `@simplewebauthn/server`, ethers/SIWE, multer uploads, Next apps as compilers.

`api-go/` is documented as a non-deployed sidecar of Node. Writes stay in Node until a Vire guest matches recorded JSON.

---

## 6. What stays unproven

- Whether one inserted compiler statement actually yields PE file 998912. That page step is inferred from alignment, not recompiled.
- CouchStation PE execute of TLS listen/wrap after later TLS merges (#168–#172).
- Private contract markdown `fcgcpa-prod` `docs/vire-contracts/*.md` (not fetched file-by-file on this pass). In-tree `docs/fcg-contracts-missing.md` lists those paths.
- Full ARM `dotnet test` (F2 filter only).
- S7 root cause (environment vs interpreter).

Operator go is still required to launch G1–G5. This document does not start them.
