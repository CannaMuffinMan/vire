# rpc-portal-go blocked (no stubs)

TODO(VIRE-FINISH-NOW): remaining routes stay out of host listen until a later guest lane.

- GET `/api/holdings` with a live node (outbound HTTP, wallet rows, `updatedAt`)
- GET `/api/rpc` with `FCGBC_BASE_URL` set (outbound JSON-RPC)
- POST `/api/dev/auth` success (admin password, Set-Cookie bytes)
- `/api/dev/*` AES-GCM vault, Origin CSRF, Postgres pool
- Private Next dist bytes (sandbox HTML is `dist-sandbox.json` parse_only)
- `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` (native listen headers are fixed)
- capabilities `Cache-Control: private, max-age=5` (native is `no-store`)
- POST `/api/health` Go ServeMux empty 405 body (Vire JSON is `method-not-allowed.json`)

parse_only JSON (runner parse, not HTTP): `api-holdings-unconfigured.json`, `api-holdings-empty.json`, `api-holdings-rate-limited.json`, `dist-sandbox.json`.

See `docs/fcg-contracts-missing.md`.
