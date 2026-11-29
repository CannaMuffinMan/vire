# CouchStation PE proof for FCG /payments /mine /chain /block.
# Linux ELF proof is tools/rebuild-health-diff.sh and tools/rebuild-chain-diff.sh.
# This script is the Windows steps only. Do not treat a Linux run as PE proof.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
$env:VIRE_BUDGET = "5000000"
$env:VIRE_HEADLESS = "1"
$Data = Join-Path $Root "data"
$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $VireDll)) { throw "missing $VireDll" }

function Convert-HexToExe($HexPath, $ExePath) {
    $hex = [System.IO.File]::ReadAllText([string]$HexPath).Trim()
    if ($hex.Length -eq 0 -or ($hex.Length % 2) -ne 0) { throw "bad hex $HexPath" }
    $n = [int]($hex.Length / 2)
    $arr = [System.Array]::CreateInstance([byte], $n)
    $i = 0
    while ($i -lt $n) {
        $arr.SetValue([Convert]::ToByte($hex.Substring($i * 2, 2), 16), $i)
        $i = $i + 1
    }
    [System.IO.File]::WriteAllBytes([string]$ExePath, $arr)
}

. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
$gen1 = Ensure-VireGen1 $Root

Get-ChildItem -LiteralPath (Join-Path $Root "src") -Filter "*.vire" | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $Data $_.Name) -Force
}

function Compile-Guest($Src, $Stem) {
    $vire = Get-Content -Raw -LiteralPath $Src
    $vire = $vire.Replace("listen with 18080", "listen with 0")
    $outSrc = Join-Path $Data "$Stem.vire"
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($outSrc, $vire, $utf8)
    $hex = Join-Path $Data "$Stem.hex"
    $exe = Join-Path $Data "$Stem.exe"
    if (Test-Path $hex) { Remove-Item -Force $hex }
    $savedBudget = $env:VIRE_BUDGET
    Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
    $clog = Join-Path $Data "$Stem.gen1.log"
    $cerr = $clog + ".err"
    $genArgs = New-Object System.Collections.Generic.List[string]
    [void]$genArgs.Add("data/$Stem.vire")
    [void]$genArgs.Add("data/$Stem.hex")
    [void]$genArgs.Add("pe")
    try {
        $p = Start-Process -FilePath $gen1 -ArgumentList $genArgs.ToArray() -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $clog -RedirectStandardError $cerr
        $code = Get-ChildExitCode $p
        $text = ""
        if (Test-Path $clog) { $text = [IO.File]::ReadAllText($clog) }
        if (Test-Path $cerr) { $text = $text + "`n" + [IO.File]::ReadAllText($cerr) }
        if ($text) { Write-Host $text }
        if ($code -ne 0) { throw "gen1 $Stem compile exit $code log=$text" }
    } finally {
        if ($savedBudget) { $env:VIRE_BUDGET = $savedBudget }
    }
    Convert-HexToExe $hex $exe
    $mz = [IO.File]::OpenRead($exe)
    try {
        $b0 = $mz.ReadByte()
        $b1 = $mz.ReadByte()
    } finally { $mz.Dispose() }
    if ($b0 -ne 0x4d -or $b1 -ne 0x5a) { throw "gen1 $Stem missing MZ (pass pe so this is not ELF named .exe)" }
    return [string]$exe
}

function Start-PeListen($ExePath, $OutLog, $ApiToken, $BlockToken) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = [string]$ExePath
    $psi.WorkingDirectory = $Root
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.EnvironmentVariables["VIRE_HEADLESS"] = "1"
    foreach ($k in @("VIRE_BUDGET", "FCG_API_TOKEN", "FCG_BLOCK_TOKEN")) {
        if ($psi.EnvironmentVariables.ContainsKey($k)) { $psi.EnvironmentVariables.Remove($k) }
    }
    if ($ApiToken) { $psi.EnvironmentVariables["FCG_API_TOKEN"] = [string]$ApiToken }
    if ($BlockToken) { $psi.EnvironmentVariables["FCG_BLOCK_TOKEN"] = [string]$BlockToken }
    $proc = [System.Diagnostics.Process]::Start($psi)
    $null = $proc.Handle
    $port = 0
    $buf = New-Object System.Text.StringBuilder
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        if ($proc.HasExited) {
            $tail = ""
            try { $tail = $proc.StandardOutput.ReadToEnd() } catch { }
            throw "PE guest exited early code=$($proc.ExitCode) $buf $tail"
        }
        $task = $proc.StandardOutput.ReadLineAsync()
        if (-not $task.Wait(200)) { continue }
        $line = $task.Result
        if ($null -eq $line) { continue }
        [void]$buf.AppendLine($line)
        if ($line -match "listening on 127.0.0.1:(\d+)") { $port = [int]$Matches[1]; break }
    }
    if ($port -lt 1) { throw "PE listen port missing $buf" }
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [IO.File]::WriteAllText($OutLog, $buf.ToString(), $utf8)
    return @{ Proc = $proc; Port = $port }
}

$BlockTok = "test-block-token1"
$env:FCG_BLOCK_TOKEN = $BlockTok
$Bearer = "Bearer $BlockTok"

function Read-Http([int]$Port, [string]$Method, [string]$Path, [string]$Send, [string]$Authorization) {
    return Invoke-VireHttpRequest -Port $Port -Method $Method -Path $Path -Send $Send -Authorization $Authorization
}

function Assert-Case($got, $wantStatus, $wantBody, $name) {
    if ($got.Status -ne $wantStatus -or $got.Body -ne $wantBody) {
        throw "$name got $($got.Status) $($got.Body) want $wantStatus $wantBody"
    }
    Write-Host "case $name status $($got.Status) body $($got.Body)"
}

Write-Host "CouchStation PE: compile guest-health.vire and guest-chain.vire with gen1.exe"
$healthExe = Compile-Guest (Join-Path $Root "guest-health.vire") "rebuild-health-pe"
$chainExe = Compile-Guest (Join-Path $Root "guest-chain.vire") "rebuild-chain-pe"

New-Item -ItemType Directory -Force -Path (Join-Path $Data "chain") | Out-Null
Copy-Item (Join-Path $Root "data/rebuild/chain/head.json") (Join-Path $Data "chain/head.json") -Force
Copy-Item (Join-Path $Root "data/rebuild/chain/000001.json") (Join-Path $Data "chain/000001.json") -Force

$hg = Start-PeListen $healthExe (Join-Path $Data "rebuild-health-pe.out") $null $BlockTok
$hp = $hg.Proc
$hport = $hg.Port
try {
    Assert-Case (Read-Http $hport "GET" "/payments" $null) 403 '{"ok":false,"status":403,"error":"payments are off"}' "get_payments"
    Assert-Case (Read-Http $hport "GET" "/mine" $null) 403 '{"ok":false,"status":403,"error":"mining stays inside the app"}' "get_mine"
} finally {
    Stop-Process -ErrorAction SilentlyContinue -Id $hp.Id -Force
}

$cg = Start-PeListen $chainExe (Join-Path $Data "rebuild-chain-pe.out") $null $BlockTok
$cp = $cg.Proc
$cport = $cg.Port
try {
    Assert-Case (Read-Http $cport "GET" "/chain" $null) 200 '[{"index":0,"previous":"0","proof":"a9df21e6e7672bdb9cea28047aa39ba0fa96d54ae0791a9bab30078f5a2d4fad","text":""}]' "get_chain_genesis"
    Assert-Case (Read-Http $cport "POST" "/block" "not-json") 401 '{"error":"unauthorized"}' "post_block_unauth"
    Assert-Case (Read-Http $cport "POST" "/block" "not-json" $Bearer) 400 '{"ok":false,"status":400,"error":"bad block"}' "post_block_not_json"
    Copy-Item (Join-Path $Root "data/rebuild/chain/head.json") (Join-Path $Data "chain/head.json") -Force
    Copy-Item (Join-Path $Root "data/rebuild/chain/000001.json") (Join-Path $Data "chain/000001.json") -Force
    Assert-Case (Read-Http $cport "POST" "/block" '{"text":"fixture-one"}' $Bearer) 200 '{"ok":true,"accepted":true,"index":1,"proof":"52d7f3a9d3dfa0458a20ff820cab94c1df2acea128dacd450a6e45456c27f561"}' "post_block_accept_fixture_one"
    Copy-Item (Join-Path $Root "data/rebuild/chain/head.json") (Join-Path $Data "chain/head.json") -Force
    Copy-Item (Join-Path $Root "data/rebuild/chain/000001.json") (Join-Path $Data "chain/000001.json") -Force
    Assert-Case (Read-Http $cport "POST" "/block" '{"text":"x","previousHash":"not-the-tip"}' $Bearer) 400 '{"ok":false,"status":400,"error":"previous does not match"}' "post_block_previousHash_mismatch"
    Assert-Case (Read-Http $cport "POST" "/block" '{"text":"x","hash":"deadbeef"}' $Bearer) 400 '{"ok":false,"status":400,"error":"proof does not match"}' "post_block_hash_alias_mismatch"
    Copy-Item (Join-Path $Root "data/rebuild/chain/head.json") (Join-Path $Data "chain/head.json") -Force
    Copy-Item (Join-Path $Root "data/rebuild/chain/000001.json") (Join-Path $Data "chain/000001.json") -Force
    $keep = Read-Http $cport "POST" "/block" '{"text":"keep"}' $Bearer
    if ($keep.Status -ne 200) { throw "tamper setup $($keep.Status) $($keep.Body)" }
    $seg = Join-Path $Data "chain/000001.json"
    $raw = [System.IO.File]::ReadAllText($seg)
    [System.IO.File]::WriteAllText($seg, $raw.Replace("keep", "tamper"))
    Assert-Case (Read-Http $cport "POST" "/block" '{"text":"more"}' $Bearer) 503 '{"ok":false,"status":503,"error":"chain invalid"}' "post_block_tamper_503"
    Write-Host "PE remainder rotate/507/migrate/concurrent: run Linux tools/rebuild-chain-diff.sh; this script does not fill 512 KB segments."
} finally {
    Stop-Process -ErrorAction SilentlyContinue -Id $cp.Id -Force
}

Write-Host "CouchStation PE: unauth sidecar guests (rpc-portal-go, edge-go, dev-portal-go, fcgbds-dashboard-go)"
function Assert-GuestGet([string]$Src, [string]$Stem, [string]$Path, [int]$WantStatus, [string]$WantBody, [string]$Name) {
    $exe = Compile-Guest $Src $Stem
    $out = Join-Path $Data "$Stem.out"
    $g = Start-PeListen $exe $out $null $null
    $p = $g.Proc
    $port = $g.Port
    try {
        Assert-Case (Read-Http $port "GET" $Path $null) $WantStatus $WantBody $Name
    } finally {
        Stop-Process -ErrorAction SilentlyContinue -Id $p.Id -Force
    }
}
$guestDir = Join-Path $Root "tests/rebuild/guests"
Assert-GuestGet (Join-Path $guestDir "rpc-portal-go.vire") "rebuild-rpc-portal-pe" "/api/capabilities" 200 '{"node":false}' "rpc_capabilities"
Assert-GuestGet (Join-Path $guestDir "rpc-portal-go.vire") "rebuild-rpc-portal-rpc-pe" "/api/rpc" 503 '{"enabled":false,"status":503}' "rpc_rpc_off"
Assert-GuestGet (Join-Path $guestDir "edge-go.vire") "rebuild-edge-pe" "/healthz" 200 "ok" "edge_healthz"
Assert-GuestGet (Join-Path $guestDir "dev-portal-go.vire") "rebuild-dev-portal-pe" "/" 503 '{"reason":"dist_missing","status":503}' "dev_dist_missing"
$dashHealth = '{"ok":true,"service":"fcgbds-dashboard"}' + [char]10
Assert-GuestGet (Join-Path $guestDir "fcgbds-dashboard-go.vire") "rebuild-dash-pe" "/api/health" 200 $dashHealth "dash_health"
Write-Host "CouchStation PE: landing-go unauth fixtures (Linux ELF is tools/rebuild-landing-diff.sh; this is not Linux proof)"
$landingExe = Compile-Guest (Join-Path $Root "tests/rebuild/guests/landing-go.vire") "rebuild-landing-pe"
$lg = Start-PeListen $landingExe (Join-Path $Data "rebuild-landing-pe.out") $null $null
$lp = $lg.Proc
$lport = $lg.Port
try {
    Assert-Case (Read-Http $lport "GET" "/healthz" $null) 200 'ok' "get_healthz"
    Assert-Case (Read-Http $lport "GET" "/api/capabilities" $null) 200 '{"merch":false,"adsense":false,"adsenseClientId":null,"billing":false}' "get_capabilities"
    Assert-Case (Read-Http $lport "GET" "/api/auth" $null) 401 'Authentication required.' "get_auth"
    Assert-Case (Read-Http $lport "GET" "/api/subscription" $null) 503 '{"enabled":false}' "get_subscription"
    Assert-Case (Read-Http $lport "GET" "/partnership" $null) 307 '{"status":307,"location":"/partners"}' "get_partnership"
    Assert-Case (Read-Http $lport "GET" "/partners" $null) 503 '{"reason":"data_held"}' "get_partners_held"
} finally {
    Stop-Process -ErrorAction SilentlyContinue -Id $lp.Id -Force
}

Write-Host "PASS_AFTER Windows PE rebuild fcgcpa + unauth sidecar + landing-go steps completed on this CouchStation. Linux is not PE proof."
& (Join-Path $PSScriptRoot "native-json-parse-windows.ps1")
