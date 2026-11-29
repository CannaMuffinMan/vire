using System;
using System.Globalization;
using System.IO;
using System.Text;
using Xunit;

public class TlsSchannelTests
{
    [Fact]
    public void NativePeTlsGuestImportsSchannelAllowlist()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "tls-schannel", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define main\n  tls_connect with \"127.0.0.1\", 443, \"localhost\", \"\"\nend\n");
            string srcRel = Rel(work, "guest.vire");
            string hexRel = Rel(work, "guest.hex");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", srcRel, hexRel, "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            Assert.Contains("compiled", DualMode.Norm(compiled.Out));
            byte[] pe = HexToBytes(root, hexRel);
            Assert.Equal((byte)'M', pe[0]);
            Assert.Equal((byte)'Z', pe[1]);
            string ascii = Encoding.ASCII.GetString(pe);
            Assert.Contains("secur32.dll", ascii.ToLowerInvariant());
            Assert.Contains("crypt32.dll", ascii.ToLowerInvariant());
            Assert.Contains("ws2_32.dll", ascii.ToLowerInvariant());
            Assert.Contains("Microsoft Unified Security Protocol Provider", ascii);
            Assert.DoesNotContain("libssl.so.3", ascii);
            var names = PeImports.Names(pe);
            Assert.Contains("AcquireCredentialsHandleA", names);
            Assert.Contains("InitializeSecurityContextA", names);
            Assert.Contains("AcceptSecurityContext", names);
            Assert.Contains("EncryptMessage", names);
            Assert.Contains("DecryptMessage", names);
            Assert.Contains("QueryContextAttributesA", names);
            Assert.Contains("CertFreeCertificateContext", names);
            Assert.Contains("CryptHashCertificate", names);
            Assert.Contains("PFXImportCertStore", names);
            Assert.DoesNotContain("LoadLibraryA", names);
            Assert.DoesNotContain("GetProcAddress", names);
            Assert.DoesNotContain("CreateProcessA", names);
            Assert.True(pe.Length > 64);
            int e = BitConverter.ToInt32(pe, 0x3c);
            int oh = e + 24;
            Assert.Equal(0x20b, BitConverter.ToUInt16(pe, oh));
            uint textChars = BitConverter.ToUInt32(pe, 432 + 36);
            Assert.Equal(0x60000020u, textChars);
            Assert.Equal(0, (int)(textChars & 0x80000000));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NativePeTlsWrapGuestImportsSchannelAllowlist()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "tls-schannel", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define main\n  tls_wrap with 1, \"localhost\", \"\", 1\nend\n");
            string srcRel = Rel(work, "guest.vire");
            string hexRel = Rel(work, "guest.hex");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", srcRel, hexRel, "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            Assert.Contains("compiled", DualMode.Norm(compiled.Out));
            byte[] pe = HexToBytes(root, hexRel);
            Assert.Equal((byte)'M', pe[0]);
            Assert.Equal((byte)'Z', pe[1]);
            string ascii = Encoding.ASCII.GetString(pe);
            Assert.Contains("secur32.dll", ascii.ToLowerInvariant());
            Assert.Contains("crypt32.dll", ascii.ToLowerInvariant());
            Assert.DoesNotContain("libssl.so.3", ascii);
            var names = PeImports.Names(pe);
            Assert.Contains("InitializeSecurityContextA", names);
            Assert.Contains("EncryptMessage", names);
            Assert.DoesNotContain("LoadLibraryA", names);
            Assert.DoesNotContain("GetProcAddress", names);
            string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
            Assert.Contains("rt_tls_wrap", peSrc);
            Assert.Contains("76, 137, 77, 216, 76, 137, 13", peSrc);
            Assert.DoesNotContain("76, 137, 77, 216, 72, 137, 13", peSrc);
            Assert.Contains("76, 137, 77, 208", peSrc);
            Assert.Contains("4c894dd0", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-blob.txt")));
            Assert.DoesNotContain("73, 139, 1, 73, 133, 192, 15, 132", peSrc);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NativePeTlsListenGuestCompilesWithWsCli()
    {
        string root = DualMode.FindRoot();
        Assert.Contains("needWs", File.ReadAllText(Path.Combine(root, "compile-native.vire")));
        string work = Path.Combine(root, "data", "tls-schannel", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define route with method, path, body\n  return \"{\\\"ok\\\":true}\"\nend\n" +
                "define main\n  tls_listen with 0, \"data/tls-health.pfx\", \"x\"\nend\n");
            string srcRel = Rel(work, "guest.vire");
            string hexRel = Rel(work, "guest.hex");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", srcRel, hexRel, "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            Assert.DoesNotContain("ws_cli", DualMode.Norm(compiled.Err));
            Assert.Contains("compiled", DualMode.Norm(compiled.Out));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NativePeTlsZeroHelperWritesRcxNotRax()
    {
        // FAIL_BEFORE: packed tls_zero was 85d27409c60000 (mov [rax],0 after BOOL TRUE).
        // PASS_AFTER: rcx dest, edx count. ELF has no this helper (OpenSSL).
        string root = DualMode.FindRoot();
        byte[] badZero = HexBytes("85d27409c6000048ffc1ffc975f7c3");
        byte[] goodZero = HexBytes("85d2740ac6010048ffc1ffca75f6c3");
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        Assert.Contains("85d2740ac6010048ffc1ffca75f6c3", peSrc);
        Assert.DoesNotContain("85d27409c6000048ffc1ffc975f7c3", peSrc);
        string elfSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-elf.vire"));
        Assert.DoesNotContain("85d27409c6000048ffc1ffc975f7c3", elfSrc);
        Assert.DoesNotContain("c6000048ffc1ffc9", File.ReadAllText(Path.Combine(root, "src", "rt-tls-elf-blob.txt")));
        string work = Path.Combine(root, "data", "tls-zero", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define main\n  tls_connect with \"127.0.0.1\", 443, \"localhost\", \"\"\nend\n");
            string srcRel = Rel(work, "guest.vire");
            string hexRel = Rel(work, "guest.hex");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", srcRel, hexRel, "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] pe = HexToBytes(root, hexRel);
            Assert.True(IndexOf(pe, goodZero) >= 0, "compiled PE missing tls_zero rcx dest");
            Assert.True(IndexOf(pe, badZero) < 0, "compiled PE still has tls_zero rax dest");
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static byte[] HexBytes(string hex)
    {
        byte[] b = new byte[hex.Length / 2];
        for (int i = 0; i < b.Length; i++)
            b[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return b;
    }

    static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i <= hay.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }

    [Fact]
    public void NativeElfTlsGuestDoesNotImportSchannel()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "tls-schannel", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define main\n  tls_connect with \"127.0.0.1\", 443, \"localhost\", \"\"\nend\n");
            string srcRel = Rel(work, "guest.vire");
            string hexRel = Rel(work, "guest.hex");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", srcRel, hexRel, "elf" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] elf = HexToBytes(root, hexRel);
            Assert.Equal(0x7f, elf[0]);
            string ascii = Encoding.ASCII.GetString(elf);
            Assert.Contains("libssl.so.3", ascii);
            Assert.DoesNotContain("secur32.dll", ascii);
            Assert.DoesNotContain("AcquireCredentialsHandleA", ascii);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static string Rel(string work, string name)
    {
        string root = DualMode.FindRoot();
        return Path.GetRelativePath(root, Path.Combine(work, name)).Replace('\\', '/');
    }

    static byte[] HexToBytes(string root, string hexRel)
    {
        string hex = File.ReadAllText(Path.Combine(root, hexRel.Replace('/', Path.DirectorySeparatorChar))).Trim();
        byte[] pe = new byte[hex.Length / 2];
        for (int i = 0; i < pe.Length; i++)
            pe[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return pe;
    }
}
