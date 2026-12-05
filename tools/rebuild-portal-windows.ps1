# Compile rpc/dev/dashboard guests to native and match Linux portal JSON contracts.
# Linux ELF is not Windows PE proof. CouchStation must compile with pe.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:FCG_API_TOKEN -ErrorAction SilentlyContinue
Remove-Item Env:JWT_SECRET -ErrorAction SilentlyContinue

$AfterSha = (git rev-parse HEAD).Trim()
Write-Host "FAIL_BEFORE at 6693e0e5d78c9df775d0531a39a14a574239cfac: tools/rebuild-portal-windows.ps1 stub exit 1"
Write-Host ("PASS_AFTER expect " + $AfterSha)
Assert-VireCaps $Root

$SelfText = Get-Content -Raw -LiteralPath $PSCommandPath
if ($SelfText -notmatch "Assert-HttpContract") {
    throw "self-check: script is still a stub (no Assert-HttpContract)"
}
$stubTodo = "TODO" + "(VIRE-FINISH-NOW)"
if ($SelfText.Contains($stubTodo)) {
    throw "self-check: finish-now stub still present"
}

$ContractRoot = Join-Path $Root "tests/rebuild/contracts"
$DashDoc = Join-Path $ContractRoot "fcgbds-dashboard-go.json"
$RpcDoc = Join-Path $ContractRoot "rpc-portal-go.json"
$DevAuthDoc = Join-Path $ContractRoot "dev-portal-go-auth.json"
foreach ($doc in @($DashDoc, $RpcDoc, $DevAuthDoc)) {
    if (-not (Test-Path -LiteralPath $doc)) { throw "missing portal JSON $doc" }
}

$OnWindows = Test-VireOnWindows
$VireDll = Get-VireDll $Root
$Stage = Join-Path $Root "data/native-portal-win"
$Dist = Join-Path $Root "data/rebuild-dist"
if (-not (Test-Path -LiteralPath $Dist)) { throw "missing sandbox dist $Dist" }
New-Item -ItemType Directory -Force -Path $Stage | Out-Null
Copy-Item (Join-Path $Root "src/http-client.vire") (Join-Path $Stage "http-client.vire") -Force
Copy-Item (Join-Path $Root "src/rt-crypto.vire") (Join-Path $Stage "rt-crypto.vire") -Force
Copy-Item (Join-Path $Root "src/dist-static.vire") (Join-Path $Stage "dist-static.vire") -Force
Copy-Item (Join-Path $Root "src/portal-jwt.vire") (Join-Path $Stage "portal-jwt.vire") -Force
Copy-Item (Join-Path $Root "tests/rebuild/guests/portal-fail.vire") (Join-Path $Stage "portal-fail.vire") -Force
Copy-Item (Join-Path $Root "tests/rebuild/guests/rpc-portal-go.vire") (Join-Path $Stage "rpc-portal-go.vire") -Force
Copy-Item (Join-Path $Root "tests/rebuild/guests/dev-portal-go.vire") (Join-Path $Stage "dev-portal-go.vire") -Force
Copy-Item (Join-Path $Root "tests/rebuild/guests/fcgbds-dashboard-go.vire") (Join-Path $Stage "fcgbds-dashboard-go.vire") -Force
New-Item -ItemType Directory -Force -Path (Join-Path $Stage "data") | Out-Null
if (Test-Path (Join-Path $Stage "data/rebuild-dist")) { Remove-Item -Recurse -Force (Join-Path $Stage "data/rebuild-dist") }
Copy-Item $Dist (Join-Path $Stage "data/rebuild-dist") -Recurse -Force

function Compile-Portal([string]$Stem) {
    $out = Join-Path $Stage ($Stem + $(if ($OnWindows) { ".exe" } else { ".elf" }))
    $rel = "data/native-portal-win/" + $Stem + ".vire"
    $hex = "data/native-portal-win/" + $Stem + ".hex"
    if ($OnWindows) {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $rel -HexRel $hex -OutPath $out -Pe
        $ascii = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($out))
        if ($ascii.Length -lt 2 -or $ascii.Substring(0, 2) -cne "MZ") { throw "PE missing MZ $out" }
        if ($Stem -ne "portal-fail" -and $ascii -notmatch "ws2_32") { throw "portal PE missing ws2_32 $Stem" }
    } else {
        Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $rel -HexRel $hex -OutPath $out
        Write-Host ("LINUX_ELF_NOT_PE " + $Stem)
    }
    return $out
}

function Assert-CliMatch([string]$Label, $HostRun, $NatRun, [string]$Needle) {
    if ($HostRun.Text -cne $NatRun.Text) {
        throw ("HOST_NATIVE_MISMATCH " + $Label + " host=" + $HostRun.Text + " pe=" + $NatRun.Text)
    }
    if ($Needle -and ($HostRun.Text -notmatch [regex]::Escape($Needle))) {
        throw ("missing " + $Needle + " in " + $Label + " " + $HostRun.Text)
    }
    Write-Host ("HOST_NATIVE_MATCH " + $Label)
}

try {
    $failPath = Compile-Portal "portal-fail"
    $failProc = Start-OwnedProcess -FilePath $failPath -ArgumentList @() -WorkingDirectory $Root
    $fport = Get-ListenPort $failProc
    $mismatch = $false
    try {
        Assert-HttpContract -Port $fport -DocPath $DashDoc -Label "portal-fail"
    } catch {
        $mismatch = $true
        Write-Host ("FAIL_BEFORE portal-fail vs dashboard: " + $_.Exception.Message)
    }
    Stop-OwnedProcessTree $failProc.Id
    if (-not $mismatch) { throw "FAIL_BEFORE expected mismatch" }

    $dash = Compile-Portal "fcgbds-dashboard-go"
    $rpc = Compile-Portal "rpc-portal-go"
    $dev = Compile-Portal "dev-portal-go"

    $hostDash = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/fcgbds-dashboard-go.vire", "-") -WorkingDirectory $Root
    $hDash = Get-ListenPort $hostDash
    $natDash = Start-OwnedProcess -FilePath $dash -ArgumentList @("-") -WorkingDirectory $Root
    $nDash = Get-ListenPort $natDash
    Assert-HttpContract -Port $hDash -DocPath $DashDoc -Label "host-dash"
    Assert-HttpContract -Port $nDash -DocPath $DashDoc -Label "native-dash"
    Write-Host "HOST_NATIVE_MATCH dashboard contract"
    Stop-OwnedProcessTree $hostDash.Id
    Stop-OwnedProcessTree $natDash.Id

    $hostSt = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/fcgbds-dashboard-go.vire", "data/rebuild-dist") -WorkingDirectory $Root
    $hSt = Get-ListenPort $hostSt
    $natSt = Start-OwnedProcess -FilePath $dash -ArgumentList @("data/rebuild-dist") -WorkingDirectory $Root
    $nSt = Get-ListenPort $natSt
    [void](Compare-HostNativeHttp -HostPort $hSt -NatPort $nSt -Method "GET" -Path "/" -WantStatus 200 -WantContains "portal-index")
    [void](Compare-HostNativeHttp -HostPort $hSt -NatPort $nSt -Method "GET" -Path "/about" -WantStatus 200 -WantContains "portal-about")
    [void](Compare-HostNativeHttp -HostPort $hSt -NatPort $nSt -Method "GET" -Path "/defense-reports" -WantStatus 200 -WantContains "defense-reports")
    Write-Host "HOST_NATIVE_MATCH dashboard static"
    Stop-OwnedProcessTree $hostSt.Id
    Stop-OwnedProcessTree $natSt.Id

    $NOW = "1000"
    $hostRpc = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/rpc-portal-go.vire", "9", "listen", "-", $NOW, "-", "-") -WorkingDirectory $Root
    $hRpc = Get-ListenPort $hostRpc
    $natRpc = Start-OwnedProcess -FilePath $rpc -ArgumentList @("9", "listen", "-", $NOW, "-", "-") -WorkingDirectory $Root
    $nRpc = Get-ListenPort $natRpc
    Assert-HttpContract -Port $hRpc -DocPath $RpcDoc -Label "host-rpc"
    Assert-HttpContract -Port $nRpc -DocPath $RpcDoc -Label "native-rpc"
    Write-Host "HOST_NATIVE_MATCH rpc-portal-go contract"
    Stop-OwnedProcessTree $hostRpc.Id
    Stop-OwnedProcessTree $natRpc.Id

    $hTrav = Invoke-OwnedCli -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/rpc-portal-go.vire", "9", "dist-probe", "-", "0", "-", "data/rebuild-dist", "/escape..path") -WorkingDirectory $Root -Stage $Stage
    $nTrav = Invoke-OwnedCli -FilePath $rpc -ArgumentList @("9", "dist-probe", "-", "0", "-", "data/rebuild-dist", "/escape..path") -WorkingDirectory $Root -Stage $Stage
    Assert-CliMatch "rpc dist-probe deny" $hTrav $nTrav "deny"
    $hOkp = Invoke-OwnedCli -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/rpc-portal-go.vire", "9", "dist-probe", "-", "0", "-", "data/rebuild-dist", "/about") -WorkingDirectory $Root -Stage $Stage
    $nOkp = Invoke-OwnedCli -FilePath $rpc -ArgumentList @("9", "dist-probe", "-", "0", "-", "data/rebuild-dist", "/about") -WorkingDirectory $Root -Stage $Stage
    Assert-CliMatch "rpc dist-probe about" $hOkp $nOkp "about.html"

    $SECRET = "fixture-jwt-secret"
    $RPC_PAY = '{"role":"dev","exp":2000}'
    $utf8 = New-Object System.Text.UTF8Encoding $false
    New-Item -ItemType Directory -Force -Path (Join-Path $Root "data") | Out-Null
    [IO.File]::WriteAllText((Join-Path $Root "data/jwt-pay.json"), $RPC_PAY, $utf8)
    [IO.File]::WriteAllText((Join-Path $Stage "data/jwt-pay.json"), $RPC_PAY, $utf8)
    $payArg = "@data/jwt-pay.json"
    $hJwt = Invoke-OwnedCli -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/rpc-portal-go.vire", "9", "jwt-sign", $SECRET, $NOW, "-", "-", "-", $payArg) -WorkingDirectory $Root -Stage $Stage
    $nJwt = Invoke-OwnedCli -FilePath $rpc -ArgumentList @("9", "jwt-sign", $SECRET, $NOW, "-", "-", "-", $payArg) -WorkingDirectory $Root -Stage $Stage
    Assert-CliMatch "rpc jwt-sign" $hJwt $nJwt ""
    $tok = ([string](($hJwt.Text -split "`n")[1])).Trim()
    if (-not $tok) { throw "missing jwt" }
    $seg = $tok.Split(".")
    if ($seg.Length -ne 3) { throw "jwt shape" }
    $p = $seg[1]
    $pad = (4 - ($p.Length % 4)) % 4
    if ($pad -gt 0) { $p = $p + ("=" * $pad) }
    $p = $p.Replace("-", "+").Replace("_", "/")
    $decoded = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($p))
    if ($decoded -cne $RPC_PAY) { throw "jwt decoded payload mismatch" }
    $hVer = Invoke-OwnedCli -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/rpc-portal-go.vire", "9", "jwt-verify", $SECRET, $NOW, "-", "-", $tok) -WorkingDirectory $Root -Stage $Stage
    $nVer = Invoke-OwnedCli -FilePath $rpc -ArgumentList @("9", "jwt-verify", $SECRET, $NOW, "-", "-", $tok) -WorkingDirectory $Root -Stage $Stage
    Assert-CliMatch "rpc jwt-verify" $hVer $nVer "ok"

    $hostOk = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/rpc-portal-go.vire", "9", "listen", $SECRET, $NOW, "-", "-") -WorkingDirectory $Root
    $hOk = Get-ListenPort $hostOk
    $natOk = Start-OwnedProcess -FilePath $rpc -ArgumentList @("9", "listen", $SECRET, $NOW, "-", "-") -WorkingDirectory $Root
    $nOk = Get-ListenPort $natOk
    [void](Compare-HostNativeHttp -HostPort $hOk -NatPort $nOk -Method "GET" -Path "/api/dev/auth" -Cookie ("dev_session=" + $tok) -WantStatus 200 -WantContains '{"ok":true}')
    Write-Host "HOST_NATIVE_MATCH rpc JWT cookie gate"
    Stop-OwnedProcessTree $hostOk.Id
    Stop-OwnedProcessTree $natOk.Id

    $hostRpcSt = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/rpc-portal-go.vire", "9", "listen", "-", $NOW, "-", "data/rebuild-dist") -WorkingDirectory $Root
    $hRpcSt = Get-ListenPort $hostRpcSt
    $natRpcSt = Start-OwnedProcess -FilePath $rpc -ArgumentList @("9", "listen", "-", $NOW, "-", "data/rebuild-dist") -WorkingDirectory $Root
    $nRpcSt = Get-ListenPort $natRpcSt
    [void](Compare-HostNativeHttp -HostPort $hRpcSt -NatPort $nRpcSt -Method "GET" -Path "/" -WantStatus 200 -WantContains "portal-index")
    Write-Host "HOST_NATIVE_MATCH rpc static"
    Stop-OwnedProcessTree $hostRpcSt.Id
    Stop-OwnedProcessTree $natRpcSt.Id

    $hostDev = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/dev-portal-go.vire", "9", "listen", "-", $NOW, "-", "-") -WorkingDirectory $Root
    $hDev = Get-ListenPort $hostDev
    $natDev = Start-OwnedProcess -FilePath $dev -ArgumentList @("9", "listen", "-", $NOW, "-", "-") -WorkingDirectory $Root
    $nDev = Get-ListenPort $natDev
    Assert-HttpContract -Port $hDev -DocPath $DevAuthDoc -Label "host-dev"
    Assert-HttpContract -Port $nDev -DocPath $DevAuthDoc -Label "native-dev"
    $h405 = Invoke-LoopHttp -Port $hDev -Method "POST" -Path "/login"
    $n405 = Invoke-LoopHttp -Port $nDev -Method "POST" -Path "/login"
    if ($h405.Status -ne 405 -or $n405.Status -ne 405 -or $h405.Body -ne $n405.Body) { throw "dev 405 mismatch" }
    Write-Host "HOST_NATIVE_MATCH dev-portal 307/405"
    Stop-OwnedProcessTree $hostDev.Id
    Stop-OwnedProcessTree $natDev.Id

    $DEV_PAY = '{"type":"dev_session","exp":2000}'
    [IO.File]::WriteAllText((Join-Path $Root "data/dev-jwt-pay.json"), $DEV_PAY, $utf8)
    [IO.File]::WriteAllText((Join-Path $Stage "data/dev-jwt-pay.json"), $DEV_PAY, $utf8)
    $devPayArg = "@data/dev-jwt-pay.json"
    $hDevJwt = Invoke-OwnedCli -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/dev-portal-go.vire", "9", "jwt-sign", $SECRET, $NOW, "-", "-", "1", $devPayArg) -WorkingDirectory $Root -Stage $Stage
    $nDevJwt = Invoke-OwnedCli -FilePath $dev -ArgumentList @("9", "jwt-sign", $SECRET, $NOW, "-", "-", "1", $devPayArg) -WorkingDirectory $Root -Stage $Stage
    Assert-CliMatch "dev jwt-sign" $hDevJwt $nDevJwt ""
    $dtok = ([string](($hDevJwt.Text -split "`n")[1])).Trim()
    if (-not $dtok) { throw "missing dev jwt" }
    $hostDevOk = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/dev-portal-go.vire", "9", "listen", $SECRET, $NOW, "-", "-", "1") -WorkingDirectory $Root
    $hDevOk = Get-ListenPort $hostDevOk
    $natDevOk = Start-OwnedProcess -FilePath $dev -ArgumentList @("9", "listen", $SECRET, $NOW, "-", "-", "1") -WorkingDirectory $Root
    $nDevOk = Get-ListenPort $natDevOk
    [void](Compare-HostNativeHttp -HostPort $hDevOk -NatPort $nDevOk -Method "GET" -Path "/api/auth/session" -Cookie ("fcg_dev_portal_session=" + $dtok) -WantStatus 200 -WantContains '{"ok":true}')
    $sessBody = '{"token":"' + $dtok + '"}'
    [void](Compare-HostNativeHttp -HostPort $hDevOk -NatPort $nDevOk -Method "POST" -Path "/api/auth/session" -Body $sessBody -WantStatus 200 -WantContains '{"ok":true}')
    Write-Host "HOST_NATIVE_MATCH dev-portal JWT session"
    Stop-OwnedProcessTree $hostDevOk.Id
    Stop-OwnedProcessTree $natDevOk.Id

    $hostDevSt = Start-OwnedProcess -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "data/native-portal-win/dev-portal-go.vire", "9", "listen", "-", $NOW, "-", "data/rebuild-dist", "1") -WorkingDirectory $Root
    $hDevSt = Get-ListenPort $hostDevSt
    $natDevSt = Start-OwnedProcess -FilePath $dev -ArgumentList @("9", "listen", "-", $NOW, "-", "data/rebuild-dist", "1") -WorkingDirectory $Root
    $nDevSt = Get-ListenPort $natDevSt
    [void](Compare-HostNativeHttp -HostPort $hDevSt -NatPort $nDevSt -Method "GET" -Path "/" -WantStatus 200 -WantContains "portal-index")
    Write-Host "HOST_NATIVE_MATCH dev-portal static"
    Stop-OwnedProcessTree $hostDevSt.Id
    Stop-OwnedProcessTree $natDevSt.Id

    if ($OnWindows) {
        Write-Host ("PASS_AFTER at " + $AfterSha + " host-vs-PE portal JSON")
    } else {
        Write-Host ("LINUX_ELF_NOT_PE pass_after_sha " + $AfterSha)
        Write-Host "CouchStation PE proof: powershell -NoProfile -ExecutionPolicy Bypass -File tools/rebuild-portal-windows.ps1"
        Write-Host ("PASS_AFTER at " + $AfterSha + " host-vs-native portal JSON (ELF, not PE)")
    }
} finally {
    Stop-AllOwnedTrees
}
exit 0
