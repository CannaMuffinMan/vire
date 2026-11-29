# Round-4 fuzz harness

One command, fixed budget, committed seeds:

```bash
VIRE_FUZZ_SECONDS=30 VIRE_FUZZ_SEED=20261129 bash tools/fuzz/run.sh
```

Default budget is 30 wall-clock seconds **per in-process target** (lexer/parser, HTTP, JSON, DNS, token compare, caps, Redis RESP, PG row, TLS DER), then a bounded host-vs-native ELF differential (`VIRE_FUZZ_NATIVE_ITERS`, default 4).

PR `dotnet test … ~Fuzz` keeps the short seeded path (`VIRE_FUZZ_SECONDS` unset → 400 iterations/target).

## Oracles

- no host crash / SEGV / unexpected exception
- no hang past 4000 ms per iteration
- caps fail closed (arena 33554432, list 100000, steps 5000000, itemCap 1e6)
- HTTP empty recv / chunked / oversize refuse
- DNS compression loops and truncation return fail-closed
- token/auth compare is not a prefix match
- host stdout equals native ELF stdout on the valid-program corpus

Fuzzing is evidence, not a guarantee. Numbers live in `docs/SECURITY-FUZZING.md` after a measured run.

## Seeds

`tools/fuzz/corpus/` plus `tests/fuzz/corpus/`. Do not raise caps to make a seed pass.
