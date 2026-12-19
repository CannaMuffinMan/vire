# Vire 302 — Security Model, TLS, Cryptography & Sandboxing Deep Dive

This lesson applies the sandbox, TLS rules, and crypto builtins. Read [SECURITY.md](../../SECURITY.md) with this lesson.

## Path gate

Every guest path goes through `VirePaths.CheckName`. SECURITY.md calls that gate `SafeName`.

Refused:

- a rooted path
- `..`
- an NTFS alternate data stream (`:`)
- a Windows device name
- a trailing dot or space
- a reparse point or symlink on the Linux `openat` walk

Then `read` and `write` must sit under `data/` or `site/`.

```text
dotnet exec bin/Release/net10.0/vire.dll samples/guard.vire
dotnet exec bin/Release/net10.0/vire.dll samples/limits.vire
```

`guard` prints `files stay inside the program folder` twice. `limits` prints `files stay in data or site`, then `while ran too long`.

`tests/Vire.Tests/PathSsrfTests.cs` is the host path suite.

## `listen` and `fetch`

`listen` binds `127.0.0.1` by default. Public bind needs `VIRE_BIND=public` and `VIRE_API_TOKEN` of at least 16 characters.

Host `fetch` and `post`:

- scheme `http` or `https` is parsed
- a URL that is not `https` then fails with `fetch allows https only`
- private, loopback, and link-local addresses are refused
- at most 3 redirects, each hop checked again
- body at most 1,000,000 bytes, wait 8 seconds

```vire
define main
  try
    fetch with "http://example.com"
  miss problem
    say problem
  end
end
```

That prints `fetch allows https only`.

## TLS

Guest API, from [docs/native-tls.md](../native-tls.md):

```text
tls_connect with host, port, name, ca
tls_wrap with handle, name, ca, checkHost
tls_send with handle, text
tls_recv with handle, size
tls_close with handle
tls_listen with port, cert, key
```

Certificate checks stay on. There is no skip-verify flag. TLS 1.2 is the minimum.

`tls_connect` is loopback `127.0.0.1` only, same as `connect`.

A non-empty CA path uses the `data/` / `site/` gate. Host and Linux ELF treat an empty CA as the system store. A Windows PE empty CA fails closed.

Linux ELF TLS guests dynamically link OpenSSL 3. Hello and TCP-only ELFs stay static.

Prove PE TLS on Windows with `tools/tls-schannel-windows.ps1`. A Linux agent cannot execute that PE.

## DNS

Guest `resolve` does not call `getaddrinfo`. Linux reads `/etc/resolv.conf`. Windows calls `GetNetworkParams`. [docs/native-dns.md](../native-dns.md) is the query rule list. Host `fetch` uses `Dns.GetHostAddresses` instead.

## Cryptography

Host builtins:

| Call | Result |
| --- | --- |
| `hash with text` | SHA-256 hex of the text |
| `digest with list` | SHA-256 bytes as a list of whole numbers 0..255 |
| `hex with list` | hex text of those bytes |
| `hmac with key, text` | HMAC-SHA256 |
| `os_random with n` | `n` bytes, `n` from 1 to 256, host only |

```vire
define main
  say hash with "abc"
  say hex with (digest with [97, 98, 99])
end
```

Both lines are `ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad`.

`digest with "abc"` fails with `digest needs a list of whole numbers`.

`crypto-abc.vire` `use`s `src/rt-crypto.vire` and prints the same SHA-256 of `abc`. `tools/crypto-prove.sh` is the crypto workflow script.

`samples/sec-os-prove.vire` prints `OS RANDOM pass` when two 32-byte draws differ and stay in 0..255.

Guest SHA-512, Ed25519, replay guard, and CIDv1 live in the root `sec-*-prove.vire` programs that `use "src/…"`.

`src/rt-log.vire` writes one JSON log line. `log_redact` masks `_token`, `_secret`, `_password`, `_passwd`, and `_auth`. It does not mask `_key` or `_nonce`.

## Seal

`VC2` is AES-256-GCM. The key is never printed. Lesson 205 covers `keygen` and `run`.

## Hands-on

1. Run `samples/guard.vire` and `samples/limits.vire`.
2. Run the `hash` / `digest` program and match the known SHA-256 of `abc`.
3. Run `samples/sec-os-prove.vire`.
4. Run `crypto-abc.vire` from the repository root.

## Exercise

Write `sandbox-lab.vire` that:

1. Tries `read with "README.md"` inside `try` / `miss` and prints the error.
2. Writes `data/lab.txt` with `ok` and reads it back.
3. Prints `hash with "abc"`.

## Check

- The README read fails with `files stay in data or site`.
- The lab file prints `ok`.
- The hash matches the `abc` vector.

## Next

[Vire 303 — Compiler Architecture — Lexer, Parser, Type/Semantic Pass & IR](vire-303.md)
