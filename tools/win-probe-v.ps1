$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
$After = (git rev-parse HEAD).Trim()
Write-Host "probe_sha $After"
Write-Host "probe_os $([Environment]::OSVersion.VersionString)"
Write-Host "probe_ps $($PSVersionTable.PSVersion)"
$fail = 0
function Item([string]$Name, [scriptblock]$Body) {
    $errFile = Join-Path $Root ("data/win-probe-v-" + $Name + ".err")
    try {
        & $Body 2> $errFile
        $err = ""
        if (Test-Path -LiteralPath $errFile) { $err = (Get-Content -Raw -LiteralPath $errFile) }
        if ($err) { Write-Host ("stderr_" + $Name + " " + ([string]($err -replace '\s+', ' ')).Trim()) }
        Write-Host "PASS $Name"
    } catch {
        $script:fail = 1
        Write-Host "FAIL $Name $($_.Exception.Message)"
        if (Test-Path -LiteralPath $errFile) {
            Write-Host ("stderr_" + $Name + " " + ([string]((Get-Content -Raw -LiteralPath $errFile) -replace '\s+', ' ')).Trim())
        }
    }
}

New-Item -ItemType Directory -Force -Path (Join-Path $Root "data") | Out-Null
$VireDll = Get-VireDll $Root
$OnWindows = Test-VireOnWindows

Item "caps" { Assert-VireCaps $Root }

Item "rpc_compile_without_uses_exit1" {
    $bare = Join-Path $Root "data/probe-rpc-bare.vire"
    $text = (Get-Content -Raw (Join-Path $Root "tests/rebuild/guests/rpc-portal-go.vire")).Replace("listen with 18080", "listen with 0")
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [IO.File]::WriteAllText($bare, $text, $utf8)
    if (Test-Path (Join-Path $Root "data/http-client.vire")) { Remove-Item -Force (Join-Path $Root "data/http-client.vire") }
    $hex = Join-Path $Root "data/probe-rpc-bare.hex"
    if (Test-Path $hex) { Remove-Item -Force $hex }
    $bareArgs = New-Object System.Collections.Generic.List[string]
    [void]$bareArgs.Add("exec")
    [void]$bareArgs.Add($VireDll)
    [void]$bareArgs.Add("--compiler")
    [void]$bareArgs.Add("compile-native.vire")
    [void]$bareArgs.Add("data/probe-rpc-bare.vire")
    [void]$bareArgs.Add("data/probe-rpc-bare.hex")
    $p = Start-Process -FilePath "dotnet" -ArgumentList $bareArgs.ToArray() -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $Root "data/probe-rpc-bare.out") -RedirectStandardError (Join-Path $Root "data/probe-rpc-bare.err2")
    $code = Get-ChildExitCode $p
    $out = ""
    if (Test-Path (Join-Path $Root "data/probe-rpc-bare.out")) { $out = [IO.File]::ReadAllText((Join-Path $Root "data/probe-rpc-bare.out")) }
    if ($code -eq 0) { throw "expected compile exit 1, got 0 $out" }
    if ($out -notmatch "could not read http-client.vire") { throw "missing fail-before needle $out" }
}

Item "rpc_compile_with_uses" {
    Get-ChildItem -LiteralPath (Join-Path $Root "src") -Filter "*.vire" | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path (Join-Path $Root "data") $_.Name) -Force
    }
    $out = Join-Path $Root "data/probe-rpc-ok.exe"
    if (-not $OnWindows) { $out = Join-Path $Root "data/probe-rpc-ok.elf" }
    if ($OnWindows) {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/probe-rpc-bare.vire" -HexRel "data/probe-rpc-ok.hex" -OutPath $out -Pe
    } else {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/probe-rpc-bare.vire" -HexRel "data/probe-rpc-ok.hex" -OutPath $out
    }
    if (-not (Test-Path $out)) { throw "missing $out" }
}

Item "chain_pe_or_elf_shape" {
    $vire = (Get-Content -Raw (Join-Path $Root "guest-chain.vire")).Replace("listen with 18080", "listen with 0")
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [IO.File]::WriteAllText((Join-Path $Root "data/probe-chain.vire"), $vire, $utf8)
    $out = Join-Path $Root $(if ($OnWindows) { "data/probe-chain.exe" } else { "data/probe-chain.elf" })
    if ($OnWindows) {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/probe-chain.vire" -HexRel "data/probe-chain.hex" -OutPath $out -Pe
    } else {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/probe-chain.vire" -HexRel "data/probe-chain.hex" -OutPath $out
    }
    $bytes = [IO.File]::ReadAllBytes($out)
    $ascii = [Text.Encoding]::ASCII.GetString($bytes)
    if ($OnWindows) {
        if ($bytes[0] -ne 0x4d -or $bytes[1] -ne 0x5a) { throw "missing MZ" }
        if ($ascii -notmatch "GetEnvironmentVariableA") { throw "missing GetEnvironmentVariableA" }
    } else {
        if ($bytes[0] -ne 0x7f) { throw "missing ELF" }
    }
    if ($ascii -notmatch "FCG_BLOCK_TOKEN") { throw "missing FCG_BLOCK_TOKEN" }
    if ($ascii -notmatch "unauthorized") { throw "missing unauthorized" }
}

Item "session_prove_compile" {
    Copy-Item (Join-Path $Root "session-prove.vire") (Join-Path $Root "data/session-prove.vire") -Force
    $out = Join-Path $Root $(if ($OnWindows) { "data/session-prove.exe" } else { "data/session-prove.elf" })
    if ($OnWindows) {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/session-prove.vire" -HexRel "data/session-prove.hex" -OutPath $out -Pe
    } else {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/session-prove.vire" -HexRel "data/session-prove.hex" -OutPath $out
    }
}

Item "unauth_not_json_401" {
    $exe = Join-Path $Root $(if ($OnWindows) { "data/probe-chain.exe" } else { "data/probe-chain.elf" })
    if (-not (Test-Path $exe)) { throw "missing $exe" }
    New-Item -ItemType Directory -Force -Path (Join-Path $Root "data/chain") | Out-Null
    Copy-Item (Join-Path $Root "data/rebuild/chain/head.json") (Join-Path $Root "data/chain/head.json") -Force
    Copy-Item (Join-Path $Root "data/rebuild/chain/000001.json") (Join-Path $Root "data/chain/000001.json") -Force
    $env:FCG_BLOCK_TOKEN = "test-block-token1"
    $chainOut = Join-Path $Root "data/probe-chain.out"
    $p = Start-Process -FilePath $exe -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $chainOut -RedirectStandardError (Join-Path $Root "data/probe-chain.err")
    $owned = $p.Id
    $port = 0
    $i = 0
    while ($i -lt 80) {
        $i = $i + 1
        $t = Read-SharedText $chainOut
        if ($t -match "listening on 127.0.0.1:(\d+)") { $port = [int]$Matches[1]; break }
        Start-Sleep -Milliseconds 50
    }
    if ($port -lt 1) {
        try { Stop-Process -Id $owned -Force -ErrorAction SilentlyContinue } catch { }
        $null = $p.WaitForExit(8000)
        throw "no listen"
    }
    try {
        $got = Invoke-VireHttpRequest -Port $port -Method "POST" -Path "/block" -Send "not-json"
        if ($got.Status -ne 401) { throw "unauth got $($got.Status) $($got.Body)" }
        $ok = Invoke-VireHttpRequest -Port $port -Method "POST" -Path "/block" -Send "not-json" -Authorization "Bearer test-block-token1"
        if ($ok.Status -ne 400) { throw "authed not-json got $($ok.Status) $($ok.Body)" }
    } finally {
        try { Stop-Process -Id $owned -Force -ErrorAction SilentlyContinue } catch { }
        $null = $p.WaitForExit(8000)
        $w = 0
        while ($w -lt 40) {
            try {
                [void][IO.File]::ReadAllText($chainOut)
                break
            } catch {
                Start-Sleep -Milliseconds 50
                $w = $w + 1
            }
        }
        Remove-Item Env:FCG_BLOCK_TOKEN -ErrorAction SilentlyContinue
    }
}

Item "session-prove-pe" {
    Copy-Item (Join-Path $Root "session-prove.vire") (Join-Path $Root "data/session-prove.vire") -Force
    $out = Join-Path $Root $(if ($OnWindows) { "data/session-prove.exe" } else { "data/session-prove.elf" })
    if ($OnWindows) {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/session-prove.vire" -HexRel "data/session-prove.hex" -OutPath $out -Pe
    } else {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/session-prove.vire" -HexRel "data/session-prove.hex" -OutPath $out
    }
    $peRun = Invoke-OwnedCli -FilePath $out -ArgumentList @() -WorkingDirectory $Root -Stage (Join-Path $Root "data")
    $hostRun = Invoke-OwnedCli -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "session-prove.vire") -WorkingDirectory $Root -Stage (Join-Path $Root "data")
    if (([string]$peRun.Text).Trim() -ne ([string]$hostRun.Text).Trim()) { throw "session-prove host vs PE stdout mismatch" }
}

function Run-LaneScript([string]$Rel, [int]$TimeoutMs) {
    $path = Join-Path $Root $Rel
    if (-not (Test-Path -LiteralPath $path)) { throw "missing $Rel" }
    $stamp = [IO.Path]::GetFileNameWithoutExtension($Rel)
    $outLog = Join-Path $Root ("data/win-probe-v-extra-" + $stamp + ".out")
    $errLog = Join-Path $Root ("data/win-probe-v-extra-" + $stamp + ".err")
    $shell = "powershell"
    if (-not (Get-Command powershell -ErrorAction SilentlyContinue)) { $shell = "pwsh" }
    $runArgs = New-Object System.Collections.Generic.List[string]
    [void]$runArgs.Add("-NoProfile")
    [void]$runArgs.Add("-File")
    [void]$runArgs.Add($path)
    $p = Start-Process -FilePath $shell -ArgumentList $runArgs.ToArray() -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $outLog -RedirectStandardError $errLog
    $code = Get-OwnedExitCode $p -TimeoutMs $TimeoutMs
    if ($code -ne 0) {
        $t = (Read-SharedText $outLog) + "`n" + (Read-SharedText $errLog)
        throw "$Rel exit $code $t"
    }
}

Item "rebuild-fcgcpa" { Run-LaneScript "tools/rebuild-fcgcpa-windows.ps1" 2400000 }
Item "post-block-auth" { Run-LaneScript "tools/post-block-auth-windows.ps1" 2400000 }
Item "rebuild-portal" { Run-LaneScript "tools/rebuild-portal-windows.ps1" 900000 }
Item "rebuild-sop-proxy" { Run-LaneScript "tools/rebuild-sop-proxy-windows.ps1" 900000 }
Item "rebuild-proxy" { Run-LaneScript "tools/rebuild-proxy-windows.ps1" 900000 }
Item "rebuild-proxy-ws" { Run-LaneScript "tools/rebuild-proxy-ws-windows.ps1" 900000 }
Item "apigo-ws" { Run-LaneScript "tools/apigo-ws-windows.ps1" 900000 }

Write-Host "PROBE_DONE fail=$fail"
if ($fail -ne 0) { exit 1 }
exit 0
