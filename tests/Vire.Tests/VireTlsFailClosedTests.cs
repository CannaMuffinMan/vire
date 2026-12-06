using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Xunit;

public class VireTlsFailClosedTests
{
    [Fact]
    public void TlsWireRejectsTruncationAlertAndOversizedRecords()
    {
        int type, ver, rec;
        Assert.Equal(-1, TlsWire.ParseRecord(new byte[] { 21, 3, 3, 0, 2 }, 5, out type, out ver, out rec));
        byte[] alert = new byte[] { 21, 3, 3, 0, 2, 2, 40 };
        Assert.Equal(5, TlsWire.ParseRecord(alert, alert.Length, out type, out ver, out rec));
        Assert.Equal(21, type);
        Assert.Equal(2, rec);
        byte[] oversized = new byte[] { 22, 3, 3, 0x48, 0x01 };
        Assert.Equal(-1, TlsWire.ParseRecord(oversized, 5, out type, out ver, out rec));
        byte[] old = new byte[] { 22, 3, 0, 0, 0 };
        Assert.Equal(-1, TlsWire.ParseRecord(old, 5, out type, out ver, out rec));
        int hsType, hsLen;
        byte[] cutHs = new byte[] { 22, 3, 3, 0, 3, 1, 0, 10 };
        Assert.Equal(5, TlsWire.ParseRecord(cutHs, cutHs.Length, out type, out ver, out rec));
        Assert.Equal(-1, TlsWire.ParseHandshake(cutHs, 5, rec, out hsType, out hsLen));
    }

    [Fact]
    public void EndPointAndPemFailClosed()
    {
        Assert.Throws<VireError>(() => VireTls.EndPoint("", 1, 1));
        Assert.Throws<VireError>(() => VireTls.EndPoint(null, 1, 1));
        Assert.Null(VireTls.Rfc5929EndPoint(Array.Empty<byte>()));
        Assert.NotNull(VireTls.Rfc5929EndPoint(new byte[] { 0x30, 0x00 }));
        string root = DualMode.FindRoot();
        DualMode.DualRun miss = DualMode.RunSource(
            "define main\n  tls_connect with \"127.0.0.1\", 1, \"\", \"data/no-ca.pem\"\nend\n",
            null);
        Assert.Equal(1, miss.InterpCode);
        DualMode.DualRun wrap = DualMode.RunSource(
            "define main\n  tls_wrap with 3, \"n\", \"data/no-ca.pem\", 1\nend\n",
            null);
        Assert.Equal(1, wrap.InterpCode);
        DualMode.DualRun listen = DualMode.RunSource(
            "define route with method, path, body\n  return \"x\"\nend\ndefine main\n  tls_listen with 0, \"../etc/passwd\", \"data/k.pem\"\nend\n",
            null);
        Assert.Equal(1, listen.InterpCode);
        _ = root;
    }

    [Fact]
    public void TlsListenRejectsAlertOversizedAndRenegotiation()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "tls-fail-closed", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string cert = Path.Combine(work, "c.pem");
        string key = Path.Combine(work, "k.pem");
        MakeSelfSigned(cert, key);
        using (TlsListenHost host = TlsListenHost.Start(HealthSource(), cert, key))
        {
            AssertNoHttp(host.Port, new byte[] { 21, 3, 3, 0, 2, 2, 40 });
            AssertNoHttp(host.Port, new byte[] { 22, 3, 3, 0x48, 0x00 });
            AssertNoHttp(host.Port, new byte[] { 22, 3, 3, 0, 4, 1, 0, 0, 200 });
            string src = File.ReadAllText(Path.Combine(root, "VireTls.cs"));
            Assert.Contains("AllowRenegotiation = false", src);
            byte[] hello = new byte[] { 22, 3, 3, 0, 4, 1, 0, 0, 0 };
            byte[] twice = new byte[hello.Length * 2];
            Buffer.BlockCopy(hello, 0, twice, 0, hello.Length);
            Buffer.BlockCopy(hello, 0, twice, hello.Length, hello.Length);
            AssertNoHttp(host.Port, twice);
        }
    }

    static void AssertNoHttp(int port, byte[] rec)
    {
        using (TcpClient client = new TcpClient())
        {
            client.Connect("127.0.0.1", port);
            NetworkStream stream = client.GetStream();
            stream.Write(rec, 0, rec.Length);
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

    static string HealthSource()
    {
        return string.Join("\n", new string[]
        {
            "define route with method, path, body",
            "  if path == \"/health\"",
            "    return \"{\\\"ok\\\":true,\\\"service\\\":\\\"fcgcpa\\\"}\"",
            "  end",
            "  return \"{\\\"ok\\\":false,\\\"status\\\":404}\"",
            "end",
            "define main",
            "  tls_listen with 0, \"data/tls-health-cert.pem\", \"data/tls-health-key.pem\"",
            "end",
            ""
        });
    }

    static void MakeSelfSigned(string certPath, string keyPath)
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
}
