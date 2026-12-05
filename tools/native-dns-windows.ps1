$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
$env:VIRE_HEADLESS = "1"
$Data = Join-Path $Root "data"
New-Item -ItemType Directory -Force -Path $Data | Out-Null
$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $VireDll)) { throw "missing $VireDll" }
$BaseSha = "e236272cbf2355dbe79b13bc71d18f481da2e5b5"
$AfterSha = (git rev-parse HEAD).Trim()
Write-Output "fail_before_sha $BaseSha"
Write-Output "pass_after_sha $AfterSha"

function Convert-HexToExe([string]$HexPath, [string]$ExePath) {
    $hex = [System.IO.File]::ReadAllText($HexPath).Trim()
    if ($hex.Length -eq 0 -or ($hex.Length % 2) -ne 0) { throw "bad hex $HexPath" }
    $bytes = New-Object byte[] ($hex.Length / 2)
    for ($i = 0; $i -lt $bytes.Length; $i++) {
        $bytes[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
    }
    [System.IO.File]::WriteAllBytes($ExePath, $bytes)
}

function Invoke-Vire {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Args)
    $leaf = [IO.Path]::GetFileName($Args[0])
    $savedBudget = $env:VIRE_BUDGET
    if ($leaf -eq "compile-native.vire" -or $leaf -eq "compiler.vire") {
        $Args = @("--compiler") + $Args
        Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
    }
    try {
        $out = & dotnet exec $VireDll @Args
        $code = $LASTEXITCODE
        if ($null -ne $out) { $out | Write-Host }
        if ($null -eq $code) { return 0 }
        return [int]$code
    } finally {
        if ($savedBudget) { $env:VIRE_BUDGET = $savedBudget }
    }
}

git cat-file -e "$BaseSha^{commit}" 2>$null
if ($LASTEXITCODE -ne 0) {
    git fetch --depth 1 origin $BaseSha
}
$oldLines = @(& git -C $Root show "${BaseSha}:compile-native.vire")
$oldNative = ($oldLines | ForEach-Object { $_ }) -join "`n"
if ($oldNative -match 'nm == "resolve"') { throw "base compile-native already has resolve" }
Write-Output "FAIL_BEFORE at $BaseSha showing resolve is unavailable"

$ProofDll = Get-VireProofDll
$map = Join-Path $Data "vire-dns"
$stubOut = Join-Path $Data "dns-stub.out"
$stubErr = Join-Path $Data "dns-stub.err"
Remove-VireDnsArtifacts $Data
if (Test-Path -LiteralPath $map) { throw "FAIL_BEFORE fixture data/vire-dns still present" }
$dnsProc = $null
try {
$dnsProc = Start-VireDetached -FilePath "dotnet" -ArgumentList @("exec", $ProofDll, "dns-stub", "127.0.0.1:53") -WorkingDirectory $Root -OutLog $stubOut -ErrLog $stubErr
$port = 0
$until = (Get-Date).AddSeconds(8)
while ((Get-Date) -lt $until) {
    if ($dnsProc.HasExited) { throw "dns-stub exited $($dnsProc.ExitCode)" }
    if (Test-Path -LiteralPath $stubOut) {
        $txt = Read-SharedText $stubOut
        if ($txt -match "dns_stub 127\.0\.0\.1:53") { $port = 53; break }
    }
    Start-Sleep -Milliseconds 50
}
if ($port -ne 53) { throw "dns-stub did not bind 127.0.0.1:53" }
if (Test-Path -LiteralPath $map) { throw "dns-stub wrote fixture data/vire-dns" }
Remove-Item Env:VIRE_DNS -ErrorAction SilentlyContinue
Write-Output "dns_stub 127.0.0.1:53 no_fixture"
$check = Test-VireDnsStub -Port 53
Write-Output $check
if ("$check" -notmatch "^stub_selfcheck ok") { throw "stub_selfcheck failed" }
    Copy-Item (Join-Path $Root "tests/native/dns-resolve.vire") (Join-Path $Data "dns-resolve.vire") -Force
    $code = Invoke-Vire "compile-native.vire" "data/dns-resolve.vire" "data/dns-resolve.hex"
    if ($code -ne 0) { throw "compile-native dns-resolve failed" }
    Convert-HexToExe (Join-Path $Data "dns-resolve.hex") (Join-Path $Data "dns-resolve.exe")
    $peBytes = [IO.File]::ReadAllBytes((Join-Path $Data "dns-resolve.exe"))
    $share7 = [byte[]](0x41, 0xb8, 7, 0, 0, 0)
    $pushRbx = [byte[]](0x53, 0x48, 0x89, 0x4d, 0xf8)
    $align88 = [byte[]](0x48, 0x81, 0xec, 0x88, 0, 0, 0, 0x53)
    function IndexOfBytes([byte[]]$hay, [byte[]]$needle) {
        for ($i = 0; $i -le $hay.Length - $needle.Length; $i++) {
            $ok = $true
            for ($j = 0; $j -lt $needle.Length; $j++) {
                if ($hay[$i + $j] -ne $needle[$j]) { $ok = $false; break }
            }
            if ($ok) { return $i }
        }
        return -1
    }
    if ((IndexOfBytes $peBytes $share7) -lt 0) { throw "FAIL_BEFORE PE DNS missing FILE_SHARE 7 (packed r4)" }
    if ((IndexOfBytes $peBytes $pushRbx) -lt 0) { throw "FAIL_BEFORE PE DNS missing push rbx in dns_hostok" }
    if ((IndexOfBytes $peBytes $align88) -lt 0) { throw "FAIL_BEFORE PE DNS rbx frame still sub rsp,0x80 (Win64 RSP misaligned at CreateFileA)" }
    $nsPro = [byte[]](0x55, 0x48, 0x89, 0xe5, 0x48, 0x81, 0xec, 0x88, 0, 0, 0, 0x53, 0x48, 0x8b, 0x05)
    $ns = IndexOfBytes $peBytes $nsPro
    if ($ns -lt 0) { throw "PE missing dns_ns prologue" }
    if ($peBytes[$ns + 22] -ne 0x90 -or $peBytes[$ns + 23] -ne 0xe9) {
        throw ("PE dns_ns still je linux_flag at +22 (syscall reachable) bytes=" + ("{0:x2}{1:x2}" -f $peBytes[$ns+22], $peBytes[$ns+23]))
    }
    $port28 = [byte[]](0x44, 0x89, 0x4d, 0xe0, 0x8b, 0x45, 0x28, 0x89, 0x45, 0xd8)
    $port30 = [byte[]](0x44, 0x89, 0x4d, 0xe0, 0x8b, 0x45, 0x30, 0x89, 0x45, 0xd8)
    if ((IndexOfBytes $peBytes $port30) -lt 0) { throw "PE dns_udp 5th arg not [rbp+0x30]" }
    if ((IndexOfBytes $peBytes $port28) -ge 0) { throw "PE dns_udp still reads [rbp+0x28] (r9 home) as port" }
    $noGt = [byte[]](0x89, 0x45, 0xf0, 0x89, 0x55, 0xe8, 0x31, 0xc0, 0x90, 0x90, 0x90, 0x90)
    if ((IndexOfBytes $peBytes $noGt) -lt 0) { throw "PE resolve still calls GetTickCount with leftover rcx" }
    $bindLoop = [byte[]](0xc6, 0x45, 0xb4, 0x7f, 0xc6, 0x45, 0xb5, 0, 0xc6, 0x45, 0xb6, 0, 0xc6, 0x45, 0xb7, 1)
    if ((IndexOfBytes $peBytes $bindLoop) -lt 0) { throw "PE dns_udp not binding 127.0.0.1" }
    Write-Output "VIRE_DNS_unset_for_pe"
    if ($dnsProc.HasExited) { throw "dns-stub exited $($dnsProc.ExitCode) before host/PE" }
    Write-Output "child_no_fixture stub_alive pid=$($dnsProc.Id)"
    $peLog = Join-Path $Data "native-dns-pe.out"
    $peErr = Join-Path $Data "native-dns-pe.err"
    foreach ($lf in @($peLog, $peErr)) { if (Test-Path $lf) { Remove-Item $lf -Force } }
    $peProc = Start-Process -FilePath (Join-Path $Data "dns-resolve.exe") -WorkingDirectory $Root -PassThru -NoNewWindow -RedirectStandardOutput $peLog -RedirectStandardError $peErr
    if (-not (Wait-VireDetachedExit $peProc 15000)) { Stop-VireProcess $peProc; throw "PE hung 15s" }
    $pe = ""
    if (Test-Path $peLog) { $pe = Get-Content -Raw $peLog }
    $peE = ""
    if (Test-Path $peErr) { $peE = Get-Content -Raw $peErr }
    Write-Output "pe_exit $(Get-VireExitCode $peProc)"
    Write-Output "pe_out $pe"
    Write-Output ("stub_recv " + ((Read-SharedText $stubOut) -split "`n" | Where-Object { $_ -match "dns_stub_recv" } | Select-Object -Last 1))
    if ($peE) { Write-Output "pe_err $peE" }
    $env:VIRE_DNS = "127.0.0.1:53"
    $hostOut = & dotnet exec $VireDll "data/dns-resolve.vire"
    $hostCode = $LASTEXITCODE
    Remove-Item Env:VIRE_DNS -ErrorAction SilentlyContinue
    Write-Output "host_exit $hostCode"
    Write-Output "host_out $hostOut"
    if ("$pe" -notmatch "127.0.0.1") { throw "PE missing 127.0.0.1" }
    if ("$hostOut" -notmatch "127.0.0.1") { throw "host missing 127.0.0.1" }
    Stop-VireProcess $dnsProc
    $dnsProc = $null
    if (Test-Path -LiteralPath $map) { throw "fixture data/vire-dns appeared during proof" }
    $deadLog = Join-Path $Data "native-dns-pe-dead.out"
    $deadErr = Join-Path $Data "native-dns-pe-dead.err"
    foreach ($lf in @($deadLog, $deadErr)) { if (Test-Path $lf) { Remove-Item $lf -Force } }
    $deadProc = Start-Process -FilePath (Join-Path $Data "dns-resolve.exe") -WorkingDirectory $Root -PassThru -NoNewWindow -RedirectStandardOutput $deadLog -RedirectStandardError $deadErr
    if (-not (Wait-VireDetachedExit $deadProc 15000)) { Stop-VireProcess $deadProc; throw "PE dead-port hung 15s" }
    $deadOut = ""
    if (Test-Path $deadLog) { $deadOut = Get-Content -Raw $deadLog }
    Write-Output "pe_dead_exit $(Get-VireExitCode $deadProc)"
    Write-Output "pe_dead_out $deadOut"
    if ("$deadOut" -notmatch "could not resolve") { throw "PE dead port missing could not resolve" }
    Write-Output "PASS_AFTER native DNS loopback 127.0.0.1:53 no fixture"
} finally {
    Stop-VireProcess $dnsProc
}
