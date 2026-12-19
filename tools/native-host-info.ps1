function Snapshot-UserCngKeys {
    $d = Join-Path $env:APPDATA "Microsoft\Crypto\Keys"
    $h = @{}
    if (Test-Path -LiteralPath $d) {
        Get-ChildItem -LiteralPath $d -File -ErrorAction SilentlyContinue | ForEach-Object { $h[$_.Name] = $true }
    }
    return $h
}

function Forget-NewUserCngKeys($before, $item) {
    if ($null -eq $before) { return }
    if (-not $item) { $item = "item" }
    $d = Join-Path $env:APPDATA "Microsoft\Crypto\Keys"
    if (-not (Test-Path -LiteralPath $d)) { return }
    Get-ChildItem -LiteralPath $d -File -ErrorAction SilentlyContinue | ForEach-Object {
        if (-not $before.ContainsKey($_.Name)) {
            $n = $_.Length
            try {
                Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop
                Write-Output ("KEY_CLEANUP item=" + $item + " file=" + $_.Name + " bytes=" + $n)
            } catch {
                Write-Output ("KEY_CLEANUP_FAIL item=" + $item + " file=" + $_.Name + " bytes=" + $n)
            }
        }
    }
}

function Write-VireHostInfo {
    Write-Output ("os " + [System.Runtime.InteropServices.RuntimeInformation]::OSDescription)
    Write-Output ("framework " + [System.Runtime.InteropServices.RuntimeInformation]::FrameworkDescription)
    Write-Output ("cores " + [Environment]::ProcessorCount)
    $cpu = ""
    try {
        $cpu = (Get-CimInstance -ClassName Win32_Processor | Select-Object -First 1).Name
    } catch {
        $cpu = $env:PROCESSOR_IDENTIFIER
    }
    if (-not $cpu) { $cpu = "unknown" }
    Write-Output ("cpu " + $cpu.Trim())
    $dotnet = $null
    try { $dotnet = (& dotnet --version 2>$null | Out-String).Trim() } catch { }
    if ($dotnet) { Write-Output ("dotnet_sdk " + $dotnet) }
    Write-Output ("DOTNET_TieredCompilation=" + $(if ($null -eq $env:DOTNET_TieredCompilation) { "unset(default on)" } else { $env:DOTNET_TieredCompilation }))
    Write-Output ("DOTNET_TieredPGO=" + $(if ($null -eq $env:DOTNET_TieredPGO) { "unset" } else { $env:DOTNET_TieredPGO }))
    Write-Output ("DOTNET_ReadyToRun=" + $(if ($null -eq $env:DOTNET_ReadyToRun) { "unset" } else { $env:DOTNET_ReadyToRun }))
    Write-Output "heartbeat: still running steps=N every 2s wall; N is budget.Steps (one per 64 interpreter Step calls). total_steps is the final N, not extra work."
}

function Get-VireProofDll {
    $p = Join-Path $PSScriptRoot "VireProof/bin/Release/net10.0/vire-proof.dll"
    if (-not (Test-Path $p)) {
        $proj = Join-Path $PSScriptRoot "VireProof/VireProof.csproj"
        & dotnet build $proj -c Release --nologo | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "vire-proof build failed" }
    }
    if (-not (Test-Path $p)) { throw "missing $p" }
    return $p
}

function ConvertTo-ProcessArguments {
    param([string[]]$Argv)
    $parts = New-Object System.Collections.Generic.List[string]
    if ($null -eq $Argv) { return "" }
    foreach ($a in $Argv) {
        if ($null -eq $a) { continue }
        if ($a -match '[ \t"]') {
            $esc = $a.Replace('"', '""')
            [void]$parts.Add('"' + $esc + '"')
        } else {
            [void]$parts.Add($a)
        }
    }
    return ($parts -join ' ')
}

function Read-SharedText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return "" }
    $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $sr = New-Object IO.StreamReader($fs)
        return $sr.ReadToEnd()
    } finally {
        $fs.Dispose()
    }
}

function Get-UserKeyPaths {
    $out = New-Object System.Collections.Generic.List[string]
    $dirs = New-Object System.Collections.Generic.List[string]
    if ($env:APPDATA) { [void]$dirs.Add((Join-Path $env:APPDATA "Microsoft\Crypto\Keys")) }
    if ($env:LOCALAPPDATA) { [void]$dirs.Add((Join-Path $env:LOCALAPPDATA "Microsoft\Crypto\Keys")) }
    $i = 0
    while ($i -lt $dirs.Count) {
        $d = $dirs[$i]
        $i = $i + 1
        if (-not (Test-Path -LiteralPath $d)) { continue }
        foreach ($f in @(Get-ChildItem -LiteralPath $d -File -ErrorAction SilentlyContinue)) {
            [void]$out.Add($f.FullName)
        }
    }
    return $out
}

function Remove-UserKeyDelta($before) {
    $now = Get-UserKeyPaths
    $keep = @{}
    foreach ($p in @($before)) { $keep["$p"] = 1 }
    foreach ($p in @($now)) {
        if ($keep.ContainsKey("$p")) { continue }
        $name = [IO.Path]::GetFileName($p)
        $gone = $false
        try {
            $k = [System.Security.Cryptography.CngKey]::Open($name, [System.Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider)
            $k.Delete()
            $gone = $true
        } catch { }
        if (-not $gone) {
            try {
                $k = [System.Security.Cryptography.CngKey]::Open($name)
                $k.Delete()
                $gone = $true
            } catch { }
        }
        if (-not $gone) {
            try {
                $csp = New-Object System.Security.Cryptography.CspParameters
                $csp.KeyContainerName = $name
                $rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider($csp)
                $rsa.PersistKeyInCsp = $false
                $rsa.Clear()
            } catch { }
        }
    }
}

function Test-VireRstException($err) {
    $cur = $err
    while ($null -ne $cur) {
        $msg = ""
        try { $msg = "$($cur.Message)" } catch { }
        if ($msg -match "forcibly closed|10054|WSAECONNRESET|connection reset") { return $true }
        if ($cur -is [System.IO.IOException]) { return $true }
        if ($cur -is [System.Net.Sockets.SocketException]) { return $true }
        try { $cur = $cur.InnerException } catch { break }
    }
    return $false
}

function Invoke-VireHttpRequest {
    param(
        [Parameter(Mandatory = $true)][int]$Port,
        [Parameter(Mandatory = $true)][string]$Method,
        [Parameter(Mandatory = $true)][string]$Path,
        [string]$Send,
        [string]$Authorization
    )
    $payload = if ($null -eq $Send) { [byte[]]@() } else { [Text.Encoding]::UTF8.GetBytes($Send) }
    $sb = New-Object Text.StringBuilder
    [void]$sb.Append("$Method $Path HTTP/1.1`r`nHost: 127.0.0.1`r`nConnection: close`r`n")
    if ($Authorization) { [void]$sb.Append("Authorization: $Authorization`r`n") }
    if ($Method -eq "POST") {
        [void]$sb.Append("Content-Type: application/json`r`nContent-Length: $($payload.Length)`r`n")
    }
    [void]$sb.Append("`r`n")
    $head = [Text.Encoding]::ASCII.GetBytes($sb.ToString())
    $req = New-Object byte[] ($head.Length + $payload.Length)
    [Array]::Copy($head, 0, $req, 0, $head.Length)
    if ($payload.Length -gt 0) { [Array]::Copy($payload, 0, $req, $head.Length, $payload.Length) }
    $last = $null
    $i = 0
    while ($i -lt 8) {
        $i = $i + 1
        try {
            $tcp = New-Object System.Net.Sockets.TcpClient
            $tcp.ReceiveTimeout = 20000
            $tcp.SendTimeout = 20000
            $tcp.Connect("127.0.0.1", $Port)
            $st = $tcp.GetStream()
            $st.Write($req, 0, $req.Length)
            $st.Flush()
            $raw = Read-VireHttpStream $st
            $tcp.Close()
            $text = [Text.Encoding]::UTF8.GetString($raw)
            $split = $text.IndexOf("`r`n`r`n")
            $add = 4
            if ($split -lt 0) { $split = $text.IndexOf("`n`n"); $add = 2 }
            if ($split -lt 0) { throw "missing header terminator: $text" }
            $start = $text.Substring(0, $split)
            $body = $text.Substring($split + $add)
            $status = [int]($start.Split(" ")[1])
            return @{ Status = $status; Body = $body }
        } catch {
            $last = $_
            Start-Sleep -Milliseconds (40 * $i)
        }
    }
    throw $last
}

function Read-VireHttpStream([System.Net.Sockets.NetworkStream]$Stream) {
    $ms = New-Object System.IO.MemoryStream
    $buf = New-Object byte[] 4096
    try {
        while (($n = $Stream.Read($buf, 0, $buf.Length)) -gt 0) { $ms.Write($buf, 0, $n) }
    } catch {
        if ($ms.Length -eq 0 -and -not (Test-VireRstException $_.Exception)) { throw }
    }
    return $ms.ToArray()
}

function Get-ChildExitCode {
    param(
        [Parameter(Mandatory = $true)][System.Diagnostics.Process]$Proc,
        [int]$TimeoutMs = 0
    )
    $null = $Proc.Handle
    if ($TimeoutMs -gt 0) {
        if (-not $Proc.WaitForExit($TimeoutMs)) { throw "ERROR process wait timeout" }
    } else {
        $Proc.WaitForExit()
    }
    $Proc.WaitForExit()
    if (-not $Proc.HasExited) { throw "ERROR process still running after WaitForExit" }
    if ($null -eq $Proc.ExitCode) { throw "ERROR unknown exit code" }
    return [int]$Proc.ExitCode
}

function Wait-VireDetachedExit {
    param(
        [Parameter(Mandatory = $true)][System.Diagnostics.Process]$Proc,
        [int]$TimeoutMs = 15000
    )
    # PS 5.1 Start-Process -PassThru: ExitCode stays empty until Handle is touched.
    $null = $Proc.Handle
    $ok = $Proc.WaitForExit($TimeoutMs)
    if ($ok) { $null = $Proc.WaitForExit() }
    return $ok
}

function Get-VireExitCode {
    param([Parameter(Mandatory = $true)][System.Diagnostics.Process]$Proc)
    $null = $Proc.Handle
    if (-not $Proc.HasExited) { return $null }
    return [int]$Proc.ExitCode
}

function Stop-VireProcess {
    param([System.Diagnostics.Process]$Proc)
    if ($null -eq $Proc) { return }
    $id = 0
    try { $id = $Proc.Id } catch { }
    try { if (-not $Proc.HasExited) { $Proc.Kill() } } catch { }
    if ($id -gt 0) {
        try { & taskkill.exe /PID $id /T /F 2>$null | Out-Null } catch { }
    }
}

function Start-VireDetached {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$ArgumentList,
        [string]$WorkingDirectory,
        [Parameter(Mandatory = $true)][string]$OutLog,
        [Parameter(Mandatory = $true)][string]$ErrLog
    )
    # File redirects, not anonymous pipes. A pipe-backed child inherits the
    # caller's stdout handle; if this script dies, Windows proof PC WaitForExit
    # hangs until that orphan is killed. Manual isolation used Start-Process
    # -RedirectStandardOutput to a file and the stub answered UDP.
    foreach ($p in @($OutLog, $ErrLog)) {
        $dir = Split-Path -Parent $p
        if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
        New-Item -ItemType File -Path $p | Out-Null
    }
    $wd = $(if ($WorkingDirectory) { $WorkingDirectory } else { (Get-Location).Path })
    $list = New-Object System.Collections.Generic.List[string]
    if ($ArgumentList) {
        foreach ($a in @($ArgumentList)) {
            if ($null -ne $a) { [void]$list.Add([string]$a) }
        }
    }
    if ($list.Count -gt 0) {
        return Start-Process -FilePath $FilePath -ArgumentList $list.ToArray() -WorkingDirectory $wd -PassThru -NoNewWindow -RedirectStandardOutput $OutLog -RedirectStandardError $ErrLog
    }
    return Start-Process -FilePath $FilePath -WorkingDirectory $wd -PassThru -NoNewWindow -RedirectStandardOutput $OutLog -RedirectStandardError $ErrLog
}

function Remove-VireDnsArtifacts([string]$Data) {
    foreach ($n in @("vire-dns", "dns-stub.out", "dns-stub.err")) {
        $p = Join-Path $Data $n
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
    }
    Get-ChildItem -LiteralPath $Data -Filter "vire-dns.tmp*" -ErrorAction SilentlyContinue | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Force
    }
}

function Wait-VireDnsStub {
    param(
        [Parameter(Mandatory = $true)][System.Diagnostics.Process]$Proc,
        [Parameter(Mandatory = $true)][string]$MapPath,
        [Parameter(Mandatory = $true)][string]$OutLog,
        [int]$Seconds = 8
    )
    $until = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $until) {
        if ($Proc.HasExited) { throw "dns-stub exited $($Proc.ExitCode)" }
        $logged = $null
        if (Test-Path -LiteralPath $OutLog) {
            $txt = Read-SharedText $OutLog
            if ($txt -match "dns_stub 127\.0\.0\.1:(\d+)") { $logged = [int]$Matches[1] }
        }
        $mapped = $null
        if (Test-Path -LiteralPath $MapPath) {
            $line = (Read-SharedText $MapPath).Trim()
            if ($line -match "^127\.0\.0\.1 (\d+)$") { $mapped = [int]$Matches[1] }
        }
        if ($logged -and $mapped -and ($logged -eq $mapped)) { return $logged }
        Start-Sleep -Milliseconds 50
    }
    throw "dns-stub did not publish a matching map+log port"
}

function Test-VireDnsStub {
    param(
        [Parameter(Mandatory = $true)][int]$Port,
        [int]$TimeoutMs = 2000
    )
    $q = [byte[]](0x11, 0x11, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x6f, 0x6b, 0x04, 0x74, 0x65, 0x73, 0x74, 0x00, 0x00, 0x01, 0x00, 0x01)
    $udp = New-Object System.Net.Sockets.UdpClient
    try {
        $udp.Client.Bind((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
        $udp.Client.ReceiveTimeout = $TimeoutMs
        $udp.Connect([System.Net.IPAddress]::Loopback, $Port)
        [void]$udp.Send($q, $q.Length)
        $from = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
        $got = $udp.Receive([ref]$from)
        if ($got -and $got.Length -ge 16) {
            $tail = $got[($got.Length - 4)..($got.Length - 1)]
            if ($tail[0] -eq 127 -and $tail[1] -eq 0 -and $tail[2] -eq 0 -and $tail[3] -eq 1) {
                return "stub_selfcheck ok bytes=$($got.Length)"
            }
        }
        return ("stub_selfcheck timeout unexpected_len=" + $(if ($got) { $got.Length } else { 0 }))
    } catch {
        return ("stub_selfcheck timeout ERR=" + $_.Exception.Message)
    } finally {
        try { $udp.Close() } catch { }
    }
}

function Start-VireProcess {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$ArgumentList,
        [string]$WorkingDirectory,
        [hashtable]$ExtraEnv,
        [switch]$DrainOutput
    )
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    if ($ArgumentList) { $psi.Arguments = ConvertTo-ProcessArguments -Argv $ArgumentList }
    $psi.WorkingDirectory = $(if ($WorkingDirectory) { $WorkingDirectory } else { (Get-Location).Path })
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    # PS 5.1 / .NET Framework: touching EnvironmentVariables replaces inherit
    # with a snapshot that can omit vars set later. Copy the process block,
    # then force allow-listed VIRE_DNS (test stub) if the parent has it.
    $block = [Environment]::GetEnvironmentVariables("Process")
    foreach ($key in @($block.Keys)) {
        $psi.EnvironmentVariables[$key] = [string]$block[$key]
    }
    $dns = [Environment]::GetEnvironmentVariable("VIRE_DNS", "Process")
    if (-not $dns) { $dns = $env:VIRE_DNS }
    if ($dns) { $psi.EnvironmentVariables["VIRE_DNS"] = [string]$dns }
    if ($ExtraEnv) {
        foreach ($k in $ExtraEnv.Keys) {
            $psi.EnvironmentVariables[$k] = [string]$ExtraEnv[$k]
        }
    }
    $proc = [System.Diagnostics.Process]::Start($psi)
    if ($DrainOutput) {
        $proc.add_OutputDataReceived({ })
        $proc.add_ErrorDataReceived({ })
        $proc.BeginOutputReadLine()
        $proc.BeginErrorReadLine()
    }
    return $proc
}

function Get-ListenPort {
    param(
        [Parameter(Mandatory = $true)][System.Diagnostics.Process]$Proc,
        [int]$Seconds = 12
    )
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    $buf = New-Object System.Text.StringBuilder
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($Proc.HasExited) {
            $tail = ""
            try { $tail = $Proc.StandardOutput.ReadToEnd() } catch { }
            $err = ""
            try { $err = $Proc.StandardError.ReadToEnd() } catch { }
            throw ("no listen port (exited $($Proc.ExitCode)): $buf $tail $err")
        }
        $ms = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($ms -lt 1) { break }
        $task = $Proc.StandardOutput.ReadLineAsync()
        if (-not $task.Wait($ms)) { break }
        $line = $task.Result
        if ($null -eq $line) { Start-Sleep -Milliseconds 50; continue }
        [void]$buf.AppendLine($line)
        if ($line -match "listening on 127.0.0.1:(\d+)") { return [int]$Matches[1] }
    }
    $err = ""
    try { $err = $Proc.StandardError.ReadToEnd() } catch { }
    throw "no listen port: $buf $err"
}

