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

function Find-Bytes([byte[]]$Hay, [byte[]]$Needle) {
    if ($Hay.Length -lt $Needle.Length) { return -1 }
    for ($i = 0; $i -le $Hay.Length - $Needle.Length; $i++) {
        $ok = $true
        for ($j = 0; $j -lt $Needle.Length; $j++) {
            if ($Hay[$i + $j] -ne $Needle[$j]) { $ok = $false; break }
        }
        if ($ok) { return $i }
    }
    return -1
}

function Resolve-CPython {
    $tried = @()
    $candidates = @(
        @{ File = "py"; Args = @("-3") },
        @{ File = "python"; Args = @() },
        @{ File = "python3"; Args = @() }
    )
    foreach ($c in $candidates) {
        $label = $c.File + " " + ($c.Args -join " ")
        try {
            $vout = & $c.File @($c.Args + "--version") 2>&1 | Out-String
            $code = $LASTEXITCODE
            $tried += ($label.Trim() + " => " + ($vout -replace '\s+', ' ').Trim() + " exit=" + $code)
            if ($code -ne 0) { continue }
            if ($vout -match "WindowsApps") { continue }
            if ($vout -match "Python was not found") { continue }
            $cmd = Get-Command $c.File -ErrorAction SilentlyContinue
            if ($cmd -and $cmd.Source -match "WindowsApps") {
                $tried += ("reject " + $cmd.Source)
                continue
            }
            if ($vout -notmatch "Python 3\.") { continue }
            return @{ File = $c.File; Args = $c.Args; Log = $tried }
        } catch {
            $tried += ($label.Trim() + " => " + $_.Exception.GetType().Name)
        }
    }
    Fail ("no CPython 3.x (tried py -3, python, python3; reject WindowsApps): " + ($tried -join " | "))
    return $null
}

function Write-AsciiLf([string]$Path, [byte[]]$Bytes) {
    [IO.File]::WriteAllBytes($Path, $Bytes)
}

function Stamp-TlsBld([string]$Sha) {
    $needle = [Text.Encoding]::ASCII.GetBytes("tls_bld=")
    $shaB = [Text.Encoding]::ASCII.GetBytes($Sha.Substring(0, [Math]::Min(7, $Sha.Length)).PadRight(7, "0"))
    foreach ($rel in @("src/rt-tls-pe-blob.txt", "data/src/rt-tls-pe-blob.txt")) {
        $p = Join-Path $Root $rel
        $raw = [IO.File]::ReadAllBytes($p)
        if ($raw.Length -ge 3 -and $raw[0] -eq 0xEF -and $raw[1] -eq 0xBB -and $raw[2] -eq 0xBF) {
            $tmp = New-Object byte[] ($raw.Length - 3)
            [Array]::Copy($raw, 3, $tmp, 0, $tmp.Length)
            $raw = $tmp
        }
        $hex = [Text.Encoding]::ASCII.GetString($raw).Replace("`r", "").Trim()
        if (($hex.Length % 2) -ne 0) { Fail ("stamp odd hex in " + $rel); return }
        $b = New-Object byte[] ($hex.Length / 2)
        for ($i = 0; $i -lt $b.Length; $i++) {
            $b[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
        }
        $at = Find-Bytes $b $needle
        if ($at -lt 0) { Fail ("stamp tls_bld= missing in " + $rel); return }
        for ($j = 0; $j -lt 7; $j++) { $b[$at + 8 + $j] = $shaB[$j] }
        $b[$at + 15] = 10
        $out = New-Object byte[] ($b.Length * 2)
        $hexChars = [Text.Encoding]::ASCII.GetBytes("0123456789abcdef")
        for ($i = 0; $i -lt $b.Length; $i++) {
            $v = [int]$b[$i]
            $out[$i * 2] = $hexChars[$v -shr 4]
            $out[$i * 2 + 1] = $hexChars[$v -band 15]
        }
        Write-AsciiLf $p $out
    }
}

function Assert-TlsPeNames {
    $p = Join-Path $Root "data/src/rt-tls-pe-names.txt"
    $raw = [IO.File]::ReadAllBytes($p)
    if ($raw.Length -ge 3 -and $raw[0] -eq 0xEF -and $raw[1] -eq 0xBB -and $raw[2] -eq 0xBF) {
        Fail "rt-tls-pe-names.txt has UTF-8 BOM"
        return
    }
    foreach ($b in $raw) {
        if ($b -eq 13) { Fail "rt-tls-pe-names.txt has CR (Windows text mode)"; return }
    }
    $text = [Text.Encoding]::ASCII.GetString($raw)
    foreach ($need in @("rt_tls_connect", "rt_tls_listen", "rt_tls_send", "rt_tls_recv", "rt_tls_close", "rt_tls_wrap", "rt_tls_end_point", "rt_tls_peer_cert")) {
        if ($text -notmatch ("(?m)^" + $need + "`$")) {
            Fail ("names map missing " + $need)
        } else {
            P ("PASS names_map " + $need)
        }
    }
}

P "pack_tls_pe regenerate from src/rt-tls-pe.vire"
$py = Resolve-CPython
if ($null -ne $py) {
    P ("cpython " + $py.File + " " + ($py.Args -join " "))
    $packOut = & $py.File @($py.Args + (Join-Path $Root "tools/pack-tls-pe.py")) 2>&1 | Out-String
    P $packOut.Trim()
    $checkOut = & $py.File @($py.Args + (Join-Path $Root "tools/pack-tls-pe.py") + "--check") 2>&1 | Out-String
    P $checkOut.Trim()
    if ($LASTEXITCODE -ne 0 -or $checkOut -notmatch "blob==pack\(source\) ok") {
        Fail "blob!=pack(source)"
    } else {
        P "PASS blob_eq_pack_source"
    }
}
$shortStamp = (git rev-parse --short=7 HEAD).Trim()
Stamp-TlsBld $shortStamp
P ("stamped tls_bld=" + $shortStamp)
Assert-TlsPeNames

$dllProbe = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (Test-Path $dllProbe) {
    $pinDir = Join-Path $Data "win-probe-u-artifact"
    New-Item -ItemType Directory -Force -Path $pinDir | Out-Null
    Set-Content -Path (Join-Path $pinDir "guest.vire") -Value "define main`n  tls_connect with `"127.0.0.1`", 443, `"localhost`", `"`"`nend`n"
    $hexRel = "data/win-probe-u-artifact/guest.hex"
    $srcRel = "data/win-probe-u-artifact/guest.vire"
    $comp = & dotnet exec $dllProbe --compiler compile-native.vire $srcRel $hexRel pe 2>&1 | Out-String
    P ("artifact_compile " + (($comp -replace '\s+', ' ').Trim()))
    if ($LASTEXITCODE -ne 0) {
        Fail "artifact_compile"
    } else {
        $hex = [IO.File]::ReadAllText((Join-Path $Root $hexRel)).Trim()
        $peBytes = New-Object byte[] ($hex.Length / 2)
        for ($i = 0; $i -lt $peBytes.Length; $i++) {
            $peBytes[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
        }
        $chunk = [byte[]](0x8B, 0x45, 0xB0, 0x48, 0x01, 0x45, 0xF0, 0x29, 0x45, 0xC0)
        if ((Find-Bytes $peBytes $chunk) -lt 0) {
            Fail "artifact_tls_enc_chunk_sub"
        } else {
            P "PASS artifact_tls_enc_chunk_sub"
        }
        $ascii = [Text.Encoding]::ASCII.GetString($peBytes)
        $short = (git rev-parse --short=7 HEAD).Trim()
        if ($ascii -notmatch "tls_bld=$short") {
            Fail ("artifact_tls_bld missing tls_bld=" + $short)
        } else {
            P ("PASS artifact_tls_bld tls_bld=" + $short)
        }
        if ($ascii -notmatch "plain_off=" -or $ascii -notmatch "plain_len=") {
            Fail "artifact_plain_trace_emit"
        } else {
            P "PASS artifact_plain_trace_emit"
        }
    }
} else {
    P "artifact_compile skipped (no vire.dll yet); CouchStation builds first"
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
