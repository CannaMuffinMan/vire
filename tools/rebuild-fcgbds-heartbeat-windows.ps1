# Host-vs-native PE proof for fcgbds-go JSON heartbeat sessionId (sidecar guest).
# guest-fcgbds.vire is proven by tools/rebuild-fcgbds-worker-windows.ps1.
# Linux ELF is not Windows PE proof. This agent does not run CouchStation PE.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:FCG_API_TOKEN -ErrorAction SilentlyContinue

$AfterSha = (git rev-parse HEAD).Trim()
Write-Host "FAIL_BEFORE query-only heartbeat guest vs tests/rebuild/contracts/fcgbds-heartbeat.json"
Write-Host ("PASS_AFTER expect " + $AfterSha + " heartbeat sessionId host==native")
Assert-VireCaps $Root

$OnWindows = Test-VireOnWindows
$VireDll = Get-VireDll $Root
$Stage = Join-Path $Root "data/native-fcgbds-heartbeat-win"
$Contract = Join-Path $Root "tests/rebuild/contracts/fcgbds-heartbeat.json"
$FailGuest = Join-Path $Root "tests/rebuild/guests/fcgbds-heartbeat-fail.vire"
$GoodGuest = Join-Path $Root "tests/rebuild/guests/fcgbds-heartbeat.vire"
foreach ($p in @($Contract, $FailGuest, $GoodGuest)) {
    if (-not (Test-Path -LiteralPath $p)) { throw "missing $p" }
}
New-Item -ItemType Directory -Force -Path $Stage | Out-Null
Copy-Item $FailGuest (Join-Path $Stage "fcgbds-heartbeat-fail.vire") -Force
Copy-Item $GoodGuest (Join-Path $Stage "fcgbds-heartbeat.vire") -Force

function Compile-Heartbeat([string]$Stem) {
    $ext = $(if ($OnWindows) { ".exe" } else { ".elf" })
    $out = Join-Path $Stage ($Stem + $ext)
    $rel = "data/native-fcgbds-heartbeat-win/" + $Stem + ".vire"
    $hex = "data/native-fcgbds-heartbeat-win/" + $Stem + ".hex"
    if ($OnWindows) {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $rel -HexRel $hex -OutPath $out -Pe
    } else {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $rel -HexRel $hex -OutPath $out
    }
    return $out
}

function Invoke-HeartbeatHttp {
    param(
        [Parameter(Mandatory = $true)][int]$Port,
        [Parameter(Mandatory = $true)][string]$Method,
        [Parameter(Mandatory = $true)][string]$Path,
        [string]$Send = ""
    )
    $payload = if ($null -eq $Send) { [byte[]]@() } else { [Text.Encoding]::UTF8.GetBytes($Send) }
    $sb = New-Object Text.StringBuilder
    [void]$sb.Append("$Method $Path HTTP/1.1`r`nHost: 127.0.0.1`r`nConnection: close`r`n")
    if ($Method -eq "POST") {
        [void]$sb.Append("Content-Type: application/json`r`nContent-Length: $($payload.Length)`r`n")
    }
    [void]$sb.Append("`r`n")
    $head = [Text.Encoding]::ASCII.GetBytes($sb.ToString())
    $wire = New-Object byte[] ($head.Length + $payload.Length)
    [Array]::Copy($head, 0, $wire, 0, $head.Length)
    if ($payload.Length -gt 0) { [Array]::Copy($payload, 0, $wire, $head.Length, $payload.Length) }
    $tcp = New-Object System.Net.Sockets.TcpClient
    $tcp.ReceiveTimeout = 8000
    $tcp.SendTimeout = 8000
    $tcp.Connect("127.0.0.1", $Port)
    $st = $tcp.GetStream()
    $st.Write($wire, 0, $wire.Length)
    $st.Flush()
    $raw = Read-VireHttpStream $st
    try { $tcp.Close() } catch { }
    $text = [Text.Encoding]::UTF8.GetString($raw)
    $split = $text.IndexOf("`r`n`r`n")
    $add = 4
    if ($split -lt 0) { $split = $text.IndexOf("`n`n"); $add = 2 }
    if ($split -lt 0) { throw "missing header terminator bytes=$($raw.Length) text=$text" }
    $start = $text.Substring(0, $split)
    $body = $text.Substring($split + $add)
    $status = [int]($start.Split(" ")[1])
    return @{ Status = $status; Body = $body }
}

function Assert-Heartbeat([int]$Port, [string]$Label) {
    $doc = Get-Content -Raw $Contract | ConvertFrom-Json
    $bad = @($doc.cases | Where-Object { [int]$_.status -eq 400 })
    $n = 0
    while ($n -lt 20) {
        $n = $n + 1
        foreach ($c in $bad) {
            $got = Invoke-HeartbeatHttp -Port $Port -Method $c.method -Path $c.path -Send $c.body
            if ($got.Status -ne 400) { throw "$Label 400-replay $n $($c.name) status $($got.Status) body $($got.Body)" }
            if ($got.Body -notmatch "sessionId is required") { throw "$Label 400-replay $n $($c.name) body $($got.Body)" }
        }
    }
    foreach ($c in $doc.cases) {
        $got = Invoke-HeartbeatHttp -Port $Port -Method $c.method -Path $c.path -Send $c.body
        if ($got.Status -ne [int]$c.status) {
            throw "$Label $($c.name) status $($got.Status) want $($c.status) body $($got.Body)"
        }
        $json = $got.Body | ConvertFrom-Json
        foreach ($prop in $c.body_fields.PSObject.Properties) {
            $name = $prop.Name
            $want = $prop.Value
            if ($want -is [PSCustomObject]) {
                foreach ($inner in $want.PSObject.Properties) {
                    $gv = $json.$name.($inner.Name)
                    $wv = $inner.Value
                    if ($wv -is [bool] -or "$wv" -eq "True" -or "$wv" -eq "False") {
                        if ([bool]$gv -ne [bool]$wv) { throw "$Label $($c.name) field $name.$($inner.Name)=$gv want $wv" }
                    } else {
                        if ("$gv" -cne "$wv") { throw "$Label $($c.name) field $name.$($inner.Name)=$gv want $wv" }
                    }
                }
            } elseif ($want -is [bool] -or "$want" -eq "True" -or "$want" -eq "False") {
                if ([bool]$json.$name -ne [bool]$want) { throw "$Label $($c.name) field $name=$($json.$name) want $want" }
            } else {
                if ("$($json.$name)" -cne "$want") { throw "$Label $($c.name) field $name=$($json.$name) want $want" }
            }
        }
        Write-Host "case $Label $($c.name) status $($got.Status)"
    }
}

try {
    $failExe = Compile-Heartbeat "fcgbds-heartbeat-fail"
    $failProc = Start-OwnedProcess -FilePath $failExe -ArgumentList @() -WorkingDirectory $Root
    $fport = Get-ListenPort $failProc
    $mismatch = $false
    try {
        Assert-Heartbeat $fport "fail-before"
    } catch {
        $mismatch = $true
        Write-Host ("FAIL_BEFORE heartbeat-fail " + $_.Exception.Message)
    }
    Stop-OwnedProcessTree $failProc.Id
    if (-not $mismatch) { throw "FAIL_BEFORE expected heartbeat-fail mismatch" }

    $exe = Compile-Heartbeat "fcgbds-heartbeat"
    $hostProc = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-fcgbds-heartbeat-win/fcgbds-heartbeat.vire") -WorkingDirectory $Root
    $hport = Get-ListenPort $hostProc
    Assert-Heartbeat $hport "host"
    $natProc = Start-OwnedProcess -FilePath $exe -ArgumentList @() -WorkingDirectory $Root
    $nport = Get-ListenPort $natProc
    Assert-Heartbeat $nport "pe"
    Stop-OwnedProcessTree $hostProc.Id
    Stop-OwnedProcessTree $natProc.Id
    Write-Host "HOST_NATIVE_MATCH fcgbds-heartbeat sessionId"
    Write-Host ("PASS_AFTER at " + $AfterSha + " replay tests/rebuild/contracts/fcgbds-heartbeat.json host vs native")
} finally {
    Stop-AllOwnedTrees
}
exit 0
