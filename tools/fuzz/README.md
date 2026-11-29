# Round-4 fuzz harness

Short (PR):

```bash
VIRE_FUZZ_SECONDS=30 VIRE_FUZZ_SEED=20261129 bash tools/fuzz/run.sh
```

Coverage-guided, 10 minutes per target on every core, then 500 host==native ELF programs:

```bash
VIRE_FUZZ_SECONDS=600 VIRE_FUZZ_SEED=20261129 bash tools/fuzz/campaign.sh
```

`tools/fuzz/Vire.Fuzz` is a SharpFuzz-capable driver (`VIRE_FUZZ_SHARP=1` for `Fuzzer.Run`). The campaign uses in-process edge maps plus all `nproc` workers so it runs without libFuzzer/AFL installed.

## Oracles

- no host crash / unexpected exception
- no hang past 4s per guest
- caps fail closed (arena 33554432, list 100000, steps 5000000, itemCap 1e6)
- HTTP empty recv / chunked / oversize / query-only `GET ?q` → 400 (host and native)
- DNS pointer loops and truncation fail closed
- TLS record/handshake headers fail closed (`TlsWire`)
- host stdout equals native ELF stdout on generated valid programs

Numbers: `docs/SECURITY-FUZZING.md` and `tools/fuzz/CAMPAIGN-R4B.md`.
