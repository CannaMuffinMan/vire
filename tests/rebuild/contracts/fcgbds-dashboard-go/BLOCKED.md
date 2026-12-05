# fcgbds-dashboard-go blocked (no stubs)

TODO(VIRE-FINISH-NOW): remaining dashboard-go routes/headers stay off host listen.

- static HTML from the private Next export (`dist-sandbox.json` is public sandbox HTML, parse_only)
- Go `Location: /obs-transparency` on `/obs` (guest body is JSON `status` 307)
- optional Upstream HTTP (main leaves nil; no live fetch)
- `X-FCGBDS-Fallback` / `X-FCGBDS-Wall` headers
- stream `Cache-Control: public, max-age=3` (native is `no-store`)
- Go `Content-Type: application/json; charset=utf-8`
- GET 405 mapping (another agent)
- upstream 429 on tilt (nil-Upstream 502 is `api-stream-wall-tilt.json`)
- WebSockets, TLS, Postgres, Redis, Railway, Stripe
