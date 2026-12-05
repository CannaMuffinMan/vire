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
