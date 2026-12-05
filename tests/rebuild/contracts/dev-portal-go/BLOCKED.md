# dev-portal-go blocked (no stubs)

TODO(VIRE-FINISH-NOW): remaining cookie/JWT/proxy/static routes stay private or wait for a guest argv.

- cookie page gate HTML when `DEV_PORTAL_DIST` is a private Next export
- JWT session POST success Set-Cookie wire bytes
- `/fcg-api/` reverse-proxy onto a public HTTPS `FCG_API` target
- GET `/api/auth/session` 503 `not_configured` with auth cookie present (needs the cookie plus missing secret)
- static 405 Allow GET, HEAD after dist exists
- sandbox HTML when Dist is set (`dist-sandbox.json` is parse_only)

See `docs/fcg-contracts-missing.md`. In-tree HTTP JSON includes `dist-missing.json`, `session-unauth.json`, `session-post-unauth.json`.
