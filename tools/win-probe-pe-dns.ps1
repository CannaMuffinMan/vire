# Read-only CouchStation probe for PE DNS AV (c0000005 addr=-1).
# No installs. Headless. Target < 2 minutes.
# Coordinator: powershell -NoProfile -File tools/win-probe-pe-dns.ps1
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue

function IndexOfBytes([byte[]]$hay, [byte[]]$needle) {
    for ($i = 0; $i -le $hay.Length - $needle.Length; $i++) {
        $ok = $true
        for ($j = 0; $j -lt $needle.Length; $j++) {
            if ($hay[$i + $j] -ne $needle[$j]) { $ok = $false; break }
        }
        if ($ok) { return $i }
    }
    return -1
}

function HexAt([byte[]]$b, [int]$off, [int]$n) {
    $slice = $b[$off..($off + $n - 1)]
    return ([BitConverter]::ToString($slice)).Replace("-", "").ToLowerInvariant()
}

Write-Output "probe_pe_dns head $((git rev-parse HEAD).Trim())"
$dll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $dll)) { throw "missing $dll (dotnet build vire.csproj -c Release)" }

New-Item -ItemType Directory -Force -Path (Join-Path $Root "data") | Out-Null
Copy-Item (Join-Path $Root "tests/native/dns-resolve.vire") (Join-Path $Root "data/dns-resolve.vire") -Force
$hexPath = Join-Path $Root "data/dns-resolve.hex"
$code = & dotnet exec $dll --compiler compile-native.vire data/dns-resolve.vire data/dns-resolve.hex pe
if ($code -ne 0) { throw "compile-native pe dns-resolve exit $code" }
$hex = [IO.File]::ReadAllText($hexPath).Trim()
$pe = New-Object byte[] ($hex.Length / 2)
for ($i = 0; $i -lt $pe.Length; $i++) { $pe[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16) }
Write-Output ("pe_mz {0:x2}{1:x2} bytes {2}" -f $pe[0], $pe[1], $pe.Length)

$nsPro = [byte[]](0x55, 0x48, 0x89, 0xe5, 0x48, 0x81, 0xec, 0x88, 0, 0, 0, 0x53, 0x48, 0x8b, 0x05)
$ns = IndexOfBytes $pe $nsPro
Write-Output "dns_ns_file $ns"
if ($ns -ge 0) {
    Write-Output ("dns_ns_je_or_jmp " + (HexAt $pe ($ns + 22) 6))
    $op = $pe[$ns + 22]
    if ($op -eq 0x0f -and $pe[$ns + 23] -eq 0x84) { Write-Output "dns_ns_still_je_linux_flag (PE can fall through to syscall)" }
    elseif ($op -eq 0x90 -and $pe[$ns + 23] -eq 0xe9) { Write-Output "dns_ns_forced_jmp_createfile" }
    else { Write-Output "dns_ns_opcode_unexpected" }
}

$exe = Join-Path $Root "data/dns-resolve.exe"
[IO.File]::WriteAllBytes($exe, $pe)

# Map crash RIP against this process's system DLLs (same boot ASLR).
function Map-Rip([UInt64]$rip) {
    $mods = [Diagnostics.Process]::GetCurrentProcess().Modules
    foreach ($m in $mods) {
        $base = [UInt64]$m.BaseAddress.ToInt64()
        $end = $base + [UInt64]$m.ModuleMemorySize
        if ($rip -ge $base -and $rip -lt $end) {
            $off = $rip - $base
            Write-Output ("rip_module {0} base {1:x} size {2:x} off {3:x}" -f $m.ModuleName, $base, $m.ModuleMemorySize, $off)
            return
        }
    }
    Write-Output "rip_module unknown"
}

$map = Join-Path $Root "data/vire-dns"
if (Test-Path $map) {
    Write-Output ("vire_dns_file " + ((Get-Content -Raw -LiteralPath $map).Trim() -replace "`r", ""))
} else {
    Write-Output "vire_dns_file missing"
}

$p = Start-Process -FilePath $exe -WorkingDirectory $Root -Wait -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $Root "data/win-probe-pe-dns.out") -RedirectStandardError (Join-Path $Root "data/win-probe-pe-dns.err")
$out = ""
if (Test-Path (Join-Path $Root "data/win-probe-pe-dns.out")) { $out = Get-Content -Raw (Join-Path $Root "data/win-probe-pe-dns.out") }
Write-Output "pe_exit $($p.ExitCode)"
Write-Output "pe_out $out"

if ($out -match "crash rip=([0-9a-f]+)") {
    $rip = [Convert]::ToUInt64($Matches[1], 16)
    Write-Output ("crash_rip_u64 {0:x}" -f $rip)
    Map-Rip $rip
}
if ($out -match "addr=([0-9a-f]+)") { Write-Output "crash_addr $($Matches[1])" }
if ($out -match "127\.0\.0\.1") { Write-Output "PROBE_HAS_127" } else { Write-Output "PROBE_MISSING_127" }

Write-Output "confirm_fix: dns_ns_forced_jmp_createfile AND PROBE_HAS_127 AND no crash rip="
Write-Output "refute_fix: still crash; rip_module ntdll with syscall/KiSystemCall means linux_flag path still taken; kernel32 ReadFile/NtReadFile means CreateFile handle -1; ws2_32 means UDP/WSA"
Write-Output "probe_pe_dns done"
