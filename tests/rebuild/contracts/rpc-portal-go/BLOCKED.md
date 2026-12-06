# rpc-portal-go blocked (no stubs)

Remaining routes stay out of host listen until a later guest lane.

- GET `/api/holdings` with a live node (outbound HTTP, wallet rows, `updatedAt`)
- GET `/api/rpc` with `FCGBC_BASE_URL` set (outbound JSON-RPC)
- POST `/api/dev/auth` success (admin password, Set-Cookie bytes)
- `/api/dev/*` AES-GCM vault, Origin CSRF, Postgres pool
- Private Next dist bytes (sandbox HTML is `dist-sandbox.json` parse_only)
- `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` values (names are allowlisted in `listen-reply-extra.txt`; this tree has no public value, so they are not sent)
- POST `/api/health` Go ServeMux empty 405 body (Vire JSON is `method-not-allowed.json`)

parse_only JSON (runner parse, not HTTP): `api-holdings-unconfigured.json`, `api-holdings-empty.json`, `api-holdings-rate-limited.json`, `dist-sandbox.json`.

See `docs/fcg-contracts-missing.md`.
