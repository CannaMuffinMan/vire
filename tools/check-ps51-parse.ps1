$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$bad = New-Object System.Collections.Generic.List[string]
Get-ChildItem -LiteralPath (Join-Path $Root "tools") -Filter "*.ps1" -Recurse -File | ForEach-Object {
    $tok = $null
    $errs = $null
    $null = [System.Management.Automation.Language.Parser]::ParseFile($_.FullName, [ref]$tok, [ref]$errs)
    if ($errs -and $errs.Count -gt 0) {
        $i = 0
        while ($i -lt $errs.Count) {
            [void]$bad.Add($_.Name + ":" + $errs[$i].Extent.StartLineNumber + " " + $errs[$i].Message)
            $i = $i + 1
        }
    }
    $raw = [IO.File]::ReadAllText($_.FullName)
    if ($raw -match '\[char\][0-9]+\.') {
        [void]$bad.Add($_.Name + " PS5.1 cannot parse [char]N.Method(); wrap as ([string][char]N)")
    }
    $q = [string][char]63
    $coalesce = $q + $q
    $nullCond = $q + "."
    $par = "-Para" + "llel"
    if ($_.Name -ne "check-ps51-parse.ps1") {
        if ($raw.Contains($coalesce) -or $raw.Contains($nullCond) -or $raw.Contains($par)) {
            [void]$bad.Add($_.Name + " PS7-only operator")
        }
    }
}
if ($bad.Count -gt 0) {
    Write-Output ($bad -join "`n")
    exit 1
}
Write-Output "PASS_AFTER PS 5.1 parse tools/*.ps1"
exit 0
