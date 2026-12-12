$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
. (Join-Path $PSScriptRoot "native-host-info.ps1")
. (Join-Path $PSScriptRoot "native-loopback-proof.ps1")
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Remove-Item Env:VIRE_API_TOKEN -ErrorAction SilentlyContinue
Remove-Item Env:JWT_SECRET -ErrorAction SilentlyContinue

if (-not (Test-VireOnWindows)) {
    throw "LINUX_ELF_NOT_PE (this script is the Windows PE portal Location check)"
}

$VireDll = Get-VireDll $Root
$Stage = Join-Path $Root "data/portal-location"
New-Item -ItemType Directory -Force -Path $Stage | Out-Null
Copy-Item (Join-Path $Root "src/http-client.vire") (Join-Path $Stage "http-client.vire") -Force
Copy-Item (Join-Path $Root "src/rt-crypto.vire") (Join-Path $Stage "rt-crypto.vire") -Force
Copy-Item (Join-Path $Root "src/dist-static.vire") (Join-Path $Stage "dist-static.vire") -Force
Copy-Item (Join-Path $Root "src/portal-jwt.vire") (Join-Path $Stage "portal-jwt.vire") -Force
Copy-Item (Join-Path $Root "tests/rebuild/guests/location-field-go.vire") (Join-Path $Stage "location-field-go.vire") -Force

function Compile-Loc([string]$Stem) {
    $out = Join-Path $Stage ($Stem + ".exe")
    $rel = "data/portal-location/" + $Stem + ".vire"
    $hex = "data/portal-location/" + $Stem + ".hex"
    Compile-VireNative -Root $Root -VireDll $VireDll -SrcRel $rel -HexRel $hex -OutPath $out -Pe
    return $out
}

function Assert-ContractLocation([int]$Port, [string]$DocPath, [string[]]$Only) {
    $doc = Get-Content -Raw -LiteralPath $DocPath | ConvertFrom-Json
    foreach ($c in $doc.cases) {
        if ($Only -and ($Only -notcontains [string]$c.name)) { continue }
        $got = Invoke-LoopHttp -Port $Port -Method "GET" -Path ([string]$c.path)
        if ($got.Status -ne [int]$c.status -or $got.Body -ne [string]$c.body) {
            throw ("status/body " + $c.name + " got " + $got.Status + " " + $got.Body)
        }
        $want = $null
        if ($c.headers -and $c.headers.PSObject.Properties["location"]) {
            $want = [string]$c.headers.location
        }
        $bare = $false
        if ($c.PSObject.Properties["noLocation"]) { $bare = [bool]$c.noLocation }
        if ($bare) {
            $splitBare = $got.Raw.IndexOf("`r`n`r`n")
            if ($splitBare -lt 0) { throw ("no header end " + $c.name) }
            $headBare = $got.Raw.Substring(0, $splitBare)
            foreach ($line in ($headBare -split "`r`n")) {
                if ($line.StartsWith("Location:")) { throw ($c.name + " unexpected Location " + $headBare) }
            }
            Write-Host ("LOCATION_ABSENT " + $c.name)
            continue
        }
        if (-not $want) { continue }
        $split = $got.Raw.IndexOf("`r`n`r`n")
        if ($split -lt 0) { throw ("no header end " + $c.name) }
        $head = $got.Raw.Substring(0, $split)
        $n = 0
        foreach ($line in ($head -split "`r`n")) {
            if ($line.StartsWith("Location:")) { $n = $n + 1 }
        }
        $have = [string]$got.Headers["location"]
        if ($n -ne 1 -or $have -cne $want) {
            throw ($c.name + " Location lines " + $n + " value '" + $have + "' want '" + $want + "' " + $head)
        }
        Write-Host ("LOCATION_OK " + $c.name + " " + $want)
    }
}

$field = Compile-Loc "location-field-go"
$fieldProc = Start-OwnedProcess -FilePath $field -ArgumentList @() -WorkingDirectory $Root
try {
    $port = Get-ListenPort $fieldProc
    Assert-ContractLocation $port (Join-Path $Root "tests/rebuild/contracts/location-field-go.json") @()
} finally {
    Stop-OwnedProcessTree $fieldProc.Id
}
Write-Host "PASS portal location PE"
