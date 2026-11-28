# Read-only CouchStation probe for PE DNS AV (c0000005 addr=-1).
# PowerShell 5.1: never assign $code = & dotnet ... (stdout pollutes the value).
# Coordinator: powershell.exe -NoProfile -File tools/win-probe-pe-dns.ps1
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:FCG_API_TOKEN -ErrorAction SilentlyContinue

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
    if ($off -lt 0 -or ($off + $n) -gt $b.Length) { return "oob" }
    $slice = $b[$off..($off + $n - 1)]
    return ([BitConverter]::ToString($slice)).Replace("-", "").ToLowerInvariant()
}

function Get-PeSections([byte[]]$pe) {
    $e = [BitConverter]::ToInt32($pe, 0x3c)
    $soh = [BitConverter]::ToUInt16($pe, $e + 20)
    $n = [BitConverter]::ToUInt16($pe, $e + 6)
    $off = $e + 24 + $soh
    $secs = @()
    for ($i = 0; $i -lt $n; $i++) {
        $o = $off + $i * 40
        $name = [Text.Encoding]::ASCII.GetString($pe, $o, 8).Trim([char]0)
        $va = [BitConverter]::ToUInt32($pe, $o + 12)
        $rsz = [BitConverter]::ToUInt32($pe, $o + 16)
        $rp = [BitConverter]::ToUInt32($pe, $o + 20)
        $secs += @{ Name = $name; Va = $va; Rp = $rp; Rsz = $rsz }
    }
    return $secs
}

function FileToRva($secs, [int]$fileOff) {
    foreach ($s in $secs) {
        if ($fileOff -ge $s.Rp -and $fileOff -lt ($s.Rp + $s.Rsz)) {
            return [uint32]($s.Va + ($fileOff - $s.Rp))
        }
    }
    return [uint32]0
}

function RvaToFile($secs, [uint32]$rva) {
    foreach ($s in $secs) {
        if ($rva -ge $s.Va -and $rva -lt ($s.Va + $s.Rsz)) {
            return [int]($s.Rp + ($rva - $s.Va))
        }
    }
    return -1
}

function IatNameAt([byte[]]$pe, $secs, [uint32]$slotRva) {
    $off = RvaToFile $secs $slotRva
    if ($off -lt 0) { return "?" }
    $hintRva = [BitConverter]::ToUInt32($pe, $off)
    $hoff = RvaToFile $secs $hintRva
    if ($hoff -lt 0) { return ("hint {0:x}" -f $hintRva) }
    $end = $hoff + 2
    while ($end -lt $pe.Length -and $pe[$end] -ne 0) { $end++ }
    return [Text.Encoding]::ASCII.GetString($pe, $hoff + 2, $end - ($hoff + 2))
}

Write-Output "probe_pe_dns head $((git rev-parse HEAD).Trim())"
$dll = Get-VireDll $Root
New-Item -ItemType Directory -Force -Path (Join-Path $Root "data") | Out-Null
Copy-Item (Join-Path $Root "tests/native/dns-resolve.vire") (Join-Path $Root "data/dns-resolve.vire") -Force
$exe = Join-Path $Root "data/dns-resolve.exe"
Compile-VireNative -Root $Root -VireDll $dll -SrcRel "data/dns-resolve.vire" -HexRel "data/dns-resolve.hex" -OutPath $exe -Pe
$pe = [IO.File]::ReadAllBytes($exe)
Write-Output ("pe_mz {0:x2}{1:x2} bytes {2}" -f $pe[0], $pe[1], $pe.Length)
$secs = Get-PeSections $pe

$port28 = IndexOfBytes $pe ([byte[]](0x44, 0x89, 0x4d, 0xe0, 0x8b, 0x45, 0x28, 0x89, 0x45, 0xd8))
$port30 = IndexOfBytes $pe ([byte[]](0x44, 0x89, 0x4d, 0xe0, 0x8b, 0x45, 0x30, 0x89, 0x45, 0xd8))
Write-Output "dns_udp_port_rbp28 $port28"
Write-Output "dns_udp_port_rbp30 $port30"
$noGt = IndexOfBytes $pe ([byte[]](0x89, 0x45, 0xf0, 0x89, 0x55, 0xe8, 0x31, 0xc0, 0x90, 0x90, 0x90, 0x90))
$oldGt = IndexOfBytes $pe ([byte[]](0x89, 0x45, 0xf0, 0x89, 0x55, 0xe8, 0xff, 0x15))
Write-Output "resolve_xor_eax $noGt"
Write-Output "resolve_gettickcount_call $oldGt"

$udp = IndexOfBytes $pe ([byte[]](0x55, 0x48, 0x89, 0xe5, 0x48, 0x81, 0xec, 0x80, 0, 0, 0, 0x48, 0x81, 0xec, 0, 1, 0, 0))
Write-Output "dns_udp_file $udp"
if ($udp -ge 0) {
    $regionEnd = [Math]::Min($pe.Length, $udp + 220)
    for ($i = $udp; $i + 6 -le $regionEnd; $i++) {
        if ($pe[$i] -eq 0xff -and $pe[$i + 1] -eq 0x15) {
            $disp = [BitConverter]::ToInt32($pe, $i + 2)
            $nextRva = FileToRva $secs ($i + 6)
            $slot = [uint32]([int64]$nextRva + $disp)
            $nm = IatNameAt $pe $secs $slot
            Write-Output ("dns_udp_ff15 file={0:x} iat={1}" -f $i, $nm)
        }
    }
}

function Map-Rip([UInt64]$rip) {
    $mods = [Diagnostics.Process]::GetCurrentProcess().Modules
    foreach ($m in $mods) {
        $base = [UInt64]$m.BaseAddress.ToInt64()
        $end = $base + [UInt64]$m.ModuleMemorySize
        if ($rip -ge $base -and $rip -lt $end) {
            $off = $rip - $base
            Write-Output ("rip_module {0} base {1:x} size {2:x} rva {3:x}" -f $m.ModuleName, $base, $m.ModuleMemorySize, $off)
            if ($m.ModuleName -match 'ntdll') {
                Write-Output "rip_ntdll_rva_expect_5a0b_if_same_crash"
            }
            return
        }
    }
    Write-Output "rip_module unknown"
}

$outLog = Join-Path $Root "data/win-probe-pe-dns.out"
$errLog = Join-Path $Root "data/win-probe-pe-dns.err"
$p = Start-OwnedProcess -FilePath $exe -ArgumentList @() -WorkingDirectory $Root -OutLog $outLog -ErrLog $errLog
$code = Get-OwnedExitCode $p
$out = (Read-OwnedLog $outLog).Trim()
Write-Output "pe_exit $code"
Write-Output "pe_out $out"
if ($out -match "crash rip=([0-9a-f]+)") {
    $rip = [Convert]::ToUInt64($Matches[1], 16)
    Write-Output ("crash_rip_u64 {0:x}" -f $rip)
    Map-Rip $rip
}
if ($out -match "addr=([0-9a-f]+)") { Write-Output "crash_addr $($Matches[1])" }
if ($out -match "127\.0\.0\.1") { Write-Output "PROBE_HAS_127" } else { Write-Output "PROBE_MISSING_127" }
Write-Output "confirm_fix: dns_udp_port_rbp28>=0 AND resolve_xor_eax>=0 AND resolve_gettickcount_call<0 AND PROBE_HAS_127 AND no crash rip="
Write-Output "refute_fix: still crash rip=; if rip_module ntdll rva still 5a0b the fault is after GetTickCount (socket/WSAStartup/bind/connect) with a garbage pointer"
Write-Output "probe_pe_dns done"
