# Security fuzzing (round 4)

Fuzzing is evidence, not a guarantee. This run shows the named surfaces did not crash, hang past 4s, or violate pinned caps on the inputs and budget below. It does not prove absence of bugs.

Replay:

```bash
VIRE_FUZZ_SECONDS=30 VIRE_FUZZ_SEED=20261129 bash tools/fuzz/run.sh
```

Host: Linux 6.12, .NET SDK 10.0.404, seed `20261129`, wall clock for `dotnet test --filter FullyQualifiedName~Fuzz` **324 s** (one core; DNS/JSON/token hit the 8e6 iter cap before 30 s because those parsers are cheap on tiny buffers, not because the grammar is exhausted). Coverage was **not** collected (no sanitizer map, no `dotnet-coverage`). Frontend ~2k exec/s is lexer+parser bound. HTTP ~170k exec/s is `ParseComplete` on ≤96-byte buffers.

## In-process targets (30 s or until 8e6 iters)

| Target | Seed | Executions | Seconds | Findings |
|---|---:|---:|---:|---:|
| frontend (campaign) | 20261230 | 61808 | 30.001 | 0 |
| builtins | 20261231 | 174419 | 30.000 | 0 |
| gc | 20261232 | 19018 | 30.003 | 0 |
| path | 20261233 | 406208 | 30.000 | 0 |
| http | 20261234 | 5132967 | 30.000 | 0 |
| json | 20261235 | 8000000 | 15.682 | 0 |
| dns | 20261236 | 8000000 | 1.503 | 0 |
| token | 20261237 | 8000000 | 5.533 | 0 |
| frontend (r4) | 20261230 | 66530 | 30.000 | 0 |
| caps | 20261238 | 192297 | 30.000 | 0 |
| redis (`redis_decode_full`) | 20261239 | 526986 | 30.000 | 0 |
| pg (`pg_rows_parse`) | 20261240 | 127447 | 30.000 | 0 |
| tls (`VireTls.EndPoint` DER) | 20261241 | 5425173 | 30.000 | 0 |

## Native differential

`tools/fuzz/diff-host-native.sh`: 4 valid programs, host interpreter stdout == native ELF stdout, compile-native from this tree. ok=4 fail=0. Not a random grammar walk of the compiler (compile cost).

## Finding fixed this round

`GET ?q HTTP/1.1` made `HttpWire.ParseHeaders` return status 0 with an empty path (query stripped to nothing). Fail-before: `FuzzRound4Tests.QueryOnlyRequestLineDoesNotParseAsOkEmptyPath` (status 0). Fix: refuse empty path as 400. Pass-after: that fact plus `FuzzTests.ListenRequestParseSeededFuzzNeverCrashes` at 200000 iters.

## Honest limits

- Host JSON/HTTP/DNS/token are C# parsers. Redis/PG wire is the guest library driven on the host `Machine`, not a second C# decoder.
- TLS fuzz is DER/`EndPoint`, not a full handshake fuzzer (SslStream owns the record layer).
- Native packed `rt-net` HTTP is not byte-patched here. Query-only lines on a native listener are a residual.
- No ASAN/UBSAN. Hangs are a 4s wall check, not a timeout thread inside the runtime.
- Caps were not raised: arena 33554432, list 100000, steps 5000000, itemCap 1e6.

Seeds: `tools/fuzz/corpus/` and `tests/fuzz/corpus/`.
