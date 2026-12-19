# Vire 205 — Bytecode (`VC2`), Packaging & Distributing Vire Programs

This lesson compiles a program to sealed `VC2` bytecode and runs it with `vire run`.

A `VC2` file is not an ELF and not a PE. The interpreter loads it in `Compiled.cs`.

## Seal key

A seal key is required. Use either:

- `VIRE_SEAL_KEY`: base64 of exactly 32 bytes
- `--seal-key-file`: a path to 32 raw bytes or that same base64, outside the program folder

```text
dotnet exec bin/Release/net10.0/vire.dll keygen --out /tmp/vire-train.seal
```

That prints `seal key fingerprint` plus 8 hex characters of SHA-256 of the key. The key file mode is owner-only.

Throwaway key for a local compile:

```text
export VIRE_SEAL_KEY="$(python3 -c 'import os,base64; print(base64.b64encode(os.urandom(32)).decode())')"
```

Without a key, `vire run` exits 2:

```text
vire: a seal key is required (set VIRE_SEAL_KEY or --seal-key-file)
```

## Compile

`compiler.vire` reads the source with `read`. `read` only opens `data/` or `site/` under the compiler's program folder. From the repository root, copy the guest into `data/` first.

```text
mkdir -p data
cp samples/hello.vire data/hello-train.vire
dotnet exec bin/Release/net10.0/vire.dll --compiler compiler.vire data/hello-train.vire data/hello-train.vc
```

`--compiler` raises host compiler limits, sets compiler progress, and prints `compiled` on success. Compiling `samples/hello.vire` directly fails with `files stay in data or site`.

`compiler.vire` writes `seal with (json with out)` where `out` holds `funcs`. The file magic is `VIRE-VC2`. An old XOR seal is refused with `this .vc uses the old seal; recompile it`.

## Run

```text
dotnet exec bin/Release/net10.0/vire.dll run data/hello-train.vc
```

Stdout is `hello from vire`. Because the `.vc` sits directly in `data/`, the sandbox folder hops up to the repository root. `data/` still means the repository `data/`.

Pass extra arguments after the `.vc` path. The compiled program reads them with `args`.

## Inspect a payload

With the same key loaded:

```text
dotnet exec bin/Release/net10.0/vire.dll payload-sha256 data/hello-train.vc
dotnet exec bin/Release/net10.0/vire.dll payload-write data/hello-train.vc data/hello-train.bin
```

`payload-sha256` prints the SHA-256 of the unsealed payload. `payload-write` writes that payload. `tools/selfhost-check.sh` uses both, then `cmp`, because a random nonce makes sealed files differ even when the payload matches.

## Self-host bytecode

```text
bash tools/selfhost-check.sh
```

Stage 1: the interpreter compiles `compiler.vire`. Stage 2: `stage1.vc` compiles `compiler.vire`. Stage 3 repeats that. The three payload hashes must match.

The script copies `compiler.vire` to `data/compiler.vire` so `read` can open it.

## Distribute

To give someone a `.vc`:

1. Give them the `.vc`.
2. Give them a way to run `vire run`.
3. Give them the seal key through a channel that is not the program folder.
4. Tell them the program folder rules still apply.

A person who has the interpreter and the seal key can still read the program. The seal stops casual reading and casual patches.

Do not commit `.vc` outputs. `tools/check-tracked-binaries.sh` fails if git tracks them. Fixture `.vc` files under `tests/fixtures/` are the allowed exception.

## Hands-on

Compile and run `samples/hello.vire` with the commands above. Then compile `samples/count.vire` the same way: copy it to `data/count-train.vire`, write `data/count-train.vc`, and `run` it. Stdout is `1` through `5`.

## Exercise

1. Copy `samples/greet.vire` to `data/greet-train.vire`.
2. Compile it to `data/greet-train.vc`.
3. Run the `.vc` and confirm the same three lines as the source run.
4. Unset `VIRE_SEAL_KEY` and confirm `run` exits 2.

## Check

- Source and bytecode both print `hello vire`, `42`, and `it ran`.
- Missing key exits 2.

## Next

[Vire 301 — Native Compilation — Linux x86-64 ELF & Windows x64 PE](vire-301.md)
