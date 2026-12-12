# edge guest blocked behaviors

These stay off the public sample.

- reverse-proxy `Host` map to a non-loopback name
- `Location` rewrite, `X-Forwarded-Host` / `X-Forwarded-Proto`
- maintenance bypass header and allow-list
- `PAYMENTS_ENABLED` startup refuse (process exit, no HTTP body). Fixture `payments-stay-off.json` is parse_only with `PAYMENTS_ENABLED=false`.
- maintenance HTML, `Retry-After`, `X-Robots-Tag`
- public `0.0.0.0` bind (Vire is loopback only)

In-tree HTTP JSON includes `healthz.json`, `not-found.json`, `maintenance.json`, `echo-unmapped.json`.
