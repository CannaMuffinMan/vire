using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

static class Program
{
    static int Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "win-tls-probe");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        Run(dir);
        return 0;
    }

    static void Run(string dir)
    {
        HashSet<string> machineBefore = MachineKeyFiles();
        HashSet<string> userBefore = UserKeyFiles();
        using (RSA rsa = RSA.Create(2048))
        {
            CertificateRequest req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            SubjectAlternativeNameBuilder san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("localhost");
            san.AddIpAddress(IPAddress.Loopback);
            req.CertificateExtensions.Add(san.Build());
            using (X509Certificate2 pem = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1)))
            {
                try
                {
                string certPem = pem.ExportCertificatePem();
                string keyPem = rsa.ExportRSAPrivateKeyPem();
                string certPath = Path.Combine(dir, "data", "tls-health-cert.pem");
                string keyPath = Path.Combine(dir, "data", "tls-health-key.pem");
                File.WriteAllText(certPath, certPem);
                File.WriteAllText(keyPath, keyPem);
                string pw = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                byte[] pfx = pem.Export(X509ContentType.Pfx, pw);
                Try("CreateFromPem", delegate
                {
                    X509Certificate2 c = X509Certificate2.CreateFromPem(certPem, keyPem);
                    try { Console.WriteLine("CreateFromPem has_key=" + c.HasPrivateKey + " exportable_try=" + CanExport(c)); }
                    finally { VireTls.ReleaseListenCertificate(c); }
                });
                Try("EphemeralKeySet", delegate
                {
                    using (X509Certificate2 c = X509CertificateLoader.LoadPkcs12(pfx, pw, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet))
                        Console.WriteLine("EphemeralKeySet has_key=" + c.HasPrivateKey + " exportable_try=" + CanExport(c));
                });
                Try("Exportable_only", delegate
                {
                    X509Certificate2 c = X509CertificateLoader.LoadPkcs12(pfx, pw, X509KeyStorageFlags.Exportable);
                    try { Console.WriteLine("Exportable_only has_key=" + c.HasPrivateKey + " exportable_try=" + CanExport(c)); }
                    finally { VireTls.ReleaseListenCertificate(c); }
                });
                Try("LoadPemPair", delegate
                {
                    X509Certificate2 c = VireTls.LoadPemPair(certPath, keyPath, 1, 1);
                    try { ServeOnce(c, "LoadPemPair"); }
                    finally { VireTls.ReleaseListenCertificate(c); }
                });
                CryptographicOperations.ZeroMemory(pfx);
                }
                finally { VireTls.ReleaseListenCertificate(pem); }
            }
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        HashSet<string> leftover = MachineKeyFiles();
        leftover.ExceptWith(machineBefore);
        DropUserKeyDelta(userBefore);
        if (leftover.Count == 0)
            Console.WriteLine("machinekeys_clean 0");
        else
        {
            Console.WriteLine("machinekeys_leftover " + leftover.Count);
            foreach (string path in leftover)
            {
                long n = 0;
                try { n = new FileInfo(path).Length; } catch (IOException) { }
                Console.WriteLine("machinekeys_file " + n + " " + path);
            }
        }
    }

    static HashSet<string> UserKeyFiles()
    {
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return names;
        string app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        AddFiles(names, Path.Combine(app, "Microsoft", "Crypto", "Keys"));
        AddFiles(names, Path.Combine(local, "Microsoft", "Crypto", "Keys"));
        return names;
    }

    static void DropUserKeyDelta(HashSet<string> before)
    {
        HashSet<string> leftover = UserKeyFiles();
        leftover.ExceptWith(before);
        foreach (string path in leftover)
        {
            string name = Path.GetFileName(path);
            try
            {
                using (CngKey k = CngKey.Open(name, CngProvider.MicrosoftSoftwareKeyStorageProvider))
                    k.Delete();
            }
            catch (CryptographicException) { }
            try
            {
                using (CngKey k = CngKey.Open(name))
                    k.Delete();
            }
            catch (CryptographicException) { }
        }
    }

    static HashSet<string> MachineKeyFiles()
    {
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return names;
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        AddFiles(names, Path.Combine(common, "Microsoft", "Crypto", "RSA", "MachineKeys"));
        AddFiles(names, Path.Combine(common, "Microsoft", "Crypto", "Keys"));
        return names;
    }

    static void AddFiles(HashSet<string> names, string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            names.Add(path);
    }

    static bool CanExport(X509Certificate2 c)
    {
        try
        {
            using (RSA k = c.GetRSAPrivateKey())
            {
                if (k == null) return false;
                k.ExportParameters(true);
                return true;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("export_fail " + ex.GetType().FullName + " " + OneLine(ex));
            return false;
        }
    }

    static void ServeOnce(X509Certificate2 cert, string tag)
    {
        TcpListener l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        Exception serverEx = null;
        Thread t = new Thread(() =>
        {
            try
            {
                using (TcpClient c = l.AcceptTcpClient())
                using (SslStream s = new SslStream(c.GetStream(), false))
                {
                    s.AuthenticateAsServer(new SslServerAuthenticationOptions
                    {
                        ServerCertificateContext = SslStreamCertificateContext.Create(cert, null, true),
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                        ClientCertificateRequired = false
                    });
                    Console.WriteLine(tag + " server_ok proto=" + s.SslProtocol);
                }
            }
            catch (Exception ex) { serverEx = ex; }
        });
        t.IsBackground = true;
        t.Start();
        try
        {
            using (TcpClient c = new TcpClient())
            {
                c.Connect(IPAddress.Loopback, port);
                using (SslStream s = new SslStream(c.GetStream(), false, delegate { return true; }))
                {
                    s.AuthenticateAsClient("localhost");
                    Console.WriteLine(tag + " client_ok proto=" + s.SslProtocol);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(tag + " client_fail " + ex.GetType().FullName + " " + OneLine(ex));
            for (Exception i = ex.InnerException; i != null; i = i.InnerException)
                Console.WriteLine(tag + " inner " + i.GetType().FullName + " " + OneLine(i));
        }
        t.Join(3000);
        if (serverEx != null)
        {
            Console.WriteLine(tag + " server_fail " + serverEx.GetType().FullName + " " + OneLine(serverEx));
            for (Exception i = serverEx.InnerException; i != null; i = i.InnerException)
                Console.WriteLine(tag + " server_inner " + i.GetType().FullName + " " + OneLine(i));
        }
        try { l.Stop(); } catch (Exception) { }
    }

    static void Try(string name, Action a)
    {
        Console.WriteLine("case " + name);
        try { a(); Console.WriteLine(name + " ok"); }
        catch (Exception ex)
        {
            Console.WriteLine(name + " fail " + ex.GetType().FullName + " " + OneLine(ex));
            for (Exception i = ex.InnerException; i != null; i = i.InnerException)
                Console.WriteLine(name + " inner " + i.GetType().FullName + " " + OneLine(i));
        }
    }

    static string OneLine(Exception ex)
    {
        string m = ex.Message;
        if (m == null) return "";
        return m.Replace("\r", " ").Replace("\n", " ");
    }
}
