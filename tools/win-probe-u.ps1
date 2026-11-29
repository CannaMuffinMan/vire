$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:FCG_API_TOKEN -ErrorAction SilentlyContinue
$Data = Join-Path $Root "data"
New-Item -ItemType Directory -Force -Path $Data | Out-Null
$Log = Join-Path $Data "win-probe-u.log"
$Head = (git rev-parse HEAD).Trim()
Set-Content -LiteralPath $Log -Value "win-probe-u start $Head"
$script:fail = 0
function P([string]$m) {
    Add-Content -LiteralPath $Log -Value $m
    Write-Host $m
}
function Fail([string]$m) {
    $script:fail = 1
    P ("FAIL " + $m)
}
P ("head " + $Head)
P ("ps_version " + $PSVersionTable.PSVersion.ToString())
P ("os " + $env:OS)

$pe = Get-Content -Raw (Join-Path $Root "src/rt-tls-pe.vire")
$tlsCs = Get-Content -Raw (Join-Path $Root "VireTls.cs")
if ($pe -match "CRYPT_STRING_BASE64_ANY" -and $pe -match "emitU32 with image, 6") {
    P "PASS src_crypt_string_base64_any"
} else {
    Fail "src_crypt_string_base64_any"
}
if ($pe -match 'fixes, "tls_plain"' -and $pe -match 'fixes, "tls_outbuf8"') {
    P "PASS src_hs_out_tls_plain"
} else {
    Fail "src_hs_out_tls_plain"
}
if ($tlsCs -match "Exportable \| X509KeyStorageFlags.EphemeralKeySet" -and $tlsCs -match "return ImportPemThenPfx\(certPem, keyPem\);") {
    P "PASS src_host_ephemeral_exportable"
} else {
    Fail "src_host_ephemeral_exportable"
}
if ($pe -match "85d2740ac6010048ffc1ffca75f6c3" -and $pe -notmatch "85d27409c6000048ffc1ffc975f7c3") {
    P "PASS src_tls_zero_rcx"
} else {
    Fail "src_tls_zero_rcx"
}
if ($pe -match "emitU32 with image, 32769" -and $pe -notmatch "emitU32 with image, 65537") {
    P "PASS src_pe_pfx_32769"
} else {
    Fail "src_pe_pfx_32769"
}
if ($tlsCs -match "PersistKeySet" -or $tlsCs -match "MachineKeySet") {
    Fail "src_host_no_persist_flags"
} else {
    P "PASS src_host_no_persist_flags"
}

function Stop-Tree([int]$Id) {
    try { & taskkill.exe /PID $Id /T /F | Out-Null } catch { }
    try { Stop-Process -ErrorAction SilentlyContinue -Id $Id -Force } catch { }
}

function Run-Item([string]$Name, [string]$Rel, [string[]]$DotnetArgs) {
    $outLog = Join-Path $Data ("win-probe-u-" + $Name + ".out")
    $errLog = Join-Path $Data ("win-probe-u-" + $Name + ".err")
    if (Test-Path $outLog) { Remove-Item -Force $outLog }
    if (Test-Path $errLog) { Remove-Item -Force $errLog }
    $file = "dotnet"
    $args = $DotnetArgs
    if ($Rel) {
        $file = "powershell"
        $args = @("-NoProfile", "-File", (Join-Path $Root $Rel))
    }
    P ("BEGIN " + $Name)
    $p = Start-Process -FilePath $file -ArgumentList $args -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $outLog -RedirectStandardError $errLog
    $null = $p.Handle
    if (-not $p.WaitForExit(900000)) {
        Stop-Tree $p.Id
        Fail ($Name + " wall timeout")
        return
    }
    $p.WaitForExit()
    $out = ""
    $err = ""
    if (Test-Path $outLog) { $out = [IO.File]::ReadAllText($outLog) }
    if (Test-Path $errLog) { $err = [IO.File]::ReadAllText($errLog) }
    if ($out) { Write-Host $out }
    if ($err) {
        P ("STDERR " + $Name + " " + (($err -replace '\s+', ' ').Trim()))
        Write-Host $err
    }
    $code = [int]$p.ExitCode
    $blob = $out + $err
    foreach ($pat in @(
        "tls_listen_pe_exit \d+",
        "tls_listen_pe_schannel_status 0x[0-9A-Fa-f]+",
        "pg_tls_pe_exit \d+",
        "pg_tls_pe_schannel_status 0x[0-9A-Fa-f]+",
        "redis_tls_pe_exit \d+",
        "redis_tls_pe_schannel_status 0x[0-9A-Fa-f]+",
        "honest_pe_exit \d+",
        "honest_pe_schannel_status 0x[0-9A-Fa-f]+",
        "wrap_pe_exit \d+",
        "wrap_pe_schannel_status 0x[0-9A-Fa-f]+",
        "schannel_status 0x[0-9A-Fa-f]+"
    )) {
        $m = [regex]::Matches($blob, $pat)
        foreach ($hit in $m) { P ("PE_STAGE " + $Name + " " + $hit.Value) }
    }
    $ok = ($code -eq 0) -and ($blob -match "PASS_AFTER|\bPASS\b|Passed!")
    if ($ok) { P ("PASS " + $Name + " exit " + $code) }
    else { Fail ($Name + " exit " + $code) }
}

$OnWindows = ($env:OS -eq "Windows_NT")
if (Get-Variable -Name IsWindows -ErrorAction SilentlyContinue) { if ($IsWindows) { $OnWindows = $true } }
if (-not $OnWindows) {
    P "linux_agent cannot execute PE; CouchStation runs the proofs below"
    if ($script:fail -ne 0) {
        P "FAIL_AFTER win-probe-u source facts"
        exit 1
    }
    P "PASS_AFTER win-probe-u source facts; PE proofs are CouchStation"
    exit 0
}

$dll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $dll)) {
    Fail "missing vire.dll; build Release first"
}

Run-Item "tls-schannel" "tools/tls-schannel-windows.ps1" $null
Run-Item "pg-tls-prove" "tools/pg-tls-prove-windows.ps1" $null
Run-Item "pg-peercert" "tools/pg-peercert-windows.ps1" $null
Run-Item "redis-tls-prove" "tools/redis-tls-prove-windows.ps1" $null
Run-Item "pg-redis-tls" "tools/pg-redis-tls-windows.ps1" $null
Run-Item "tls-dispose" $null @("test", (Join-Path $Root "tests/Vire.Tests/Vire.Tests.csproj"), "-c", "Release", "--nologo", "--filter", "FullyQualifiedName~TlsListenDisposeLeavesNoPersistedPrivateKey")

if ($script:fail -ne 0) {
    P "FAIL_AFTER win-probe-u one or more proofs failed"
    exit 1
}
P "PASS_AFTER win-probe-u all items passed"
exit 0
