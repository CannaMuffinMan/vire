$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:VIRE_DNS -ErrorAction SilentlyContinue
$env:VIRE_HEADLESS = "1"
$Data = Join-Path $Root "data"
New-Item -ItemType Directory -Force -Path $Data | Out-Null
$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $VireDll)) { throw "missing $VireDll" }
$map = Join-Path $Data "vire-dns"
if (Test-Path -LiteralPath $map) { Remove-Item -LiteralPath $map -Force }
Copy-Item (Join-Path $Root "tests/native/dns-public.vire") (Join-Path $Data "dns-public.vire") -Force
$compile = & dotnet exec $VireDll --compiler compile-native.vire data/dns-public.vire data/dns-public.hex
$code = $LASTEXITCODE
if ($null -ne $compile) { $compile | Write-Host }
if ($code -ne 0) { throw "compile-native dns-public failed" }
$hex = [System.IO.File]::ReadAllText((Join-Path $Data "dns-public.hex")).Trim()
$bytes = New-Object byte[] ($hex.Length / 2)
for ($i = 0; $i -lt $bytes.Length; $i++) {
    $bytes[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
}
$exe = Join-Path $Data "dns-public.exe"
[System.IO.File]::WriteAllBytes($exe, $bytes)
if (Test-Path -LiteralPath $map) { throw "public DNS must not use data/vire-dns" }
$hostLines = @(& dotnet exec $VireDll "data/dns-public.vire")
$hostCode = $LASTEXITCODE
$hostOut = $hostLines -join "`n"
Write-Output "host_exit $hostCode"
Write-Output "host_out"
Write-Output $hostOut
$peLog = Join-Path $Data "native-dns-public-pe.out"
$peErr = Join-Path $Data "native-dns-public-pe.err"
foreach ($lf in @($peLog, $peErr)) { if (Test-Path $lf) { Remove-Item $lf -Force } }
$peProc = Start-Process -FilePath $exe -WorkingDirectory $Root -PassThru -NoNewWindow -RedirectStandardOutput $peLog -RedirectStandardError $peErr
if (-not $peProc.WaitForExit(20000)) { try { $peProc.Kill() } catch {} ; throw "PE public DNS hung 20s" }
$pe = ""
if (Test-Path $peLog) { $pe = Get-Content -Raw $peLog }
Write-Output "pe_exit $($peProc.ExitCode)"
Write-Output "pe_out $pe"
function Test-PublicDns([string]$text, [string]$who) {
    $lines = @($text -split "`r?`n" | Where-Object { $_ -ne "" })
    if ($lines.Count -lt 2) { throw "$who expected an address and an error" }
    if ($lines[0] -notmatch '^[0-9A-Fa-f:.]+$' -or ($lines[0] -notmatch '\.' -and $lines[0] -notmatch ':')) {
        throw "$who address $($lines[0])"
    }
    if ($lines[1] -ne "no such name") { throw "$who error $($lines[1])" }
    if ($text -match "nx-missed") { throw "$who missed NXDOMAIN" }
}
Test-PublicDns "$hostOut" "host"
Test-PublicDns "$pe" "PE"
Write-Output "HOST_PE_PUBLIC_OK"
Write-Output "native_dns_public_windows ok"
