# CouchStation probe: PE DNS AV. PS 5.1. No installs. < 2 min.
# Uses native-host-info.ps1 (ConvertTo-ProcessArguments, Start-VireProcess).
# Do not dot-source native-loopback-proof.ps1 alone — it needs host-info first
# (this rollup branch does not include PR #169's combined helper).
# powershell.exe -NoProfile -File tools/win-probe-pe-dns.ps1
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:FCG_API_TOKEN -ErrorAction SilentlyContinue

Write-Output "probe_pe_dns head $((git rev-parse HEAD).Trim())"
$dll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $dll)) { throw "missing $dll" }
$Data = Join-Path $Root "data"
New-Item -ItemType Directory -Force -Path $Data | Out-Null

function Invoke-Compiler([string[]]$CompilerArgs) {
    $p = Start-VireProcess -FilePath "dotnet" -ArgumentList (@("exec", $dll, "--compiler") + $CompilerArgs) -WorkingDirectory $Root
    $code = Get-ChildExitCode $p
    $o = ""
    $e = ""
    try { $o = $p.StandardOutput.ReadToEnd() } catch { }
    try { $e = $p.StandardError.ReadToEnd() } catch { }
    if ($o) { Write-Output $o.Trim() }
    if ($e) { Write-Output $e.Trim() }
    if ($code -ne 0) { throw "compile-native exit $code" }
}

function Convert-HexToExe([string]$HexPath, [string]$ExePath) {
    $hex = [IO.File]::ReadAllText($HexPath).Trim()
    $bytes = New-Object byte[] ($hex.Length / 2)
    for ($i = 0; $i -lt $bytes.Length; $i++) {
        $bytes[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
    }
    [IO.File]::WriteAllBytes($ExePath, $bytes)
}

function Assert-StubAlive {
    if ($dnsProc.HasExited) {
        throw "dns-stub exited $($dnsProc.ExitCode) before guest"
    }
    Write-Output "dns_stub_alive pid=$($dnsProc.Id) VIRE_DNS=$env:VIRE_DNS"
}

function Run-PeGuest([string]$Stem) {
    $src = Join-Path $Root "tests/native/$Stem.vire"
    Copy-Item $src (Join-Path $Data "$Stem.vire") -Force
    Invoke-Compiler @("compile-native.vire", "data/$Stem.vire", "data/$Stem.hex", "pe")
    $exe = Join-Path $Data "$Stem.exe"
    Convert-HexToExe (Join-Path $Data "$Stem.hex") $exe
    Assert-StubAlive
    $extra = @{ VIRE_DNS = [string]$env:VIRE_DNS; VIRE_HEADLESS = "1" }
    $p = Start-VireProcess -FilePath $exe -WorkingDirectory $Root -ExtraEnv $extra
    $code = Get-ChildExitCode $p
    $out = ""
    $err = ""
    try { $out = $p.StandardOutput.ReadToEnd() } catch { }
    try { $err = $p.StandardError.ReadToEnd() } catch { }
    Write-Output "=== case $Stem exit $code child_VIRE_DNS=$($extra.VIRE_DNS) ==="
    Write-Output "pe_out $out"
    if ($err) { Write-Output "pe_err $err" }
    if ($out -match "rax=") { Write-Output "HAS_CONTEXT_GPRS" } else { Write-Output "NO_CONTEXT_GPRS" }
    if ($out -match "stk=") { Write-Output "HAS_STACK_QWORDS" } else { Write-Output "NO_STACK_QWORDS" }
    if ($out -match "pe\+") { Write-Output "HAS_PE_PLUS_OFF" }
    if ($out -match "127\.0\.0\.1") { Write-Output "HAS_127" } else { Write-Output "MISSING_127" }
    if ($out -match "that name is not valid") { Write-Output "HAS_INVALID_NAME" }
    if ($out -match "could not resolve") { Write-Output "HAS_RESOLVE_ERR" }
    if ($out -match "crash rip=") { Write-Output "HAS_CRASH" } else { Write-Output "NO_CRASH" }
}

$ProofDll = Get-VireProofDll
$map = Join-Path $Data "vire-dns"
$dnsProc = Start-VireProcess -FilePath "dotnet" -ArgumentList @("exec", $ProofDll, "dns-stub", $map) -WorkingDirectory $Root -DrainOutput
$port = $null
$until = (Get-Date).AddSeconds(8)
while ((Get-Date) -lt $until) {
    if ($dnsProc.HasExited) { throw "dns-stub exited $($dnsProc.ExitCode)" }
    if (Test-Path -LiteralPath $map) {
        $line = (Read-SharedText $map).Trim()
        if ($line -match "^127\.0\.0\.1 (\d+)$") { $port = [int]$Matches[1]; break }
    }
    Start-Sleep -Milliseconds 50
}
if (-not $port) { throw "dns-stub did not write map" }
$env:VIRE_DNS = "127.0.0.1:$port"
Write-Output "dns_stub $env:VIRE_DNS"
Write-Output ("vire_dns_file " + (Read-SharedText $map).Trim())
try {
    Write-Output "confirm: both HAS_127 NO_CRASH; ok-only HAS_127 NO_CRASH; bad-only HAS_INVALID_NAME NO_CRASH. ok-only empty used to be silent exit 1; now must print could not resolve if the stub is missed."
    Write-Output "refute: HAS_CRASH. Host and PE both use VIRE_DNS=127.0.0.1:port (PE also data/vire-dns). Bind is 127.0.0.1, not Any."
    Run-PeGuest "dns-resolve"
    Run-PeGuest "dns-resolve-ok"
    Run-PeGuest "dns-resolve-bad"
} finally {
    try { if (-not $dnsProc.HasExited) { $dnsProc.Kill() } } catch { }
}
Write-Output "probe_pe_dns done"
