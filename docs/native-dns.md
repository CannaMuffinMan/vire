# Native DNS

Linux ELF and Windows PE share one UDP codec. A guest `resolve` reads the OS nameserver list and sends one A query. `tests/Vire.Tests/NativeNetTests.cs` asserts the PE image has no `getaddrinfo` string. `connect` stays loopback-only. DNS UDP goes only to port 53 of the configured nameserver.

The query id comes from `rdtsc` and is forced odd (`src/rt-dns.vire`). The socket wait is 3 seconds (`poll` timeout 3000). The socket binds `127.0.0.1`. A bad reply fails that one exchange. rcode 3 on the A query is `no such name`. Timeout, a missing nameserver, and a malformed reply are `could not resolve`. A name the guest rejects before the query is `that name is not valid`.

The host interpreter is a different path. `VireDns` queries A and AAAA, retries once, and follows a CNAME at most four times. `fetch` and `post` do not use either of these. They call `Dns.GetHostAddresses`.

## Linux

`data/vire-dns`, when present, is `127.0.0.1 PORT`. The address is forced to 127.0.0.1 and the port is the one in the file. That is the loopback fixture used by `tools/native-elf-dns.sh`.

Otherwise the runtime maps a 4096-byte scratch page, reads that much of `/etc/resolv.conf`, and uses the first `nameserver` IPv4, port 53. A long comment header still reaches the nameserver line. There is no silent fallback to 127.0.0.1. If the file has no IPv4 nameserver, resolve fails with `could not resolve`.

The UDP socket binds `127.0.0.1`. `src/rt-dns.vire` says not to use `INADDR_ANY`.

## Windows

`VIRE_DNS=ip:port` still wins, and the address is 127.0.0.1 with the given port. PE does not read `data/vire-dns`.

When `VIRE_DNS` is unset, the runtime calls `GetNetworkParams` (`iphlpapi`) and takes the first IPv4 in `FIXED_INFO.DnsServerList`, port 53. The query is the same single A exchange as ELF. TCP connect is still only `127.0.0.1`.

`tools/native-dns-windows.ps1` sets `VIRE_DNS=127.0.0.1:53` and checks the loopback stub. `tools/native-dns-public-windows.ps1` leaves `VIRE_DNS` unset and checks the adapter DNS list.

## Checks

`tools/native-elf-dns-public.sh` unsets `VIRE_DNS`, does not write `data/vire-dns`, and compares the host with the ELF guest on `one.one.one.one` and `no-such-name-vire-dns.invalid`. Both must print an address and `no such name`. The Windows pair is `tools/native-dns-public-windows.ps1`.
