$ErrorActionPreference = "Stop"
$env:UseSharedCompilation = "false"
$env:MSBUILDDISABLENODEREUSE = "1"
$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = "1"
try { dotnet build-server shutdown | Out-Null } catch { }
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:FCG_API_TOKEN -ErrorAction SilentlyContinue
$env:VIRE_HEADLESS = "1"
$Data = Join-Path $Root "data"
New-Item -ItemType Directory -Force -Path $Data | Out-Null
Get-ChildItem -LiteralPath $Root -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -match '^\.(exe|dll|pdb)$' } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }
Remove-Item -ErrorAction SilentlyContinue -Force (Join-Path $Root "g1.exe")
$Log = Join-Path $Data "couchstation-windows-all.log"
$Head = (git rev-parse HEAD).Trim()
$Stamp = Get-Date -Format "yyyy-MM-ddTHH:mm:ssK"
$Results = New-Object System.Collections.Generic.List[string]
$ExitCodes = New-Object System.Collections.Generic.List[string]
function Log([string]$msg) {
    $line = "$(Get-Date -Format o) $msg"
    Add-Content -LiteralPath $Log -Value $line
    Write-Host $line
}
Set-Content -LiteralPath $Log -Value "couchstation-windows-all start $Stamp"
Log "head_sha $Head"
Log "VIRE_BUDGET unset (do not export 5000000)"
Log "Defender: not touched. Reboot: not requested."
$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
$fail = 0
$script:FailTails = New-Object System.Collections.Generic.List[string]
function After-Child {
    Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
    Remove-Item Env:FCG_API_TOKEN -ErrorAction SilentlyContinue
    Remove-Item Env:FCG_BLOCK_TOKEN -ErrorAction SilentlyContinue
}
function Get-UserKeysSnapshot {
    $dirs = New-Object System.Collections.Generic.List[string]
    if ($env:APPDATA) { [void]$dirs.Add((Join-Path $env:APPDATA "Microsoft\Crypto\Keys")) }
    if ($env:LOCALAPPDATA) { [void]$dirs.Add((Join-Path $env:LOCALAPPDATA "Microsoft\Crypto\Keys")) }
    $n = 0
    $i = 0
    while ($i -lt $dirs.Count) {
        $d = $dirs[$i]
        $i = $i + 1
        if (-not (Test-Path -LiteralPath $d)) { continue }
        $n = $n + @(Get-ChildItem -LiteralPath $d -File -ErrorAction SilentlyContinue).Count
    }
    return $n
}
function Write-ProofLog([string]$msg) {
    Add-Content -LiteralPath $script:ProofLog -Value $msg
}
function Get-ProofTail([string]$Path, [int]$N = 30) {
    if (-not (Test-Path -LiteralPath $Path)) { return "(no log $Path)" }
    $lines = Get-Content -LiteralPath $Path
    if ($null -eq $lines) { return "(empty log)" }
    if ($lines -is [string]) { return [string]$lines }
    $start = $lines.Count - $N
    if ($start -lt 0) { $start = 0 }
    return ($lines[$start..($lines.Count - 1)] -join "`n")
}
function Run-Proof([string]$Name, [scriptblock]$Body) {
    $script:CurrentProof = $Name
    $script:LastCommand = $Name
    $script:ProofLog = Join-Path $Data ("couchstation-" + $Name + ".log")
    Set-Content -LiteralPath $script:ProofLog -Value "BEGIN $Name sha $Head"
    Log "BEGIN $Name sha $Head log $($script:ProofLog)"
    $keysBefore = Get-UserKeysSnapshot
    try {
        & $Body
        $keysAfter = Get-UserKeysSnapshot
        if ($keysAfter -ne $keysBefore) {
            throw ("UserKeys $keysBefore -> $keysAfter after $Name")
        }
        Log "PASS $Name sha $Head exit 0"
        $script:Results.Add("PASS $Name exit 0")
        $script:ExitCodes.Add("$Name 0")
        Write-ProofLog "PASS $Name sha $Head exit 0"
    } catch {
        $script:fail = 1
        $code = 1
        if ($_.Exception.Message -match "exit (\d+)") { $code = [int]$Matches[1] }
        if ($code -eq 0) { $code = 1 }
        $err = $_.Exception.Message
        Log "FAIL $Name sha $Head exit $code err $err"
        $script:Results.Add("FAIL $Name exit $code")
        $script:ExitCodes.Add("$Name $code")
        Write-ProofLog "FAILING_COMMAND $($script:LastCommand)"
        Write-ProofLog "EXIT $code"
        Write-ProofLog "EXCEPTION $err"
        if ($_.Exception.ToString()) { Write-ProofLog $_.Exception.ToString() }
        $tail = Get-ProofTail $script:ProofLog 30
        $fence = ([string][char]96) * 3
        $script:FailTails.Add(("## FAIL " + $Name + "`n`n" + $fence + "`n" + $tail + "`n" + $fence + "`n"))
    } finally {
        After-Child
    }
}
function Require-Script([string]$Rel) {
    $path = Join-Path $Root $Rel
    if (-not (Test-Path $path)) { throw "missing required $Rel (must not skip)" }
}
function Stop-ProcessTree([int]$Id) {
    try { & taskkill.exe /PID $Id /T /F | Out-Null } catch { }
    try { Stop-Process -ErrorAction SilentlyContinue -Id $Id -Force } catch { }
}
function Run-Script([string]$Rel, [int]$TimeoutSec = 0) {
    $path = Join-Path $Root $Rel
    Require-Script $Rel
    $script:LastCommand = "powershell -NoProfile -File $path"
    Write-ProofLog "COMMAND $($script:LastCommand)"
    if ($TimeoutSec -le 0) {
        if ($Rel -match "selfhost") { $TimeoutSec = 2400 } else { $TimeoutSec = 900 }
    }
    $outLog = Join-Path $Data ("couchstation-" + $script:CurrentProof + "-child.log")
    $errLog = $outLog + ".err"
    $p = Start-Process -FilePath "powershell" -ArgumentList @("-NoProfile","-File",$path) -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $outLog -RedirectStandardError $errLog
    $null = $p.Handle
    if (-not $p.WaitForExit($TimeoutSec * 1000)) {
        Stop-ProcessTree $p.Id
        throw "$Rel wall timeout ${TimeoutSec}s"
    }
    $p.WaitForExit()
    $outText = ""
    $errText = ""
    $fsOut = $null
    try {
        if (Test-Path -LiteralPath $outLog) {
            $fsOut = [IO.File]::Open($outLog, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $outText = (New-Object IO.StreamReader($fsOut)).ReadToEnd()
        }
    } finally { if ($fsOut) { $fsOut.Dispose() } }
    try {
        if (Test-Path -LiteralPath $errLog) {
            $fsErr = [IO.File]::Open($errLog, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            try { $errText = (New-Object IO.StreamReader($fsErr)).ReadToEnd() } finally { $fsErr.Dispose() }
        }
    } catch { }
    if ($outText) { Write-Host $outText }
    if ($errText) { Write-Host $errText }
    if (-not $p.HasExited) { throw "$Rel ERROR process still running after WaitForExit" }
    $codeObj = $p.ExitCode
    if ($null -eq $codeObj) { throw "$Rel ERROR unknown exit code" }
    $code = [int]$codeObj
    $combined = $outText + "`n" + $errText
    Write-ProofLog "CHILD_STDOUT"
    Write-ProofLog $outText
    Write-ProofLog "CHILD_STDERR"
    Write-ProofLog $errText
    Write-ProofLog "CHILD_EXIT $code"
    if ($code -ne 0) { throw "$Rel exit $code cmd $($script:LastCommand)" }
    if ($combined -notmatch "PASS_AFTER|HOST_NATIVE_MATCH|\bPASS\b") {
        throw "$Rel exit 0 missing PASS/FAIL marker cmd $($script:LastCommand)"
    }
}

function Test-HarnessExitGuard {
    $probe = Join-Path $Data "harness-nopass.ps1"
    Set-Content -LiteralPath $probe -Value "Write-Host silent-ok`nexit 0"
    $p = Start-Process -FilePath "powershell" -ArgumentList @("-NoProfile","-File",$probe) -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $Data "harness-nopass.out") -RedirectStandardError (Join-Path $Data "harness-nopass.err")
    $null = $p.Handle
    if (-not $p.WaitForExit(15000)) { Stop-ProcessTree $p.Id; throw "harness probe wall timeout" }
    $p.WaitForExit()
    if ($null -eq $p.ExitCode) { throw "ERROR unknown exit code" }
    $text = ""
    if (Test-Path (Join-Path $Data "harness-nopass.out")) { $text = [IO.File]::ReadAllText((Join-Path $Data "harness-nopass.out")) }
    if ($p.ExitCode -eq 0 -and $text -notmatch "PASS_AFTER|HOST_NATIVE_MATCH|\bPASS\b") {
        Log "harness_guard: null-safe ExitCode=$($p.ExitCode); missing PASS marker treated as FAIL"
    } else {
        throw "harness guard expected missing PASS marker"
    }
    $caught = $false
    try { Run-Script "data/harness-nopass.ps1" } catch {
        if ("$($_.Exception.Message)" -match "missing PASS/FAIL marker") { $caught = $true } else { throw }
    }
    if (-not $caught) { throw "Run-Script must FAIL scripts that exit 0 with no PASS/FAIL marker" }
    Log "harness_exit_guard_ok Handle+WaitForExit+unknown-null+PASS marker"
}
function Convert-HexToExe([string]$HexPath, [string]$ExePath) {
    Convert-VireHexToFile $HexPath $ExePath
}

Run-Proof "ps51-parse" { Run-Script "tools/check-ps51-parse.ps1" }
Run-Proof "harness-exit-guard" { Test-HarnessExitGuard }

Run-Proof "dotnet-build" {
    dotnet build (Join-Path $Root "vire.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "build failed" }
    if (-not (Test-Path $VireDll)) { throw "missing $VireDll" }
    dotnet build (Join-Path $Root "tools/VireProof/VireProof.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "vire-proof build failed" }
}

Run-Proof "win-probe-t" { Run-Script "tools/win-probe-t.ps1" }

Run-Proof "windows-host-csproj" { Run-Script "tools/windows-host-csproj-windows.ps1" }

Run-Proof "win-probe-tls" { Run-Script "tools/win-probe-tls.ps1" }

Run-Proof "dotnet-test" {
    Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
    dotnet test (Join-Path $Root "tests/Vire.Tests/Vire.Tests.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed" }
}

Run-Proof "native-selfhost-handoff" {
    Require-Script "tools/native-selfhost-handoff.ps1"
    Run-Script "tools/native-selfhost-handoff.ps1"
}

Run-Proof "pe-selfhost-gen1-eq-gen2-x3" {
    $i = 0
    while ($i -lt 3) {
        $i = $i + 1
        Run-Script "tools/native-selfhost-proof.ps1"
        Log "selfhost_run $i sha $Head"
    }
}

Run-Proof "native-net-windows" { Run-Script "tools/native-net-windows.ps1" }
Run-Proof "rebuild-fcgcpa-windows" { Run-Script "tools/rebuild-fcgcpa-windows.ps1" }
Run-Proof "rebuild-fcgbds-worker-windows" { Run-Script "tools/rebuild-fcgbds-worker-windows.ps1" }
Run-Proof "json-prove-windows" { Run-Script "tools/json-prove-windows.ps1" }
Run-Proof "crypto-prove-windows" { Run-Script "tools/crypto-prove-windows.ps1" }
Run-Proof "pg-prove-windows" { Run-Script "tools/pg-prove-windows.ps1" }
Run-Proof "pg-tls-prove-windows" { Run-Script "tools/pg-tls-prove-windows.ps1" }
Run-Proof "pg-scram-plus-windows" { Run-Script "tools/pg-scram-plus-windows.ps1" }
Run-Proof "pg-peercert-windows" { Run-Script "tools/pg-peercert-windows.ps1" }
Run-Proof "fuzz-windows" { Run-Script "tools/fuzz-windows.ps1" }

Run-Proof "pe-json-map-fault-90" {
    $exe = Join-Path $Data "json-map.exe"
    Copy-Item (Join-Path $Root "tests/fuzz/findings/native-pe-json-map.vire") (Join-Path $Data "json-map.vire") -Force
    $script:LastCommand = "Compile-VireNative compile-native.vire data/json-map.vire data/json-map.hex pe"
    Write-ProofLog "COMMAND $($script:LastCommand)"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/json-map.vire" -HexRel "data/json-map.hex" -OutPath $exe -Pe
    $out = & $exe
    $text = if ($null -eq $out) { "" } else { ($out | Out-String).Trim() }
    Log "pe_json_map_stdout $text"
    Write-ProofLog "STDOUT $text"
    if ($text -notmatch '"a"') { throw "json-map PE stdout missing map; host expects {`"a`": 2}" }
}

Run-Proof "pe-parse-array-fault-90" {
    $exe = Join-Path $Data "parse-array.exe"
    Copy-Item (Join-Path $Root "tests/fuzz/findings/native-pe-parse-array.vire") (Join-Path $Data "parse-array.vire") -Force
    $script:LastCommand = "Compile-VireNative compile-native.vire data/parse-array.vire data/parse-array.hex pe"
    Write-ProofLog "COMMAND $($script:LastCommand)"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/parse-array.vire" -HexRel "data/parse-array.hex" -OutPath $exe -Pe
    $code = 0
    & $exe
    $code = $LASTEXITCODE
    Log "pe_parse_array_exit $code"
    Write-ProofLog "PE_EXIT $code"
    if ($code -ne 0) { throw "parse-array PE exit $code cmd $($script:LastCommand)" }
}

Run-Proof "native-forms" { Run-Script "tools/native-forms.ps1" }

Run-Proof "native-json-parse-windows" { Run-Script "tools/native-json-parse-windows.ps1" }
Run-Proof "rebuild-sop-proxy-windows" { Run-Script "tools/rebuild-sop-proxy-windows.ps1" }
Run-Proof "rebuild-portal-windows" { Run-Script "tools/rebuild-portal-windows.ps1" }
Run-Proof "native-dns-windows" { Run-Script "tools/native-dns-windows.ps1" }
Run-Proof "pe-windows-gaps-check" {
    $py = Join-Path $Root "tools/pe-windows-gaps-check.py"
    if (-not (Test-Path $py)) { throw "missing tools/pe-windows-gaps-check.py" }
    $r4 = (Get-Content -Raw (Join-Path $Root "src/rt-net-r4-blob.txt")).Trim()
    if ($r4 -notmatch "41b807000000") { throw "FAIL_BEFORE packed r4 DNS CreateFileA share is not 7" }
    if ($r4 -notmatch "5348894df8") { throw "FAIL_BEFORE packed r4 dns_hostok missing push rbx" }
}
Run-Proof "rebuild-chain-limits-windows" { Run-Script "tools/rebuild-chain-limits-windows.ps1" }
Run-Proof "post-block-auth-windows" { Run-Script "tools/post-block-auth-windows.ps1" }
Run-Proof "rebuild-fcgbds-heartbeat-windows" { Run-Script "tools/rebuild-fcgbds-heartbeat-windows.ps1" }
Run-Proof "redis-tls-prove-windows" { Run-Script "tools/redis-tls-prove-windows.ps1" }
Run-Proof "aes-gcm-windows" { Run-Script "tools/aes-gcm-windows.ps1" }
Run-Proof "rebuild-headers-windows" { Run-Script "tools/rebuild-headers-windows.ps1" }
Run-Proof "rebuild-obs-listen-windows" { Run-Script "tools/rebuild-obs-listen-windows.ps1" }
Run-Proof "rebuild-proxy-windows" { Run-Script "tools/rebuild-proxy-windows.ps1" }
Run-Proof "tls-server-windows" { Run-Script "tools/tls-server-windows.ps1" }
Run-Proof "pbkdf2-windows" { Run-Script "tools/pbkdf2-windows.ps1" }
Run-Proof "apigo-ws-windows" { Run-Script "tools/apigo-ws-windows.ps1" }
Run-Proof "rebuild-proxy-ws-windows" { Run-Script "tools/rebuild-proxy-ws-windows.ps1" }
Run-Proof "tls-schannel-windows" { Run-Script "tools/tls-schannel-windows.ps1" }
Run-Proof "pg-redis-tls-windows" { Run-Script "tools/pg-redis-tls-windows.ps1" }
Run-Proof "listen-ws-windows" { Run-Script "tools/listen-ws-windows.ps1" }
Run-Proof "ws-refuse-windows" { Run-Script "tools/ws-refuse-windows.ps1" }
Run-Proof "proxy-reply-windows" { Run-Script "tools/proxy-reply-windows.ps1" }
Run-Proof "listen-recv0-windows" { Run-Script "tools/listen-recv0-windows.ps1" }

Run-Proof "session-prove-pe" {
    $src = Join-Path $Root "session-prove.vire"
    if (-not (Test-Path $src)) { throw "missing session-prove.vire" }
    Copy-Item $src (Join-Path $Data "session-prove.vire") -Force
    $hex = Join-Path $Data "session-prove.hex"
    if (Test-Path $hex) { Remove-Item -Force $hex }
    $script:LastCommand = "Compile-VireNative compile-native.vire data/session-prove.vire data/session-prove.hex pe"
    Write-ProofLog "COMMAND $($script:LastCommand)"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/session-prove.vire" -HexRel "data/session-prove.hex" -OutPath (Join-Path $Data "session-prove.exe") -Pe
    $peOut = ((& (Join-Path $Data "session-prove.exe") | Out-String) -replace "`r", "").Trim()
    $hostOut = ((& dotnet exec $VireDll $src | Out-String) -replace "`r", "").Trim()
    if ($peOut -ne $hostOut) { throw "session-prove host vs PE stdout mismatch" }
    Log "session_prove_host_native_match"
}

Log "summary_head $Head fail=$fail log=$Log"
Log "=== PASS/FAIL (every proof ran; none skipped) ==="
$i = 0
while ($i -lt $Results.Count) {
    Log $Results[$i]
    $i = $i + 1
}
Log "=== exit codes ==="
$i = 0
while ($i -lt $ExitCodes.Count) {
    Log ("exit " + $ExitCodes[$i])
    $i = $i + 1
}
$Md = Join-Path $Data "couchstation-windows-all-results.md"
$mdLines = New-Object System.Collections.Generic.List[string]
$mdLines.Add("# CouchStation Windows all results")
$mdLines.Add("")
$mdLines.Add("head_sha $Head")
$mdLines.Add("stamp $Stamp")
$mdLines.Add("fail $fail")
$mdLines.Add("")
$mdLines.Add("| proof | result |")
$mdLines.Add("|---|---|")
$i = 0
while ($i -lt $Results.Count) {
    $mdLines.Add("| " + $Results[$i] + " | " + $ExitCodes[$i] + " |")
    $i = $i + 1
}
$mdLines.Add("")
$mdLines.Add("Full log: data/couchstation-windows-all.log")
$mdLines.Add("")
$i = 0
while ($i -lt $script:FailTails.Count) {
    $mdLines.Add($script:FailTails[$i])
    $i = $i + 1
}
Set-Content -LiteralPath $Md -Value ($mdLines -join "`n")
Log "results_markdown $Md"
if ($fail -ne 0) { exit 1 }
Write-Host "couchstation-windows-all ok. PE proof lives only on this Windows PC."
Write-Host "results $Md"
exit 0
