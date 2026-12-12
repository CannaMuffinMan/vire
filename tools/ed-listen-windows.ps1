# Windows PE: listen verifies many Ed25519 POSTs without exhausting the 32MB arena,
# and a 4-param listen emits 429 plus an allowlisted CORS preflight (204).
# This Linux agent cannot execute PE. Do not claim PE proof from this run.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue

$rt = Get-Content -Raw (Join-Path $Root "src\rt.vire")
if ($rt -notmatch "33554432") { throw "arena cap drifted" }
$cs = Get-Content -Raw (Join-Path $Root "Vire.cs")
if ($cs -notmatch "int itemCap = 100000;") { throw "list cap missing" }
if ($cs -notmatch "5000000") { throw "step cap missing" }

$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $VireDll)) {
    dotnet build (Join-Path $Root "vire.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "build failed" }
}

function Write-HexExe([string]$HexPath, [string]$ExePath) {
    $hexText = (Get-Content -Raw $HexPath).Trim()
    $pe = New-Object byte[] ($hexText.Length / 2)
    for ($i = 0; $i -lt $pe.Length; $i++) { $pe[$i] = [Convert]::ToByte($hexText.Substring($i * 2, 2), 16) }
    if ($pe.Length -gt 999424) { throw "gen1 image $($pe.Length) exceeds 999424" }
    if ($pe[0] -ne 0x4d -or $pe[1] -ne 0x5a) { throw "PE missing MZ" }
    [IO.File]::WriteAllBytes($ExePath, $pe)
}

function Send-Http([int]$Port, [string]$Head) {
    $tcp = New-Object System.Net.Sockets.TcpClient
    $tcp.ReceiveTimeout = 60000
    $tcp.SendTimeout = 5000
    $tcp.Connect("127.0.0.1", $Port)
    $stream = $tcp.GetStream()
    $req = [Text.Encoding]::ASCII.GetBytes($Head)
    $stream.Write($req, 0, $req.Length)
    $ms = New-Object IO.MemoryStream
    $buf = New-Object byte[] 4096
    try {
        while (($n = $stream.Read($buf, 0, $buf.Length)) -gt 0) { $ms.Write($buf, 0, $n) }
    } catch {
        if ($ms.Length -eq 0) { throw }
    }
    $tcp.Close()
    return [Text.Encoding]::ASCII.GetString($ms.ToArray())
}

$stage = Join-Path $Root "data/ed-listen-win"
New-Item -ItemType Directory -Force -Path $stage | Out-Null
$sha = Get-Content -Raw (Join-Path $Root "src\sec-sha512.vire")
$ed = Get-Content -Raw (Join-Path $Root "src\sec-ed25519.vire")
$guest = Get-Content -Raw (Join-Path $Root "tests\native\ed-listen.vire")
$text = $sha + "`n" + $ed + "`n" + $guest
$text = $text.Replace("use `"src/sec-sha512.vire`"`r`n", "").Replace("use `"src/sec-sha512.vire`"`n", "")
$text = $text.Replace("use `"src/sec-ed25519.vire`"`r`n", "").Replace("use `"src/sec-ed25519.vire`"`n", "")
Set-Content -Path (Join-Path $stage "ed-listen.vire") -Value $text -NoNewline
$hex = Join-Path $stage "ed-listen.hex"
$exe = Join-Path $stage "ed-listen.exe"
if (Test-Path $hex) { Remove-Item -Force $hex }
& dotnet exec $VireDll --compiler compile-native.vire data/ed-listen-win/ed-listen.vire data/ed-listen-win/ed-listen.hex pe
if ($LASTEXITCODE -ne 0) { throw "ed compile exit $LASTEXITCODE" }
Write-HexExe $hex $exe

$nat = Start-VireProcess -FilePath $exe -ArgumentList @() -WorkingDirectory $Root
$nport = Get-ListenPort $nat
for ($i = 0; $i -lt 12; $i++) {
    $bad = (($i % 3) -eq 2)
    $path = "/verify"
    if ($bad) { $path = "/bad" }
    $raw = Send-Http $nport ("POST $path HTTP/1.1`r`nHost: 127.0.0.1`r`nContent-Length: 2`r`nConnection: close`r`n`r`n{}")
    if ($nat.HasExited) { throw "PE listen died on $path after $i" }
    if ($bad) {
        if ($raw -notmatch "^HTTP/1.1 401") { throw "bad signature was not 401: $raw" }
    } else {
        if ($raw -notmatch "^HTTP/1.1 200") { throw "valid signature was not 200: $raw" }
        if ($raw -notmatch '"ok":true') { throw "valid signature body: $raw" }
    }
}
$nat.Kill()
Write-Host "ed_listen_pe_ok signed=8 rejected=4"

$cstage = Join-Path $Root "data/cors-listen-win"
New-Item -ItemType Directory -Force -Path $cstage | Out-Null
Copy-Item (Join-Path $Root "tests\native\cors-listen.vire") (Join-Path $cstage "cors-listen.vire") -Force
$chex = Join-Path $cstage "cors-listen.hex"
$cexe = Join-Path $cstage "cors-listen.exe"
if (Test-Path $chex) { Remove-Item -Force $chex }
& dotnet exec $VireDll --compiler compile-native.vire data/cors-listen-win/cors-listen.vire data/cors-listen-win/cors-listen.hex pe
if ($LASTEXITCODE -ne 0) { throw "cors compile exit $LASTEXITCODE" }
Write-HexExe $chex $cexe
$cors = Start-VireProcess -FilePath $cexe -ArgumentList @() -WorkingDirectory $Root
$cport = Get-ListenPort $cors
$pre = Send-Http $cport "OPTIONS /cors HTTP/1.1`r`nHost: 127.0.0.1`r`nOrigin: https://evil.example`r`nConnection: close`r`n`r`n"
if ($pre -notmatch "^HTTP/1.1 204 No Content") { throw "preflight status: $pre" }
if ($pre -notmatch "Access-Control-Allow-Origin: https://app.example") { throw "origin missing: $pre" }
if ($pre -notmatch "Access-Control-Allow-Methods: GET, POST, OPTIONS") { throw "methods missing: $pre" }
if ($pre -notmatch "Access-Control-Allow-Headers: Content-Type") { throw "headers missing: $pre" }
if ($pre -match "Access-Control-Allow-Origin: \*") { throw "wildcard origin: $pre" }
if ($pre -match "evil.example") { throw "reflected origin: $pre" }
$lim = Send-Http $cport "POST /limited HTTP/1.1`r`nHost: 127.0.0.1`r`nContent-Length: 2`r`nConnection: close`r`n`r`n{}"
if ($lim -notmatch "^HTTP/1.1 429 Too Many Requests") { throw "429 missing: $lim" }
if ($cors.HasExited) { throw "cors listener died" }
$cors.Kill()
Write-Host "cors_listen_pe_ok 204 429"

$lstage = Join-Path $Root "data/loop-listen-win"
New-Item -ItemType Directory -Force -Path $lstage | Out-Null
Copy-Item (Join-Path $Root "tests\native\loop-listen.vire") (Join-Path $lstage "loop-listen.vire") -Force
$lhex = Join-Path $lstage "loop-listen.hex"
$lexe = Join-Path $lstage "loop-listen.exe"
if (Test-Path $lhex) { Remove-Item -Force $lhex }
& dotnet exec $VireDll --compiler compile-native.vire data/loop-listen-win/loop-listen.vire data/loop-listen-win/loop-listen.hex pe
if ($LASTEXITCODE -ne 0) { throw "loop compile exit $LASTEXITCODE" }
Write-HexExe $lhex $lexe
$loop = Start-VireProcess -FilePath $lexe -ArgumentList @() -WorkingDirectory $Root
$lport = Get-ListenPort $loop
for ($i = 0; $i -lt 6; $i++) {
    $spin = Send-Http $lport "GET /spin HTTP/1.1`r`nHost: 127.0.0.1`r`nConnection: close`r`n`r`n"
    if ($loop.HasExited) { throw "PE listen died on spin $i" }
    if ($spin -notmatch '"n":400000') { throw "spin $i : $spin" }
}
$echo = Send-Http $lport "POST /echo HTTP/1.1`r`nHost: 127.0.0.1`r`nContent-Length: 90000`r`nConnection: close`r`n`r`n$('b' * 90000)"
if ($echo -notmatch '"n":90000') { throw "90k body was not kept: $echo" }
$over = Send-Http $lport "POST /echo HTTP/1.1`r`nHost: 127.0.0.1`r`nContent-Length: 1000001`r`nConnection: close`r`n`r`n"
if ($over -notmatch "^HTTP/1.1 413") { throw "oversize was not 413: $over" }
$tooLong = Send-Http $lport "GET /long HTTP/1.1`r`nHost: 127.0.0.1`r`nConnection: close`r`n`r`n"
if ($tooLong -notmatch "^HTTP/1.1 500") { throw "2100000-trip while was not rejected: $tooLong" }
if ($tooLong -notmatch "route failed") { throw "capped while did not fail the route: $tooLong" }
if ($loop.HasExited) { throw "capped while killed the listener" }
$again = Send-Http $lport "GET /spin HTTP/1.1`r`nHost: 127.0.0.1`r`nConnection: close`r`n`r`n"
if ($again -notmatch '"n":400000') { throw "spin after the cap: $again" }
$loop.Kill()
Write-Host "loop_listen_pe_ok spins=6 body=90000 cap held"
