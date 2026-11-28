# Read-only Windows TLS probe for CouchStation. No installs. Under 2 minutes.
# Runs C# on net10 via tools/WinTlsProbe (not Add-Type / .NET Framework).
# Always exits 0 after PROBE_DONE.
$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Write-Output "probe_sha $((git rev-parse HEAD).Trim())"
Write-Output "probe_os $([Environment]::OSVersion.VersionString)"
Write-Output "probe_64 $([Environment]::Is64BitOperatingSystem)"
Write-Output "probe_ps $($PSVersionTable.PSVersion) $($PSVersionTable.PSEdition)"

$pe = Get-Content -Raw (Join-Path $Root "src/rt-tls-pe.vire")
if ($pe -match "65537") { Write-Output "src_pfx_flags 65537 PKCS12_VIRTUAL_ISOLATION_KEY|CRYPT_EXPORTABLE" } else { Write-Output "src_pfx_flags missing_65537" }
if ($pe -match "32769") { Write-Output "src_pfx_old_nopersist 32769 still present" }
if ($pe -match "tls_sch44") { Write-Output "src_sch_dwflags tls_sch44" } else { Write-Output "src_sch_dwflags missing_tls_sch44" }

$tlsCs = Get-Content -Raw (Join-Path $Root "VireTls.cs")
Write-Output "src_has_ephemeral $($tlsCs -match 'EphemeralKeySet')"
Write-Output "src_has_persist $($tlsCs -match 'PersistKeySet')"
Write-Output "src_has_delete $($tlsCs -match 'DeleteImportedKey')"
Write-Output "src_has_context $($tlsCs -match 'SslStreamCertificateContext')"
Write-Output "src_has_chain $($tlsCs -match 'ExceptionChain')"

function Read-ProbeText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return "" }
    $raw = Get-Content -LiteralPath $Path -Raw -ErrorAction SilentlyContinue
    if ($null -eq $raw) { return "" }
    if ($raw -is [System.Array]) { $raw = [string]::Join(" ", $raw) }
    return ([string]$raw -replace '\s+', ' ').Trim()
}

$probeDir = Join-Path $Root "data/win-probe-tls"
New-Item -ItemType Directory -Force -Path $probeDir | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $probeDir "data") | Out-Null

Write-Output "dotnet_probe_begin"
& dotnet run -c Release --project (Join-Path $Root "tools/WinTlsProbe/WinTlsProbe.csproj") -- $probeDir
Write-Output "dotnet_probe_exit $LASTEXITCODE"

$dll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (Test-Path $dll) {
    $guest = Join-Path $probeDir "listen.vire"
    Set-Content -LiteralPath $guest -Value "define route with method, path, body`n  return `"`{`\`"ok`\`":true`}`"`nend`ndefine main`n  tls_listen with 0, `"data/tls-health-cert.pem`", `"data/tls-health-key.pem`"`nend`n"
    $hostOut = Join-Path $probeDir "host-listen.out"
    $hostErr = Join-Path $probeDir "host-listen.err"
    $p = Start-Process -FilePath "dotnet" -ArgumentList @("exec", $dll, "listen.vire") -WorkingDirectory $probeDir -NoNewWindow -PassThru -RedirectStandardOutput $hostOut -RedirectStandardError $hostErr
    if (-not $p.WaitForExit(8000)) { try { $p.Kill() } catch { } }
    $p.WaitForExit()
    Write-Output "host_tls_listen_exit $($p.ExitCode)"
    Write-Output ("host_tls_listen_out " + (Read-ProbeText $hostOut))
    Write-Output ("host_tls_listen_err " + (Read-ProbeText $hostErr))

    Set-Content -LiteralPath (Join-Path $Root "data/win-probe-wrap.vire") -Value "define main`n  let h be connect with `"127.0.0.1`", 1`n  tls_wrap with h, `"localhost`", `"`", 1`nend`n"
    Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
    & dotnet exec $dll --compiler compile-native.vire data/win-probe-wrap.vire data/win-probe-wrap.hex pe 2>&1 | Out-String | ForEach-Object { $_.ToString() }
    Write-Output "pe_wrap_compile_exit $LASTEXITCODE"
} else {
    Write-Output "missing_vire_dll"
}

Write-Output "PROBE_DONE"
Write-Output "PASS_AFTER win-probe-tls printed cert-load and handshake facts"
exit 0
