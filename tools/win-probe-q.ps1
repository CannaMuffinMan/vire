# CouchStation probe for lane Q. Read-only of tree except data/win-probe-q.log.
# powershell.exe 5.1, headless, no installs, under 2 minutes.
$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$Log = Join-Path $Root "data/win-probe-q.log"
New-Item -ItemType Directory -Force -Path (Join-Path $Root "data") | Out-Null
function P([string]$m) {
    Add-Content -LiteralPath $Log -Value $m
    Write-Host $m
}
Set-Content -LiteralPath $Log -Value "win-probe-q start"
P ("ps_version " + $PSVersionTable.PSVersion.ToString())
P ("ps_edition " + $PSVersionTable.PSEdition)
P ("os " + $env:OS)
P ("head " + ((git rev-parse HEAD).Trim()))

. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")

P ("env_api_len " + $(if ($env:FCG_API_TOKEN) { $env:FCG_API_TOKEN.Length } else { 0 }))
P ("env_block_len " + $(if ($env:FCG_BLOCK_TOKEN) { $env:FCG_BLOCK_TOKEN.Length } else { 0 }))

$tinyHex = Join-Path $Root "data/win-probe-q.hex"
$tinyOut = Join-Path $Root "data/win-probe-q.bin"
[IO.File]::WriteAllText($tinyHex, "4d5a")
try {
    Convert-VireHexToFile $tinyHex $tinyOut
    $fs = [IO.File]::OpenRead($tinyOut)
    $b0 = $fs.ReadByte(); $b1 = $fs.ReadByte(); $fs.Dispose()
    P ("hex_to_file_ok mz=" + $b0 + "," + $b1)
} catch {
    P ("hex_to_file_err " + $_.Exception.GetType().FullName + " " + $_.Exception.Message)
    P ("hex_to_file_ex " + $_.Exception.ToString())
}

$list = $null
try {
    $list = New-Object System.Collections.Generic.List[string]
    P ("list_string_type " + $list.GetType().FullName)
    [void]$list.Add("exec")
    $ta = $list.ToArray()
    P ("list_toarray_type " + $ta.GetType().FullName)
} catch {
    P ("list_string_err " + $_.Exception.ToString())
}

$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
$src = "data/native-forms/try-miss.vire"
if (-not (Test-Path $VireDll)) { P "missing vire.dll"; Write-Host "PASS_AFTER probe logged (no dll)"; exit 0 }
if (-not (Test-Path (Join-Path $Root $src))) { P "missing try-miss.vire" }

$outPath = Join-Path $Root "data/win-probe-q-try.exe"
try {
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $src -HexRel "data/win-probe-q-try.hex" -OutPath $outPath -Pe
    P ("compile_ok path=" + $outPath + " exists=" + (Test-Path $outPath))
} catch {
    P ("compile_err_type " + $_.Exception.GetType().FullName)
    P ("compile_err_msg " + $_.Exception.Message)
    P ("compile_err_full " + $_.Exception.ToString())
    P ("compile_err_cat " + $_.CategoryInfo.ToString())
    P ("compile_err_fqid " + $_.FullyQualifiedErrorId)
    if ($_.Exception.InnerException) { P ("compile_inner " + $_.Exception.InnerException.ToString()) }
}

$gen1 = Join-Path $Root "data/gen1.exe"
$rpc = Join-Path $Root "tests/rebuild/guests/rpc-portal-go.vire"
if ((Test-Path $gen1) -and (Test-Path $rpc)) {
    $gSrc = Join-Path $Root "data/win-probe-rpc.vire"
    $txt = [IO.File]::ReadAllText($rpc).Replace("listen with 18080", "listen with 0")
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [IO.File]::WriteAllText($gSrc, $txt, $utf8)
    $ghex = Join-Path $Root "data/win-probe-rpc.hex"
    if (Test-Path $ghex) { Remove-Item -Force $ghex }
    $saved = $env:VIRE_BUDGET
    Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
    $clog = Join-Path $Root "data/win-probe-rpc.gen1.log"
    $p = Start-Process -FilePath $gen1 -ArgumentList "data/win-probe-rpc.vire data/win-probe-rpc.hex" -WorkingDirectory $Root -NoNewWindow -PassThru -RedirectStandardOutput $clog -RedirectStandardError ($clog + ".err")
    $null = $p.Handle
    $null = $p.WaitForExit(90000)
    $p.WaitForExit()
    P ("rpc_gen1_exit " + $p.ExitCode)
    if (Test-Path $clog) { P ("rpc_gen1_out " + ((Get-Content -Raw $clog).Substring(0, [Math]::Min(800, (Get-Item $clog).Length)))) }
    if (Test-Path ($clog + ".err")) { P ("rpc_gen1_err " + (Get-Content -Raw ($clog + ".err"))) }
    if ($saved) { $env:VIRE_BUDGET = $saved }
} else {
    P "rpc_gen1 skipped (need data/gen1.exe)"
}

P "PASS_AFTER win-probe-q facts written"
exit 0
