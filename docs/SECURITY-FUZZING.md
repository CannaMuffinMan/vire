# Security fuzzing (round 4d)

`IlInstrument` now inserts AFL `loc^prev` probes with `ILProcessor.InsertBefore` on the original instruction references (never rebuilt branch targets). After each insert, `ExceptionHandler` `TryStart`/`TryEnd`/`HandlerStart`/`HandlerEnd`/`FilterStart` are retargeted to the first probe opcode when that probe sits on a region bound. `SimplifyMacros`/`OptimizeMacros` wrap the rewrite. `--smoke` JIT-invokes instrumented `HttpWire`/`Lexer`/`Parser`/`VireDns`/`TlsWire`/`Json`/`VireTls` and fails on `InvalidProgramException` (680 blocks this tree). Seed corpora for DNS/HTTP/TLS/Redis/PG are the same fixtures as `DnsTests` / `FuzzRound4Tests` / `VireTlsFailClosedTests`. Instrumented dll lives under `data/ilcov-instrumented` so `GitTracksNoBinaries` does not see it.

900 s × 4 jobs, seed `20261129` (vs round-4c: HttpWire 39, DNS 13, TLS DER 6, Redis 110, PG 112, caps 60):

| Target | Execs | execs/s | IL edges before→after | Corpus in→out | Findings |
|---|---:|---:|---|---|---:|
| lexer | 47877775 | 53200 | 125→128 | 165→165 | 0 |
| HttpWire | 72114019 | 80127 | 47→53 | 40→40 | 0 |
| JSON | 45200430 | 50223 | 72→72 | 104→104 | 0 |
| DNS | 33059689 | 36733 | 13→13 | 27→27 | 0 |
| TLS DER | 47684200 | 52982 | 8→8 | 31→31 | 0 |
| handshake | 653728 | 726 | 18→18 | 33→33 | 0 |
| Redis | 33532401 | 37258 | 117→117 | 20→20 | 0 |
| PG | 25430 | 28 | 119→119 | 17→17 | 0 |
| caps | 4520465 | 5023 | 65→65 | 27→27 | 0 |

HttpWire **39→47** from EH-region probes on `ParseHeaders`, then **47→53** in the 900 s run. TLS DER **6→8** from `Rfc5929EndPoint`/`TlsWire` entry blocks. DNS stays **13** (SkipName/ParseResponse already had no EH; few distinct `Hit` edges). Redis/PG/caps grew corpus in (2–3 → 17–20) from fixtures; IL edges of the host `Machine` decoder stay flat (guest Vire, not C#).

PG cost: each exec is `new Machine` + `pg_tab` + `pg_rows_parse` on the host interpreter (`ApplyStepLimit(50000)`). Round-4c ~6.5k execs/s used 2 tiny seeds. This run’s 17 fixture/grown buffers make the interpreter walk larger row encodings, so **28 execs/s**. The hot path is Vire bytecode `at`/list ops inside `rt-pg.vire`, not C# IL.

## Native WS exit 1 — gen1 wall (not patched)

Finding: `GET /ws/echo` Upgrade (`tests/fuzz/findings/native-ws-exit.bin`) against `tests/rebuild/guests/listen-ws.vire` (`number with (args at 0)` with empty args). Host: HTTP 500 `route failed`, process stays up. Native 3-param ELF: `rt_fail` with empty trap stack → `ExitProcess` 1.

A same-length packed overlay is not enough: the 3-param blob’s `fn_route` site at offset **2752** is a 5-byte `e8`, and a trap frame needs **68** extra x86 bytes (lea rcx / `rt_trap_push` / `fn_route` / `rt_trap_pop` / jmp restore / catch → `txt_err500` + `rt_net_sendhttp` + leave/ret).

Tried and measured:

- Appending those 68 bytes to `src/rt-net-blob.txt` (11519 → **11587**) plus packed pins/fixes.
- Adding 6 names to `netNames` (`pr_route_wrap`, `pr_route_catch`, `pr_route_resume`, `rt_trap_push`, `rt_trap_pop`, `txt_err500`) so packed relocs can name runtime labels.

`netNames`-only (+6 strings, no blob change) makes host `compile-native.vire` → `data/gen1.hex` throw `list is too large` at `compile-native.vire:274` (`parseClimb`). HEAD gen1 ELF is already **999424** (the cap). Compiler-mode image list cap is **1000000** (`Vire.cs` `itemCap`). Extra names/statements in `emitLandingHttp` (15 Vire ops) hit the same error. Removing 4 `say` lines from `compile-native.vire` did not free enough. Unpacked `rt-net-unpacked.vire` is **not** on the compile-native use graph (3-param guests use `rt-net-blob.txt`).

No cap raise. No test removal. Native ELF still exits 1 on this payload until Lane A can free ≥ the packed 68 bytes **and** the `netNames` slots without growing the compiler image list past 1e6.

# Security fuzzing (round 4c)

Replay host IL campaign:

```bash
VIRE_FUZZ_SECONDS=900 VIRE_FUZZ_SEED=20261129 bash tools/fuzz/campaign2.sh
```

Native ELF sockets:

```bash
VIRE_FUZZ_NATIVE_SECONDS=600 VIRE_FUZZ_SEED=20261129 python3 tools/fuzz/native-net.py
```

`IlInstrument` (Mono.Cecil, AFL `loc ^ prev` map) probes Lexer/Parser/Json/HttpWire/VireDns/VireTls/TlsWire. Methods with exception handlers get a method-entry probe only (full-block rewrite made `InvalidProgramException`). Dictionaries in `tools/fuzz/dict/`.

Host 900 s × 4 cores, seed `20261129`. Crashes/hangs/OOM: **0**.

| Target | Execs | execs/s | IL edges before→after | Corpus in→out | Findings |
|---|---:|---:|---|---|---:|
| lexer | 48535892 | 53929 | 86→125 | 67→156 | 0 |
| HttpWire | 73957282 | 82175 | 39→39 | 15→15 | 0 |
| JSON | 49272563 | 54747 | 42→72 | 28→93 | 0 |
| DNS | 75121208 | 83468 | 13→13 | 11→11 | 0 |
| TLS DER | 49198731 | 54665 | 6→6 | 14→14 | 0 |
| handshake | 57974184 | 64416 | 15→17 | 12→16 | 0 |
| Redis | 37213509 | 41348 | 110→110 | 3→3 | 0 |
| PG | 5831649 | 6480 | 112→112 | 2→2 | 0 |
| caps | 5037549 | 5597 | 60→60 | 16→16 | 0 |

Grown files on disk: lexer 102, json 90, dns 10, handshake 10, http 9, caps 2 (`tools/fuzz/corpus/grown/`). Round-4b outcome-bucket edges were lexer 4 / JSON 3 / TLS 2.

Coverlet after `VireTlsFailClosedTests`: VireTls branch **46.6%** (was 5.4%), TlsWire **86.1%**. `AllowRenegotiation = false` on `WrapServer`.

Native 600 s: HTTP 794 execs 0 die; JSON 841 0 die; WS 844 with **14× exit 1** (not SEGV) on `/ws/echo` Upgrade when route throws; host 500 and stays up. TLS ELF OpenSSL **3352** execs, 0 crashes. No gen1 blob patch.

# Security fuzzing (round 4b)

Fuzzing is evidence, not a guarantee. This file records one measured campaign on this tree.

Replay:

```bash
VIRE_FUZZ_SECONDS=600 VIRE_FUZZ_SEED=20261129 bash tools/fuzz/campaign.sh
```

Host: Linux 6.12, 4 cores, .NET 10.0.404, seed `20261129`.

## Coverage-guided in-process campaign

`tools/fuzz/Vire.Fuzz` (SharpFuzz package; `VIRE_FUZZ_SHARP=1` uses `Fuzzer.Run`). Campaign workers: **4**. Budget: **600 s wall per target** (40 CPU-minutes per target, **360 CPU-minutes** for nine targets). Edge counts are a 64 KiB map of **observable parser outcomes** (status, token counts, TLS type), not IL branch coverage.

| Target | Execs | Outcome edges | Findings | Seconds | Jobs |
|---|---:|---:|---:|---:|---:|
| lexer/parser | 94127921 | 4 | 0 | 600 | 4 |
| http (`HttpWire`) | 105138334 | 385 | 0 | 600 | 4 |
| json | 97386681 | 3 | 0 | 600 | 4 |
| dns | 106656996 | 7 | 0 | 600 | 4 |
| tls DER/`EndPoint` | 80855553 | 2 | 0 | 600 | 4 |
| tls handshake framing (`TlsWire`) | 106260715 | 3 | 0 | 600 | 4 |
| redis (`redis_decode_full`) | 37569327 | 2 | 0 | 600 | 4 |
| pg (`pg_rows_parse`) | 4220484 | 4 | 0 | 600 | 4 |
| caps/sandbox escape | 4240115 | 2 | 0 | 600 | 4 |

Coverlet (`dotnet test --collect:"XPlat Code Coverage"` on Fuzz/Dns/TlsWire tests, not the 10-minute run): assembly line **34.9%** / branch **30.2%**. Parser-facing classes: Lexer branch **96.5%**, Parser **91.3%**, Json **75.2%**, HttpWire **59.0%**, VireDns **75.7%**, TlsWire **88.9%**, VireTls (handshake/SslStream) **5.4%**.

## Host vs native ELF

Grammar generator `tools/fuzz/gen-valid.py` wrote **500** programs (`tools/fuzz/corpus/valid/p0000.vire`–`p0499.vire`). `diff-host-native.py`: **ok=500 fail=0**.

## Native `GET ?q`

Packed `rt-net` already 400s query-only lines because `rt_net_pathok` requires a leading `/`. No blob patch (gen1 stays **999424**). ELF proof: `NativeQueryOnlyListenTests.NativeListenRejectsQueryOnlyRequestLineWith400`. Host `HttpWire` 400 from the empty-path fix. PE: `tools/win-probe-w.ps1` item `native-pe-query-only-400`.

## Finding (host, earlier)

`GET ?q HTTP/1.1` → `HttpWire` status 0 empty path. Fail-before `QueryOnlyRequestLineDoesNotParseAsOkEmptyPath`. Fix: 400 if path empty after `?`. Pass-after that fact plus 200000-iter HTTP fuzz.

## Limits

- Outcome-edge maps under-count JSON/lexer (few distinct Cov sites). IL coverlet is from the short xUnit filter, not 94M execs.
- No ASAN. Redis/PG are guest libraries on the host `Machine`.
- `TlsWire` frames records; `SslStream` still does the crypto handshake (`VireTls` coverlet 5.4%).
- Caps fuzzer uses step 4000 / recursion / `../secret` / string doubling, not a 32MB native arena fill.

Caps unchanged: arena 33554432, list 100000, steps 5000000, itemCap 1e6.
