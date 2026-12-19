# Windows proof PC PE proof for native POST /block deny-by-default Bearer.
# Linux ELF proof is tools/post-block-auth-native.sh. Do not treat a Linux run as PE proof.
# Loopback 127.0.0.1 only. Never prints VIRE_API_TOKEN / VIRE_AUTH_TOKEN.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:VIRE_API_TOKEN -ErrorAction SilentlyContinue
Remove-Item Env:VIRE_AUTH_TOKEN -ErrorAction SilentlyContinue
$After = (git rev-parse HEAD).Trim()
Write-Host "pass_after_sha $After"
$Data = Join-Path $Root "data"
$gen1 = Ensure-VireGen1 $Root
$vire = Get-Content -Raw -LiteralPath (Join-Path $Root "samples/guest-chain.vire")
$vire = $vire.Replace("listen with 18080", "listen with 0")
$utf8nb = New-Object System.Text.UTF8Encoding $false
[IO.File]::WriteAllText((Join-Path $Data "block-auth.vire"), $vire, $utf8nb)
$hex = Join-Path $Data "block-auth.hex"
$exe = Join-Path $Data "block-auth.exe"
if (Test-Path $hex) { Remove-Item -Force $hex }
$blockArgs = New-Object System.Collections.Generic.List[string]
[void]$blockArgs.Add("data/block-auth.vire")
[void]$blockArgs.Add("data/block-auth.hex")
[void]$blockArgs.Add("pe")
$p = Start-Process -FilePath $gen1 -ArgumentList $blockArgs.ToArray() -WorkingDirectory $Root -NoNewWindow -PassThru
$code = Get-ChildExitCode $p
if ($code -ne 0) { throw "gen1 compile exit $code" }
$h = [IO.File]::ReadAllText($hex).Trim()
$n = [int]($h.Length / 2)
$arr = [System.Array]::CreateInstance([byte], $n)
$i = 0
while ($i -lt $n) {
    $arr.SetValue([Convert]::ToByte($h.Substring($i * 2, 2), 16), $i)
    $i = $i + 1
}
[IO.File]::WriteAllBytes($exe, $arr)
$mz = [IO.File]::OpenRead($exe)
try {
    $b0 = $mz.ReadByte()
    $b1 = $mz.ReadByte()
} finally { $mz.Dispose() }
if ($b0 -ne 0x4d -or $b1 -ne 0x5a) { throw "block-auth missing MZ; pass pe to gen1" }
New-Item -ItemType Directory -Force -Path (Join-Path $Data "chain") | Out-Null
Copy-Item (Join-Path $Root "data/rebuild/chain/head.json") (Join-Path $Data "chain/head.json") -Force
Copy-Item (Join-Path $Root "data/rebuild/chain/000001.json") (Join-Path $Data "chain/000001.json") -Force
Copy-Item (Join-Path $Root "data/rebuild/chain/blocks.json") (Join-Path $Data "chain/blocks.json") -Force
function Stop-StartedPid {
    param($Proc)
    if ($null -eq $Proc) { return }
    $id = $Proc.Id
    if ($id -le 0) { return }
    try { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue } catch { }
    try { $null = $Proc.WaitForExit(15000) } catch { }
}

function Start-PeGuest($ExePath, $OutLog, $ApiToken, $BlockToken) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = [string]$ExePath
    $psi.WorkingDirectory = $Root
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.EnvironmentVariables["VIRE_HEADLESS"] = "1"
    foreach ($k in @("VIRE_BUDGET", "VIRE_API_TOKEN", "VIRE_AUTH_TOKEN")) {
        if ($psi.EnvironmentVariables.ContainsKey($k)) { $psi.EnvironmentVariables.Remove($k) }
    }
    if ($ApiToken) { $psi.EnvironmentVariables["VIRE_API_TOKEN"] = [string]$ApiToken }
    if ($BlockToken) { $psi.EnvironmentVariables["VIRE_AUTH_TOKEN"] = [string]$BlockToken }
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

$env:VIRE_API_TOKEN = "short-token"
$outLog = Join-Path $Data "block-auth-pe.log"
$proc = $null
$proc2 = $null
try {
$g1 = Start-PeGuest $exe $outLog "short-token" $null
$proc = $g1.Proc
$port = $g1.Port
function Invoke-Raw($Port, $Req) {
    $tcp = New-Object System.Net.Sockets.TcpClient
    $tcp.Connect("127.0.0.1", $Port)
    $s = $tcp.GetStream()
    $buf = [Text.Encoding]::ASCII.GetBytes($Req)
    $s.Write($buf, 0, $buf.Length)
    $ms = New-Object IO.MemoryStream
    $tmp = New-Object byte[] 2048
    $s.ReadTimeout = 4000
    try {
        while (($n = $s.Read($tmp, 0, $tmp.Length)) -gt 0) { $ms.Write($tmp, 0, $n) }
    } catch [System.IO.IOException] {
        if ($ms.Length -lt 1) { $tcp.Close(); throw "Invoke-Raw timeout/error port=$Port $($_.Exception.Message)" }
    }
    $tcp.Close()
    if ($ms.Length -lt 1) { throw "Invoke-Raw empty response port=$Port" }
    return [Text.Encoding]::ASCII.GetString($ms.ToArray())
}
$before = Invoke-Raw $port "GET /chain HTTP/1.1`r`nHost: x`r`nConnection: close`r`n`r`n"
$post = Invoke-Raw $port "POST /block HTTP/1.1`r`nHost: x`r`nContent-Length: 16`r`nConnection: close`r`n`r`n{`"text`":`"pwned`"}"
Write-Host ("POST short-secret " + ($post.Split("`r`n")[0]))
if ($post -notmatch "401") { throw "PE short secret expected 401" }
if ($post -match "pwned" -and $post -match "accepted") { throw "PE short secret appended" }
$after = Invoke-Raw $port "GET /chain HTTP/1.1`r`nHost: x`r`nConnection: close`r`n`r`n"
$bbody = if ($before.Contains("`r`n`r`n")) { $before.Substring($before.IndexOf("`r`n`r`n") + 4) } else { $before }
$abody = if ($after.Contains("`r`n`r`n")) { $after.Substring($after.IndexOf("`r`n`r`n") + 4) } else { $after }
if ($bbody -ne $abody) { throw "PE chain changed after 401" }
Stop-StartedPid $proc
$proc = $null
Write-Host "PASS_AFTER PE short configured secret 401 chain unchanged"

Remove-Item Env:VIRE_API_TOKEN -ErrorAction SilentlyContinue
Remove-Item Env:VIRE_AUTH_TOKEN -ErrorAction SilentlyContinue
$env:VIRE_API_TOKEN = "test-block-token1"
$outLog2 = Join-Path $Data "block-auth-pe-api.log"
$g2 = Start-PeGuest $exe $outLog2 "test-block-token1" $null
$proc2 = $g2.Proc
$port2 = $g2.Port
$none = Invoke-Raw $port2 "POST /block HTTP/1.1`r`nHost: x`r`nContent-Length: 16`r`nConnection: close`r`n`r`n{`"text`":`"none`"}"
$noneLine = ($none.Split("`r`n")[0])
Write-Host ("POST api-token no-bearer " + $noneLine)
if ($none -notmatch "401") { throw "PE VIRE_API_TOKEN write path expected 401 without Bearer raw=$none" }
$wrong = Invoke-Raw $port2 "POST /block HTTP/1.1`r`nHost: x`r`nAuthorization: Bearer wrong-token-16x`r`nContent-Length: 16`r`nConnection: close`r`n`r`n{`"text`":`"wrong`"}"
if ($wrong -notmatch "401") { throw "PE VIRE_API_TOKEN wrong Bearer expected 401" }
Stop-StartedPid $proc2
$proc2 = $null
$null = Read-SharedText $outLog2
Write-Host "PASS_AFTER PE VIRE_API_TOKEN deny-by-default 401 (Windows proof PC execute, not claimed from Linux)"
Write-Host "post-block-auth windows ok"
} finally {
    Stop-StartedPid $proc
    Stop-StartedPid $proc2
}
