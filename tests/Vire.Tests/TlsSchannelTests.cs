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
            Assert.Contains("CryptAcquireCertificatePrivateKey", names);
            Assert.Contains("NCryptDeleteKey", names);
            Assert.Contains("ncrypt.dll", ascii.ToLowerInvariant());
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
    public void NativePeAchCallSiteNullsPvLogonIdAndUsesX64SchannelCred()
    {
        string root = DualMode.FindRoot();
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        int start = peSrc.IndexOf("define emitTlsFillCred", StringComparison.Ordinal);
        int stop = peSrc.IndexOf("define emitTlsSetupOut", StringComparison.Ordinal);
        Assert.True(start >= 0 && stop > start);
        string fill = peSrc.Substring(start, stop - start);
        Assert.Contains("xor r9d", fill);
        Assert.Contains("[49, 201, 69, 49, 201, 72, 141, 21]", fill);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_sch\", 4", fill);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_sch4\", 1", fill);
        Assert.Contains("emitU8 with image, 6", fill);
        Assert.DoesNotContain("emitU8 with image, 7", fill);
        Assert.Contains("fixes, \"tls_cflags\"", fill);
        int flagsTo = fill.IndexOf("fixes, \"tls_sch72\"", StringComparison.Ordinal);
        int protoTo = fill.IndexOf("fixes, \"tls_sch56\"", StringComparison.Ordinal);
        Assert.True(flagsTo >= 0 && protoTo >= 0);
        int flagsFrom = fill.LastIndexOf("fixes, \"tls_cflags\"", flagsTo, StringComparison.Ordinal);
        int protoFrom = fill.LastIndexOf("fixes, \"tls_proto\"", protoTo, StringComparison.Ordinal);
        Assert.True(flagsFrom >= 0 && flagsTo > flagsFrom && flagsTo - flagsFrom < 120);
        Assert.True(protoFrom >= 0 && protoTo > protoFrom && protoTo - protoFrom < 120);
        Assert.DoesNotContain("fixes, \"tls_sch44\"", fill);
        string bss = File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire"));
        int sch = bss.IndexOf("pin with labels, \"tls_sch\"", StringComparison.Ordinal);
        int sch56 = bss.IndexOf("pin with labels, \"tls_sch56\"", StringComparison.Ordinal);
        int sch72 = bss.IndexOf("pin with labels, \"tls_sch72\"", StringComparison.Ordinal);
        Assert.True(sch >= 0 && sch56 > sch && sch72 > sch56);
        string layout = bss.Substring(sch, sch72 - sch);
        Assert.Contains("tls_sch4", layout);
        Assert.Contains("tls_sch8", layout);
        Assert.Contains("tls_sch16", layout);
        string work = Path.Combine(root, "data", "tls-ach", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define main\n  tls_connect with \"127.0.0.1\", 443, \"localhost\", \"\"\nend\n");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", Rel(work, "guest.vire"), Rel(work, "guest.hex"), "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] pe = HexToBytes(root, Rel(work, "guest.hex"));
            Assert.True(IndexOf(pe, HexBytes("31c94531c9488d15")) >= 0, "ACH missing xor ecx / xor r9d / lea rdx");
            Assert.True(IndexOf(pe, HexBytes("41b8020000004885c0740641b801000000")) >= 0,
                "ACH outbound SECPKG_CRED_OUTBOUND then jz +6 then inbound SECPKG_CRED_INBOUND");
            Assert.True(IndexOf(pe, HexBytes("41b8020000004885c07407")) < 0,
                "ACH jz +7 after outbound r8d=2 still present (skips into xor r9d)");
            byte[] leaZero = HexBytes("488d0d");
            byte[] mov80 = HexBytes("ba50000000");
            int schAt = -1;
            int search = 0;
            while (search < pe.Length)
            {
                int lea = IndexOfFrom(pe, leaZero, search);
                if (lea < 0) break;
                if (lea + 7 + mov80.Length <= pe.Length && IndexOfFrom(pe, mov80, lea + 7) == lea + 7)
                {
                    schAt = RipTarget(pe, lea + 3);
                    break;
                }
                search = lea + 1;
            }
            Assert.True(schAt >= 0, "lea rcx,tls_sch / mov edx,80 not found");
            int verStore = IndexOf(pe, HexBytes("b8040000008905"));
            Assert.True(verStore >= 0, "mov eax,4 / mov [disp],eax (dwVersion) missing");
            Assert.Equal(schAt, RipTarget(pe, verStore + 7));
            int credsStore = IndexOf(pe, HexBytes("b8010000008905"));
            Assert.True(credsStore >= 0, "mov eax,1 / mov [disp],eax (cCreds) missing");
            Assert.Equal(schAt + 4, RipTarget(pe, credsStore + 7));
            int flagsStore = -1;
            int protoStore = -1;
            int p = credsStore;
            byte[] load = HexBytes("8b05");
            byte[] stor = HexBytes("8905");
            while (p >= 0 && p < pe.Length)
            {
                int ld = IndexOfFrom(pe, load, p);
                if (ld < 0) break;
                if (ld + 12 <= pe.Length && IndexOfFrom(pe, stor, ld + 6) == ld + 6)
                {
                    int dest = RipTarget(pe, ld + 8);
                    if (dest == schAt + 72) flagsStore = ld + 6;
                    if (dest == schAt + 56) protoStore = ld + 6;
                }
                p = ld + 1;
            }
            Assert.True(flagsStore >= 0, "dwFlags store is not SCHANNEL_CRED+72");
            Assert.True(protoStore >= 0, "grbitEnabledProtocols store is not SCHANNEL_CRED+56");
            Assert.True(IndexOf(pe, HexBytes("b8180040008905")) >= 0, "client dwFlags 0x400018 not stored");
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
        return IndexOfFrom(hay, needle, 0);
    }

    static int IndexOfFrom(byte[] hay, byte[] needle, int start)
    {
        if (start < 0) start = 0;
        for (int i = start; i <= hay.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }

    static int RipTarget(byte[] pe, int dispAt)
    {
        int rel = BitConverter.ToInt32(pe, dispAt);
        return dispAt + 4 + rel;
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
