# Native ELF socket campaign (600 s / guest)

- seed 20261129
- http listen-recv0: execs=794 crashes=0 hangs=0 rss=0 bad_status=0
- json listen-parse: execs=841 crashes=0 hangs=0 rss=0 bad_status=0
- ws listen-ws: execs=844 process_exit_1=14 (not SEGV; rc=1) hangs=0 rss=0 bad_status=0
- tls_listen OpenSSL ELF: kind=ok execs=3352 crashes=0

WS exit 1: `GET /ws/echo` Upgrade when route does `number with (args at 0)` with no args. Host returns HTTP 500 `route failed` and keeps listening. Native process exits 1. Not a signal/OOM. No packed blob patch (gen1 999424).
