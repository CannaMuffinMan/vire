# Same-source FAIL_BEFORE / PASS_AFTER for conservative-mark / precise-update GC.
# Compiler is the pinned WS compile-native + rt-ws fixture (a6dde53 bytes).
# FAIL_BEFORE: 103f189e rt-more is untagged (no pin mark/fwd; emits 33554432).
# That source pin is load-independent. Runtime gen1!=gen2 on that SHA is not.
# PASS_AFTER: fixture compiler on HEAD rt-more (pin ambiguous, update tagged only)
# plus HEAD pe.vire so F5 MoveFileExA (iat_mv) is in the fixture IAT map.
# The pinned fixture compile-native is what the worktree runs. It is not HEAD
# compile-native, and it is not paired with 103f189 pe.vire. If HEAD pe.vire
# calls emitPeClockUnix, that definition is loaded from HEAD rt-linux.vire.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$FailSha = "103f189e54630f11a127907a84b91faa1b59375c"
$FixDir = Join-Path $Root "tests/native/fixtures/gc-tagged-walk"
Write-Output "fail_before_sha $FailSha"
Write-Output "pass_after_sha $((git rev-parse HEAD).Trim())"
Write-Output "fixture_rt_ws_sha256 2a0d152692b18feb9458f6220900081827b3344b748639f603011997e322f2e3"
Write-Output "fixture_compile_native_sha256 498b2b1d1fc07c9c6b22c9f402119eb1f4a4550a3f924ef2a4b90fc71d0e6a83"

function Get-NormSha256([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { throw "missing fixture $Path" }
    $text = [IO.File]::ReadAllText($Path) -replace "`r`n", "`n" -replace "`r", "`n"
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))
        return -join ($bytes | ForEach-Object { $_.ToString("x2") })
    } finally { $sha.Dispose() }
}

function Assert-Fixture {
    $wsPath = Join-Path $FixDir "rt-ws.vire"
    $cnPath = Join-Path $FixDir "compile-native.vire"
    $ws = Get-NormSha256 $wsPath
    $cn = Get-NormSha256 $cnPath
    Write-Output "fixture_rt_ws_got $ws"
    Write-Output "fixture_compile_native_got $cn"
    if ($ws -ne "2a0d152692b18feb9458f6220900081827b3344b748639f603011997e322f2e3") { throw "fixture rt-ws.vire sha $ws" }
    if ($cn -ne "498b2b1d1fc07c9c6b22c9f402119eb1f4a4550a3f924ef2a4b90fc71d0e6a83") { throw "fixture compile-native.vire sha $cn" }
}

function Patch-HandoffWs([string]$Tree) {
    $handoff = Join-Path $Tree "tools/native-selfhost-handoff.ps1"
    $hp = [IO.File]::ReadAllText($handoff)
    if ($hp -notmatch "rt-ws.vire") {
        $hp = $hp.Replace(
            'Copy-Item (Join-Path $Root "src/rt-net.vire") (Join-Path $Src "rt-net.vire") -Force',
            'Copy-Item (Join-Path $Root "src/rt-net.vire") (Join-Path $Src "rt-net.vire") -Force' + "`r`n" + 'Copy-Item (Join-Path $Root "src/rt-ws.vire") (Join-Path $Src "rt-ws.vire") -Force')
        $hp = $hp.Replace(
            '@("src/rt-net.vire", "data/src/rt-net.vire"),',
            '@("src/rt-net.vire", "data/src/rt-net.vire"),' + "`r`n" + '    @("src/rt-ws.vire", "data/src/rt-ws.vire"),')
        if ($hp -notmatch "rt-ws.vire") { throw "could not patch selfhost handoff to copy rt-ws" }
    }
    # 103f189 copies only the net blobs. Packed rt-more is already in src/ and
    # data/src/ before this handoff runs. The old copy list does not delete
    # those files, and a here-string match missed them on the Windows checkout.
    if ($hp -notmatch "gen_hex_first_body_diff") {
        $hp = $hp.Replace(
            'if ($h1 -ne $h2) { throw "gen1/gen2 SHA-256 differ" }',
            @'
if ($h1 -ne $h2) {
    $s1 = [System.IO.File]::ReadAllText($gen1Hex).Trim()
    $s2 = [System.IO.File]::ReadAllText($gen2Hex).Trim()
    $n = [Math]::Min($s1.Length, $s2.Length)
    $k = 1024
    while ($k -lt $n -and $s1[$k] -eq $s2[$k]) { $k++ }
    Write-Output ("gen_hex_first_body_diff " + $k)
    if ($k -lt $n) {
        $even = $k - ($k % 2)
        $a = [Math]::Max(0, $even - 16)
        $b = [Math]::Min($n, $even + 32)
        Write-Output ("gen1_at_body " + $s1.Substring($a, $b - $a))
        Write-Output ("gen2_at_body " + $s2.Substring($a, $b - $a))
    }
    throw "gen1/gen2 SHA-256 differ"
}
'@)
    }
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [IO.File]::WriteAllText($handoff, $hp, $utf8)
}

function Install-SameCompiler([string]$Tree, [bool]$FixedGc) {
    $cn = [IO.File]::ReadAllBytes((Join-Path $FixDir "compile-native.vire"))
    $ws = [IO.File]::ReadAllBytes((Join-Path $FixDir "rt-ws.vire"))
    foreach ($rel in @("compile-native.vire", "data/compile-native.vire")) {
        $path = Join-Path $Tree $rel
        New-Item -ItemType Directory -Force -Path (Split-Path $path) | Out-Null
        [IO.File]::WriteAllBytes($path, $cn)
    }
    foreach ($rel in @("src/rt-ws.vire", "data/src/rt-ws.vire")) {
        $path = Join-Path $Tree $rel
        New-Item -ItemType Directory -Force -Path (Split-Path $path) | Out-Null
        [IO.File]::WriteAllBytes($path, $ws)
    }
    if ($FixedGc) {
        foreach ($rel in @(
            "src/rt-more.vire", "data/src/rt-more.vire",
            "src/rt-more-blob.txt", "data/src/rt-more-blob.txt",
            "src/rt-more-pins.txt", "data/src/rt-more-pins.txt",
            "src/rt-more-fixes.txt", "data/src/rt-more-fixes.txt",
            "src/rt-more-names.txt", "data/src/rt-more-names.txt",
            "src/pe.vire", "data/src/pe.vire"
        )) {
            $dst = Join-Path $Tree $rel
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dst) | Out-Null
            [IO.File]::Copy((Join-Path $Root $rel), $dst, $true)
            if (-not (Test-Path -LiteralPath $dst)) { throw "packed rt-more file missing after copy: $rel" }
        }
        # HEAD pe.vire (clock_unix) calls emitPeClockUnix. The fixture compiler
        # loads pe.vire, asm, rt, rt-more, rt-net, and rt-ws only. 103f189
        # rt-linux.vire does not define emitPeClockUnix, so hello_host died at
        # pe.vire's call. Bring HEAD's definition into that load set. Do not
        # compile HEAD compile-native against the historical pe.vire.
        Install-ClockUnixDef $Tree
        Install-ListenCells $Tree
    }
    $cnPath = Join-Path $Tree "compile-native.vire"
    $pePath = Join-Path $Tree "src/pe.vire"
    $cnText = [IO.File]::ReadAllText($cnPath)
    $peText = [IO.File]::ReadAllText($pePath)
    $gotCn = (Get-FileHash -Algorithm SHA256 -LiteralPath $cnPath).Hash
    $wantCn = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $FixDir "compile-native.vire")).Hash
    if ($gotCn -ne $wantCn) { throw "worktree compile-native is not the pinned fixture" }
    if ($cnText.Contains("clock_unix") -or $cnText.Contains("emitPeClockUnix")) {
        if (-not $peText.Contains("emitPeClockUnix") -and -not $peText.Contains("GetSystemTimeAsFileTime")) {
            throw "refusing to compile clock_unix compile-native against 103f189 pe.vire"
        }
    }
    Patch-HandoffWs $Tree
}

function Install-ListenCells([string]$Tree) {
    # HEAD rt-more's packed fixups name net_hold_ctx, net_hold_buf, and req_gen.
    # 103f189 rt.vire does not pin them, so the fixture compile exits 1.
    $cells = @(
        '  pin with labels, "net_hold_ctx", image',
        '  let image be emitU64 with image, 0',
        '  pin with labels, "net_hold_buf", image',
        '  let image be emitU64 with image, 0',
        '  pin with labels, "req_gen", image',
        '  let image be emitU64 with image, 0'
    )
    foreach ($rel in @("src/rt.vire", "data/src/rt.vire")) {
        $path = Join-Path $Tree $rel
        if (-not (Test-Path -LiteralPath $path)) { continue }
        $t = [IO.File]::ReadAllText($path)
        if ($t.Contains('"req_gen"') -and $t.Contains('"net_hold_ctx"') -and $t.Contains('"net_hold_buf"')) { continue }
        $nl = "`n"
        if ($t.Contains("`r`n")) { $nl = "`r`n" }
        $anchor = '  pin with labels, "wait_cell", image' + $nl + '  let image be emitU64 with image, 0' + $nl + '  pin with labels, "crash_rip_msg", image'
        if (-not $t.Contains($anchor)) { throw "rt.vire has no wait_cell site for the listen cells: $rel" }
        $block = ($cells -join $nl) + $nl + '  pin with labels, "crash_rip_msg", image'
        $t = $t.Replace($anchor, ('  pin with labels, "wait_cell", image' + $nl + '  let image be emitU64 with image, 0' + $nl + $block))
        $utf8 = New-Object System.Text.UTF8Encoding $false
        [IO.File]::WriteAllText($path, $t, $utf8)
    }
}

function Install-ClockUnixDef([string]$Tree) {
    $needs = $false
    foreach ($rel in @("src/pe.vire", "data/src/pe.vire")) {
        $path = Join-Path $Tree $rel
        if (-not (Test-Path -LiteralPath $path)) { continue }
        $t = [IO.File]::ReadAllText($path)
        if ($t.Contains("emitPeClockUnix") -and ($t -notmatch "define emitPeClockUnix")) { $needs = $true }
    }
    if (-not $needs) {
        Write-Output "fixture_isolated compile-native is the pinned fixture; pe.vire does not call emitPeClockUnix"
        return
    }
    foreach ($rel in @("src/rt-linux.vire", "data/src/rt-linux.vire")) {
        $src = Join-Path $Root $rel
        if (-not (Test-Path -LiteralPath $src)) { throw "HEAD pe.vire calls emitPeClockUnix but $rel is missing" }
        $body = [IO.File]::ReadAllText($src)
        if ($body -notmatch "define emitPeClockUnix") { throw "HEAD $rel does not define emitPeClockUnix" }
        $dst = Join-Path $Tree $rel
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dst) | Out-Null
        [IO.File]::Copy($src, $dst, $true)
    }
    foreach ($rel in @("src/pe.vire", "data/src/pe.vire")) {
        $path = Join-Path $Tree $rel
        if (-not (Test-Path -LiteralPath $path)) { continue }
        $t = [IO.File]::ReadAllText($path)
        if ($t.Contains('use "src/rt-linux.vire"')) { continue }
        $nl = "`n"
        if ($t.Contains("`r`n")) { $nl = "`r`n" }
        $use = 'use "src/rt.vire"'
        if ($t.Contains($use)) {
            $t = $t.Replace($use, ($use + $nl + 'use "src/rt-linux.vire"'))
        } else {
            $t = 'use "src/rt-linux.vire"' + $nl + $t
        }
        $utf8 = New-Object System.Text.UTF8Encoding $false
        [IO.File]::WriteAllText($path, $t, $utf8)
    }
    Write-Output "fixture_isolated pinned compile-native; HEAD pe.vire loads HEAD rt-linux emitPeClockUnix (not 103f189 pe)"
}

function Get-HandoffSha([string]$Text, [string]$Kind) {
    $m = [regex]::Match($Text, [regex]::Escape($Kind) + " ([0-9a-f]{64})")
    if ($m.Success) { return $m.Groups[1].Value }
    return ""
}

function Invoke-FixtureSelfhost([string]$Dir) {
    Push-Location -LiteralPath $Dir
    try {
        if (-not (Test-Path "bin/Release/net10.0/vire.dll")) {
            dotnet build vire.csproj -c Release | Out-Host
        }
        $out = & pwsh -File tools/native-selfhost-handoff.ps1 2>&1 | Out-String
        return @{ Text = $out; Code = $LASTEXITCODE }
    } finally {
        Pop-Location
    }
}

Assert-Fixture
$more = Get-Content -Raw (Join-Path $Root "src/rt-more-emit.vire")
$loader = Get-Content -Raw (Join-Path $Root "src/rt-more.vire")
if ($more -notmatch 'rt_gc_mark_pin') { throw "HEAD rt-more-emit missing pin mark" }
if ($more -notmatch 'rt_gc_fwd_one') { throw "HEAD rt-more-emit missing pin-aware compact" }
if ($loader -notmatch 'emitKindHdr') { throw "HEAD rt-more missing header kind" }
if ($more -notmatch 'try_zero_loop') { throw "HEAD rt-more-emit missing payload zero" }

git cat-file -t $FailSha 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) { git fetch origin $FailSha 2>&1 | Out-Host }

$oldMore = & git show "${FailSha}:src/rt-more.vire" | Out-String
if ($LASTEXITCODE -ne 0) { throw "FAIL_BEFORE cannot read ${FailSha}:src/rt-more.vire" }
if ($oldMore -match "rt_gc_mark_pin") { throw "FAIL_BEFORE at $FailSha already has rt_gc_mark_pin" }
if ($oldMore -match "rt_gc_fwd_one") { throw "FAIL_BEFORE at $FailSha already has rt_gc_fwd_one" }
Write-Output "FAIL_BEFORE at ${FailSha}: rt-more untagged (no rt_gc_mark_pin/rt_gc_fwd_one)"

$PassDir = Join-Path $Root "data/pass-after-tagged-gc"
if (Test-Path $PassDir) { git worktree remove --force $PassDir 2>$null; Remove-Item -Recurse -Force $PassDir -ErrorAction SilentlyContinue }
git worktree add --detach $PassDir $FailSha
Install-SameCompiler $PassDir $true

$after = Invoke-FixtureSelfhost $PassDir
Write-Output $after.Text
if ($after.Code -ne 0) { throw "PASS_AFTER same fixture compiler + tagged GC exit $($after.Code)" }
$g1 = Get-HandoffSha $after.Text "gen1_sha256"
$g2 = Get-HandoffSha $after.Text "gen2_sha256"
if (-not $g1 -or $g1 -ne $g2) { throw "PASS_AFTER gen1!=gen2 gen1=$g1 gen2=$g2" }
Write-Output "PASS_AFTER same fixture compiler tagged GC gen1=gen2 $g1"
Write-Output "PASS_AFTER tagged-gc gen2 ok"
git worktree remove --force $PassDir
