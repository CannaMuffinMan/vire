# Windows proof PC probe for lane W (round-4 fuzz). PowerShell 5.1.
# Prints PASS/FAIL per item. Captures stderr. No Defender / no installs.
$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$Log = Join-Path $Root "data/win-probe-w.log"
$ErrLog = Join-Path $Root "data/win-probe-w.err.log"
New-Item -ItemType Directory -Force -Path (Join-Path $Root "data") | Out-Null
Set-Content -LiteralPath $Log -Value "win-probe-w start"
Set-Content -LiteralPath $ErrLog -Value "win-probe-w stderr"
function P([string]$m) {
    Add-Content -LiteralPath $Log -Value $m
    Write-Host $m
}
function Capture-Err([string]$m) {
    Add-Content -LiteralPath $ErrLog -Value $m
}
$fail = 0
function Item([string]$name, [scriptblock]$body) {
    try {
        & $body
        P ("PASS " + $name)
    } catch {
        $script:fail = 1
        $msg = $_.Exception.Message
        Capture-Err ("FAIL " + $name + " " + $_.Exception.ToString())
        P ("FAIL " + $name + " " + $msg)
    }
}

P ("ps_version " + $PSVersionTable.PSVersion.ToString())
P ("os " + $env:OS)
try { P ("head " + ((git rev-parse HEAD).Trim())) } catch { P "head unavailable" }
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")

Item "caps-arena-33554432" {
    $rt = Get-Content -LiteralPath (Join-Path $Root "src/rt.vire") -Raw
    if ($rt -notmatch "33554432") { throw "arena cap missing" }
    if ($rt -match "33554433") { throw "arena cap raised" }
}
Item "caps-list-100000" {
    $cs = Get-Content -LiteralPath (Join-Path $Root "Vire.cs") -Raw
    if ($cs -notmatch "int itemCap = 100000;") { throw "list cap missing" }
}
Item "caps-itemCap-1e6" {
    $cs = Get-Content -LiteralPath (Join-Path $Root "Vire.cs") -Raw
    if ($cs -notmatch "itemCap = 1000000;") { throw "compiler itemCap missing" }
    if ($cs -match "itemCap = 1000001") { throw "itemCap raised" }
}
Item "caps-steps-5000000" {
    $cs = Get-Content -LiteralPath (Join-Path $Root "Vire.cs") -Raw
    if ($cs -notmatch "ProgramStepCap = 5000000") { throw "step cap missing" }
}
Item "harness-present" {
    foreach ($rel in @("tools/fuzz/run.sh","tools/fuzz/README.md","tests/Vire.Tests/FuzzRound4Tests.cs","docs/SECURITY-FUZZING.md")) {
        if (-not (Test-Path (Join-Path $Root $rel))) { throw "missing $rel" }
    }
}
Item "corpus-seeds" {
    $n = (Get-ChildItem -LiteralPath (Join-Path $Root "tools/fuzz/corpus") -File).Count
    if ($n -lt 8) { throw "too few corpus files $n" }
}

$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
$env:VIRE_HEADLESS = "1"
$env:VIRE_FUZZ_SECONDS = "0"
$env:VIRE_FUZZ_ITERS = "80"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue

Item "build-tests" {
    if (-not (Test-Path $VireDll)) {
        $bout = Join-Path $Root "data/win-probe-w-build.out"
        $berr = Join-Path $Root "data/win-probe-w-build.err"
        $p = Start-Process -FilePath "dotnet" -ArgumentList @("build","tests/Vire.Tests/Vire.Tests.csproj","-c","Release","--nologo") -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $bout -RedirectStandardError $berr
        $null = $p.Handle
        if (-not $p.WaitForExit(180000)) { throw "dotnet build timeout" }
        if ($p.ExitCode -ne 0) {
            Capture-Err (Get-Content -LiteralPath $berr -Raw)
            throw "dotnet build exit $($p.ExitCode)"
        }
    }
}

Item "native-pe-query-only-400" {
    $VireDll = Get-VireDll $Root
    $guest = Join-Path $Root "tests/native/listen-recv0.vire"
    if (-not (Test-Path $guest)) { throw "missing listen-recv0.vire" }
    $stage = Join-Path $Root "data/native-listen-recv0"
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Copy-Item $guest (Join-Path $stage "listen-recv0.vire") -Force
    $src = "data/native-listen-recv0/listen-recv0.vire"
    $outPath = Join-Path $Root "data/win-probe-w-listen.exe"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $src -HexRel "data/win-probe-w-listen.hex" -OutPath $outPath -Pe
    $plog = Join-Path $Root "data/win-probe-w-listen.out"
    $perr = $plog + ".err"
    $p = Start-Process -FilePath $outPath -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $plog -RedirectStandardError $perr
    $null = $p.Handle
    $port = 0
    $until = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $until) {
        Start-Sleep -Milliseconds 100
        if (Test-Path $plog) {
            $txt = Get-Content -LiteralPath $plog -Raw -ErrorAction SilentlyContinue
            if ($txt -match "listening on 127.0.0.1:(\d+)") { $port = [int]$Matches[1]; break }
        }
        if ($p.HasExited) { throw "listen PE exited early $(Get-Content -LiteralPath $perr -Raw)" }
    }
    if ($port -le 0) { try { Stop-Process -Id $p.Id -Force } catch {}; throw "listen PE did not bind" }
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $tcp.Connect("127.0.0.1", $port)
        $st = $tcp.GetStream()
        $bytes = [Text.Encoding]::ASCII.GetBytes("GET ?q HTTP/1.1`r`nHost: x`r`nConnection: close`r`n`r`n")
        $st.Write($bytes, 0, $bytes.Length)
        $buf = New-Object byte[] 512
        $n = $st.Read($buf, 0, $buf.Length)
        $got = [Text.Encoding]::ASCII.GetString($buf, 0, [Math]::Max(0, $n))
        $tcp.Close()
        if ($got -notmatch "^HTTP/1.1 400") { throw "PE GET ?q got $got" }
    } finally {
        try { Stop-Process -Id $p.Id -Force } catch { }
    }
}

Item "native-pe-ws-route-500" {
    $VireDll = Get-VireDll $Root
    $guest = Join-Path $Root "tests/rebuild/guests/listen-ws.vire"
    if (-not (Test-Path $guest)) { throw "missing listen-ws.vire" }
    $stage = Join-Path $Root "data/native-listen-ws"
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Copy-Item $guest (Join-Path $stage "listen-ws.vire") -Force
    $src = "data/native-listen-ws/listen-ws.vire"
    $outPath = Join-Path $Root "data/win-probe-w-ws.exe"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $src -HexRel "data/win-probe-w-ws.hex" -OutPath $outPath -Pe
    $plog = Join-Path $Root "data/win-probe-w-ws.out"
    $perr = $plog + ".err"
    $p = Start-Process -FilePath $outPath -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $plog -RedirectStandardError $perr
    $null = $p.Handle
    $port = 0
    $until = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $until) {
        Start-Sleep -Milliseconds 100
        if (Test-Path $plog) {
            $txt = Get-Content -LiteralPath $plog -Raw -ErrorAction SilentlyContinue
            if ($txt -match "listening on 127.0.0.1:(\d+)") { $port = [int]$Matches[1]; break }
        }
        if ($p.HasExited) { throw "ws PE exited early $(Get-Content -LiteralPath $perr -Raw)" }
    }
    if ($port -le 0) { try { Stop-Process -Id $p.Id -Force } catch {}; throw "ws PE did not bind" }
    try {
        $bytes = [Text.Encoding]::ASCII.GetBytes("GET /ws/echo HTTP/1.1`r`nHost: x`r`nUpgrade: websocket`r`nConnection: Upgrade`r`nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==`r`nSec-WebSocket-Version: 13`r`n`r`n")
        $health = [Text.Encoding]::ASCII.GetBytes("GET /health HTTP/1.1`r`nHost: x`r`nConnection: close`r`n`r`n")
        1..6000 | ForEach-Object {
            if ($p.HasExited) { throw "ws PE exited after fail $_" }
            $tcp = New-Object System.Net.Sockets.TcpClient
            $tcp.Connect("127.0.0.1", $port)
            $st = $tcp.GetStream()
            $st.Write($bytes, 0, $bytes.Length)
            $buf = New-Object byte[] 512
            $n = $st.Read($buf, 0, $buf.Length)
            $got = [Text.Encoding]::ASCII.GetString($buf, 0, [Math]::Max(0, $n))
            $tcp.Close()
            if ($got -notmatch "500") { throw "PE GET /ws/echo #$_ got $got" }
        }
        if ($p.HasExited) { throw "ws PE exited before health" }
        $tcp = New-Object System.Net.Sockets.TcpClient
        $tcp.Connect("127.0.0.1", $port)
        $st = $tcp.GetStream()
        $st.Write($health, 0, $health.Length)
        $buf = New-Object byte[] 512
        $n = $st.Read($buf, 0, $buf.Length)
        $got = [Text.Encoding]::ASCII.GetString($buf, 0, [Math]::Max(0, $n))
        $tcp.Close()
        if ($got -notmatch "^HTTP/1.1") { throw "PE GET /health got $got" }
        if ($p.HasExited) { throw "ws PE exited after health" }
    } finally {
        try { Stop-Process -Id $p.Id -Force } catch { }
    }
}

Item "fuzz-round4-xunit" {
    $tout = Join-Path $Root "data/win-probe-w-test.out"
    $terr = Join-Path $Root "data/win-probe-w-test.err"
    $p = Start-Process -FilePath "dotnet" -ArgumentList @("test","tests/Vire.Tests/Vire.Tests.csproj","-c","Release","--nologo","--filter","FullyQualifiedName~FuzzRound4") -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $tout -RedirectStandardError $terr
    $null = $p.Handle
    if (-not $p.WaitForExit(180000)) { throw "dotnet test timeout" }
    if ($p.ExitCode -ne 0) {
        Capture-Err (Get-Content -LiteralPath $terr -Raw)
        Capture-Err (Get-Content -LiteralPath $tout -Raw)
        throw "dotnet test exit $($p.ExitCode)"
    }
}

P ("stderr_log " + $ErrLog)
if ($fail -ne 0) { P "win-probe-w FAIL"; exit 1 }
P "win-probe-w PASS"
exit 0
