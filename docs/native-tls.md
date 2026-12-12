# Native TLS (Linux ELF + host)

## Goal

Outbound TLS for HTTPS upstream calls and (with the Postgres lane) `sslmode=require`. Inbound TLS for a loopback service is `tls_listen` on the existing HTTP listener, so a separate proxy is not required on the Windows proof PC. Guest APIs: `tls_connect`, `tls_send`, `tls_recv`, `tls_close`, `tls_listen`. Existing TCP `connect` / `listen` / `send` / `recv` / `close` are unchanged.

## Linux choice (OS TLS stack)

Linux has no SChannel. The kernel does not perform the handshake.

**Only TLS guests** are dynamically linked (`PT_INTERP` `/lib64/ld-linux-x86-64.so.2`, `DT_NEEDED` `libssl.so.3` and `libcrypto.so.3`). Hello, TCP-only, and selfhost ELFs stay **static** syscall images (no libc, no OpenSSL).

### Supply chain / version

| Point | Choice |
|---|---|
| Why OpenSSL 3, not a from-scratch TLS 1.3 | Handshake and PKI are not something this lane can fully test against known vectors in Vire. |
| Why `.so.3` not bundled | Distro OpenSSL gets CVE patches; we do not vendor a copy. Tradeoff: the guest trusts the host's `libssl.so.3` / `libcrypto.so.3` (same as any dynamically linked Linux binary). |
| Minimum version | `OpenSSL_version_num() >= 0x30000000` (3.0.0). Below that, `tls_connect` fail-closes. Loading `libssl.so.3` already requires the OPENSSL_3.0 ELF version. |
| Not used for non-TLS | If a program never calls `tls_*`, the image has no INTERP and no DT_NEEDED. |

Windows native PE: `openTlsPeImage` SChannel via a fixed `secur32.dll` + `crypt32.dll` IAT (`AcquireCredentialsHandleA`, `InitializeSecurityContextA` / `AcceptSecurityContext`, `EncryptMessage` / `DecryptMessage`). Legacy `SCHANNEL_CRED` (v4) enables TLS 1.2 only on the server (`SP_PROT_TLS1_2_SERVER`). Client uses `SCH_CRED_MANUAL_CRED_VALIDATION` plus a post-handshake exclusive-root chain (`hExclusiveRoot` = the provided CA PEM store) and `CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_SSL)` with `pszTargetName` on every ISC. Empty `ca` fail-closes. `VIRE_TLS_TRACE=1` prints ASC rounds to stderr. Host `SslStream` still runs on both OS. Windows PE execute proofs: `tools/tls-schannel-windows.ps1` and `tools/pg-redis-tls-windows.ps1` (PENDING unless Windows proof PC ran them).

## Guest API

```
tls_connect with host, port, name, ca
tls_wrap with handle, name, ca, checkHost
tls_send with handle, text
tls_recv with handle, size
tls_close with handle
tls_listen with port, cert, key   ~ host SslStream; Linux ELF PEM; Windows PE sandboxed PFX + password
```

- `tls_connect` is loopback `127.0.0.1` only (same gate as `connect`). `name` is SNI and the name checked on the certificate.
- `tls_wrap` runs the same handshake on an existing TCP handle (`checkHost` 1 = verify-full hostname, 0 = require: encrypt + chain, no hostname). Used after Postgres SSLRequest `'S'`.
- On the host and on Linux ELF, an empty `ca` uses the system trust store. The ELF call is `SSL_CTX_set_default_verify_paths`. A Windows PE empty `ca` fails closed. A non-empty `ca` must pass the same **data/ / site/** sandbox as `read` (`rt_check_path` on ELF, `SafePath` on the host). Traversal and paths outside that gate fail closed. OpenSSL never sees a path that skipped the gate.
- Validation is on. There is no skip-verify flag.
- Recv cap 1_000_000 bytes, same as TCP.

## Security review

| Rule | Status |
|---|---|
| Certificate validation on by default | Host: `SslClientAuthenticationOptions` with custom root or system roots. Native ELF: `SSL_CTX_set_verify(SSL_VERIFY_PEER)`, `SSL_set1_host`, `SSL_get_verify_result == 0`. Native PE: `SCH_CRED_MANUAL_CRED_VALIDATION` + exclusive-root `CertGetCertificateChain` / `CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_SSL)` + `pszTargetName` on every ISC. |
| No protocol downgrade | Host: `Tls12 \| Tls13`. Native: min TLS1.2 / max TLS1.3 via `SSL_CTX_ctrl`. |
| No insecure flags by default | No skip-verify, no `SSL_VERIFY_NONE`. |
| Path sandbox | A non-empty CA, cert, or key stays under `data/` or `site/`. An empty CA uses the system store on the host and on Linux ELF. A Windows PE empty CA fails closed. |
| TLS server | Host: `Tls12 \| Tls13`, `RequireEncryption`, Linux `CipherSuitesPolicy` AEAD suites. ELF: `TLS_server_method`, min TLS 1.2 / max TLS 1.3, `SSL_OP_NO_COMPRESSION \| SSL_OP_NO_TLSv1 \| SSL_OP_NO_TLSv1_1`. PE: SChannel inbound cred + PFX, same protocol bits. Handshake / plaintext / truncated ClientHello fail closed (no HTTP). Tests bind `127.0.0.1` only. |
| Caps | Arena 32MB, list 100000, steps 5M unchanged. Native `connect` still refuses non-loopback. |
| Dynamic ELF only for TLS guests | TCP/hello/selfhost images stay static. |

## Postgres and Redis

The clients are in this tree.

- PostgreSQL 16 on loopback is `tools/pg-prove-pg16.sh` (job `native-pg16-linux`). `pg_open_ssl` uses `sslmode=require` or `verify-full` after SSLRequest.
- HTTPS upstream on native is still `tls_connect`, `tls_send`, and `tls_recv`, and `tls_connect` is loopback-only.
- Redis `rediss://`: `src/rt-redis.vire` `redis_open_tls` / `redis_open_rediss` call `tls_connect` (verify-full) then RESP2 `AUTH`/`PING`/`SET`/`GET` over `tls_send`/`tls_recv`. Plaintext `redis://` is refused by `redis_open_rediss`. Linux proof is `tools/redis-tls-prove-linux.sh`.

## Tests

- Host: `tests/Vire.Tests/TlsTests.cs` (handshake vs `openssl s_server`; DualMode refuses `../` and `/etc/...` CA paths).
- Host TLS server: `tests/Vire.Tests/TlsServerTests.cs` (`GET /health` vs `tests/rebuild/contracts/health.json`; plaintext, TLS 1.0, truncated handshake, bad cert path).
- Native ELF: `tools/native-elf-tls.sh` (`tls_connect` ping; `tls_listen` `/health`; negatives fail-closed).
- Windows host: `tools/tls-server-windows.ps1` (SslStream `/health`).
- Windows PE SChannel: `tools/tls-schannel-windows.ps1`, workflow `check` job `native-windows` on `windows-latest`.
- Windows PE Postgres/Redis TLS: `tools/pg-tls-prove-windows.ps1` and `tools/redis-tls-prove-windows.ps1` start `vire-proof pg-tls-stub` / `redis-tls-stub` on loopback. They do not install PostgreSQL 16 or `redis-server`. Combined wrap ping: `tools/pg-redis-tls-windows.ps1`. Those scripts run in `check.yml` on `windows-latest`.

## Shared files

`compile-native.vire`, `src/elf.vire`, `Vire.cs`, `Compiled.cs`, `VireNet.cs`, `VireListen.cs`, `tools/stage-compiler-src.sh`. New: `src/rt-tls.vire`, `VireTls.cs`, this doc, tests, prove script. `src/rt-net.vire` was not modified.
