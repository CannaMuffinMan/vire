# Native TLS (Linux ELF + host)

## Goal

Outbound TLS for HTTPS upstream calls and for Postgres `sslmode=require` on loopback. Host and Linux ELF `tls_listen` terminate TLS on the loopback HTTP listener. Windows PE `tls_listen` is still marked in flight in [FINISH-LIST.md](FINISH-LIST.md), even though job `native-windows` runs `tools/tls-schannel-windows.ps1`. Guest APIs: `tls_connect`, `tls_send`, `tls_recv`, `tls_close`, `tls_listen`. `connect` stays on `127.0.0.1` (`src/rt-net.vire`).

## Linux choice (OS TLS stack)

Linux has no SChannel. The kernel does not perform the handshake.

**Only TLS guests** are dynamically linked (`PT_INTERP` `/lib64/ld-linux-x86-64.so.2`, `DT_NEEDED` `libssl.so.3` and `libcrypto.so.3`). Hello, TCP-only, and selfhost ELFs stay **static** syscall images (no libc, no OpenSSL).

### Supply chain / version

| Point | Choice |
|---|---|
| Why OpenSSL 3 | The ELF TLS guest calls `libssl.so.3` and `libcrypto.so.3`. It does not ship its own handshake. |
| Why `.so.3` is not in the repository | The image has `DT_NEEDED` for those two libraries. It does not contain a copy of OpenSSL. |
| Minimum version | `OpenSSL_version_num() >= 0x30000000` (3.0.0). Below that, `tls_connect` fail-closes. Loading `libssl.so.3` already requires the OPENSSL_3.0 ELF version. |
| Not used for non-TLS | If a program never calls `tls_*`, the image has no INTERP and no DT_NEEDED. |

Windows native PE: `openTlsPeImage` SChannel via a fixed `secur32.dll` + `crypt32.dll` IAT (`AcquireCredentialsHandleA`, `InitializeSecurityContextA` / `AcceptSecurityContext`, `EncryptMessage` / `DecryptMessage`). Legacy `SCHANNEL_CRED` (v4) enables TLS 1.2 only on the server (`SP_PROT_TLS1_2_SERVER`). Client uses `SCH_CRED_MANUAL_CRED_VALIDATION` plus a post-handshake exclusive-root chain (`hExclusiveRoot` = the provided CA PEM store) and `CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_SSL)` with `pszTargetName` on every ISC. Empty `ca` fail-closes. `VIRE_TLS_TRACE=1` prints ASC rounds to stderr. Host `SslStream` still runs on both OS. `check.yml` job `native-windows` runs `tools/tls-schannel-windows.ps1`. Job `native-pg-redis-tls-windows` runs `tools/pg-redis-tls-windows.ps1`. Both jobs use `windows-latest`. A Linux agent does not execute the PE.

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
- `tls_wrap` runs the handshake on an existing TCP handle. Postgres calls it after SSLRequest `'S'`. On the host, `checkHost` 0 drops a name mismatch and keeps other certificate errors (`VireTls.cs`). ELF and PE type-check `checkHost` and then ignore it. The hostname stays checked (`src/rt-tls-elf.vire`, `src/rt-tls-pe.vire`). The flag is not a skip-verify switch.
- Host and Linux ELF empty `ca` (`""`) uses the system trust store (`SSL_CTX_set_default_verify_paths` on ELF). Windows PE empty `ca` fails closed (`src/rt-tls-pe.vire`). A non-empty `ca` must pass the same `data/` or `site/` sandbox as `read` (`rt_check_path` on ELF, `SafePath` on the host). Traversal and paths outside that gate fail closed.
- Validation is on. There is no skip-verify flag.
- Recv cap 1_000_000 bytes, same as TCP.

## Security review

| Rule | Status |
|---|---|
| Certificate validation on by default | Host: `SslClientAuthenticationOptions` with custom root or system roots. Native ELF: `SSL_CTX_set_verify(SSL_VERIFY_PEER)`, `SSL_set1_host`, `SSL_get_verify_result == 0`. Native PE: `SCH_CRED_MANUAL_CRED_VALIDATION` + exclusive-root `CertGetCertificateChain` / `CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_SSL)` + `pszTargetName` on every ISC. |
| No protocol downgrade | Host: `Tls12` or `Tls13`. ELF: minimum TLS 1.2 and maximum TLS 1.3 via `SSL_CTX_ctrl` (`src/rt-tls-elf.vire`). PE server credential is TLS 1.2 only. `SCHANNEL_CRED` v4 in `src/rt-tls-pe.vire` stores `SP_PROT_TLS1_2_SERVER`. |
| No insecure flags by default | No skip-verify, no `SSL_VERIFY_NONE`. |
| Path sandbox | CA, cert, and key files stay in `data/` or `site/`. Host and Linux ELF empty CA uses the system store. Windows PE empty `ca` fails closed. |
| TLS server | Host: `Tls12` or `Tls13`, `RequireEncryption`. ELF: `TLS_server_method`, minimum TLS 1.2, maximum TLS 1.3. The server option immediate is 335675392, which is `SSL_OP_NO_COMPRESSION`, `SSL_OP_NO_TLSv1`, and `SSL_OP_NO_TLSv1_1`. PE: SChannel inbound credential and a PFX. The PE server protocol bit is TLS 1.2 only, not the ELF maximum of TLS 1.3. Handshake failure, plaintext, and a truncated ClientHello fail closed. Tests bind `127.0.0.1` only. |
| Caps | Native arena 33554432. Guest list cap 100000. Host step cap 5000000. The native `while` counter compared in `src/rt-more-emit.vire` is 2000000. Native `connect` still refuses non-loopback. |
| Dynamic ELF only for TLS guests | TCP/hello/selfhost images stay static. |

## Postgres, Redis, and HTTPS

The guest clients are on this tree. Native TCP and `tls_connect` stay on `127.0.0.1`.

- Postgres. `src/rt-pg.vire`. Linux job `native-pg16-linux` runs `tools/pg-prove-pg16.sh` against PostgreSQL 16 on `127.0.0.1`. Windows jobs `native-pg-windows` and `native-pg-tls-windows` use the in-tree `VireProof` stub. They do not install PostgreSQL.
- HTTPS upstream. `tls_connect`, then `tls_send` of an HTTP/1.1 request, then `tls_recv`. Still loopback on native.
- Redis `rediss://`. `redis_open_tls` connects to `127.0.0.1` and then calls `tls_wrap` with `checkHost` 1 (`src/rt-redis.vire`). ELF and PE ignore that flag and still check the hostname. `redis_open_rediss` refuses a scheme other than `rediss` with `plaintext redis url`, and it refuses a host other than `127.0.0.1`. CI runs `tools/redis-tls-prove-windows.ps1`. `tools/redis-tls-prove-linux.sh` is not a workflow step. Live Windows RESP2 without TLS is `tools/redis-prove-windows.ps1`.

## Tests

- Host: `tests/Vire.Tests/TlsTests.cs` (handshake vs `openssl s_server`; DualMode refuses `../` and `/etc/...` CA paths).
- Host TLS server: `tests/Vire.Tests/TlsServerTests.cs` (`GET /health` vs `tests/rebuild/contracts/health.json`; plaintext, TLS 1.0, truncated handshake, bad cert path).
- Native ELF: `tools/native-elf-tls.sh` (`tls_connect` ping; `tls_listen` `/health`; negatives fail-closed).
- Windows host: `tools/tls-server-windows.ps1` (SslStream `/health`).
- Windows PE SChannel `tls_listen`: `check.yml` job `native-windows` runs `tools/tls-schannel-windows.ps1`. `docs/FINISH-LIST.md` still marks that PE `tls_listen` row in flight. A green reading of this file is not a substitute for that row.
- Windows PE Postgres and Redis TLS: `tools/pg-tls-prove-windows.ps1` and `tools/redis-tls-prove-windows.ps1` start `vire-proof` stubs on loopback. They do not install PostgreSQL 16 or Redis. Combined wrap ping is `tools/pg-redis-tls-windows.ps1` in job `native-pg-redis-tls-windows`. Those jobs run on `windows-latest`. They do not make a Linux agent execute the PE.

## Shared files

`compile-native.vire`, `src/elf.vire`, `Vire.cs`, `Compiled.cs`, `VireNet.cs`, `VireListen.cs`, `tools/stage-compiler-src.sh`, `src/rt-tls.vire`, `src/rt-tls-elf.vire`, `src/rt-tls-pe.vire`, `VireTls.cs`. `src/rt-net.vire` is the TCP and DNS guest. It is not a TLS handshake.
