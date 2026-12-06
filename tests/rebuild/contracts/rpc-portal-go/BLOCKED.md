# rpc-portal-go blocked (no stubs)

TODO(VIRE-FINISH-NOW): prove remaining rpc-portal-go outbound/auth/static routes listed below on host and native without raising caps.

- GET `/api/holdings` (outbound HTTP, 429 rate limit)
- GET `/api/rpc` with a node (outbound)
- `/api/dev/*` JWT cookie, Origin CSRF, AES-GCM vault, Postgres pool
- static files when `RPC_PORTAL_DIST` is a directory
- `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` values (names are allowlisted in `listen-reply-extra.txt`; this tree has no public value, so they are not sent)
- Go mux 405 empty body (Vire JSON `"status":405` is `method-not-allowed.json`)
- GET `/api/rpc` with a configured node (outbound)

See `docs/fcg-contracts-missing.md`.
