# Vire 202 — Building HTTP/Web Services in Vire

This lesson serves HTTP with `listen` and an optional `route` definition.

There is no `serve` builtin. A leftover `serve with …` is `there is no definition named serve`.

## Static files

`listen with port` binds a socket and serves GET and HEAD of `site/` next to the program. Port `0` asks the OS for a free port. Other ports must be from 1024 through 65535.

`samples/serve.vire`:

```vire
define route with method, path, body
  return "{\"ok\":false,\"status\":404,\"error\":\"not found\"}"
end

define main
  listen with 0
end
```

Run it from the repository root:

```text
dotnet exec bin/Release/net10.0/vire.dll samples/serve.vire
```

The interpreter prints `listening on 127.0.0.1:` plus the port. Press Ctrl+C to stop.

`listen` allows `.html`, `.css`, `.js`, `.svg`, `.json`, `.txt`, `.mp4`, `.webm`, and `.ogv` from `site/`. There is no directory listing. A symlink, a `..` path, or a `.vire` request returns 404.

## A JSON route

If the program defines `route with method, path, body`, `listen` calls it for paths that are not static files. Return JSON text. A map with `"status"` sets the HTTP status.

Scratch `health.vire`:

```vire
define route with method, path, body
  if method == "GET"
    if path == "/health"
      return "{\"ok\":true}"
    end
  end
  return "{\"ok\":false,\"status\":404,\"error\":\"not found\"}"
end

define main
  listen with 0
end
```

Start it, read the printed port, then:

```text
curl -sS http://127.0.0.1:PORT/health
curl -sS http://127.0.0.1:PORT/nope
```

`/health` returns `{"ok":true}`. `/nope` returns status 404 and `{"ok":false,"status":404,"error":"not found"}`.

`samples/guest-health.vire` is the native health guest. It listens on `18080` and answers `/health` and `/api/health`.

A 4-parameter route `route with method, path, body, head` can read request headers. Native listen uses that shape when the guest defines it.

## Bind address and tokens

`listen` binds `127.0.0.1` unless `VIRE_BIND` is `public` and `VIRE_API_TOKEN` is at least 16 characters. `PORT` overrides the port argument when it is set.

`GET`/`HEAD` `/health`, `/info`, and `/chain` do not need a token. Other paths need `X-Api-Token` when `VIRE_API_TOKEN` is set. `POST /block` needs `Authorization: Bearer` matching `VIRE_AUTH_TOKEN`, or `VIRE_API_TOKEN` if the block token is unset.

These rules are in [GUIDE.md](../../GUIDE.md) section 14 and [SECURITY.md](../../SECURITY.md). Caps stop a runaway request. They do not make a public listener safe by themselves.

Each request gets a fresh step budget and a 5 second deadline. At most 64 requests run at once. Extra connections get 503.

## TLS listen

`tls_listen with port, cert, key` terminates TLS on the HTTP listener. Cert and key paths stay under `data/` or `site/`. `guest-health-tls.vire` stays at the repository root so `data/tls-health-*.pem` resolves. Details: [docs/native-tls.md](../native-tls.md).

## Outbound HTTP on the interpreter

`fetch with "https://example.com"` is one GET. The scheme must be `https`. `http://` fails with `fetch allows https only`. Private addresses are refused. `post with url, body` is the POST twin. `optional/live.vire` fetches a public block hash and `https://example.com/`. It is not part of `tests.vire`.

Native guests do not use host `fetch` for loopback TLS. They use `tls_connect`, `tls_send`, `tls_recv`, and `tls_close`.

## Build a site, then listen

1. Run `samples/site-pages.vire` to write `samples/site/`.
2. Run `samples/serve.vire`.
3. `curl` the printed port and `/index.html`.

`samples/vault.vire` writes a catalog, a story, and a dashboard into `site/`. After it prints `vault written`, serve `samples/site/` with `samples/serve.vire`.

`web.vire` at the repository root `need`s `ui` and writes `site/index.html`.

## Exercise

1. Write `api.vire` with a `route` that returns `{"ok":true,"n":2}` for `GET /count`.
2. Listen on port `0`.
3. `curl` `/count` and `/missing`.
4. Stop the listener with Ctrl+C.

## Check

- `/count` body contains `"n":2` or `"n": 2` matching the JSON you returned.
- `/missing` is 404.

## Next

[Vire 203 — Writing CLI Tools & Working with Arguments/Environment](vire-203.md)
