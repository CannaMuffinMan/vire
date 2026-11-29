# Lane T: harness logs, PS 5.1 hex decode, json-map/parse-array compile.
$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$Log = Join-Path $Root "data/win-probe-t.log"
New-Item -ItemType Directory -Force -Path (Join-Path $Root "data") | Out-Null
function P([string]$m) {
    Add-Content -LiteralPath $Log -Value $m
    Write-Host $m
}
Set-Content -LiteralPath $Log -Value "win-probe-t start"
P ("ps_version " + $PSVersionTable.PSVersion.ToString())
P ("head " + ((git rev-parse HEAD).Trim()))
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")

$fail = 0
function Item([string]$Name, [scriptblock]$Body) {
    try {
        & $Body
        P "PASS $Name"
    } catch {
        $script:fail = 1
        P ("FAIL $Name " + $_.Exception.Message)
        P $_.Exception.ToString()
    }
}

Item "hex_setvalue" {
    $tinyHex = Join-Path $Root "data/win-probe-t.hex"
    $tinyOut = Join-Path $Root "data/win-probe-t.bin"
    [IO.File]::WriteAllText($tinyHex, "4d5a9000")
    Convert-VireHexToFile $tinyHex $tinyOut
    $fs = [IO.File]::OpenRead($tinyOut)
    $b0 = $fs.ReadByte(); $b1 = $fs.ReadByte(); $fs.Dispose()
    if ($b0 -ne 0x4d -or $b1 -ne 0x5a) { throw "mz $b0 $b1" }
}

Item "quote_spaces" {
    $line = ConvertTo-ProcessArguments @("exec", "C:\Program Files\vire.dll")
    if ($line -notlike '*"C:\Program Files\vire.dll"*') { throw "quoted line $line" }
}

$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $VireDll)) {
    P "FAIL missing vire.dll"
    Write-Host "FAIL win-probe-t missing vire.dll"
    exit 1
}

Item "json-map-compile" {
    Copy-Item (Join-Path $Root "tests/fuzz/findings/native-pe-json-map.vire") (Join-Path $Root "data/win-probe-t-map.vire") -Force
    $out = Join-Path $Root "data/win-probe-t-map.exe"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/win-probe-t-map.vire" -HexRel "data/win-probe-t-map.hex" -OutPath $out -Pe
    if (-not (Test-Path $out)) { throw "missing exe" }
}

Item "parse-array-compile" {
    Copy-Item (Join-Path $Root "tests/fuzz/findings/native-pe-parse-array.vire") (Join-Path $Root "data/win-probe-t-arr.vire") -Force
    $out = Join-Path $Root "data/win-probe-t-arr.exe"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/win-probe-t-arr.vire" -HexRel "data/win-probe-t-arr.hex" -OutPath $out -Pe
    if (-not (Test-Path $out)) { throw "missing exe" }
}

Item "json-map-run" {
    $exe = Join-Path $Root "data/win-probe-t-map.exe"
    $text = ((& $exe | Out-String) -replace '\s', '').Trim()
    P "json-map-stdout $text"
    if ($text -ne '{"a":2}') { throw "stdout $text" }
}

Item "parse-array-run" {
    $exe = Join-Path $Root "data/win-probe-t-arr.exe"
    & $exe
    if ($LASTEXITCODE -ne 0) { throw "exit $LASTEXITCODE" }
}

Item "proof-log-shape" {
    $all = Get-Content -Raw (Join-Path $Root "tools/couchstation-windows-all.ps1")
    if ($all -notmatch "FAILING_COMMAND") { throw "missing FAILING_COMMAND" }
    if ($all -notmatch "Get-ProofTail") { throw "missing Get-ProofTail" }
    if ($all -match '\$bytes\[\$i\]\s*=') { throw "Byte indexer still in couchstation-windows-all" }
}

if ($fail -ne 0) {
    P "FAIL win-probe-t"
    Write-Host "FAIL win-probe-t"
    exit 1
}
P "PASS_AFTER win-probe-t"
Write-Host "PASS_AFTER win-probe-t"
exit 0
