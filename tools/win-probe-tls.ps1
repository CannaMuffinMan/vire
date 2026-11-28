# Read-only Windows TLS probe for CouchStation. No installs. Under 2 minutes.
# Prints cert-load exception chains, SslStream server results, SChannel PFX flag,
# and PE tls_listen/tls_wrap exit text. Always exits 0 after PROBE_DONE.
$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$env:VIRE_HEADLESS = "1"
Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
Write-Output "probe_sha $((git rev-parse HEAD).Trim())"
Write-Output "probe_os $([Environment]::OSVersion.VersionString)"
Write-Output "probe_64 $([Environment]::Is64BitOperatingSystem)"

$pe = Get-Content -Raw (Join-Path $Root "src/rt-tls-pe.vire")
if ($pe -match "65537") { Write-Output "src_pfx_flags 65537 PKCS12_VIRTUAL_ISOLATION_KEY|CRYPT_EXPORTABLE" } else { Write-Output "src_pfx_flags missing_65537" }
if ($pe -match "32769") { Write-Output "src_pfx_old_nopersist 32769 still present" }
if ($pe -match "tls_sch44") { Write-Output "src_sch_dwflags tls_sch44" } else { Write-Output "src_sch_dwflags missing_tls_sch44" }

$tlsCs = Get-Content -Raw (Join-Path $Root "VireTls.cs")
Write-Output "src_has_ephemeral $($tlsCs -match 'EphemeralKeySet')"
Write-Output "src_has_persist $($tlsCs -match 'PersistKeySet')"
Write-Output "src_has_delete $($tlsCs -match 'DeleteImportedKey')"
Write-Output "src_has_context $($tlsCs -match 'SslStreamCertificateContext')"

Add-Type -ReferencedAssemblies @("System.Security.Cryptography","System.Security.Cryptography.X509Certificates","System.Net.Security","System.Net.Primitives") -TypeDefinition @"
using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
public static class WinTlsProbe {
  public static void Run(string dir) {
    Directory.CreateDirectory(dir);
    using (RSA rsa = RSA.Create(2048)) {
      CertificateRequest req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
      SubjectAlternativeNameBuilder san = new SubjectAlternativeNameBuilder();
      san.AddDnsName("localhost");
      san.AddIpAddress(IPAddress.Loopback);
      req.CertificateExtensions.Add(san.Build());
      using (X509Certificate2 pem = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1))) {
        string certPem = pem.ExportCertificatePem();
        string keyPem = rsa.ExportRSAPrivateKeyPem();
        string pw = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        byte[] pfx = pem.Export(X509ContentType.Pfx, pw);
        Try("CreateFromPem", delegate {
          using (X509Certificate2 c = X509Certificate2.CreateFromPem(certPem, keyPem))
            Console.WriteLine("CreateFromPem has_key=" + c.HasPrivateKey + " exportable_try=" + CanExport(c));
        });
        Try("EphemeralKeySet", delegate {
          using (X509Certificate2 c = X509CertificateLoader.LoadPkcs12(pfx, pw, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet))
            Console.WriteLine("EphemeralKeySet has_key=" + c.HasPrivateKey + " exportable_try=" + CanExport(c));
        });
        Try("Exportable_only", delegate {
          using (X509Certificate2 c = X509CertificateLoader.LoadPkcs12(pfx, pw, X509KeyStorageFlags.Exportable))
            Console.WriteLine("Exportable_only has_key=" + c.HasPrivateKey + " exportable_try=" + CanExport(c));
        });
        Try("Persist_Machine", delegate {
          using (X509Certificate2 c = X509CertificateLoader.LoadPkcs12(pfx, pw, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet))
            Console.WriteLine("Persist_Machine has_key=" + c.HasPrivateKey + " exportable_try=" + CanExport(c));
        });
        Try("BindFromPem", delegate {
          using (X509Certificate2 loaded = X509Certificate2.CreateFromPem(certPem, keyPem))
          using (RSA k = loaded.GetRSAPrivateKey()) {
            RSA eph = RSA.Create();
            eph.ImportParameters(k.ExportParameters(true));
            using (X509Certificate2 bound = loaded.CopyWithPrivateKey(eph))
              ServeOnce(bound, "BindFromPem");
          }
        });
        Try("BindFromExportablePfx", delegate {
          using (X509Certificate2 loaded = X509CertificateLoader.LoadPkcs12(pfx, pw, X509KeyStorageFlags.Exportable))
          using (RSA k = loaded.GetRSAPrivateKey()) {
            RSA eph = RSA.Create();
            eph.ImportParameters(k.ExportParameters(true));
            using (X509Certificate2 bound = loaded.CopyWithPrivateKey(eph))
              ServeOnce(bound, "BindFromExportablePfx");
          }
        });
        CryptographicOperations.ZeroMemory(pfx);
      }
    }
  }
  static bool CanExport(X509Certificate2 c) {
    try {
      using (RSA k = c.GetRSAPrivateKey()) {
        if (k == null) return false;
        k.ExportParameters(true);
        return true;
      }
    } catch (Exception ex) {
      Console.WriteLine("export_fail " + ex.GetType().FullName + " " + OneLine(ex));
      return false;
    }
  }
  static void ServeOnce(X509Certificate2 cert, string tag) {
    TcpListener l = new TcpListener(IPAddress.Loopback, 0);
    l.Start();
    int port = ((IPEndPoint)l.LocalEndpoint).Port;
    Exception serverEx = null;
    Thread t = new Thread(() => {
      try {
        using (TcpClient c = l.AcceptTcpClient())
        using (SslStream s = new SslStream(c.GetStream(), false)) {
          s.AuthenticateAsServer(new SslServerAuthenticationOptions {
            ServerCertificateContext = SslStreamCertificateContext.Create(cert, null, true),
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            ClientCertificateRequired = false
          });
          Console.WriteLine(tag + " server_ok proto=" + s.SslProtocol);
        }
      } catch (Exception ex) { serverEx = ex; }
    });
    t.IsBackground = true;
    t.Start();
    try {
      using (TcpClient c = new TcpClient()) {
        c.Connect(IPAddress.Loopback, port);
        using (SslStream s = new SslStream(c.GetStream(), false, delegate { return true; })) {
          s.AuthenticateAsClient("localhost");
          Console.WriteLine(tag + " client_ok proto=" + s.SslProtocol);
        }
      }
    } catch (Exception ex) {
      Console.WriteLine(tag + " client_fail " + ex.GetType().FullName + " " + OneLine(ex));
      for (Exception i = ex.InnerException; i != null; i = i.InnerException)
        Console.WriteLine(tag + " inner " + i.GetType().FullName + " " + OneLine(i));
    }
    t.Join(3000);
    if (serverEx != null) {
      Console.WriteLine(tag + " server_fail " + serverEx.GetType().FullName + " " + OneLine(serverEx));
      for (Exception i = serverEx.InnerException; i != null; i = i.InnerException)
        Console.WriteLine(tag + " server_inner " + i.GetType().FullName + " " + OneLine(i));
    }
    try { l.Stop(); } catch (Exception) { }
  }
  static void Try(string name, Action a) {
    Console.WriteLine("case " + name);
    try { a(); Console.WriteLine(name + " ok"); }
    catch (Exception ex) {
      Console.WriteLine(name + " fail " + ex.GetType().FullName + " " + OneLine(ex));
      for (Exception i = ex.InnerException; i != null; i = i.InnerException)
        Console.WriteLine(name + " inner " + i.GetType().FullName + " " + OneLine(i));
    }
  }
  static string OneLine(Exception ex) {
    string m = ex.Message;
    if (m == null) return "";
    return m.Replace("\r", " ").Replace("\n", " ");
  }
}
"@

$probeDir = Join-Path $Root "data/win-probe-tls"
New-Item -ItemType Directory -Force -Path $probeDir | Out-Null
try { [WinTlsProbe]::Run($probeDir) } catch { Write-Output "AddType_or_Run fail $($_.Exception.GetType().FullName) $($_.Exception.Message)" }

$dll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (Test-Path $dll) {
  $guest = Join-Path $probeDir "listen.vire"
  Set-Content -LiteralPath $guest -Value "define route with method, path, body`n  return `"`{`\`"ok`\`":true`}`"`nend`ndefine main`n  tls_listen with 0, `"data/tls-health-cert.pem`", `"data/tls-health-key.pem`"`nend`n"
  New-Item -ItemType Directory -Force -Path (Join-Path $probeDir "data") | Out-Null
  $p = Start-Process -FilePath "dotnet" -ArgumentList @("exec", $dll, "listen.vire") -WorkingDirectory $probeDir -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $probeDir "host-listen.out") -RedirectStandardError (Join-Path $probeDir "host-listen.err")
  if (-not $p.WaitForExit(8000)) { try { $p.Kill() } catch { } }
  $p.WaitForExit()
  Write-Output "host_tls_listen_exit $($p.ExitCode)"
  if (Test-Path (Join-Path $probeDir "host-listen.out")) { Write-Output ("host_tls_listen_out " + ((Get-Content -Raw (Join-Path $probeDir "host-listen.out")) -replace '\s+', ' ').Trim()) }
  if (Test-Path (Join-Path $probeDir "host-listen.err")) { Write-Output ("host_tls_listen_err " + ((Get-Content -Raw (Join-Path $probeDir "host-listen.err")) -replace '\s+', ' ').Trim()) }

  $src = Join-Path $Root "data/win-probe-wrap.vire"
  Set-Content -LiteralPath $src -Value "define main`n  let h be connect with `"127.0.0.1`", 1`n  tls_wrap with h, `"localhost`", `"`", 1`nend`n"
  Remove-Item Env:VIRE_BUDGET -ErrorAction SilentlyContinue
  $hex = Join-Path $Root "data/win-probe-wrap.hex"
  & dotnet exec $dll --compiler compile-native.vire data/win-probe-wrap.vire data/win-probe-wrap.hex pe 2>&1 | Out-String | Write-Output
  Write-Output "pe_wrap_compile_exit $LASTEXITCODE"
} else {
  Write-Output "missing_vire_dll"
}

Write-Output "PROBE_DONE"
Write-Output "PASS_AFTER win-probe-tls printed cert-load and handshake facts"
exit 0
