using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

static class ProofTls
{
    static readonly System.Collections.Generic.List<string> StubKeyLeaves = new System.Collections.Generic.List<string>();
    static readonly System.Collections.Generic.List<X509Certificate2> StubCerts = new System.Collections.Generic.List<X509Certificate2>();
    static bool StubExitHook;

    static string Pem(string type, byte[] der)
    {
        return "-----BEGIN " + type + "-----\n"
            + Convert.ToBase64String(der, Base64FormattingOptions.InsertLineBreaks)
            + "\n-----END " + type + "-----\n";
    }

    static X509Certificate2 MakeCert(RSA rsa, HashAlgorithmName hash, bool expired)
    {
        CertificateRequest req = new CertificateRequest("CN=localhost", rsa, hash, RSASignaturePadding.Pkcs1);
        SubjectAlternativeNameBuilder san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        req.CertificateExtensions.Add(san.Build());
        DateTimeOffset notBefore = expired ? DateTimeOffset.UtcNow.AddDays(-14) : DateTimeOffset.UtcNow.AddHours(-1);
        DateTimeOffset notAfter = expired ? DateTimeOffset.UtcNow.AddDays(-7) : DateTimeOffset.UtcNow.AddDays(7);
        return req.CreateSelfSigned(notBefore, notAfter);
    }

    public static void WritePem(string certPath, string keyPath)
    {
        using (RSA rsa = RSA.Create(2048))
        {
            X509Certificate2 cert = MakeCert(rsa, HashAlgorithmName.SHA256, false);
            try
            {
                Encoding utf8 = new UTF8Encoding(false);
                File.WriteAllText(certPath, cert.ExportCertificatePem(), utf8);
                File.WriteAllText(keyPath, rsa.ExportRSAPrivateKeyPem(), utf8);
            }
            finally { ForgetWindowsKey(cert); }
        }
    }

    static HashAlgorithmName ParseHash(string name)
    {
        if (name == "sha384") return HashAlgorithmName.SHA384;
        if (name == "sha512") return HashAlgorithmName.SHA512;
        return HashAlgorithmName.SHA256;
    }

    public static void WritePfx(string pfxPath, string cerPath, string password, bool expired, string hashName)
    {
        using (RSA rsa = RSA.Create(2048))
        {
            X509Certificate2 cert = MakeCert(rsa, ParseHash(hashName), expired);
            try
            {
                string pw = password ?? "";
                X509Certificate2 exportCert = cert.HasPrivateKey ? cert : cert.CopyWithPrivateKey(rsa);
                try
                {
                    File.WriteAllBytes(pfxPath, exportCert.Export(X509ContentType.Pfx, pw));
                    File.WriteAllText(cerPath, Pem("CERTIFICATE", exportCert.Export(X509ContentType.Cert)), new UTF8Encoding(false));
                }
                finally
                {
                    if (!object.ReferenceEquals(exportCert, cert))
                        ForgetWindowsKey(exportCert);
                }
            }
            finally { ForgetWindowsKey(cert); }
        }
    }

    public static string HttpsHealth(int port, string cerPath)
    {
        X509Certificate2 expected = X509CertificateLoader.LoadCertificateFromFile(cerPath);
        string want = expected.GetCertHashString();
        HttpClientHandler handler = new HttpClientHandler();
        handler.ServerCertificateCustomValidationCallback = (req, got, chain, errors) =>
            got != null && got.GetCertHashString() == want;
        using (HttpClient client = new HttpClient(handler))
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            return client.GetStringAsync("https://127.0.0.1:" + port + "/health").GetAwaiter().GetResult();
        }
    }

    public static void Tls10MustFail(int port)
    {
        using (TcpClient tcp = new TcpClient())
        {
            tcp.Connect(IPAddress.Loopback, port);
            using (SslStream s = new SslStream(tcp.GetStream(), false, (a, b, c, d) => true))
            {
                try
                {
                    s.AuthenticateAsClient("localhost", null, SslProtocols.Tls, false);
                    throw new InvalidOperationException("tls1.0 handshake must fail");
                }
                catch (AuthenticationException) { }
                catch (IOException) { }
            }
        }
    }

    public static SslServerAuthenticationOptions ServerOpts(X509Certificate2 cert)
    {
        SslStreamCertificateContext ctx = SslStreamCertificateContext.Create(cert, additionalCertificates: null, offline: true);
        SslServerAuthenticationOptions opts = new SslServerAuthenticationOptions
        {
            ServerCertificateContext = ctx,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            ClientCertificateRequired = false,
            EncryptionPolicy = EncryptionPolicy.RequireEncryption
        };
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                opts.CipherSuitesPolicy = new CipherSuitesPolicy(new TlsCipherSuite[]
                {
                    TlsCipherSuite.TLS_AES_128_GCM_SHA256,
                    TlsCipherSuite.TLS_AES_256_GCM_SHA384,
                    TlsCipherSuite.TLS_CHACHA20_POLY1305_SHA256,
                    TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
                    TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
                    TlsCipherSuite.TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256
                });
            }
            catch (PlatformNotSupportedException) { }
        }
        return opts;
    }

    const uint CryptAcquireOnlyNcrypt = 0x00040000;

    [DllImport("crypt32.dll", SetLastError = true)]
    static extern bool CryptAcquireCertificatePrivateKey(
        IntPtr pCertContext,
        uint dwFlags,
        IntPtr pvParameters,
        out IntPtr phCryptProvOrNCryptKey,
        out uint pdwKeySpec,
        out bool pfCallerFreeProvOrNCryptKey);

    [DllImport("ncrypt.dll")]
    static extern int NCryptDeleteKey(IntPtr hKey, uint dwFlags);

    static void ForgetWindowsKey(X509Certificate2 cert)
    {
        if (cert == null || !OperatingSystem.IsWindows()) return;
        string leaf = null;
        try
        {
            IntPtr hKey;
            uint spec;
            bool callerFree;
            if (cert.Handle != IntPtr.Zero
                && CryptAcquireCertificatePrivateKey(cert.Handle, CryptAcquireOnlyNcrypt, IntPtr.Zero, out hKey, out spec, out callerFree)
                && hKey != IntPtr.Zero)
            {
                NCryptDeleteKey(hKey, 0);
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        try
        {
            using (RSA rsa = cert.GetRSAPrivateKey())
            {
                RSACng cng = rsa as RSACng;
                if (cng != null && cng.Key != null)
                {
                    string keyName = null;
                    try { keyName = cng.Key.KeyName; } catch (CryptographicException) { }
                    try { leaf = cng.Key.UniqueName; } catch (CryptographicException) { }
                    if (!string.IsNullOrEmpty(keyName))
                    {
                        try
                        {
                            using (CngKey opened = CngKey.Open(keyName, CngProvider.MicrosoftSoftwareKeyStorageProvider))
                                opened.Delete();
                        }
                        catch (CryptographicException) { }
                    }
                }
                RSACryptoServiceProvider csp = rsa as RSACryptoServiceProvider;
                if (csp != null)
                {
                    try { csp.PersistKeyInCsp = false; } catch (CryptographicException) { }
                }
            }
        }
        catch (CryptographicException) { }
        catch (PlatformNotSupportedException) { }
        try { cert.Dispose(); } catch (Exception) { }
        DeleteUserKeyFileOrThrow(leaf);
    }

    static void DeleteUserKeyFileOrThrow(string unique)
    {
        if (string.IsNullOrEmpty(unique) || !OperatingSystem.IsWindows()) return;
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Crypto", "Keys", Path.GetFileName(unique));
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("could not delete CNG key file " + path + ": " + ex.Message, ex);
        }
        if (File.Exists(path))
            throw new InvalidOperationException("CNG key file still present after Delete: " + path);
    }

    public static X509Certificate2 LoadStubPfx(string pfxPath, string password)
    {
        X509Certificate2 cert = X509CertificateLoader.LoadPkcs12FromFile(pfxPath, password, X509KeyStorageFlags.Exportable);
        string leaf = null;
        try
        {
            using (RSA rsa = cert.GetRSAPrivateKey())
            {
                RSACng cng = rsa as RSACng;
                if (cng != null && cng.Key != null)
                    leaf = cng.Key.UniqueName;
            }
        }
        catch (CryptographicException) { }
        if (!string.IsNullOrEmpty(leaf))
            StubKeyLeaves.Add(leaf);
        StubCerts.Add(cert);
        if (!StubExitHook)
        {
            StubExitHook = true;
            AppDomain.CurrentDomain.ProcessExit += delegate { ForgetStubKeys(); };
        }
        return cert;
    }

    public static void ForgetStubKeys()
    {
        for (int i = 0; i < StubCerts.Count; i++)
        {
            try { ForgetWindowsKey(StubCerts[i]); } catch (Exception) { }
        }
        StubCerts.Clear();
        for (int i = 0; i < StubKeyLeaves.Count; i++)
        {
            try { DeleteUserKeyFileOrThrow(StubKeyLeaves[i]); } catch (Exception) { }
        }
        StubKeyLeaves.Clear();
    }

    public static int TlsEcho(string pfxPath, string password)
    {
        X509Certificate2 cert = LoadStubPfx(pfxPath, password);
        TcpListener l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        Console.WriteLine("listening on 127.0.0.1:" + port);
        Console.Out.Flush();
        while (true)
        {
            TcpClient c = l.AcceptTcpClient();
            System.Threading.Thread inner = new System.Threading.Thread(() => Serve(c, cert));
            inner.IsBackground = true;
            inner.Start();
        }
    }

    static void Serve(TcpClient c, X509Certificate2 cert)
    {
        try
        {
            using (c)
            using (SslStream s = new SslStream(c.GetStream(), false))
            {
                s.AuthenticateAsServer(ServerOpts(cert));
                byte[] buf = new byte[256];
                int got = s.Read(buf, 0, buf.Length);
                if (got < 0) return;
                byte[] pong = Encoding.ASCII.GetBytes("PONG");
                s.Write(pong, 0, pong.Length);
                s.Flush();
                try { c.Client.Shutdown(SocketShutdown.Send); } catch (Exception) { }
            }
        }
        catch (Exception) { }
    }
}
