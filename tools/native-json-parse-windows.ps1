$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
$env:VIRE_HEADLESS = "1"
$Data = Join-Path $Root "data"
$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $VireDll)) { throw "missing $VireDll" }
Remove-Item Env:VIRE_API_TOKEN -ErrorAction SilentlyContinue
Remove-Item Env:VIRE_AUTH_TOKEN -ErrorAction SilentlyContinue
$FailBlob = "6e969fc2e9c94f537bad69b948e56670096c2a1b"
$curBlob = (Get-Content -Raw (Join-Path $Root "src/rt-net-json-blob.txt")).Trim()
git cat-file -e "$FailBlob^{commit}" 2>$null
if ($LASTEXITCODE -eq 0) {
    $oldBlob = (git show "${FailBlob}:src/rt-net-json-blob.txt").Trim()
    if ($curBlob -eq $oldBlob) { throw "FAIL_BEFORE json blob still $FailBlob" }
}
Write-Host "FAIL_BEFORE json blob moved past $FailBlob"

function Compile-Native($Src, $Stem) {
    $dest = Join-Path $Data "$Stem.vire"
    $srcFull = [IO.Path]::GetFullPath($Src)
    $destFull = [IO.Path]::GetFullPath($dest)
    if ($srcFull -ne $destFull) {
        Copy-Item -LiteralPath $Src -Destination $dest -Force
    }
    $exe = Join-Path $Data "$Stem.exe"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel "data/$Stem.vire" -HexRel "data/$Stem.hex" -OutPath $exe -Pe
    return [string]$exe
}

Write-Host "Windows proof PC PE json/parse"
$parseExe = Compile-Native (Join-Path $Root "tests/fuzz/findings/native-pe-json-map.vire") "json-map-pe"
$parseOut = & $parseExe
if ($LASTEXITCODE -ne 0) { throw "json-map PE exit $LASTEXITCODE" }
$norm = (($parseOut | Out-String) -replace '\s', '').Trim()
if ($norm -ne '{"a":2}') { throw "json-map PE got $parseOut" }
Write-Host "json_map_pe_ok $parseOut"

$arrSrc = Join-Path $Data "parse-round.vire"
Set-Content -LiteralPath $arrSrc -Value "define main`n  say (json with (parse with `"[1,true,null]`"))`nend`n"
$arrExe = Compile-Native $arrSrc "parse-round-pe"
$arrOut = & $arrExe
if ($LASTEXITCODE -ne 0) { throw "parse-round PE exit $LASTEXITCODE" }
$arrNorm = (($arrOut | Out-String) -replace '\s', '').Trim()
if ($arrNorm -ne '[1,true,null]') { throw "parse-round PE got $arrOut" }
Write-Host "parse_round_pe_ok $arrOut"

$objSrc = Join-Path $Data "parse-obj-pe.vire"
Set-Content -LiteralPath $objSrc -Value @'
define main
  say (json with (parse with "{\"a\":1}"))
end
'@
$objExe = Compile-Native $objSrc "parse-obj-pe"
$objOut = & $objExe
if ($LASTEXITCODE -ne 0) { throw "parse-obj PE exit $LASTEXITCODE" }
$objNorm = (($objOut | Out-String) -replace '\s', '').Trim()
if ($objNorm -ne '{"a":1}') { throw "parse-obj PE got $objOut" }
Write-Host "parse_obj_pe_ok $objOut"

$escSrc = Join-Path $Data "parse-esc-pe.vire"
Set-Content -LiteralPath $escSrc -Value @'
define main
  say (json with (parse with "\"hi\\n\""))
end
'@
$escExe = Compile-Native $escSrc "parse-esc-pe"
$escOut = & $escExe
if ($LASTEXITCODE -ne 0) { throw "parse-esc PE exit $LASTEXITCODE" }
$escNorm = (($escOut | Out-String) -replace '\s', '').Trim()
if ($escNorm -ne '"hi\n"') { throw "parse-esc PE got $escOut" }
Write-Host "parse_esc_pe_ok $escOut"

$nestSrc = Join-Path $Data "parse-nest-pe.vire"
Set-Content -LiteralPath $nestSrc -Value @'
define main
  say (json with (parse with "{\"n\":{\"x\":[1,2]}}"))
end
'@
$nestExe = Compile-Native $nestSrc "parse-nest-pe"
$nestOut = & $nestExe
if ($LASTEXITCODE -ne 0) { throw "parse-nest PE exit $LASTEXITCODE" }
$nestNorm = (($nestOut | Out-String) -replace '\s', '').Trim()
if ($nestNorm -ne '{"n":{"x":[1,2]}}') { throw "parse-nest PE got $nestOut" }
Write-Host "parse_nest_pe_ok $nestOut"

$listenExe = Compile-Native (Join-Path $Root "tests/rebuild/guests/listen-parse.vire") "listen-parse-pe"
$outFile = Join-Path $Data "listen-parse-pe.out"
$hostOut = Join-Path $Data "listen-parse-host.out"
$proc = Start-Process -FilePath $listenExe -WorkingDirectory $Root -NoNewWindow -RedirectStandardOutput $outFile -PassThru
$hostProc = Start-Process -FilePath "dotnet" -ArgumentList @("exec", $VireDll, "tests/rebuild/guests/listen-parse.vire") -WorkingDirectory $Root -NoNewWindow -RedirectStandardOutput $hostOut -PassThru
Start-Sleep -Milliseconds 400
$lout = Get-Content -Raw $outFile
$hout = Get-Content -Raw $hostOut
if ($lout -notmatch "listening on 127.0.0.1:(\d+)") { if (-not $proc.HasExited) { Stop-Process -ErrorAction SilentlyContinue -Id $proc.Id -Force }; throw "listen-parse PE did not listen" }
$port = [int]$Matches[1]
if ($hout -notmatch "listening on 127.0.0.1:(\d+)") { if (-not $hostProc.HasExited) { Stop-Process -ErrorAction SilentlyContinue -Id $hostProc.Id -Force }; throw "listen-parse host did not listen" }
$hport = [int]$Matches[1]
try {
    $send = '{"a":1}'
    $got = Invoke-VireHttpRequest -Port $port -Method "POST" -Path "/p" -Send $send
    $hgot = Invoke-VireHttpRequest -Port $hport -Method "POST" -Path "/p" -Send $send
    if ([string]$got.Body -cne '{"a":1}') { throw "listen-parse POST PE $($got.Body)" }
    if ([string]$hgot.Body -cne [string]$got.Body) { throw "listen-parse host/PE body mismatch" }
    Write-Host "listen_parse_pe_ok"
} finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -ErrorAction SilentlyContinue -Id $proc.Id -Force }
    if ($hostProc -and -not $hostProc.HasExited) { Stop-Process -ErrorAction SilentlyContinue -Id $hostProc.Id -Force }
}
Write-Host "PASS_AFTER Windows PE json/parse and listen+parse completed on this Windows proof PC. Linux is not PE proof."
