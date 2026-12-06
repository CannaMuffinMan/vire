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
$hex = Join-Path $Data "gen1-cap.pe.hex"
$pe = Join-Path $Data "gen1-cap.pe"
if (Test-Path $hex) { Remove-Item -Force $hex }
dotnet exec $dll --compiler compile-native.vire data/compile-native.vire data/gen1-cap.pe.hex pe
if ($LASTEXITCODE -ne 0) { throw "gen1 PE compile failed" }
$raw = [IO.File]::ReadAllText($hex).Trim()
if ($raw.Length -eq 0 -or ($raw.Length % 2) -ne 0) { throw "bad hex $hex" }
$bytes = New-Object byte[] ($raw.Length / 2)
for ($i = 0; $i -lt $bytes.Length; $i++) {
    $bytes[$i] = [Convert]::ToByte($raw.Substring($i * 2, 2), 16)
}
[IO.File]::WriteAllBytes($pe, $bytes)
$n = (Get-Item $pe).Length
Write-Output "gen1_pe_bytes $n cap $Cap"
if ($n -gt $Cap) { throw "FAIL gen1 PE $n > $Cap" }
Write-Output "PASS_AFTER gen1 PE <= $Cap"
