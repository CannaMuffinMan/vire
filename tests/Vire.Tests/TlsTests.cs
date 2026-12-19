using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using Xunit;

public class TlsTests
{
    [Fact]
    public void DualModeTlsConnectRefusesPrivate()
    {
        DualMode.DualRun run = DualMode.RunSource(
            "define main\n  tls_connect with \"10.0.0.1\", 443, \"x\", \"\"\nend\n", null);
        Assert.True(run.Matched, Diff(run));
        Assert.Equal(1, run.InterpCode);
        Assert.Contains("private", run.InterpErr);
    }

    [Fact]
    public void DualModeTlsConnectNeedsFourValues()
    {
        DualMode.DualRun run = DualMode.RunSource(
            "define main\n  tls_connect with \"127.0.0.1\", 443\nend\n", null);
        Assert.True(run.Matched, Diff(run));
        Assert.Equal(1, run.InterpCode);
        Assert.Contains("tls_connect takes 4", run.InterpErr);
    }

    [Fact]
    public void DualModeTlsConnectRefusesPathTraversal()
    {
        DualMode.DualRun run = DualMode.RunSource(
            "define main\n  tls_connect with \"127.0.0.1\", 443, \"localhost\", \"../etc/passwd\"\nend\n", null);
        Assert.True(run.Matched, Diff(run));
        Assert.Equal(1, run.InterpCode);
        Assert.Contains("folder", DualMode.Norm(run.InterpErr) + DualMode.Norm(run.InterpOut));
    }

    [Fact]
    public void DualModeTlsConnectRefusesAbsoluteOutsideGate()
    {
        DualMode.DualRun run = DualMode.RunSource(
            "define main\n  tls_connect with \"127.0.0.1\", 443, \"localhost\", \"/etc/passwd\"\nend\n", null);
        Assert.True(run.Matched, Diff(run));
        Assert.Equal(1, run.InterpCode);
        string err = DualMode.Norm(run.InterpErr) + DualMode.Norm(run.InterpOut);
        Assert.True(err.Contains("folder") || err.Contains("inside") || err.Contains("path"), err);
    }

    [Fact]
    public void NativeCompilerWiresTlsBuiltins()
    {
        string root = DualMode.FindRoot();
        string native = File.ReadAllText(Path.Combine(root, "compile-native.vire"));
        Assert.Contains("tls_connect", native);
        Assert.Contains("tls_wrap", native);
        Assert.Contains("tls_peer_cert", native);
        Assert.Contains("tls_end_point", native);
        Assert.Contains("rt_tls_peer_cert", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        Assert.Contains("SHA384", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        Assert.Contains("SHA512", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        Assert.Contains("rt_tls_peer_cert", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire")));
        Assert.Contains("rt_tls_connect", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        Assert.Contains("rt_tls_wrap", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        Assert.Contains("rt_tls_listen", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        string elfTls = File.ReadAllText(Path.Combine(root, "src", "rt-tls-elf.vire"));
        Assert.Contains("76, 137, 77, 208", elfTls);
        Assert.DoesNotContain("emitList with image, [72, 137, 85, 208]\n  emitList with image, [72, 137, 85, 224]", elfTls);
        Assert.Contains("4c894dd0", File.ReadAllText(Path.Combine(root, "src", "rt-tls-elf-blob.txt")));
        Assert.Contains("rt_tls_wrap", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire")));
        Assert.Contains("76, 137, 77, 208", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire")));
        Assert.Contains("4c894dd0", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-blob.txt")));
        string peTlsSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        Assert.Contains("85d2740ac6010048ffc1ffca75f6c3", peTlsSrc);
        Assert.DoesNotContain("85d27409c6000048ffc1ffc975f7c3", peTlsSrc);
        Assert.Contains("SEC_E_UNKNOWN_CREDENTIALS", peTlsSrc);
        Assert.DoesNotContain("emitU32 with image, 32769", peTlsSrc);
        Assert.Contains("emitU32 with image, 65537", peTlsSrc);
        Assert.Contains("tls_sch56", peTlsSrc);
        Assert.Contains("tls_sch72", peTlsSrc);
        Assert.Contains("CRYPT_STRING_BASE64_ANY", peTlsSrc);
        Assert.Contains("[49, 210, 65, 184]\n  emitU32 with image, 6", peTlsSrc);
        Assert.DoesNotContain("[49, 210, 65, 184]\n  emitU32 with image, 1", peTlsSrc);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_bufs\", 18000", peTlsSrc);
        Assert.DoesNotContain("emitMovQwordImm32At with image, fixes, \"tls_bufs8\", 0", peTlsSrc);
        Assert.Contains("iat_fcb", peTlsSrc);
        Assert.Contains("tls_sch44", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        Assert.Contains("needWs", File.ReadAllText(Path.Combine(root, "compile-native.vire")));
        Assert.Contains("openPeTlsImage", File.ReadAllText(Path.Combine(root, "src", "pe.vire")));
        Assert.Contains("openTlsPeImage", File.ReadAllText(Path.Combine(root, "src", "pe.vire")));
        Assert.Contains("secur32.dll", File.ReadAllText(Path.Combine(root, "src", "pe.vire")));
        Assert.Contains("InitializeSecurityContextA", File.ReadAllText(Path.Combine(root, "src", "pe.vire")));
        Assert.Contains("SSL_VERIFY", File.ReadAllText(Path.Combine(root, "docs", "native-tls.md")));
        Assert.DoesNotContain("SSL_VERIFY_NONE", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        Assert.DoesNotContain("native tls_listen is fail-closed", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        string peTls = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        string peImg = File.ReadAllText(Path.Combine(root, "src", "pe.vire"));
        Assert.Contains("AcquireCredentialsHandleA", peImg);
        Assert.Contains("InitializeSecurityContextA", peImg);
        Assert.Contains("AcceptSecurityContext", peImg);
        Assert.Contains("EncryptMessage", peImg);
        Assert.Contains("iat_ach", peTls);
        Assert.Contains("iat_isc", peTls);
        Assert.Contains("iat_asc", peTls);
        Assert.Contains("iat_enc", peTls);
        Assert.DoesNotContain("SCH_CRED_NO_SERVERNAME_CHECK", peTls);
        Assert.Contains("SCH_CRED_MANUAL_CRED_VALIDATION", peTls);
        Assert.DoesNotContain("SCH_CRED_AUTO_CRED_VALIDATION", peTls);
        Assert.Contains("SCH_CRED_NO_DEFAULT_CREDS", peTls);
        Assert.Contains("tls_verify", peTls);
        Assert.Contains("CERT_CHAIN_POLICY_SSL", peTls);
        Assert.Contains("hExclusiveRoot", peTls);
        Assert.Contains("199, 64, 80", peTls);
        Assert.Contains("emitU32 with image, 1", peTls);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_vfy\", 88", peTls);
        Assert.Contains("pwszServerName", peTls);
        Assert.Contains("CERT_CHAIN_POLICY_PARA", peTls);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_pol\", 16", peTls);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_sslx\", 24", peTls);
        Assert.Contains("fixes, \"tls_pol\"", peTls);
        Assert.Contains("fixes, \"tls_polst\"", peTls);
        Assert.Contains("185", peTls);
        Assert.Contains("tls_pol_dump", peTls);
        Assert.Contains("tv_nodump", peTls);
        Assert.Contains("ths_asc_rdx", peTls);
        Assert.DoesNotContain("SCH_CRED_IGNORE_NO_REVOCATION_CHECK", peTls);
        Assert.Contains("openTlsPeImage", File.ReadAllText(Path.Combine(root, "src", "pe.vire")));
        Assert.Contains("openTlsPeImage", native);
    }

    [Fact]
    public void HostTlsRecvTwoRecordsAndSplitAcrossRecvs()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "tls-two-rec", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(work, "data"));
        string certPath = Path.Combine(work, "data", "tls-test-cert.pem");
        string keyPath = Path.Combine(work, "data", "tls-test-key.pem");
        MakeSelfSignedPem(certPath, keyPath);
        TcpListener listen = new TcpListener(IPAddress.Loopback, 0);
        listen.Start();
        int port = ((IPEndPoint)listen.LocalEndpoint).Port;
        CancellationTokenSource cts = new CancellationTokenSource();
        Thread server = new Thread(() =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    if (!listen.Pending())
                    {
                        Thread.Sleep(20);
                        continue;
                    }
                    TcpClient tcp = listen.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(_ => ServeTwoRecords(tcp, certPath, keyPath));
                }
            }
            catch (Exception) { }
        });
        server.IsBackground = true;
        server.Start();
        try
        {
            string src =
                "define main\n" +
                "  let h be tls_connect with \"127.0.0.1\", " + port + ", \"localhost\", \"data/tls-test-cert.pem\"\n" +
                "  let a be tls_recv with h, 5\n" +
                "  let b be tls_recv with h, 5\n" +
                "  let c be tls_recv with h, 3\n" +
                "  let d be tls_recv with h, 5\n" +
                "  tls_close with h\n" +
                "  say a\n  say b\n  say c\n  say d\n" +
                "end\n";
            File.WriteAllText(Path.Combine(work, "prog.vire"), src);
            DualMode.Proc interp = DualMode.RunVire(root, new string[] { "prog.vire" }, work);
            Assert.True(interp.Code == 0, DualMode.Norm(interp.Out + " " + interp.Err));
            string got = DualMode.Norm(interp.Out);
            Assert.Contains("REC1!", got);
            Assert.Contains("REC2!", got);
            Assert.Contains("SPL", got);
            Assert.Contains("ITME!", got);
            if (OperatingSystem.IsLinux())
            {
                DualMode.Proc compiled = DualMode.RunVire(
                    root,
                    new string[] { "compile-native.vire", Rel(work, "prog.vire"), Rel(work, "prog.hex"), "elf" },
                    root);
                Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
                string hex = File.ReadAllText(Path.Combine(root, Rel(work, "prog.hex"))).Trim();
                byte[] elf = new byte[hex.Length / 2];
                for (int i = 0; i < elf.Length; i++)
                    elf[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                string elfPath = Path.Combine(work, "prog.elf");
                File.WriteAllBytes(elfPath, elf);
                ProcessStartInfo chmod = new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"");
                chmod.UseShellExecute = false;
                Process.Start(chmod).WaitForExit(5000);
                ProcessStartInfo run = new ProcessStartInfo(elfPath);
                run.WorkingDirectory = work;
                run.RedirectStandardOutput = true;
                run.RedirectStandardError = true;
                run.UseShellExecute = false;
                Process native = Process.Start(run);
                Assert.True(native.WaitForExit(20000), "native tls leftover recv timed out");
                string nout = DualMode.Norm(native.StandardOutput.ReadToEnd() + " " + native.StandardError.ReadToEnd());
                Assert.True(native.ExitCode == 0, nout);
                Assert.Contains("REC1!", nout);
                Assert.Contains("REC2!", nout);
                Assert.Contains("SPL", nout);
                Assert.Contains("ITME!", nout);
            }
        }
        finally
        {
            cts.Cancel();
            try { listen.Stop(); } catch (Exception) { }
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static string Rel(string work, string name)
    {
        string root = DualMode.FindRoot();
        return Path.GetRelativePath(root, Path.Combine(work, name)).Replace('\\', '/');
    }

    static void ServeTwoRecords(TcpClient tcp, string certPath, string keyPath)
    {
        try
        {
            using (tcp)
            using (X509Certificate2 cert = VireTls.LoadPemPair(certPath, keyPath, 1, 1))
            using (SslStream ssl = new SslStream(tcp.GetStream(), false))
            {
                ssl.AuthenticateAsServer(cert, false, SslProtocols.Tls12 | SslProtocols.Tls13, false);
                byte[] rec1 = Encoding.ASCII.GetBytes("REC1!");
                byte[] rec2 = Encoding.ASCII.GetBytes("REC2!");
                byte[] rec3 = Encoding.ASCII.GetBytes("SPLITME!");
                ssl.Write(rec1, 0, rec1.Length);
                ssl.Flush();
                ssl.Write(rec2, 0, rec2.Length);
                ssl.Flush();
                ssl.Write(rec3, 0, rec3.Length);
                ssl.Flush();
                Thread.Sleep(2000);
            }
        }
        catch (Exception) { }
    }

    static void MakeSelfSignedPem(string certPath, string keyPath)
    {
        using (RSA rsa = RSA.Create(2048))
        {
            CertificateRequest req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            SubjectAlternativeNameBuilder san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("localhost");
            san.AddIpAddress(IPAddress.Loopback);
            req.CertificateExtensions.Add(san.Build());
            using (X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1)))
            {
                File.WriteAllText(certPath, cert.ExportCertificatePem());
                File.WriteAllText(keyPath, rsa.ExportRSAPrivateKeyPem());
            }
        }
    }

    [Fact]
    public void HostTlsHandshakeAgainstOpensslIfPresent()
    {
        if (!HasOpenssl()) return;
        string root = DualMode.FindRoot();
        string data = Path.Combine(root, "data");
        Directory.CreateDirectory(data);
        string cert = Path.Combine(data, "tls-test-cert.pem");
        string key = Path.Combine(data, "tls-test-key.pem");
        MakeCert(cert, key);
        int port = FreePort();
        Process server = StartOpenssl(new string[] { "s_server", "-accept", port.ToString(), "-cert", cert, "-key", key, "-www", "-tls1_2" });
        try
        {
            WaitPort(port);
            string work = Path.Combine(root, "data", "tls-host");
            Directory.CreateDirectory(Path.Combine(work, "data"));
            File.Copy(cert, Path.Combine(work, "data", "tls-test-cert.pem"), true);
            string src = "define main\n  let h be tls_connect with \"127.0.0.1\", " + port + ", \"localhost\", \"data/tls-test-cert.pem\"\n  tls_send with h, \"GET / HTTP/1.0\\r\\n\\r\\n\"\n  let got be tls_recv with h, 200\n  tls_close with h\n  say got\nend\n";
            File.WriteAllText(Path.Combine(work, "prog.vire"), src);
            DualMode.Proc interp = DualMode.RunVire(root, new string[] { "prog.vire" }, work);
            Assert.Equal(0, interp.Code);
            Assert.Contains("HTTP", interp.Out);
        }
        finally
        {
            try { server.Kill(); } catch (Exception) { }
        }
    }

    static bool HasOpenssl()
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo("openssl", "version");
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.UseShellExecute = false;
            Process p = Process.Start(info);
            p.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }

    static void MakeCert(string cert, string key)
    {
        ProcessStartInfo info = new ProcessStartInfo("openssl",
            "req -x509 -newkey rsa:2048 -keyout \"" + key + "\" -out \"" + cert + "\" -days 1 -nodes -subj /CN=localhost");
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        Process p = Process.Start(info);
        p.WaitForExit(15000);
        if (p.ExitCode != 0) throw new InvalidOperationException(p.StandardError.ReadToEnd());
    }

    static Process StartOpenssl(string[] args)
    {
        ProcessStartInfo info = new ProcessStartInfo();
        info.FileName = "openssl";
        info.Arguments = string.Join(" ", args);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        return Process.Start(info);
    }

    static int FreePort()
    {
        TcpListener l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    [Fact]
    public void TlsWrapDeletesUnusedCheckhostStoreAndAlwaysVerifies()
    {
        string root = DualMode.FindRoot();
        string pe = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        int wrap = pe.IndexOf("pin with labels, \"rt_tls_wrap\"", StringComparison.Ordinal);
        int next = pe.IndexOf("pin with labels, \"rt_tls_connect\"", wrap);
        string peWrap = pe.Substring(wrap, next - wrap);
        Assert.Contains("73, 131, 249, 1, 15, 135", peWrap);
        Assert.DoesNotContain("emitRel with image, fixes, \"tls_checkhost\"", peWrap);
        Assert.Contains("tls_nameptr", peWrap);
        Assert.DoesNotContain("SCH_CRED_NO_SERVERNAME_CHECK", pe);
        string elf = File.ReadAllText(Path.Combine(root, "src", "rt-tls-elf.vire"));
        int ewrap = elf.IndexOf("pin with labels, \"rt_tls_wrap\"", StringComparison.Ordinal);
        int enext = elf.IndexOf("pin with labels, \"rt_tls_connect\"", ewrap);
        string elfWrap = elf.Substring(ewrap, enext - ewrap);
        Assert.DoesNotContain("emitRel with image, fixes, \"tls_checkhost\"", elfWrap);
        Assert.Contains("iat_sethost", elf);
        Assert.Contains("tls_checkhost", File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire")));
        Assert.Contains("tls_wrap with h, name, ca, check", File.ReadAllText(Path.Combine(root, "src", "rt-pg.vire")));
    }

    static void WaitPort(int port)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < until)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    c.Connect("127.0.0.1", port);
                    return;
                }
            }
            catch (Exception) { Thread.Sleep(50); }
        }
        throw new TimeoutException("openssl s_server");
    }

    static string Diff(DualMode.DualRun run)
    {
        return "interp=" + run.InterpCode + " compiled=" + run.CompCode
            + " err=" + DualMode.Norm(run.InterpErr) + "/" + DualMode.Norm(run.CompErr);
    }
}
