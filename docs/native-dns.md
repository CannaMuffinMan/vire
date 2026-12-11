# Native DNS stub

Linux ELF and Windows PE share one packet codec (`src/rt-dns.vire`). Native `connect` is loopback only.

## Linux

- UDP A/AAAA query, max 512 bytes, 3s wait (`poll` then `recv`)
- Reads `/etc/resolv.conf` (`nameserver`) and `/etc/hosts` with `open(2)` (`O_RDONLY|O_NOFOLLOW|O_CLOEXEC`). Guest `CreateFileA` still rejects absolute paths.
- Fixture: `data/vire-dns` containing `127.0.0.1 PORT` (sandbox-relative). Tests bind a loopback UDP server to that port.
- Name compression: at most 16 pointer hops; every length and `rdlength` is checked against the received size before a read.

## Windows PE (Windows proof PC)

No new imports. Connected UDP uses the existing ws2 allowlist: `socket`, `bind`, `connect`, `send`, `recv`, `closesocket`, `setsockopt`, `GetTickCount`.

| Need | Plan |
| --- | --- |
| Packet codec | Same `dns_skip` / `dns_parse` / `dns_build` as ELF |
| Hosts | Parked. PE does not open `C:\Windows\System32\drivers\etc\hosts`. |
| Nameservers | `GetEnvironmentVariableA("VIRE_DNS")` as `127.0.0.1:PORT`. Missing or unusable env is **127.0.0.1:53**. PE does not open `data/vire-dns`. |
| Timeout | `setsockopt(SO_RCVTIMEO)` (already imported) |
| ID / port | Bind port 0. Query id is 1. |

### FAIL_BEFORE

PE `dns_ns` opened `data/vire-dns`. `finishImage` then poked `dns_ns_env_def` to `dns_x_ns` (`ExitProcess` 58). Without the fixture map (or a working `VIRE_DNS`), resolve never reached UDP 53.

### PASS_AFTER

`tools/native-dns-windows.ps1` starts the loopback stub on **127.0.0.1:53**, writes **no** `data/vire-dns`, and unsets `VIRE_DNS` for the PE child. PE must still print `127.0.0.1`. After the stub stops, PE against empty :53 prints `could not resolve`.

### GetAdaptersAddresses still blocked

`iphlpapi!GetAdaptersAddresses` is a new DLL plus IAT slots in `src/pe.vire` (L1 estimate 2 to 8 KiB). Adapter DNS servers on Windows proof PC and GHA are not 127.0.0.1. Using them would be a non-loopback `connect`. Filtering the list down to loopback is the same as the hardcoded 127.0.0.1:53 path, so the IAT is not earned. Caps stay 999424. Do not raise them.

Prove on Windows proof PC:

```powershell
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
$env:VIRE_HEADLESS = "1"
dotnet build vire.csproj -c Release --nologo
powershell -NoProfile -File tools/native-dns-windows.ps1
```
