# Windows proof PC probe: PE DNS. PS 5.1. No installs. < 2 min.
# powershell.exe -NoProfile -File tools/win-probe-pe-dns.ps1
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:VIRE_API_TOKEN -ErrorAction SilentlyContinue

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

function Run-PeGuest([string]$Stem) {
    try {
        if ($null -ne $dnsProc -and $dnsProc.HasExited) { throw "dns-stub exited $($dnsProc.ExitCode) before $Stem" }
        Write-Output "dns_stub_alive pid=$($dnsProc.Id) VIRE_DNS=$env:VIRE_DNS"
        $src = Join-Path $Root "tests/native/$Stem.vire"
        Copy-Item $src (Join-Path $Data "$Stem.vire") -Force
        Invoke-Compiler @("compile-native.vire", "data/$Stem.vire", "data/$Stem.hex", "pe")
        $exe = Join-Path $Data "$Stem.exe"
        Convert-HexToExe (Join-Path $Data "$Stem.hex") $exe
        $outLog = Join-Path $Data "win-probe-$Stem.out"
        $errLog = Join-Path $Data "win-probe-$Stem.err"
        foreach ($lf in @($outLog, $errLog)) {
            if (Test-Path $lf) { Remove-Item $lf -Force }
        }
        $p = Start-Process -FilePath $exe -WorkingDirectory $Root -PassThru -NoNewWindow -RedirectStandardOutput $outLog -RedirectStandardError $errLog
        if (-not (Wait-VireDetachedExit $p 15000)) {
            Stop-VireProcess $p
            throw "$Stem hung 15s"
        }
        $out = ""
        if (Test-Path $outLog) { $out = Get-Content -Raw $outLog }
        $err = ""
        if (Test-Path $errLog) { $err = Get-Content -Raw $errLog }
        $recvLine = ""
        if (Test-Path $stubOut) { $recvLine = ((Read-SharedText $stubOut) -split "`n" | Where-Object { $_ -match "dns_stub_recv" } | Select-Object -Last 1) }
        Write-Output "=== case $Stem exit $(Get-VireExitCode $p) child_VIRE_DNS=$env:VIRE_DNS $recvLine ==="
        Write-Output "pe_out $out"
        if ($err) { Write-Output "pe_err $err" }
        if ($out -match "127\.0\.0\.1") { Write-Output "HAS_127" } else { Write-Output "MISSING_127" }
        if ($out -match "that name is not valid") { Write-Output "HAS_INVALID_NAME" }
        if ($out -match "could not resolve") { Write-Output "HAS_RESOLVE_ERR" }
        if ($out -match "crash rip=") { Write-Output "HAS_CRASH" } else { Write-Output "NO_CRASH" }
    } catch {
        Write-Output "=== case $Stem ERROR $($_.Exception.Message) ==="
    }
}

$ProofDll = Get-VireProofDll
$map = Join-Path $Data "vire-dns"
$stubOut = Join-Path $Data "dns-stub.out"
$stubErr = Join-Path $Data "dns-stub.err"
Remove-VireDnsArtifacts $Data
$dnsProc = $null
try {
    $dnsProc = Start-VireDetached -FilePath "dotnet" -ArgumentList @("exec", $ProofDll, "dns-stub", $map) -WorkingDirectory $Root -OutLog $stubOut -ErrLog $stubErr
    $port = Wait-VireDnsStub -Proc $dnsProc -MapPath $map -OutLog $stubOut
    $env:VIRE_DNS = "127.0.0.1:$port"
    Write-Output "dns_stub $env:VIRE_DNS"
    $check = Test-VireDnsStub -Port $port
    Write-Output $check
    Write-Output "confirm: stub_selfcheck ok, both/ok-only HAS_127 NO_CRASH"
Write-Output "pe_exit_legend 50=bd 51=rsp_align_after_pro 52=socket 53=dns_fail_print 54=rsp_align_socket_entry 55=connect/send 58=ns_env 60=recv_len+print 61=id 62=rcode 63=ancount 64=rr 65=rdlen 70=parse0 71=not_list 72=empty_list 73=fmta_null 1=rt_fail_exit"
    Run-PeGuest "dns-resolve"
    Run-PeGuest "dns-resolve-ok"
    Run-PeGuest "dns-resolve-bad"
    try {
        Stop-VireProcess $dnsProc
        $dnsProc = $null
        if (Test-Path -LiteralPath $map) { Remove-Item -LiteralPath $map -Force }
        $env:VIRE_DNS = "127.0.0.1:1"
        Write-Output "dns_stub_dead VIRE_DNS=$env:VIRE_DNS"
        Run-PeGuest "dns-resolve-ok"
    } catch {
        Write-Output "=== case dns-resolve-ok dead ERROR $($_.Exception.Message) ==="
    }
} finally {
    Stop-VireProcess $dnsProc
}
Write-Output "probe_pe_dns done"
