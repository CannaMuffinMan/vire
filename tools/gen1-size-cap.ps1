# Host-emit gen1 PE. Fail if the file is over the hard cap. Do not raise 999424.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
$Cap = 999424
$Data = Join-Path $Root "data"
$Src = Join-Path $Data "src"
New-Item -ItemType Directory -Force -Path $Src | Out-Null
$dll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $dll)) {
    dotnet build vire.csproj -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }
}
Copy-Item (Join-Path $Root "compile-native.vire") (Join-Path $Data "compile-native.vire") -Force
Get-ChildItem (Join-Path $Root "src") -File | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $Src $_.Name) -Force
}
$pe = Join-Path $Data "gen1-cap.pe"
if (Test-Path $pe) { Remove-Item -Force $pe }
dotnet exec $dll --compiler compile-native.vire data/compile-native.vire data/gen1-cap.pe pe
if ($LASTEXITCODE -ne 0) { throw "gen1 PE compile failed" }
$bytes = [IO.File]::ReadAllBytes($pe)
if ($bytes.Length -lt 2 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { throw "gen1 PE is not MZ" }
$n = (Get-Item $pe).Length
Write-Output "gen1_pe_bytes $n cap $Cap"
if ($n -gt $Cap) { throw "FAIL gen1 PE $n > $Cap" }
Write-Output "PASS_AFTER gen1 PE <= $Cap"
