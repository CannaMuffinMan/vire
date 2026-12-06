$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:FCG_API_TOKEN -ErrorAction SilentlyContinue
Remove-Item Env:PAYMENTS_ENABLED -ErrorAction SilentlyContinue

$AfterSha = (git rev-parse HEAD).Trim()
Write-Host "FAIL_BEFORE PE unproven (tests/rebuild/FCGBDS-WORKER.md). Fail guests must mismatch contracts."
Write-Host ("expect host==native fcgbds-go sessionId and worker-go at " + $AfterSha)
Assert-VireCaps $Root

$OnWindows = Test-VireOnWindows
$VireDll = Get-VireDll $Root
$Stage = Join-Path $Root "data/native-fcgbds-worker-win"
$ContractHttp = Join-Path $Root "tests/rebuild/contracts/fcgbds-go.json"
$ContractWorker = Join-Path $Root "tests/rebuild/contracts/worker-go.json"
$FailHttp = Join-Path $Root "tests/rebuild/fail-before-fcgbds.vire"
$FailWorker = Join-Path $Root "tests/rebuild/fail-before-worker.vire"
$GoodHttp = Join-Path $Root "guest-fcgbds.vire"
$GoodWorker = Join-Path $Root "guest-worker.vire"
foreach ($p in @($ContractHttp, $ContractWorker, $FailHttp, $FailWorker, $GoodHttp, $GoodWorker)) {
    if (-not (Test-Path -LiteralPath $p)) { throw "missing $p" }
}
New-Item -ItemType Directory -Force -Path $Stage | Out-Null
Copy-Item $FailHttp (Join-Path $Stage "fail-before-fcgbds.vire") -Force
Copy-Item $FailWorker (Join-Path $Stage "fail-before-worker.vire") -Force
Copy-Item $GoodHttp (Join-Path $Stage "guest-fcgbds.vire") -Force
Copy-Item $GoodWorker (Join-Path $Stage "guest-worker.vire") -Force

function Compile-Fcgbds([string]$Stem) {
    $ext = $(if ($OnWindows) { ".exe" } else { ".elf" })
    $out = Join-Path $Stage ($Stem + $ext)
    $rel = "data/native-fcgbds-worker-win/" + $Stem + ".vire"
    $hex = "data/native-fcgbds-worker-win/" + $Stem + ".hex"
    if ($OnWindows) {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $rel -HexRel $hex -OutPath $out -Pe
    } else {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $rel -HexRel $hex -OutPath $out
    }
    return $out
}

function Invoke-FcgbdsHttp {
    param(
        [Parameter(Mandatory = $true)][int]$Port,
        [Parameter(Mandatory = $true)][string]$Method,
        [Parameter(Mandatory = $true)][string]$Path,
        [string]$Send = ""
    )
    $payload = if ($null -eq $Send) { [byte[]]@() } else { [Text.Encoding]::UTF8.GetBytes($Send) }
    $sb = New-Object Text.StringBuilder
    [void]$sb.Append("$Method $Path HTTP/1.1`r`nHost: 127.0.0.1`r`nConnection: close`r`n")
    if ($Method -eq "POST" -or $Method -eq "PUT" -or $Method -eq "PATCH") {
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
    if ($split -lt 0) { throw "missing header terminator bytes=$($raw.Length) text=$text" }
    $start = $text.Substring(0, $split)
    $body = $text.Substring($split + 4)
    $status = [int]($start.Split(" ")[1])
    $headers = @{}
    foreach ($line in ($start -split "`r`n")) {
        if ($line -match "^([^:]+):\s*(.*)$") {
            $headers[$Matches[1].ToLower()] = $Matches[2].Trim()
        }
    }
    return @{ Status = $status; Body = $body; Headers = $headers }
}

function Convert-JsonPlain($obj, $volatile) {
    if ($null -eq $obj) { return $null }
    if ($obj -is [string] -or $obj -is [bool] -or $obj -is [int] -or $obj -is [long] -or $obj -is [double] -or $obj -is [decimal]) {
        return $obj
    }
    if ($obj -is [System.Collections.IList] -and -not ($obj -is [string])) {
        $list = New-Object System.Collections.Generic.List[object]
        foreach ($item in @($obj)) { [void]$list.Add((Convert-JsonPlain $item $volatile)) }
        return $list
    }
    $h = @{}
    foreach ($p in $obj.PSObject.Properties) {
        if ($volatile -contains $p.Name) { continue }
        $h[$p.Name] = Convert-JsonPlain $p.Value $volatile
    }
    return $h
}

function Assert-JsonSubset($got, $want, [string]$Path) {
    if ($want -is [hashtable]) {
        if ($got -isnot [hashtable]) { throw "$Path want object got $got" }
        foreach ($k in $want.Keys) {
            if (-not $got.ContainsKey($k)) { throw "$Path missing key $k" }
            Assert-JsonSubset $got[$k] $want[$k] ($Path + "." + $k)
        }
        return
    }
    if ($want -is [System.Collections.IList] -and -not ($want -is [string])) {
        $gjson = ($got | ConvertTo-Json -Compress -Depth 20)
        $wjson = ($want | ConvertTo-Json -Compress -Depth 20)
        if ($gjson -cne $wjson) { throw "$Path list got $gjson want $wjson" }
        return
    }
    if ($want -is [bool] -or $got -is [bool]) {
        if ([bool]$got -ne [bool]$want) { throw "$Path field $got want $want" }
        return
    }
    if ("$got" -cne "$want") { throw "$Path field $got want $want" }
}

function Assert-FcgbdsContract {
    param(
        [Parameter(Mandatory = $true)][int]$Port,
        [Parameter(Mandatory = $true)][string]$Label,
        [switch]$HostSide
    )
    $doc = Get-Content -Raw $ContractHttp | ConvertFrom-Json
    $volatile = @()
    if ($doc.volatile_fields) { $volatile = @($doc.volatile_fields) }
    $mismatches = New-Object System.Collections.Generic.List[string]
    foreach ($c in $doc.cases) {
        if ($HostSide -and $c.native_only) {
            Write-Host ("case $Label " + $c.name + " skipped on host (native_only)")
            continue
        }
        $method = "GET"
        if ($c.method) { $method = [string]$c.method }
        $send = ""
        if (($method -eq "POST" -or $method -eq "PUT" -or $method -eq "PATCH") -and $c.PSObject.Properties["body"] -and $null -ne $c.body) {
            $send = [string]$c.body
        }
        $got = Invoke-FcgbdsHttp -Port $Port -Method $method -Path $c.path -Send $send
        Write-Host ("case $Label " + $c.name + " status " + $got.Status)
        if ($got.Status -ne [int]$c.status) {
            [void]$mismatches.Add("$($c.name) status $($got.Status) want $($c.status)")
        }
        if ($c.headers) {
            foreach ($hp in $c.headers.PSObject.Properties) {
                $hk = $hp.Name.ToLower()
                $gv = ""
                if ($got.Headers.ContainsKey($hk)) { $gv = [string]$got.Headers[$hk] }
                if ($gv.ToLower() -cne ([string]$hp.Value).ToLower()) {
                    [void]$mismatches.Add("$($c.name) header $hk got=$gv want=$($hp.Value)")
                }
            }
        }
        $stripped = $got.Body.Trim()
        $hasFields = $false
        if ($c.PSObject.Properties["body_fields"] -and $null -ne $c.body_fields) { $hasFields = $true }
        if ($c.PSObject.Properties["body"] -and -not $hasFields) {
            if ($stripped -cne ([string]$c.body).Trim()) {
                [void]$mismatches.Add("$($c.name) body got $stripped want $($c.body)")
            }
        }
        if ($hasFields) {
            try {
                $parsed = $stripped | ConvertFrom-Json
                $plain = Convert-JsonPlain $parsed $volatile
                $want = Convert-JsonPlain $c.body_fields @()
                Assert-JsonSubset $plain $want $c.name
            } catch {
                [void]$mismatches.Add("$($c.name) json $($_.Exception.Message) body=$stripped")
            }
            if ($c.absent_fields) {
                $parsedObj = $stripped | ConvertFrom-Json
                foreach ($absf in @($c.absent_fields)) {
                    if ($parsedObj.PSObject.Properties[$absf]) {
                        [void]$mismatches.Add("$($c.name) unexpected field $absf")
                    }
                }
            }
        }
    }
    if ($mismatches.Count -gt 0) {
        throw ("CONTRACT_MISMATCH $Label " + ($mismatches -join "; "))
    }
    Write-Host "CONTRACT_MATCH $Label"
}

function Assert-HostNativePair([int]$HostPort, [int]$NatPort) {
    $doc = Get-Content -Raw $ContractHttp | ConvertFrom-Json
    $volatile = @()
    if ($doc.volatile_fields) { $volatile = @($doc.volatile_fields) }
    $mismatches = New-Object System.Collections.Generic.List[string]
    foreach ($c in $doc.cases) {
        if ($c.native_only) { continue }
        $method = "GET"
        if ($c.method) { $method = [string]$c.method }
        $send = ""
        if (($method -eq "POST" -or $method -eq "PUT" -or $method -eq "PATCH") -and $c.PSObject.Properties["body"] -and $null -ne $c.body) {
            $send = [string]$c.body
        }
        $h = Invoke-FcgbdsHttp -Port $HostPort -Method $method -Path $c.path -Send $send
        $n = Invoke-FcgbdsHttp -Port $NatPort -Method $method -Path $c.path -Send $send
        Write-Host ("pair " + $c.name + " host " + $h.Status + " native " + $n.Status)
        if ($h.Status -ne $n.Status) {
            [void]$mismatches.Add("$($c.name) status host $($h.Status) native $($n.Status)")
        }
        foreach ($hk in @("content-type", "cache-control")) {
            $hv = ""; $nv = ""
            if ($h.Headers.ContainsKey($hk)) { $hv = [string]$h.Headers[$hk] }
            if ($n.Headers.ContainsKey($hk)) { $nv = [string]$n.Headers[$hk] }
            if ($hv.ToLower() -cne $nv.ToLower()) {
                [void]$mismatches.Add("$($c.name) header $hk host $hv native $nv")
            }
        }
        try {
            $hj = Convert-JsonPlain ($h.Body.Trim() | ConvertFrom-Json) $volatile
            $nj = Convert-JsonPlain ($n.Body.Trim() | ConvertFrom-Json) $volatile
            Assert-JsonSubset $hj $nj ($c.name + ".host")
            Assert-JsonSubset $nj $hj ($c.name + ".native")
        } catch {
            if ($h.Body.Trim() -cne $n.Body.Trim()) {
                [void]$mismatches.Add("$($c.name) body host $($h.Body) native $($n.Body) err=$($_.Exception.Message)")
            }
        }
    }
    if ($mismatches.Count -gt 0) {
        throw ("HOST_NATIVE_MISMATCH " + ($mismatches -join "; "))
    }
    Write-Host "HOST_NATIVE_MATCH fcgbds-go"
}

function Assert-WorkerCases {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$PrefixArgs,
        [Parameter(Mandatory = $true)][string]$Label
    )
    $doc = Get-Content -Raw $ContractWorker | ConvertFrom-Json
    $mismatches = New-Object System.Collections.Generic.List[string]
    foreach ($c in $doc.cases) {
        $args = New-Object System.Collections.Generic.List[string]
        foreach ($a in @($PrefixArgs)) { if ($null -ne $a) { [void]$args.Add([string]$a) } }
        if ($c.args) {
            foreach ($a in @($c.args)) { [void]$args.Add([string]$a) }
        }
        Remove-Item Env:PAYMENTS_ENABLED -ErrorAction SilentlyContinue
        if ($c.PSObject.Properties["env"] -and $null -ne $c.env) {
            foreach ($ep in $c.env.PSObject.Properties) {
                Set-Item -Path ("Env:" + $ep.Name) -Value ([string]$ep.Value)
            }
        }
        $got = Invoke-OwnedCli -FilePath $FilePath -ArgumentList $args.ToArray() -WorkingDirectory $Root -Stage $Stage
        Remove-Item Env:PAYMENTS_ENABLED -ErrorAction SilentlyContinue
        $lines = @()
        foreach ($ln in @($got.Text -split "`n")) {
            $t = $ln.TrimEnd("`r")
            if ($t.Trim()) { $lines += $t }
        }
        Write-Host ("$Label " + $c.name + " exit " + $got.Code)
        if ([int]$got.Code -ne [int]$c.exit) {
            [void]$mismatches.Add("$Label $($c.name) exit $($got.Code) want $($c.exit)")
        }
        $want = @($c.stderr_lines)
        $idx = 0
        foreach ($w in $want) {
            $found = $false
            while ($idx -lt $lines.Count) {
                if ($lines[$idx] -ceq [string]$w) {
                    $found = $true
                    $idx = $idx + 1
                    break
                }
                $idx = $idx + 1
            }
            if (-not $found) {
                [void]$mismatches.Add("$Label $($c.name) missing line $w in $($lines -join '|')")
            }
        }
    }
    if ($mismatches.Count -gt 0) {
        throw ("WORKER_MISMATCH $Label " + ($mismatches -join "; "))
    }
    Write-Host "WORKER_MATCH $Label"
}

function Assert-ReservedPorts([string]$NativePath) {
    foreach ($port in @(7099, 8778)) {
        $n = Invoke-OwnedCli -FilePath $NativePath -ArgumentList @("$port") -WorkingDirectory $Root -Stage $Stage
        $h = Invoke-OwnedCli -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-fcgbds-worker-win/guest-fcgbds.vire", "$port") -WorkingDirectory $Root -Stage $Stage
        Write-Host ("native port $port exit " + $n.Code)
        Write-Host ("host port $port exit " + $h.Code)
        if ($n.Text -notmatch "refusing reserved port") { throw "native missing refuse line port $port $($n.Text)" }
        if ($h.Text -notmatch "refusing reserved port") { throw "host missing refuse line port $port $($h.Text)" }
        if ([int]$n.Code -ne 1 -or [int]$h.Code -ne 1) { throw "reserved port $port exit not 1" }
    }
}

try {
    $failPath = Compile-Fcgbds "fail-before-fcgbds"
    $failProc = Start-OwnedProcess -FilePath $failPath -ArgumentList @() -WorkingDirectory $Root
    $fport = Get-ListenPort $failProc
    $mismatch = $false
    try {
        Assert-FcgbdsContract -Port $fport -Label "fail-before"
    } catch {
        $mismatch = $true
        Write-Host ("FAIL_BEFORE fcgbds " + $_.Exception.Message)
    }
    Stop-OwnedProcessTree $failProc.Id
    if (-not $mismatch) { throw "FAIL_BEFORE expected fcgbds contract mismatch" }

    $wFail = $false
    try {
        Assert-WorkerCases -FilePath (Compile-Fcgbds "fail-before-worker") -PrefixArgs @() -Label "fail-before"
    } catch {
        $wFail = $true
        Write-Host ("FAIL_BEFORE worker " + $_.Exception.Message)
    }
    if (-not $wFail) { throw "FAIL_BEFORE expected worker contract mismatch" }

    $natHttp = Compile-Fcgbds "guest-fcgbds"
    $natWorker = Compile-Fcgbds "guest-worker"

    $hostProc = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-fcgbds-worker-win/guest-fcgbds.vire") -WorkingDirectory $Root
    $hport = Get-ListenPort $hostProc
    $natProc = Start-OwnedProcess -FilePath $natHttp -ArgumentList @() -WorkingDirectory $Root
    $nport = Get-ListenPort $natProc
    Assert-FcgbdsContract -Port $hport -Label "host" -HostSide
    Assert-FcgbdsContract -Port $nport -Label "native"
    Assert-HostNativePair $hport $nport
    Stop-OwnedProcessTree $hostProc.Id
    Stop-OwnedProcessTree $natProc.Id

    Assert-ReservedPorts $natHttp
    Assert-WorkerCases -FilePath $natWorker -PrefixArgs @() -Label "native"
    Assert-WorkerCases -FilePath "dotnet" -PrefixArgs @("exec", $VireDll, "data/native-fcgbds-worker-win/guest-worker.vire") -Label "host"

    if (-not $OnWindows) { throw "LINUX_ELF_NOT_PE" }
    Write-Host ("PASS_AFTER at " + $AfterSha + " host vs native fcgbds-go sessionId and worker-go")
} finally {
    Stop-AllOwnedTrees
}
exit 0
