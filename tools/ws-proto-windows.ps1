# Windows PE: ws and wss echo, continuation, ping/pong, close, unmasked and
# oversized and huge-length rejection, then the Vire client over tls_wrap.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue

$rt = Get-Content -Raw (Join-Path $Root "src/rt.vire")
if ($rt -notmatch "33554432") { throw "arena cap drifted" }
Write-Host "caps_src_ok"

$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $VireDll)) {
    dotnet build (Join-Path $Root "vire.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "build failed" }
}

function Convert-HexToExe([string]$HexPath, [string]$ExePath) {
    $hex = [System.IO.File]::ReadAllText($HexPath).Trim()
    $bytes = New-Object byte[] ($hex.Length / 2)
    for ($i = 0; $i -lt $bytes.Length; $i++) {
        $bytes[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
    }
    [System.IO.File]::WriteAllBytes($ExePath, $bytes)
}

function Compile-Pe([string]$Src, [string]$Stem) {
    $hex = Join-Path $Root "data/$Stem.hex"
    $exe = Join-Path $Root "data/$Stem.exe"
    if (Test-Path $hex) { Remove-Item -Force $hex }
    $compileOut = & dotnet exec $VireDll --compiler compile-native.vire $Src "data/$Stem.hex" pe
    if ($LASTEXITCODE -ne 0) { throw "compile $Stem exit $LASTEXITCODE" }
    Write-Host ($compileOut | Out-String)
    Convert-HexToExe $hex $exe
    return $exe
}

$OnWindows = ($env:OS -eq "Windows_NT")
if (Get-Variable -Name IsWindows -ErrorAction SilentlyContinue) { if ($IsWindows) { $OnWindows = $true } }

New-Item -ItemType Directory -Force -Path (Join-Path $Root "data/src") | Out-Null
Copy-Item -Force (Join-Path $Root "src/rt-log.vire") (Join-Path $Root "data/src/rt-log.vire")
Copy-Item -Force (Join-Path $Root "src/rt-clock.vire") (Join-Path $Root "data/src/rt-clock.vire")
Copy-Item -Force (Join-Path $Root "src/ws-client.vire") (Join-Path $Root "data/src/ws-client.vire")
Copy-Item -Force (Join-Path $Root "log-json-prove.vire") (Join-Path $Root "data/log-json-prove.vire")
Copy-Item -Force (Join-Path $Root "ws-client-prove.vire") (Join-Path $Root "data/ws-client-prove.vire")
Copy-Item -Force (Join-Path $Root "tests/native/ws-echo.vire") (Join-Path $Root "data/ws-echo.vire")
Copy-Item -Force (Join-Path $Root "tests/native/ws-wss-echo-pe.vire") (Join-Path $Root "data/ws-wss-echo-pe.vire")

$logExe = Compile-Pe "data/log-json-prove.vire" "log-json"
if (-not $OnWindows) {
    Write-Host "pe_execute_skipped"
    exit 0
}

$logOut = & $logExe "API_TOKEN=supersecret"
if ($LASTEXITCODE -ne 0) { throw "log pe exit $LASTEXITCODE" }
$logLine = ($logOut | Select-Object -Last 1)
Write-Host $logLine
& python tools/ws_proto.py log-check $logLine supersecret
if ($LASTEXITCODE -ne 0) { throw "log check failed" }
Write-Host "log_json_pe_ok"

$ProofDll = Get-VireProofDll
New-Item -ItemType Directory -Force -Path (Join-Path $Root "data") | Out-Null
& dotnet exec $ProofDll write-pfx (Join-Path $Root "data/ws-ci.pfx") (Join-Path $Root "data/ws-ci-cert.pem") "x"
if ($LASTEXITCODE -ne 0) { throw "write-pfx failed" }

$wsExe = Compile-Pe "data/ws-echo.vire" "ws-echo"
$wssExe = Compile-Pe "data/ws-wss-echo-pe.vire" "ws-wss-echo"
$client = Compile-Pe "data/ws-client-prove.vire" "ws-client-prove"

function Start-Listener([string]$Exe) {
    $stem = [IO.Path]::GetFileName($Exe)
    $out = Join-Path $Root ("data/" + $stem + ".out")
    $err = Join-Path $Root ("data/" + $stem + ".err")
    $p = Start-VireDetached -FilePath $Exe -WorkingDirectory $Root -OutLog $out -ErrLog $err
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        $text = ""
        if (Test-Path $out) { $text += (Get-Content -Raw $out -ErrorAction SilentlyContinue) }
        if (Test-Path $err) { $text += (Get-Content -Raw $err -ErrorAction SilentlyContinue) }
        if ($text -match "listening on 127.0.0.1:(\d+)") {
            return @{ Proc = $p; Port = [int]$Matches[1] }
        }
        if ($p.HasExited) { throw "listener exited early: $text" }
        Start-Sleep -Milliseconds 50
    }
    throw "no listen line"
}

$ws = Start-Listener $wsExe
try {
    & python tools/ws_proto.py server-suite $ws.Port 0 ""
    if ($LASTEXITCODE -ne 0) {
        foreach ($name in @("data/ws-echo.exe.out", "data/ws-echo.exe.err", "data/crash.log", "crash.log")) {
            $p = Join-Path $Root $name
            if (-not (Test-Path $p)) { continue }
            Write-Host "---- $name ----"
            $text = Get-Content -Raw $p -ErrorAction SilentlyContinue
            if ($null -eq $text) { continue }
            for ($i = 0; $i -lt $text.Length; $i += 400) {
                $n = [Math]::Min(400, $text.Length - $i)
                Write-Host $text.Substring($i, $n)
            }
        }
        throw "ws suite failed"
    }
    $wss = Start-Listener $wssExe
    try {
        & python tools/ws_proto.py server-suite $wss.Port 1 (Join-Path $Root "data/ws-ci-cert.pem")
        if ($LASTEXITCODE -ne 0) {
            foreach ($name in @("data/ws-wss-echo.exe.out", "data/ws-wss-echo.exe.err", "data/crash.log", "crash.log")) {
                $p = Join-Path $Root $name
                if (-not (Test-Path $p)) { continue }
                Write-Host "---- $name ----"
                $text = Get-Content -Raw $p -ErrorAction SilentlyContinue
                if ($null -eq $text) { continue }
                for ($i = 0; $i -lt $text.Length; $i += 400) {
                    $n = [Math]::Min(400, $text.Length - $i)
                    Write-Host $text.Substring($i, $n)
                }
            }
            throw "wss suite failed"
        }
    } finally {
        Stop-Process -Id $wss.Proc.Id -Force -ErrorAction SilentlyContinue
    }
} finally {
    Stop-Process -Id $ws.Proc.Id -Force -ErrorAction SilentlyContinue
}

function Write-ClientPem {
    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    $req = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
        "CN=localhost", $rsa,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $san = [System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
    $san.AddDnsName("localhost")
    $san.AddIpAddress([System.Net.IPAddress]::Loopback)
    $req.CertificateExtensions.Add($san.Build())
    $cert = $req.CreateSelfSigned([DateTimeOffset]::UtcNow.AddHours(-1), [DateTimeOffset]::UtcNow.AddDays(1))
    [System.IO.File]::WriteAllText((Join-Path $Root "data/ws-ci-cert.pem"), $cert.ExportCertificatePem())
    [System.IO.File]::WriteAllText((Join-Path $Root "data/ws-ci-key.pem"), $rsa.ExportRSAPrivateKeyPem())
}

function Run-Client([string]$Mode, [int]$Port, [int]$Tls) {
    if ($Tls -eq 1) {
        # rt_check_path allows data/ and site/ only. An absolute path fails closed.
        & $client $Mode "$Port" "1" "data/ws-ci-cert.pem"
    } else {
        & $client $Mode "$Port" "0"
    }
    if ($LASTEXITCODE -ne 0) { throw "client $Mode tls=$Tls exit $LASTEXITCODE" }
}

Write-ClientPem
foreach ($tls in @(0, 1)) {
    foreach ($mode in @(@("echo", "echo"), @("masked", "reject-mask"), @("huge", "reject-huge"))) {
        $pf = Join-Path $Root ("data/py-" + $mode[0] + "-" + $tls + ".port")
        if (Test-Path $pf) { Remove-Item -Force $pf }
        $py = Start-Process -FilePath "python" -ArgumentList @("tools/ws_proto.py", "serve", $mode[0], "$tls", "data/ws-ci-cert.pem", "data/ws-ci-key.pem", $pf) -WorkingDirectory $Root -PassThru -WindowStyle Hidden
        try {
            $deadline = (Get-Date).AddSeconds(10)
            while (-not (Test-Path $pf) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 50 }
            if (-not (Test-Path $pf)) { throw "python server did not bind" }
            $port = [int](Get-Content -Raw $pf).Trim()
            Run-Client $mode[1] $port $tls
        } finally {
            Stop-Process -Id $py.Id -Force -ErrorAction SilentlyContinue
        }
    }
}
Write-Host "ws_proto_windows_ok"
