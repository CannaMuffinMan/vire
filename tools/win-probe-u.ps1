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
if ($pe -match 'tls_bufs8", 0' -and $pe -match 'tls_bufs20", 17' -and $pe -match "iat_fcb" -and $pe -match "rt_net_sendall") {
    P "PASS src_hs_out_alloc_token"
} else {
    Fail "src_hs_out_alloc_token"
}
if ($tlsCs -match "TryDeleteKeyFile" -and $tlsCs -match "return ImportPemThenPfx\(certPem, keyPem\);") {
    P "PASS src_host_persist_and_delete"
} else {
    Fail "src_host_persist_and_delete"
}
if ($pe -match "85d2740ac6010048ffc1ffca75f6c3" -and $pe -notmatch "85d27409c6000048ffc1ffc975f7c3") {
    P "PASS src_tls_zero_rcx"
} else {
    Fail "src_tls_zero_rcx"
}
if ($pe -notmatch "emitU32 with image, 32769" -and $pe -match "tls_sch56" -and $pe -match "emitU8 with image, 6") {
    P "PASS src_pe_ach_jz6_sch56"
} else {
    Fail "src_pe_ach_jz6_sch56"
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

function Snapshot-UserCngKeys {
    $d = Join-Path $env:APPDATA "Microsoft\Crypto\Keys"
    $h = @{}
    if (Test-Path -LiteralPath $d) {
        Get-ChildItem -LiteralPath $d -File -ErrorAction SilentlyContinue | ForEach-Object { $h[$_.Name] = $true }
    }
    return $h
}
function Forget-NewUserCngKeys($before, $item) {
    if ($null -eq $before) { return }
    if (-not $item) { $item = "item" }
    $d = Join-Path $env:APPDATA "Microsoft\Crypto\Keys"
    if (-not (Test-Path -LiteralPath $d)) { return }
    Get-ChildItem -LiteralPath $d -File -ErrorAction SilentlyContinue | ForEach-Object {
        if (-not $before.ContainsKey($_.Name)) {
            $n = $_.Length
            try {
                Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop
                P ("KEY_CLEANUP item=" + $item + " file=" + $_.Name + " bytes=" + $n)
            } catch {
                P ("KEY_CLEANUP_FAIL item=" + $item + " file=" + $_.Name + " bytes=" + $n)
            }
        }
    }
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
    $keysBefore = Snapshot-UserCngKeys
    $p = Start-Process -FilePath $file -ArgumentList $args -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $outLog -RedirectStandardError $errLog
    $null = $p.Handle
    if (-not $p.WaitForExit(900000)) {
        Stop-Tree $p.Id
        Forget-NewUserCngKeys $keysBefore $Name
        Fail ($Name + " wall timeout")
        return
    }
    $p.WaitForExit()
    Forget-NewUserCngKeys $keysBefore $Name
    $out = ""
    $err = ""
    if (Test-Path $outLog) { $out = [IO.File]::ReadAllText($outLog) }
    if (Test-Path $errLog) { $err = [IO.File]::ReadAllText($errLog) }
    if ($out) { Write-Host $out }
    P ("PE_STDERR_BYTES " + $Name + " " + $err.Length)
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
