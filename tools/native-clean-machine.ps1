# S6 clean-machine on Windows. After gen1.exe exists, compile hello with no
# dotnet on PATH.
# FAIL_BEFORE: tools/native-clean-machine.ps1 missing; Get-Command dotnet still
# required even when data/gen1.exe is present.
# PASS_AFTER: PATH without dotnet, data\gen1.exe compiles guest-hello, stdout
# "hello from stage", exit 0.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:DOTNET_ROOT -ErrorAction SilentlyContinue
$AfterSha = (git rev-parse HEAD).Trim()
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

function Get-PathWithoutDotnet {
    $parts = @()
    foreach ($d in ($env:PATH -split ';')) {
        if ([string]::IsNullOrWhiteSpace($d)) { continue }
        $probe = Join-Path $d "dotnet.exe"
        $probeNoExt = Join-Path $d "dotnet"
        if ((Test-Path $probe) -or (Test-Path $probeNoExt)) { continue }
        $parts += $d
    }
    return ($parts -join ';')
}

$Gen1Src = Join-Path $Root "data/gen1.exe"
if (-not (Test-Path $Gen1Src)) {
    throw "missing data/gen1.exe; produce it with tools/native-selfhost-handoff.ps1 first"
}

$Data = Join-Path $Root "data"
$Src = Join-Path $Data "src"
New-Item -ItemType Directory -Force -Path $Src | Out-Null
Copy-Item (Join-Path $Root "compile-native.vire") (Join-Path $Data "compile-native.vire") -Force
foreach ($leaf in @(
    "asm.vire", "pe.vire", "rt.vire", "rt-more.vire", "rt-net.vire", "rt-ws.vire",
    "rt-dns.vire", "elf.vire", "rt-linux.vire", "rt-tls.vire", "rt-tls-pe.vire",
    "rt-tls-elf.vire", "rt-crypto.vire",
    "rt-tls-pe-blob.txt", "rt-tls-pe-pins.txt", "rt-tls-pe-fixes.txt",
    "rt-tls-pe-names.txt",
    "rt-tls-elf-blob.txt", "rt-tls-elf-pins.txt", "rt-tls-elf-fixes.txt",
    "rt-net-blob.txt", "rt-net-pins.txt", "rt-net-fixes.txt",
    "rt-net-json-blob.txt", "rt-net-json-pins.txt", "rt-net-json-fixes.txt",
    "rt-net-r4-blob.txt", "rt-net-r4-pins.txt", "rt-net-r4-fixes.txt"
)) {
    $from = Join-Path $Root "src/$leaf"
    if (Test-Path $from) {
        Copy-Item $from (Join-Path $Src $leaf) -Force
    }
}
Copy-Item (Join-Path $Root "samples/guest-hello.vire") (Join-Path $Data "guest-hello.vire") -Force

$Work = Join-Path ([IO.Path]::GetTempPath()) ("vire-clean-" + [IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Force -Path (Join-Path $Work "data/src") | Out-Null
try {
    Copy-Item $Gen1Src (Join-Path $Work "data/gen1.exe") -Force
    Copy-Item (Join-Path $Data "guest-hello.vire") (Join-Path $Work "data/guest-hello.vire") -Force
    Copy-Item (Join-Path $Src "*") (Join-Path $Work "data/src") -Force
    if ($env:VIRE_CLEAN_MACHINE_REBUILD -eq "1") {
        Copy-Item (Join-Path $Data "compile-native.vire") (Join-Path $Work "data/compile-native.vire") -Force
        New-Item -ItemType Directory -Force -Path (Join-Path $Work "src") | Out-Null
        Copy-Item (Join-Path $Src "*") (Join-Path $Work "src") -Force
    }

    $env:PATH = Get-PathWithoutDotnet
    Write-Output "clean_path $($env:PATH)"
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -ne $dotnet) { throw "dotnet still on PATH after strip: $($dotnet.Source)" }
    Write-Output "dotnet_on_path no"

    $g1 = Join-Path $Work "data/gen1.exe"
    Write-Output ("gen1_exe_bytes " + (Get-Item $g1).Length)
    try { Unblock-File -Path $g1 } catch { }

    function Invoke-ClosedStdin {
        param(
            [Parameter(Mandatory = $true)][string]$FilePath,
            [string[]]$ArgumentList = @(),
            [string]$StdOutPath = "",
            [string]$StdErrPath = ""
        )
        $inFile = Join-Path $Work "data/empty.in.txt"
        Set-Content -Path $inFile -Value "" -NoNewline
        $start = @{
            FilePath = $FilePath
            WorkingDirectory = $Work
            NoNewWindow = $true
            Wait = $true
            PassThru = $true
            RedirectStandardInput = $inFile
        }
        if ($ArgumentList.Count -gt 0) { $start.ArgumentList = $ArgumentList }
        if ($StdOutPath) { $start.RedirectStandardOutput = $StdOutPath }
        if ($StdErrPath) { $start.RedirectStandardError = $StdErrPath }
        return Start-Process @start
    }

    $helloHex = Join-Path $Work "data/clean-hello.hex"
    $helloExe = Join-Path $Work "data/clean-hello.exe"
    if (Test-Path $helloHex) { Remove-Item -Force $helloHex }
    $p = Invoke-ClosedStdin -FilePath $g1 -ArgumentList @(
        "data/guest-hello.vire", "data/clean-hello.hex"
    )
    if ($p.ExitCode -ne 0) { throw "gen1 hello compile exit $($p.ExitCode)" }
    Convert-HexToExe $helloHex $helloExe
    try { Unblock-File -Path $helloExe } catch { }
    $outFile = Join-Path $Work "data/clean-hello.out.txt"
    $errFile = Join-Path $Work "data/clean-hello.err.txt"
    $run = Invoke-ClosedStdin -FilePath $helloExe -StdOutPath $outFile -StdErrPath $errFile
    $hello = ""
    if (Test-Path $outFile) { $hello = (Get-Content -Raw $outFile).Trim() }
    Write-Output $hello
    Write-Output "clean_hello_exit $($run.ExitCode)"
    if ($run.ExitCode -ne 0 -or $hello -ne "hello from stage") {
        throw "clean-machine hello failed stdout='$hello'"
    }
    Write-Output "step_clean_hello ok"

    if ($env:VIRE_CLEAN_MACHINE_REBUILD -eq "1") {
        $gen2Hex = Join-Path $Work "data/clean-gen2.hex"
        if (Test-Path $gen2Hex) { Remove-Item -Force $gen2Hex }
        $p2 = Invoke-ClosedStdin -FilePath $g1 -ArgumentList @(
            "data/compile-native.vire", "data/clean-gen2.hex"
        )
        if ($p2.ExitCode -ne 0) { throw "gen1 rebuild compile exit $($p2.ExitCode)" }
        Write-Output ("clean_gen2_hex_bytes " + ((Get-Item $gen2Hex).Length))
        Write-Output "step_clean_rebuild ok"
    }

    Write-Output "PASS_AFTER at $AfterSha PATH without dotnet, data\gen1.exe compiled hello"
    Write-Output "native clean-machine ok"
}
finally {
    if (Test-Path $Work) { Remove-Item -Recurse -Force $Work }
}
