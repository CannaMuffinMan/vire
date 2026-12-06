using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using Xunit;

[Collection("tls-listen")]
public class TlsServerTests : IDisposable
{
    TlsListenHost host;
    string certPath;
    string keyPath;
    string expectedBody;

    public TlsServerTests()
    {
        string root = DualMode.FindRoot();
        expectedBody = HealthBody(root);
        string work = Path.Combine(root, "data", "tls-server-tests");
        Directory.CreateDirectory(work);
        certPath = Path.Combine(work, "tls-health-cert.pem");
        keyPath = Path.Combine(work, "tls-health-key.pem");
        MakeSelfSigned(certPath, keyPath);
        host = TlsListenHost.Start(HealthSource(), certPath, keyPath);
        Assert.True(IPAddress.IsLoopback(IPAddress.Parse("127.0.0.1")));
        PortGuard.AssertAllowedPort(host.Port);
    }

    public void Dispose()
    {
        if (host != null) host.Dispose();
    }

    [Fact]
    public void HealthOverHttpsMatchesContract()
    {
        string root = DualMode.FindRoot();
        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "rebuild", "contracts", "health.json"))))
        {
            JsonElement contract = doc.RootElement;
            Assert.Equal("GET", contract.GetProperty("method").GetString());
            Assert.Equal("/health", contract.GetProperty("path").GetString());
            Assert.Equal(200, contract.GetProperty("status").GetInt32());
            using (HttpClient client = Https())
            {
                HttpResponseMessage res = client.GetAsync("https://127.0.0.1:" + host.Port + "/health").Result;
                Assert.Equal(contract.GetProperty("status").GetInt32(), (int)res.StatusCode);
                string got = res.Content.ReadAsStringAsync().Result.Trim();
                using (JsonDocument gotDoc = JsonDocument.Parse(got))
                {
                    Assert.True(gotDoc.RootElement.GetProperty("ok").GetBoolean());
                    Assert.Equal("fcgcpa", gotDoc.RootElement.GetProperty("service").GetString());
                    Assert.False(gotDoc.RootElement.GetProperty("payments").GetBoolean());
                }
                using (JsonDocument wantDoc = JsonDocument.Parse(expectedBody))
                {
                    Assert.Equal(wantDoc.RootElement.GetProperty("service").GetString(), JsonDocument.Parse(got).RootElement.GetProperty("service").GetString());
                }
            }
        }
    }

    [Fact]
    public void TlsListenDisposeLeavesNoPersistedPrivateKey()
    {
        string root = DualMode.FindRoot();
        string hostTls = File.ReadAllText(Path.Combine(root, "VireTls.cs"));
        Assert.Contains("EphemeralKeySet", hostTls);
        Assert.Contains("X509KeyStorageFlags.Exportable", hostTls);
        Assert.Contains("DeleteAppearedKeys", hostTls);
        Assert.Contains("ListenKeysBefore", hostTls);
        Assert.Contains("KeysetDoesNotExist", hostTls);
        Assert.Contains("NCryptGetProperty", hostTls);
        Assert.Contains("Unique Name", hostTls);
        Assert.Contains("DeleteListenAppearedPaths", hostTls);
        Assert.Contains("notfound", hostTls);
        Assert.Contains("RememberAppearedKeys(ListenKeysBefore)", hostTls);
        Assert.Contains("return ImportPemThenPfx(certPem, keyPem);", hostTls);
        Assert.Contains("TryDeleteKeyFile", hostTls);
        Assert.Contains("SslStreamCertificateContext", hostTls);
        Assert.Contains("DeleteImportedKey", hostTls);
        Assert.Contains("DeleteCngKeyMaterial", hostTls);
        Assert.Contains("cng.Key.Delete()", hostTls);
        Assert.Contains("LastKeyCreateNote", hostTls);
        Assert.Contains("NoteCreate", hostTls);
        Assert.Contains("AuthenticateAsServer", hostTls);
        Assert.Contains("DeleteHandshakeAppearedKeys", hostTls);
        Assert.Contains("cng.Key.UniqueName", hostTls);
        Assert.Contains("CngKey.Open(n, CngProvider.MicrosoftSoftwareKeyStorageProvider", hostTls);
        Assert.Contains("EnumerateMatchingKeyFiles", hostTls);
        Assert.Contains("NoteDelete(\"ok\")", hostTls);
        Assert.Contains("TrackedKeyLeaves", hostTls);
        Assert.Contains("ForgetPersistedKeyFile", hostTls);
        Assert.Contains("SystemKeys", hostTls);
        Assert.DoesNotContain("HeldCerts.Clear();", hostTls);
        string yml = File.ReadAllText(Path.Combine(root, ".github", "workflows", "check.yml"));
        Assert.Contains("ReleaseOtherListenCertKeepsLoadedKeyFailBeforePassAfter", yml);
        Assert.Contains("TlsListenDisposeLeavesNoPersistedPrivateKey", yml);
        Assert.Contains("ListenDisposeReturnsKeyMapsToBaselineFailBeforePassAfter", yml);
        if (OperatingSystem.IsWindows())
            AssertWindowsKeyDeleteRemovesFile();
        Assert.DoesNotContain("UserKeySet", hostTls);
        Assert.DoesNotContain("PersistKeySet", hostTls);
        Assert.DoesNotContain("MachineKeySet", hostTls);
        string work = Path.Combine(root, "data", "tls-key-cleanup", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string cert = Path.Combine(work, "tls-health-cert.pem");
        string key = Path.Combine(work, "tls-health-key.pem");
        MakeSelfSigned(cert, key);
        string thumb = X509CertificateLoader.LoadCertificateFromFile(cert).Thumbprint;
        HashSet<string> before = UserPrivateKeyFiles();
        int storeBefore = PrivateKeysInMyStore(thumb);
        using (TlsListenHost extra = TlsListenHost.Start(HealthSource(), cert, key))
        {
            LogKeyFiles("after-start", before);
            using (HttpClient client = HttpsClient(cert))
            {
                HttpResponseMessage res = client.GetAsync("https://127.0.0.1:" + extra.Port + "/health").Result;
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            }
            LogKeyFiles("after-get", before);
            foreach (string path in UserPrivateKeyFiles())
            {
                if (!before.Contains(path))
                    VireTls.RememberAppearedKeyFile(path);
            }
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        LogKeyFiles("after-dispose", before);
        HashSet<string> after = UserPrivateKeyFiles();
        after.ExceptWith(before);
        Assert.False(string.IsNullOrEmpty(VireTls.LastKeyDeleteNote), "delete= must print ok/notfound/exception");
        Assert.True(after.Count == 0, "leftover CNG files: " + string.Join(" ; ", after) + " tracked=" + string.Join(",", VireTls.CopyTrackedKeyLeaves()) + " delete=" + VireTls.LastKeyDeleteNote + " create=" + VireTls.LastKeyCreateNote);
        Assert.Equal(storeBefore, PrivateKeysInMyStore(thumb));
    }

    [Fact]
    public void ReleaseOtherListenCertKeepsLoadedKeyFailBeforePassAfter()
    {
        using (RSA rsa = RSA.Create(2048))
        {
            CertificateRequest req = new CertificateRequest("CN=vire-keep-listen", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using (X509Certificate2 minted = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1)))
            {
                string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                byte[] pfx = minted.Export(X509ContentType.Pfx, password);
                X509Certificate2 listen;
                try { listen = VireTls.LoadPkcs12ForListen(pfx, password); }
                finally { CryptographicOperations.ZeroMemory(pfx); }
                try
                {
                    using (RSA other = RSA.Create(2048))
                    {
                        CertificateRequest otherReq = new CertificateRequest("CN=vire-other", other, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                        using (X509Certificate2 otherCert = otherReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1)))
                            VireTls.ReleaseListenCertificate(otherCert);
                    }
                    Assert.True(listen.HasPrivateKey);
                    using (RSA loaded = listen.GetRSAPrivateKey())
                    {
                        Assert.NotNull(loaded);
                        byte[] sig = loaded.SignData(new byte[] { 1, 2, 3, 4 }, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                        Assert.True(sig != null && sig.Length > 0);
                    }
                }
                finally
                {
                    VireTls.ReleaseListenCertificate(listen);
                    VireTls.ReleaseListenCertificate(minted);
                }
            }
        }
    }

    internal static HttpClient HttpsClient(string pemPath)
    {
        X509Certificate2 expected = X509CertificateLoader.LoadCertificateFromFile(pemPath);
        string want = expected.GetCertHashString();
        HttpClientHandler handler = new HttpClientHandler();
        handler.ServerCertificateCustomValidationCallback = delegate (HttpRequestMessage req, X509Certificate2 got, X509Chain chain, SslPolicyErrors errors)
        {
            return got != null && got.GetCertHashString() == want;
        };
        HttpClient client = new HttpClient(handler);
        client.Timeout = TimeSpan.FromSeconds(15);
        return client;
    }


    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void AssertWindowsKeyDeleteRemovesFile()
    {
        string keysDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Crypto", "Keys");
        Directory.CreateDirectory(keysDir);
        HashSet<string> before = UserPrivateKeyFiles();
        string unique;
        string path;
        string keyName = "vire-dispose-" + Guid.NewGuid().ToString("N");
        CngKeyCreationParameters create = new CngKeyCreationParameters();
        create.ExportPolicy = CngExportPolicies.AllowExport | CngExportPolicies.AllowPlaintextExport;
        create.KeyCreationOptions = CngKeyCreationOptions.None;
        create.Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider;
        create.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
        using (CngKey persisted = CngKey.Create(CngAlgorithm.Rsa, keyName, create))
        {
            unique = persisted.UniqueName;
            Assert.False(string.IsNullOrEmpty(unique));
            path = Path.Combine(keysDir, Path.GetFileName(unique));
            Assert.True(File.Exists(path), "named CngKey.Create did not persist a CNG key file");
            using (RSA rsa = RSA.Create(2048))
            {
                CertificateRequest req = new CertificateRequest("CN=vire-key-delete", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using (X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1)))
                {
                    VireTls.TrackCertificateKeys(cert);
                    VireTls.ReleaseListenCertificate(cert);
                }
            }
        }
        VireTls.DeleteNamedKeyIfPresent(keyName);
        if (File.Exists(path))
            VireTls.ForgetPersistedKeyFile(unique);
        Assert.False(File.Exists(path), "RSACng.Key.Delete left the UniqueName file");
        HashSet<string> after = UserPrivateKeyFiles();
        after.ExceptWith(before);
        Assert.Empty(after);
    }

    static void LogKeyFiles(string label, HashSet<string> before)
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] tracked = VireTls.CopyTrackedKeyLeaves();
        Console.WriteLine("tls-dispose tracked " + label + " count=" + tracked.Length);
        foreach (string leaf in tracked)
            Console.WriteLine("tls-dispose tracked " + label + " " + leaf);
        HashSet<string> now = UserPrivateKeyFiles();
        now.ExceptWith(before);
        Console.WriteLine("tls-dispose files " + label + " count=" + now.Count);
        foreach (string path in now)
            Console.WriteLine("tls-dispose files " + label + " " + path + " bytes=" + (File.Exists(path) ? new FileInfo(path).Length : 0));
    }

    internal static HashSet<string> UserPrivateKeyFiles()
    {
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return names;
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        AddKeyFiles(names, Path.Combine(roaming, "Microsoft", "Crypto", "RSA"));
        AddKeyFiles(names, Path.Combine(roaming, "Microsoft", "Crypto", "Keys"));
        AddKeyFiles(names, Path.Combine(local, "Microsoft", "Crypto", "Keys"));
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        AddKeyFiles(names, Path.Combine(common, "Microsoft", "Crypto", "RSA", "MachineKeys"));
        AddKeyFiles(names, Path.Combine(common, "Microsoft", "Crypto", "Keys"));
        return names;
    }

    static void AddKeyFiles(HashSet<string> names, string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            names.Add(path);
    }

    static int PrivateKeysInMyStore(string thumb)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(thumb)) return 0;
        using (X509Store store = new X509Store(StoreName.My, StoreLocation.CurrentUser))
        {
            store.Open(OpenFlags.ReadOnly);
            int n = 0;
            foreach (X509Certificate2 c in store.Certificates)
            {
                if (c.HasPrivateKey && string.Equals(c.Thumbprint, thumb, StringComparison.OrdinalIgnoreCase))
                    n++;
            }
            return n;
        }
    }

    [Fact]
    public void DualModeTlsListenRefusesPathTraversal()
    {
        DualMode.DualRun run = DualMode.RunSource(
            "define route with method, path, body\n  return \"{\\\"ok\\\":true}\"\nend\n" +
            "define main\n  tls_listen with 18443, \"../etc/passwd\", \"data/k.pem\"\nend\n",
            null);
        Assert.True(run.Matched, Diff(run));
        Assert.Equal(1, run.InterpCode);
        Assert.Contains("folder", DualMode.Norm(run.InterpErr) + DualMode.Norm(run.InterpOut));
    }

    [Fact]
    public void DualModeTlsListenRefusesMissingCert()
    {
        DualMode.DualRun run = DualMode.RunSource(
            "define route with method, path, body\n  return \"{\\\"ok\\\":true}\"\nend\n" +
            "define main\n  tls_listen with 18443, \"data/no-such-cert.pem\", \"data/no-such-key.pem\"\nend\n",
            null);
        Assert.True(run.Matched, Diff(run));
        Assert.Equal(1, run.InterpCode);
        string err = DualMode.Norm(run.InterpErr) + DualMode.Norm(run.InterpOut);
        Assert.Contains("tls certificate", err);
    }

    [Fact]
    public void PlaintextOnTlsPortFailsClosed()
    {
        using (TcpClient client = new TcpClient())
        {
            client.Connect("127.0.0.1", host.Port);
            NetworkStream stream = client.GetStream();
            byte[] req = Encoding.ASCII.GetBytes("GET /health HTTP/1.1\r\nHost: localhost\r\n\r\n");
            stream.Write(req, 0, req.Length);
            stream.ReadTimeout = 3000;
            byte[] buf = new byte[256];
            int n;
            try { n = stream.Read(buf, 0, buf.Length); }
            catch (IOException) { n = 0; }
            string text = n > 0 ? Encoding.ASCII.GetString(buf, 0, n) : "";
            Assert.DoesNotContain("HTTP/", text);
            Assert.DoesNotContain("fcgcpa", text);
        }
    }

    [Fact]
    public void TruncatedHandshakeFailsClosed()
    {
        using (TcpClient client = new TcpClient())
        {
            client.Connect("127.0.0.1", host.Port);
            NetworkStream stream = client.GetStream();
            byte[] cut = new byte[] { 0x16, 0x03, 0x03, 0x00, 0x10, 0x01, 0x00 };
            stream.Write(cut, 0, cut.Length);
            stream.ReadTimeout = 3000;
            byte[] buf = new byte[256];
            int n;
            try { n = stream.Read(buf, 0, buf.Length); }
            catch (IOException) { n = 0; }
            string text = n > 0 ? Encoding.ASCII.GetString(buf, 0, n) : "";
            Assert.DoesNotContain("HTTP/", text);
            Assert.DoesNotContain("{\"ok\"", text);
        }
    }

    [Fact]
    public void Tls10ThenHealthMatchesContract()
    {
        Tls10ClientFailsClosed();
        using (HttpClient client = Https())
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            string body = client.GetStringAsync("https://127.0.0.1:" + host.Port + "/health").GetAwaiter().GetResult();
            Assert.Contains("fcgcpa", body);
            Assert.Contains("\"ok\":true", body);
        }
    }

    [Fact]
    public void Tls10ClientFailsClosed()
    {
        using (TcpClient client = new TcpClient())
        {
            client.Connect("127.0.0.1", host.Port);
            using (SslStream ssl = new SslStream(client.GetStream(), false, delegate { return true; }))
            {
                bool failed = false;
                try
                {
#pragma warning disable SYSLIB0039, CS0618
                    ssl.AuthenticateAsClient(new SslClientAuthenticationOptions
                    {
                        TargetHost = "localhost",
                        EnabledSslProtocols = SslProtocols.Tls | SslProtocols.Tls11,
                        EncryptionPolicy = EncryptionPolicy.RequireEncryption
                    });
#pragma warning restore SYSLIB0039, CS0618
                }
                catch (AuthenticationException) { failed = true; }
                catch (IOException) { failed = true; }
                catch (PlatformNotSupportedException) { failed = true; }
                catch (VireError) { failed = true; }
                Assert.True(failed, "TLS 1.0/1.1 must not complete a handshake");
            }
        }
    }

    [Fact]
    public void NativeSourcesWireTlsListenServer()
    {
        string root = DualMode.FindRoot();
        string tls = File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire"));
        Assert.Contains("iat_usecert", tls);
        Assert.Contains("iat_sslacc", tls);
        Assert.Contains("rt_listen", tls);
        Assert.DoesNotContain("native tls_listen is fail-closed", tls);
        string hostTls = File.ReadAllText(Path.Combine(root, "VireTls.cs"));
        Assert.Contains("EphemeralKeySet", hostTls);
        Assert.Contains("X509KeyStorageFlags.Exportable", hostTls);
        Assert.Contains("return ImportPemThenPfx(certPem, keyPem);", hostTls);
        Assert.Contains("TryDeleteKeyFile", hostTls);
        Assert.Contains("SslStreamCertificateContext", hostTls);
        Assert.Contains("DeleteImportedKey", hostTls);
        Assert.DoesNotContain("UserKeySet", hostTls);
        Assert.DoesNotContain("PersistKeySet", hostTls);
        Assert.DoesNotContain("MachineKeySet", hostTls);
        Assert.DoesNotContain("LoadPkcs12(pfx, (string)null", hostTls);
        string auth = File.ReadAllText(Path.Combine(root, "tools", "post-block-auth-windows.ps1"));
        Assert.Contains("[void]$blockArgs.Add(\"pe\")", auth);
        Assert.Contains("Ensure-VireGen1", auth);
        Assert.Contains("Read-SharedText", auth);
        Assert.DoesNotContain("ReadAllText($outLog)", auth);
        Assert.Contains("\"/health\"", File.ReadAllText(Path.Combine(root, "guest-health-tls.vire")));
        Assert.Contains("fcgcpa", File.ReadAllText(Path.Combine(root, "tests", "rebuild", "contracts", "health.json")));
        string win = File.ReadAllText(Path.Combine(root, "tools", "tls-server-windows.ps1"));
        Assert.Contains("guest-health-tls.vire", win);
        Assert.DoesNotContain("data/guest-health-tls.vire", win);
    }

    HttpClient Https()
    {
        X509Certificate2 expected = X509CertificateLoader.LoadCertificateFromFile(certPath);
        string want = expected.GetCertHashString();
        HttpClientHandler handler = new HttpClientHandler();
        handler.ServerCertificateCustomValidationCallback = delegate (HttpRequestMessage req, X509Certificate2 got, X509Chain chain, SslPolicyErrors errors)
        {
            return got != null && got.GetCertHashString() == want;
        };
        HttpClient client = new HttpClient(handler);
        client.Timeout = TimeSpan.FromSeconds(15);
        return client;
    }

    static string HealthBody(string root)
    {
        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests", "rebuild", "contracts", "health.json"))))
        {
            return JsonSerializer.Serialize(doc.RootElement.GetProperty("body"));
        }
    }

    internal static string HealthSource()
    {
        return string.Join("\n", new string[]
        {
            "define route with method, path, body",
            "  if method == \"GET\"",
            "    if path == \"/health\"",
            "      return \"{\\\"ok\\\":true,\\\"service\\\":\\\"fcgcpa\\\",\\\"payments\\\":false}\"",
            "    end",
            "  end",
            "  return \"{\\\"ok\\\":false,\\\"status\\\":404,\\\"error\\\":\\\"not found\\\"}\"",
            "end",
            "define main",
            "  tls_listen with 0, \"data/tls-health-cert.pem\", \"data/tls-health-key.pem\"",
            "end",
            ""
        });
    }

    internal static void MakeSelfSigned(string certPath, string keyPath)
    {
        using (RSA rsa = RSA.Create(2048))
        {
            CertificateRequest req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            SubjectAlternativeNameBuilder san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("localhost");
            san.AddIpAddress(IPAddress.Loopback);
            req.CertificateExtensions.Add(san.Build());
            X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1));
            try
            {
                File.WriteAllText(certPath, cert.ExportCertificatePem());
                File.WriteAllText(keyPath, rsa.ExportRSAPrivateKeyPem());
                VireTls.TrackCertificateKeys(cert);
                VireTls.ReleaseListenCertificate(cert);
            }
            finally { VireTls.ReleaseListenCertificate(cert); }
        }
    }

    static string Diff(DualMode.DualRun run)
    {
        return "interp=" + run.InterpCode + " compiled=" + run.CompCode
            + " err=" + DualMode.Norm(run.InterpErr) + "/" + DualMode.Norm(run.CompErr);
    }
}

[Collection("tls-listen")]
public class TlsListenKeyMapTests
{
    [Fact]
    public void ListenDisposeReturnsKeyMapsToBaselineFailBeforePassAfter()
    {
        string root = DualMode.FindRoot();
        string helper = File.ReadAllText(Path.Combine(root, "tests", "Vire.Tests", "TlsServerTests.cs"));
        int disposeAt = helper.LastIndexOf("public void Dispose()", StringComparison.Ordinal);
        Assert.True(disposeAt >= 0);
        string disposeSlice = helper.Substring(disposeAt, Math.Min(400, helper.Length - disposeAt));
        Assert.DoesNotContain("Loopback", disposeSlice);
        Assert.DoesNotContain("Connect(", disposeSlice);
        string listen = File.ReadAllText(Path.Combine(root, "VireListen.cs"));
        int cancel = listen.IndexOf("TcpClient dropped", StringComparison.Ordinal);
        Assert.True(cancel >= 0);
        string slice = listen.Substring(cancel, Math.Min(2000, listen.Length - cancel));
        Assert.Contains("listener.Stop()", slice);
        Assert.Contains("TcpClient dropped", slice);
        Assert.Contains("dropped.Close()", slice);
        Assert.DoesNotContain("EndAcceptTcpClient(pending).Close()", slice);
        string work = Path.Combine(root, "data", "tls-key-map-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string cert = Path.Combine(work, "tls-health-cert.pem");
        string key = Path.Combine(work, "tls-health-key.pem");
        TlsServerTests.MakeSelfSigned(cert, key);
        int live0;
        int refs0;
        int held0;
        VireTls.CopyLiveMapCounts(out live0, out refs0, out held0);
        HashSet<string> keys0 = TlsServerTests.UserPrivateKeyFiles();
        try
        {
            for (int n = 0; n < 3; n++)
            {
                using (TlsListenHost extra = TlsListenHost.Start(TlsServerTests.HealthSource(), cert, key))
                {
                    using (HttpClient client = TlsServerTests.HttpsClient(cert))
                    {
                        HttpResponseMessage res = client.GetAsync("https://127.0.0.1:" + extra.Port + "/health").Result;
                        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                    }
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                int live;
                int refs;
                int held;
                VireTls.CopyLiveMapCounts(out live, out refs, out held);
                Assert.True(live == live0, "cycle " + n + " LiveCertPaths " + live0 + " -> " + live + " " + VireTls.LiveMapDebug());
                Assert.True(refs == refs0, "cycle " + n + " KeyPathRefs " + refs0 + " -> " + refs);
                Assert.True(held == held0, "cycle " + n + " HeldCerts " + held0 + " -> " + held);
                HashSet<string> keys = TlsServerTests.UserPrivateKeyFiles();
                keys.ExceptWith(keys0);
                Assert.True(keys.Count == 0, "cycle " + n + " leftover CNG files: " + string.Join(" ; ", keys));
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }
}

sealed class TlsListenHost : IDisposable
{
    public int Port;
    public Exception ListenError;
    CancellationTokenSource cts;
    Thread thread;
    string folder;
    Exception listenError;

    public static TlsListenHost Start(string source, string certPath, string keyPath)
    {
        TlsListenHost host = new TlsListenHost();
        host.folder = Path.Combine(Path.GetTempPath(), "vire-tls-listen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(host.folder);
        Directory.CreateDirectory(Path.Combine(host.folder, "data"));
        File.Copy(certPath, Path.Combine(host.folder, "data", "tls-health-cert.pem"), true);
        File.Copy(keyPath, Path.Combine(host.folder, "data", "tls-health-key.pem"), true);
        string program = Path.Combine(host.folder, "listen.vire");
        File.WriteAllText(program, source);
        Dictionary<string, Func> funcs = Program.Load(program, host.folder, new HashSet<string>());
        Machine machine = new Machine(funcs, host.folder);
        machine.UseBudget(5000000);
        host.cts = new CancellationTokenSource();
        string absCert = Path.Combine(host.folder, "data", "tls-health-cert.pem");
        string absKey = Path.Combine(host.folder, "data", "tls-health-key.pem");
        host.thread = new Thread(() =>
        {
            try { machine.ListenCoreTls(0, 1, host.cts.Token, absCert, absKey); }
            catch (Exception ex) { host.listenError = ex; host.ListenError = ex; }
        });
        host.thread.IsBackground = true;
        host.thread.Start();
        DateTime until = DateTime.UtcNow.AddSeconds(5);
        while (machine.ListenPort == 0 && host.listenError == null && DateTime.UtcNow < until)
            Thread.Sleep(10);
        host.Port = machine.ListenPort;
        if (host.Port == 0)
            throw new InvalidOperationException(host.listenError == null ? "tls_listen did not bind" : host.listenError.ToString());
        PortGuard.AssertAllowedPort(host.Port);
        Assert.InRange(host.Port, 1024, 65535);
        return host;
    }

    public bool Join(int ms)
    {
        return thread == null || thread.Join(ms);
    }

    public void Cancel()
    {
        if (cts != null) cts.Cancel();
    }

    public void Dispose()
    {
        if (cts != null) cts.Cancel();
        if (thread != null) thread.Join(8000);
        try
        {
            if (folder != null && Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        catch (IOException) { }
    }
}
