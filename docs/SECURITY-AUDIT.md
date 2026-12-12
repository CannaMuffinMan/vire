# Security audit

This pass looked at the host interpreter and the gen1 compiler with two future public programs in mind. One is a ledger of signed transactions. The other is a bot-defense service that issues challenges, checks proof of work, rate limits, and keeps signed heartbeats. Names from any private deployment stay out of this tree.

Caps were not raised. The gen1 image cap stays 999424 bytes. The arena stays 33554432. The list cap stays 100000. The step cap stays 5000000. The compiler item cap stays 1000000.

## What was checked

The path sandbox refuses rooted paths, `..`, device names, and writes of program extensions. `fetch` refuses non-public addresses. A foreign library load stays inside the program folder and refuses `data/` and `site/`. No new escape was proved.

Gen1 index checks reject a non-integer index, a negative index, and an index past the list. The arena and list caps bound a single allocation. No integer-overflow hole in the index path was proved. SHA-512 and Ed25519 keep 16-bit and 32-bit limbs inside the range where every sum is an exact double, so a wide multiply cannot silently round.

The HTTP parser caps the header block at 16384 bytes and the body at 1 MB. `Content-Length` is digits only, does not wrap, and is rejected when it is repeated. Chunked transfer encoding is rejected. No new parser hole was proved.

Postgres and Redis TLS are already verify-on with TLS 1.2 as the minimum, and plaintext is not a fallback. This pass did not re-test the handshake byte by byte.

## Findings

| Severity | Issue | Proof | Status |
| --- | --- | --- | --- |
| High | A DNS answer was accepted when the address owner was not the question name and was not the single CNAME target. The truncation bit was ignored. A label that contained a dot was compared as if the dot were a label separator. | `DnsTests.ParseResponseRejectsForeignOwnerAndTruncatedFlag` rejects an A record for `evil.test` in a reply to `good.test`, a reply with the TC bit set, and a question whose single label is the bytes `good.test`. | Fixed in the host parser. Label bytes must be letters, digits, hyphen, or underscore. The native parser mask now includes the TC bit (the immediate changed from 120 to 122, same instruction length). The native parser still does not compare owner names. |
| Medium | The SCRAM client nonce was a pure function of the user and the database name. Joining the two names with a slash also made `a/b` plus `c` the same string as `a` plus `b/c`. | `sec-pg-prove.vire` shows the nonce is no longer the old hash of the public names. | Fixed by mixing `clock_unix` and `ticks`, and by putting the length of each name in front of the name. This is not an operating-system CSPRNG. |
| Medium | `ct_eq` adds `xor8_bit`, and that helper branches on each bit. `bcrypt_ct_eq` branches on the first differing character. | `xor8_bit` in `src/rt-crypto.vire` uses `if xb != yb`. | Left in place. `rt-crypto.vire` is inside the gen1 image, and that image is already on the 999424 byte page. `sec_ct_eq` is the compare new code should call. |
| Medium | `log_redact` masks `_token`, `_secret`, `_password`, `_passwd`, and `_auth`. It does not mask `_key` or `_nonce`. | A guest called `log_redact` with argv `VIRE_SEAL_KEY=hunter2`, `HANDSHAKE_NONCE=abc123`, and `VIRE_API_TOKEN=shh`. The line came back as `seal=hunter2 nonce=abc123 token=***`. | `src/rt-log.vire` was not edited. `sec_redact` masks `_key` and `_nonce` as well as the older suffixes. |
| High | There was no operating-system CSPRNG. | No `os_random` builtin existed. | Host `os_random` fills 1 to 256 bytes from `RandomNumberGenerator`. Native `getrandom` and `BCryptGenRandom` are not emitted yet. The size gate has room. See the open decisions. |

## Primitives

| Primitive | State | Notes |
| --- | --- | --- |
| SHA-256 and HMAC-SHA256 | Present | Guest code and the `digest` and `hmac` builtins. |
| SHA-512 and HMAC-SHA512 | Built | `src/sec-sha512.vire`. FIPS 180-4 empty and `abc`. RFC 4231 case 1. Input cap 16384 bytes so an HMAC block still fits. |
| Ed25519 sign and verify | Built | `src/sec-ed25519.vire`. RFC 8032 vectors 1 and 2. Verification requires canonical points, `S < L`, and rejects a small-order public key. Messages cap at 4096 bytes. |
| AES-256-GCM, PBKDF2, bcrypt, JWT HS256 | Present | Unchanged. |
| OS CSPRNG | Partial | Host `os_random`. Native gen1 has no `getrandom` or `BCryptGenRandom`. |
| Constant-time compare | Partial | `sec_ct_eq` scans every byte and accumulates squared differences. Older `ct_eq` and `bcrypt_ct_eq` still branch. |
| Canonical bytes | Built | `canon_encode` and `canon_parse`. Numbers, text, lists, and maps. Keys are sorted. Duplicates, trailing bytes, deep values, non-ASCII text, and any element outside 0..255 are rejected. A negative length cannot walk the cursor backward. Cap 4096 bytes and depth 8. |
| Replay window | Built | `nonce_accept` keeps 64 nonces, drops entries outside the caller-supplied window, and rejects a repeat. The store is in memory. |
| Token bucket | Built | `bucket_take` is a pure function of the state, the time, and the cost. A clock that moves backward is refused. |
| Bounded parsers | Partial | The new codec and the host DNS parser are bounded. HTTP limits were already in place. Native DNS still does not check the owner name. |
| Zeroizing buffers | Partial | `zero_bytes` and `ed_wipe` write zeros through the list. A copy the runtime already made is not cleared. |
| Append-only audit log | Built | Each record is previous MAC, sequence, length, payload, and HMAC-SHA256. `audit_open` fails when the count or the tip does not match, so a truncated log does not verify as complete. |
| Multihash sha2-256 | Built | `mh_sha256` in `src/sec-cid.vire`. Code 0x12 and length 0x20 around the `digest` builtin. |
| CIDv1 | Built | `cid_encode`, `cid_verify`, `cid_open`, and `cid_value`. Text form is multibase base32. Binary CIDv0 links parse. Verification accepts sha2-256 only. `cid_open` and `cid_value` return the bytes or the value only after the hash matches. |
| Multibase base32 | Built | RFC 4648 lowercase, no padding. Uppercase, padding, non-zero leftover bits, and a non-canonical length are rejected. |
| DAG-CBOR | Built | Strict encoder and decoder. Map keys are sorted by the encoded bytes of the key. Indefinite lengths are rejected. Caps are 65536 bytes, depth 32, and 1024 values in one array or map. Non-shortest lengths, trailing bytes, tags other than 42, half and single floats, NaN, infinities, negative zero, and whole-valued floats are rejected. Integers outside ±(2^53-1) are rejected. A binary64 value decodes as `@f64` because gen1 has no float values. The host still encodes a non-integer number as binary64. |
| Content-addressed fetch | Built | `cid_fetch` and `cid_fetch_value` in `src/sec-cid-fetch.vire`. A mismatch wipes the buffer and returns no payload. `fetch` still returns text and does not check a CID. |

`@bytes`, `@link`, `@utf8`, and `@map` are the DAG-CBOR kinds the guest has no separate type for. A two-element list with one of those tags is that kind. UTF-8 that is not ASCII is `@utf8`, because `chr` only builds a byte. A map with a non-ASCII key is `@map`.

Host and Linux gen1 both run the SHA-512, guard, Ed25519, and content-addressing proofs. `os_random` and `cid_fetch` are host-only, so the ELF proofs do not call them.

## Decisions still open

`tools/gen1-size-cap.sh` measured the compiler ELF at 643072 bytes and the PE at 634368 bytes. Both are under 999424. A native OS CSPRNG and a native DNS owner compare were not added. Each one has to be emitted into every native binary. That change is still open. Raising 999424 is not required for it.

The SCRAM nonce is unique per call on one machine and is not a CSPRNG. Host code that needs unpredictable bytes should call `os_random`. Native Postgres cannot call `os_random` until the image has room for that builtin.

`log_redact` still misses `_key` and `_nonce`. That file is left for the log-redaction change already in flight. Callers that must hide those names should use `sec_redact`.
