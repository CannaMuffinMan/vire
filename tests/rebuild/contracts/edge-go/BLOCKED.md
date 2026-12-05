# edge-go blocked (no stubs)

TODO(VIRE-FINISH-NOW): remaining Host-map/maintenance/payments behaviors stay off this public tree.

- reverse-proxy `Host` map to `*.railway.internal`
- `Location` rewrite, `X-Forwarded-Host` / `X-Forwarded-Proto`
- SHA-256 `X-FCG-Maintenance-Bypass`, CIDR `MAINTENANCE_ALLOW_IPS`
- `PAYMENTS_ENABLED` startup refuse (process exit, no HTTP body). Fixture `payments-stay-off.json` is parse_only with `PAYMENTS_ENABLED=false`.
- maintenance HTML, `Retry-After`, `X-Robots-Tag`
- public `0.0.0.0` bind (Vire is loopback only)

See `docs/fcg-contracts-missing.md`. In-tree HTTP JSON includes `healthz.json`, `not-found.json`, `maintenance.json`, `echo-unmapped.json`.
