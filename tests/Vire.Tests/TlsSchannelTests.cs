using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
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
            Assert.Contains("WSAGetLastError", names);
            Assert.Contains("DecryptMessage", names);
            Assert.Contains("QueryContextAttributesA", names);
            Assert.Contains("CertFreeCertificateContext", names);
            Assert.Contains("CryptHashCertificate", names);
            Assert.Contains("CertCreateCertificateChainEngine", names);
            Assert.Contains("CertGetCertificateChain", names);
            Assert.Contains("CertVerifyCertificateChainPolicy", names);
            Assert.Contains("CertFindCertificateInStore", names);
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
    public void NativePeTlsHex8ObjdumpDoesNotWriteRsp()
    {
        string root = DualMode.FindRoot();
        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-pins.txt")), names);
        ApplyBlobFixes(blob, File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-fixes.txt")), names, pins);
        int hex0 = pins["tls_hex8"];
        int hex1 = pins["tls_pol_dump"];
        int tr0 = pins["tls_asc_trace"];
        int tr1 = pins["tls_hex8"];
        int du0 = pins["tls_pol_dump"];
        int du1 = pins["tls_verify"];
        byte[] hex8 = Slice(blob, hex0, hex1);
        Assert.True(IndexOf(hex8, new byte[] { 0x49, 0x89, 0xCA }) == 0, "tls_hex8 must start mov r10, rcx");
        Assert.True(IndexOf(hex8, new byte[] { 0x41, 0xB8, 0x08, 0x00, 0x00, 0x00 }) >= 0, "tls_hex8 count 8");
        Assert.Equal(0xC3, hex8[hex8.Length - 1]);
        Assert.True(IndexOf(hex8, new byte[] { 0x4C, 0x89 }) < 0, "tls_hex8 must not use r12-r15 stores");
        Assert.True(IndexOf(hex8, new byte[] { 0x49, 0x89, 0xCC }) < 0);
        Assert.True(IndexOf(hex8, new byte[] { 0x49, 0x89, 0xCD }) < 0);
        Assert.False(WritesRspRegister(hex8), "tls_hex8 writes RSP");
        Assert.False(WritesRspRegisterExceptFrame(Slice(blob, tr0, tr1)), "tls_asc_trace writes RSP");
        Assert.False(WritesRspRegisterExceptFrame(Slice(blob, du0, du1)), "tls_pol_dump writes RSP");
    }

    static bool WritesRspRegister(byte[] code)
    {
        return WritesRspRegisterExceptFrame(code);
    }

    static bool WritesRspRegisterExceptFrame(byte[] code)
    {
        for (int i = 0; i < code.Length - 2; i++)
        {
            byte b0 = code[i];
            byte b1 = code[i + 1];
            byte b2 = code[i + 2];
            if (b0 == 0x48 && b1 == 0x89 && b2 == 0xE5) continue;
            if (b0 == 0x48 && b1 == 0x83 && b2 == 0xEC) continue;
            if (b0 == 0x48 && b1 == 0x81 && b2 == 0xEC) continue;
            if (b0 == 0x48 && b1 == 0x89 && (b2 == 0x44 || b2 == 0x4C || b2 == 0x54 || b2 == 0x5C || b2 == 0x6C || b2 == 0x74 || b2 == 0x7C) && i + 3 < code.Length && code[i + 3] == 0x24)
                continue;
            if (b0 == 0x48 && b1 == 0xC7 && b2 == 0x44 && i + 4 < code.Length && code[i + 4] == 0x24)
                continue;
            if (b0 == 0xC9 || b0 == 0x5D || b0 == 0x55) continue;
            if ((b0 == 0x48 || b0 == 0x49) && b1 == 0x89 && (b2 & 0xC7) == 0xC4)
                return true;
            if ((b0 == 0x48 || b0 == 0x49) && b1 == 0x8D && (b2 & 0xC7) == 0xC4)
                return true;
            if (b0 == 0x48 && b1 == 0x89 && b2 == 0xE4)
                return true;
        }
        return false;
    }

    static Dictionary<string, int> ParsePins(string pinsHex, string[] names)
    {
        Dictionary<string, int> pins = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i + 12 <= pinsHex.Length; i += 12)
        {
            int off = int.Parse(pinsHex.Substring(i, 2), NumberStyles.HexNumber)
                + (int.Parse(pinsHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(pinsHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(pinsHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(pinsHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(pinsHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            if (id >= 0 && id < names.Length) pins[names[id]] = off;
        }
        return pins;
    }

    static void ApplyBlobFixes(byte[] blob, string fixesHex, string[] names, Dictionary<string, int> pins)
    {
        for (int i = 0; i + 16 <= fixesHex.Length; i += 16)
        {
            int at = int.Parse(fixesHex.Substring(i, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(fixesHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(fixesHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(fixesHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            int extra = int.Parse(fixesHex.Substring(i + 12, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 14, 2), NumberStyles.HexNumber) << 8);
            if (id < 0 || id >= names.Length) continue;
            int pin;
            if (!pins.TryGetValue(names[id], out pin)) continue;
            int disp = pin - (at + 4 + extra);
            blob[at] = (byte)disp;
            blob[at + 1] = (byte)(disp >> 8);
            blob[at + 2] = (byte)(disp >> 16);
            blob[at + 3] = (byte)(disp >> 24);
        }
    }

    static byte[] HexToBytesFromText(string hex)
    {
        hex = hex.Trim();
        byte[] pe = new byte[hex.Length / 2];
        for (int i = 0; i < pe.Length; i++)
            pe[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return pe;
    }

    static byte[] Slice(byte[] blob, int start, int end)
    {
        byte[] s = new byte[end - start];
        Array.Copy(blob, start, s, 0, s.Length);
        return s;
    }

    [Fact]
    public void NativePeTlsPolicyParaLayout()
    {
        string root = DualMode.FindRoot();
        string peTls = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        string overlay = File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire"));
        Assert.Contains("pin with labels, \"tls_pol\"", overlay);
        Assert.Contains("pin with labels, \"tls_sslx\"", overlay);
        Assert.Contains("pin with labels, \"tls_polst\"", overlay);
        Assert.Contains("pin with labels, \"tls_wname\"", overlay);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_pol\", 16", peTls);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_sslx\", 24", peTls);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_polst\", 32", peTls);
        Assert.Contains("72, 131, 193, 8", peTls);
        Assert.Contains("72, 131, 193, 16", peTls);
        Assert.Contains("185", peTls);
        Assert.Contains("emitU32 with image, 4", peTls);
        Assert.Contains("72, 139, 18", peTls);
        Assert.Contains("76, 141, 5", peTls);
        Assert.Contains("fixes, \"tls_pol\"", peTls);
        Assert.Contains("76, 141, 13", peTls);
        Assert.Contains("fixes, \"tls_polst\"", peTls);
        Assert.Contains("iat_vcp", peTls);
        Assert.Contains("ths_asc_rdx", peTls);
        Assert.Contains("199, 68, 36, 32", peTls);
        Assert.Contains("asc st=", peTls);
        Assert.Contains("ths_fresh", peTls);
        Assert.Contains("76, 139, 74, 32", peTls);
        Assert.Contains("851968", peTls);
        Assert.Contains("emitMovQwordImm32At with image, fixes, \"tls_hs_len\", 0", peTls);
        string names = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-names.txt"));
        Assert.Contains("tls_pol", names);
        Assert.Contains("tls_sslx", names);
        Assert.Contains("tls_wname", names);
        string blob = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-blob.txt"));
        Assert.Contains("b904000000", blob);
        Assert.Contains("488b12", blob);
        string work = Path.Combine(root, "data", "tls-policy-layout", Guid.NewGuid().ToString("N"));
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
            string ascii = Encoding.ASCII.GetString(pe);
            Assert.Contains("VIRE_TLS_TRACE", ascii);
            Assert.True(IndexOf(pe, HexBytes("b904000000")) >= 0, "mov ecx,4 CERT_CHAIN_POLICY_SSL");
            Assert.True(IndexOf(pe, HexBytes("488b12")) >= 0, "mov rdx,[rdx] pChainContext value");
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
        Assert.Contains("SCH_CRED_MANUAL_CRED_VALIDATION", fill);
        Assert.DoesNotContain("SCH_CRED_AUTO_CRED_VALIDATION", fill);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_cflags\", 4194328", fill);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_proto\", 1024", fill);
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
            int verStore = FindRipStoreImm32(pe, 4, schAt);
            Assert.True(verStore >= 0, "C7 05 dwVersion=4 missing or RIP ignores imm32");
            int credsStore = FindRipStoreImm32(pe, 1, schAt + 4);
            Assert.True(credsStore >= 0, "C7 05 cCreds=1 missing or RIP ignores imm32");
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
            Assert.True(FindRipStoreImm32Any(pe, 0x00400018) >= 0, "client dwFlags 0x400018 MANUAL|NO_DEFAULT|STRONG not stored via C7 05");
            Assert.True(FindRipStoreImm32Any(pe, 0x400) >= 0, "server grbitEnabledProtocols SP_PROT_TLS1_2_SERVER 0x400 not stored via C7 05");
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

    static int RipTargetTail(byte[] pe, int dispAt, int extra)
    {
        return dispAt + 4 + extra + BitConverter.ToInt32(pe, dispAt);
    }

    static int FindRipStoreImm32(byte[] pe, int imm, int dest)
    {
        int search = 0;
        while (search < pe.Length)
        {
            int at = FindRipStoreImm32AnyFrom(pe, imm, search);
            if (at < 0) return -1;
            if (RipTargetTail(pe, at + 2, 4) == dest)
                return at;
            search = at + 1;
        }
        return -1;
    }

    static int FindRipStoreImm32Any(byte[] pe, int imm)
    {
        return FindRipStoreImm32AnyFrom(pe, imm, 0);
    }

    static int FindRipStoreImm32AnyFrom(byte[] pe, int imm, int start)
    {
        byte[] op = HexBytes("c705");
        int search = start;
        while (search < pe.Length)
        {
            int at = IndexOfFrom(pe, op, search);
            if (at < 0 || at + 10 > pe.Length) return -1;
            if ((at == 0 || pe[at - 1] != 0x48) && BitConverter.ToInt32(pe, at + 6) == imm)
                return at;
            search = at + 1;
        }
        return -1;
    }

    [Fact]
    public void NativePeRipRelImm32UsesWholeInstruction()
    {
        string root = DualMode.FindRoot();
        string asm = File.ReadAllText(Path.Combine(root, "src", "asm.vire"));
        Assert.Contains("define emitRelTail with buf, fixes, name, extra", asm);
        Assert.Contains("let rel be dest - (pos + 4 + extra)", asm);
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        Assert.Contains("emitRelTail with image, fixes, name, 4", peSrc);
        Assert.Contains("emitMovQwordImm32At", peSrc);
        Assert.DoesNotContain("emitList with image, [72, 199, 5]\n  emitRel with image, fixes", peSrc.Replace("\r\n", "\n"));
        string net = File.ReadAllText(Path.Combine(root, "src", "rt-net.vire"));
        Assert.Contains("define applyPackedFixesTail", net);
        Assert.Contains("\"tail\": extra", net);
        string fixesHex = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-fixes.txt")).Trim();
        string pinsHex = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-pins.txt")).Trim();
        string namesRaw = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-names.txt"));
        byte[] blob = HexBytes(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-blob.txt")).Trim());
        string[] names = namesRaw.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        Assert.True(fixesHex.Length % 16 == 0, "packed TLS PE fixes must be 8-byte records");
        int extra4 = 0;
        for (int i = 0; i < fixesHex.Length; i += 16)
        {
            int at = int.Parse(fixesHex.Substring(i, 8).Substring(0, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(fixesHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(fixesHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(fixesHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            int extra = int.Parse(fixesHex.Substring(i + 12, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 14, 2), NumberStyles.HexNumber) << 8);
            if (extra == 4) extra4++;
            Assert.True(id >= 0 && id < names.Length);
            Assert.True(at >= 0 && at + 4 <= blob.Length);
            if (at >= 3 && blob[at - 3] == 0x48 && blob[at - 2] == 0xC7 && blob[at - 1] == 0x05)
                Assert.Equal(4, extra);
            if (at >= 2 && blob[at - 2] == 0xC7 && blob[at - 1] == 0x05 && (at < 3 || blob[at - 3] != 0x48))
                Assert.Equal(4, extra);
            if (extra == 4)
            {
                int dest = RipTargetTail(blob, at, 4);
                int pinAt = PinOffset(pinsHex, names, names[id]);
                if (pinAt >= 0)
                    Assert.Equal(pinAt, dest);
            }
        }
        Assert.True(extra4 >= 10, "expected RIP+imm32 stores in packed TLS PE");
        Assert.Contains("tls_hs_n", namesRaw);
        Assert.Contains("15, 142", peSrc);
        Assert.Contains("15, 136", peSrc);
        Assert.Contains("tls_ep_have", peSrc);
    }

    static int PinOffset(string pinsHex, string[] names, string want)
    {
        int idWant = Array.IndexOf(names, want);
        for (int i = 0; i < pinsHex.Length; i += 12)
        {
            int off = int.Parse(pinsHex.Substring(i, 2), NumberStyles.HexNumber)
                + (int.Parse(pinsHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(pinsHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(pinsHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(pinsHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(pinsHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            if (id == idWant) return off;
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

    [Fact]
    public void NativePeTlsHookCallSaveRawDoesNotRecurse()
    {
        string root = DualMode.FindRoot();
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        Assert.Contains("emitU8 with image, 67", peSrc);
        Assert.DoesNotContain("emitU8 with image, 68", peSrc);
        Assert.Contains("tls_fd_sock", peSrc);
        Assert.Contains("tcp_socks", peSrc);
        string net = File.ReadAllText(Path.Combine(root, "src", "rt-net-blob.txt"));
        Assert.Contains("85c00f84", net);
        int saveDef = peSrc.IndexOf("define emitTlsSaveRaw", StringComparison.Ordinal);
        int hookDef = peSrc.IndexOf("define emitTlsHook", StringComparison.Ordinal);
        Assert.True(saveDef >= 0 && hookDef > saveDef);
        string saveSrc = peSrc.Substring(saveDef, hookDef - saveDef);
        Assert.Contains("72, 133, 192, 117", saveSrc);
        Assert.DoesNotContain("72, 131, 248, 255", saveSrc);
        string[] tlsNames = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> tlsPins = ParsePins(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-pins.txt")), tlsNames);
        byte[] tlsBlob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-blob.txt")));
        int saveAt = tlsPins["tls_save_raw"];
        int saveEnd = tlsPins.ContainsKey("tls_hook_io") ? tlsPins["tls_hook_io"] : saveAt + 128;
        byte[] saveSlice = Slice(tlsBlob, saveAt, saveEnd);
        Assert.True(IndexOf(saveSlice, HexBytes("4883f8ff0f84")) < 0, "save_raw must not cmp rax,-1; je (IAT hook recurse)");
        Assert.True(IndexOf(saveSlice, HexBytes("4885c075")) >= 0, "save_raw test rax,rax; jnz");
        string work = Path.Combine(root, "data", "tls-hook-call", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define route with method, path, body\n  return \"{\\\"ok\\\":true}\"\nend\n" +
                "define main\n  tls_listen with 0, \"data/tls-health.pfx\", \"x\"\nend\n");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", Rel(work, "guest.vire"), Rel(work, "guest.hex"), "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] pe = HexToBytes(root, Rel(work, "guest.hex"));
            byte[] jnz = HexBytes("4885c075");
            int at = IndexOf(pe, jnz);
            Assert.True(at >= 0, "tls_save_raw test/jnz missing");
            int skip = pe[at + 4];
            int retAt = at + 5 + skip;
            Assert.True(retAt < pe.Length && pe[retAt] == 0xC3, "jnz skips the ret into the next call (hook recursion)");
            Assert.Equal(0xE8, pe[retAt + 1]);
            int callAt = retAt + 1;
            int tgt = callAt + 5 + BitConverter.ToInt32(pe, callAt + 1);
            int save = at - 7;
            Assert.Equal(save, tgt);
            Assert.True(IndexOf(pe, HexBytes("4883f80175")) >= 0, "tls_fd_sock cmp handle 1 missing");
            Assert.True(IndexOf(pe, HexBytes("488d15")) >= 0);
            string hs = peSrc.Substring(peSrc.IndexOf("define emitTlsHs", StringComparison.Ordinal));
            int rec = hs.IndexOf("pin with labels, \"ths_append\"", StringComparison.Ordinal);
            string append = hs.Substring(rec, 900);
            Assert.Contains("72, 141, 21", append);
            Assert.Contains("fixes, \"tls_iobuf\"", append);
            Assert.Contains("72, 139, 13", append);
            Assert.Contains("fixes, \"tls_fd\"", append);
            int buf = append.IndexOf("fixes, \"tls_iobuf\"", StringComparison.Ordinal);
            int fd = append.IndexOf("fixes, \"tls_fd\"", StringComparison.Ordinal);
            Assert.True(buf >= 0 && fd > buf, "recv must load SOCKET into rcx after buf/len");
            Assert.Contains("15, 142", append);
            int sendall = hs.IndexOf("rt_net_sendall", StringComparison.Ordinal);
            string afterSend = hs.Substring(sendall, 120);
            Assert.Contains("15, 136", afterSend);
            Assert.DoesNotContain("15, 134", afterSend);
            Assert.Contains("tls_inbuf20", hs);
            Assert.Contains("emitMovImm32At with image, fixes, \"tls_indesc4\", 2", peSrc);
            Assert.DoesNotContain("emitMovImm32At with image, fixes, \"tls_indesc4\", 4", peSrc);
            Assert.Contains("tls_fcb_if_alien", hs);
            int alien = peSrc.IndexOf("pin with labels, \"tls_fcb_if_alien\"", StringComparison.Ordinal);
            Assert.True(alien >= 0);
            Assert.Contains("iat_fcb", peSrc.Substring(alien, 600));
            Assert.Contains("emitU32 with image, 114716", peSrc);
            Assert.DoesNotContain("emitU32 with image, 114972", peSrc);
            Assert.DoesNotContain("emitU32 with image, 49436", peSrc);
            Assert.DoesNotContain("emitU32 with image, 98652", peSrc);
            Assert.Contains("198, 0, 108, 198, 64, 1, 111, 198, 64, 2, 61", peSrc);
            Assert.Contains("198, 64, 12, 104, 198, 64, 13, 105, 198, 64, 14, 61", peSrc);
            Assert.Contains("emitMovImm32At with image, fixes, \"tls_outdesc4\", 1", peSrc);
            Assert.DoesNotContain("emitMovImm32At with image, fixes, \"tls_bufs20\", 17", peSrc);
            Assert.Contains("[49, 210]", peSrc);
            Assert.Contains("199, 64, 80", peSrc);
            Assert.Contains("VIRE_TLS_TRACE", peSrc);
            Assert.Contains("73, 137, 202", peSrc);
            Assert.DoesNotContain("73, 137, 192, 185", peSrc);
            Assert.Contains("15, 133", peSrc.Substring(peSrc.IndexOf("pin with labels, \"th8\"", StringComparison.Ordinal), 280));
            string asciiPe = Encoding.ASCII.GetString(pe);
            Assert.Contains("VIRE_TLS_TRACE", asciiPe);
            Assert.Contains("ths_again", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire")).Substring(
                File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire")).IndexOf("pin with labels, \"ths_xdone\"", StringComparison.Ordinal)));
            Assert.Contains("ths_xgo", peSrc);
            string sac = peSrc.Substring(peSrc.IndexOf("pin with labels, \"sac_bad\"", StringComparison.Ordinal));
            string sacOnly = sac.Substring(0, sac.IndexOf("pin with labels, \"sac_fail\"", StringComparison.Ordinal));
            Assert.Contains("iat_dsc", sacOnly);
            Assert.Contains("iat_fch", sacOnly);
            Assert.Contains("sac_dropfd", sacOnly);
            Assert.Contains("tls_server", sacOnly);
            Assert.DoesNotContain("tls_ep_raw", sacOnly);
            Assert.DoesNotContain("stub_ep_tls", sacOnly);
            string enc = peSrc.Substring(peSrc.IndexOf("define emitTlsCrypt", StringComparison.Ordinal));
            int dataPvSeq = enc.IndexOf("139, 77, 224, 72, 1, 200, 72, 137, 5", StringComparison.Ordinal);
            Assert.True(dataPvSeq > 0, "DATA pv must be tls_plain plus the header size");
            int dataPv = enc.IndexOf("fixes, \"tls_bufs24\"", dataPvSeq, StringComparison.Ordinal);
            Assert.True(dataPv > dataPvSeq);
            Assert.DoesNotContain("3, 69, 224, 72, 137, 5", enc.Substring(0, dataPv + 20));
            int trailSeq = enc.IndexOf("72, 1, 200, 139, 77, 176, 72, 1, 200, 72, 137, 5", StringComparison.Ordinal);
            Assert.True(trailSeq > 0, "trailer pv must follow header plus plaintext");
            int trailPv = enc.IndexOf("fixes, \"tls_bufs40\"", trailSeq, StringComparison.Ordinal);
            string beforeTrail = enc.Substring(Math.Max(0, trailPv - 220), 220);
            Assert.Contains("72, 1, 200, 139, 77, 176, 72, 1, 200, 72, 137, 5", beforeTrail);
            int decAt = enc.IndexOf("pin with labels, \"tls_dec\"", StringComparison.Ordinal);
            string dec = enc.Substring(decAt);
            Assert.Contains("emitMovImm32At with image, fixes, \"tls_desc4\", 4", dec);
            Assert.Contains("72, 141, 21", dec);
            Assert.Contains("fixes, \"tls_desc\"", dec);
            Assert.Contains("69, 49, 192, 69, 49, 201", dec);
            Assert.DoesNotContain("49, 210, 76, 141, 5", dec.Substring(0, dec.IndexOf("iat_dec", StringComparison.Ordinal)));
            Assert.Contains("72, 137, 5", dec.Substring(0, dec.IndexOf("tls_desc8", StringComparison.Ordinal)));
            Assert.Contains("tdc_d0", dec);
            Assert.Contains("tdc_d3", dec);
            Assert.Contains("tdc_have", dec);
            Assert.Contains("tls_crypt_trace", peSrc);
            Assert.Contains("tls_dec_have", hs);
            Assert.Contains("emitU8 with image, 1", dec);
            int d0 = dec.IndexOf("pin with labels, \"tdc_d0\"", StringComparison.Ordinal);
            int x1 = dec.IndexOf("pin with labels, \"tdc_x1\"", StringComparison.Ordinal);
            Assert.True(d0 >= 0 && x1 > d0, "scan SECBUFFER_DATA before EXTRA");
            Assert.Contains("tdc_xpv", dec);
            Assert.Contains("68, 139, 77, 208, 76, 1, 202, 72, 41, 194", dec);
            Assert.Contains("137, 69, 208, 137, 5", dec);
            Assert.Contains("tct_en", peSrc);
            Assert.DoesNotContain("emitRelTail with image, fixes, \"tls_sizes\", 8", enc);
            Assert.Contains("tenc_more", enc);
            Assert.Contains("tenc_ok", enc);
            Assert.Contains("tenc_havemax", enc);
            Assert.Contains("tenc_chunk", enc);
            Assert.Contains("tls_sizes8", enc);
            int maxLoad = enc.IndexOf("emitRel with image, fixes, \"tls_sizes8\"", StringComparison.Ordinal);
            Assert.True(maxLoad > 0);
            Assert.Contains("139, 13", enc.Substring(Math.Max(0, maxLoad - 80), 80));
            Assert.DoesNotContain("emitRelTail with image, fixes, \"tls_sizes8\"", enc);
            Assert.Contains("137, 69, 176, 137, 69, 184", enc);
            Assert.Contains("139, 69, 184, 133, 192, 126, 22, 59, 69, 192, 119, 17, 72, 1, 69, 240, 41, 69, 192", enc);
            Assert.DoesNotContain("139, 69, 176, 72, 1, 69, 240, 41, 69, 192", enc);
            Assert.DoesNotContain("76, 1, 238", enc);
            Assert.Contains("emitJmpTo with image, fixes, \"tenc_more\"", enc);
            string park = File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire"));
            int sizes = park.IndexOf("pin with labels, \"tls_sizes\"", StringComparison.Ordinal);
            int sizes8 = park.IndexOf("pin with labels, \"tls_sizes8\"", StringComparison.Ordinal);
            Assert.True(sizes >= 0 && sizes8 > sizes);
            string between = park.Substring(sizes, sizes8 - sizes);
            int u32 = 0;
            int pos = 0;
            while (true)
            {
                int n = between.IndexOf("emitU32 with image, 0", pos, StringComparison.Ordinal);
                if (n < 0) break;
                u32++;
                pos = n + 1;
            }
            Assert.Equal(2, u32);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void TlsEncChunkLoopArithmetic()
    {
        Assert.Empty(EncChunks(0, 16384));
        Assert.Equal(new int[] { 5 }, EncChunks(5, 16384));
        Assert.Equal(new int[] { 16, 16, 16, 4 }, EncChunks(52, 16));
        int[] rec = EncChunks(100, 16);
        Assert.Equal((100 + 16 - 1) / 16, rec.Length);
        int sum = 0;
        for (int i = 0; i < rec.Length; i++) sum += rec[i];
        Assert.Equal(100, sum);
        Assert.Equal(new int[] { 10 }, EncChunks(10, 0));
        Assert.Equal(-1, EncLoopStatus(8, 0, false));
        Assert.Equal(new int[] { 0x4c }, EncChunks(0x4c, 0x4000));
        int[] big = EncChunks(0x10000, 0x4000);
        Assert.Equal(4, big.Length);
        Assert.Equal(new int[] { 0x4000, 0x4000, 0x4000, 0x4000 }, big);
        string root = DualMode.FindRoot();
        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-pins.txt")), names);
        int more = pins["tenc_more"];
        int chunk = pins["tenc_chunk"];
        byte[] loop = Slice(blob, more, chunk);
        Assert.True(IndexOf(loop, new byte[] { 0x8B, 0x0D }) >= 0, "mov ecx, [tls_sizes8] (cbMaximumMessage at +8)");
        Assert.True(IndexOf(loop, new byte[] { 0xB9, 0x00, 0x40, 0x00, 0x00 }) >= 0, "default 16384 in ecx");
        byte[] enc = Slice(blob, pins["tls_enc"], pins["tls_dec"]);
        Assert.True(IndexOf(enc, new byte[] { 0x48, 0x01, 0x45, 0xF0, 0x29, 0x45, 0xC0 }) >= 0,
            "ptr += chunk; remaining -= frozen [rbp-72], not SecBuffer cbBuffer");
        Assert.True(IndexOf(enc, new byte[] { 0x8B, 0x45, 0xB8, 0x85, 0xC0, 0x7E }) >= 0,
            "remaining fail-closed if frozen chunk <= 0");
        Assert.True(IndexOf(enc, new byte[] { 0x01, 0x45, 0xC0 }) < 0, "remaining must not be added to");
        string encSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        int crypt = encSrc.IndexOf("define emitTlsCrypt", StringComparison.Ordinal);
        int decAt = encSrc.IndexOf("pin with labels, \"tls_dec\"", crypt, StringComparison.Ordinal);
        string encOnly = encSrc.Substring(crypt, decAt - crypt);
        int chunkStore = encOnly.IndexOf("137, 69, 176", StringComparison.Ordinal);
        Assert.True(chunkStore > 0);
        string afterChunk = encOnly.Substring(chunkStore);
        Assert.DoesNotContain("fixes, \"tls_sizes4\"", afterChunk.Substring(0, afterChunk.IndexOf("tls_copy", StringComparison.Ordinal)));
        Assert.Contains("tenc_send", encOnly);
        Assert.Contains("tenc_sloop", encOnly);
        Assert.Contains("tls_sd_raw", encOnly);
        Assert.DoesNotContain("fixes, \"rt_net_sendall\"", encOnly);
        Assert.Contains("15, 136", encOnly);
        Assert.Contains("tls_plain", encOnly);
        Assert.Equal(0x69, 0xd + 0x4c + 0x10);
    }

    [Fact]
    public void PackedTlsEncCallOrderSbEncSbCopySendallSnd()
    {
        string root = DualMode.FindRoot();
        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-pins.txt")), names);
        string fixesHex = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-fixes.txt")).Trim();
        int enc = pins["tls_enc"];
        int dec = pins["tls_dec"];
        byte[] body = Slice(blob, enc, dec);
        int encIat = -1;
        for (int i = 0; i + 16 <= fixesHex.Length; i += 16)
        {
            int at = int.Parse(fixesHex.Substring(i, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(fixesHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(fixesHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(fixesHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            if (at >= enc && at < dec && id >= 0 && id < names.Length && names[id] == "iat_enc" && blob[at - 1] == 0x15)
            {
                encIat = at - enc;
                break;
            }
        }
        Assert.True(encIat >= 13, "iat_enc missing in packed tls_enc");
        Assert.Equal(0x15, body[encIat - 1]);
        Assert.Equal(0xFF, body[encIat - 2]);
        byte[] align = new byte[] { 0x48, 0x8D, 0x65, 0x80, 0x48, 0x83, 0xE4, 0xF0 };
        for (int k = 0; k < align.Length; k++)
        {
            Assert.Equal(align[k], body[encIat - 10 + k]);
        }
        Assert.Equal(0xC9, body[encIat - 11]);
        Assert.Equal(0x31, body[encIat - 12]);
        Assert.Equal(0x45, body[encIat - 13]);
        List<string> seq = new List<string>();
        for (int i = 0; i + 16 <= fixesHex.Length; i += 16)
        {
            int at = int.Parse(fixesHex.Substring(i, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(fixesHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(fixesHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(fixesHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            if (at < enc || at >= dec || id < 0 || id >= names.Length) continue;
            if (blob[at - 1] == 0xE8)
                seq.Add("call:" + names[id]);
            else if (at >= 2 && blob[at - 2] == 0xFF && blob[at - 1] == 0x15)
                seq.Add("iat:" + names[id]);
        }
        string joined = string.Join(" ", seq);
        Assert.Contains("call:tls_secbuf_trace iat:iat_enc call:tls_secbuf_trace", joined);
        Assert.Contains("call:tls_copy call:tls_copy call:tls_copy iat:tls_sd_raw iat:iat_wge call:tls_snd_trace call:tls_crypt_trace", joined);
        int sb0 = seq.IndexOf("call:tls_secbuf_trace");
        int iat = seq.IndexOf("iat:iat_enc");
        int sb1 = seq.LastIndexOf("call:tls_secbuf_trace");
        int packCopy = -1;
        for (int i = sb1 + 1; i < seq.Count; i++)
        {
            if (seq[i] == "call:tls_copy") { packCopy = i; break; }
        }
        int send = seq.IndexOf("iat:tls_sd_raw");
        int snd = seq.IndexOf("call:tls_snd_trace");
        int crypt = seq.IndexOf("call:tls_crypt_trace");
        Assert.True(sb0 >= 0 && sb0 < iat && iat < sb1 && sb1 < packCopy && packCopy < send && send < snd && snd < crypt, joined);
        Assert.Contains("4585c0740f8a02880148ffc148ffc241ffc875f1c3", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire")));
        Assert.DoesNotContain("4d85c0740f8a02880148ffc148ffc249ffc875f1c3", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire")));
    }

    [Fact]
    public void PackedTlsEncStubEncryptOneRecordNoSpin()
    {
        byte[] fdfdfd7Sub = new byte[] { 0x8B, 0x45, 0xB0, 0x48, 0x01, 0x45, 0xF0, 0x29, 0x45, 0xC0 };
        int rem = 0x4c;
        int spins = 0;
        while (rem > 0 && spins < 64)
        {
            int chunk = rem > 0x4000 ? 0x4000 : rem;
            int dataAfter = chunk >= 0x4c ? 0x2f : chunk;
            rem -= dataAfter;
            spins++;
        }
        Assert.True(spins > 1, "fdfdfd7 remaining-=ciphertext(0x2f) must leftover 0x1d and spin");

        string root = DualMode.FindRoot();
        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-pins.txt")), names);
        byte[] enc = Slice(blob, pins["tls_enc"], pins["tls_dec"]);
        Assert.True(IndexOf(enc, fdfdfd7Sub) < 0, "fdfdfd7 subtracted [rbp-80] after traces could smash it");
        Assert.True(IndexOf(enc, new byte[] { 0x8B, 0x45, 0xB8, 0x85, 0xC0, 0x7E }) >= 0, "frozen chunk [rbp-72] with jle fail-closed");

        EncStubRun run = RunEncStub(0x4c, 0x4000, true);
        Assert.Equal(0, run.Status);
        Assert.Equal(1, run.Sends);
        Assert.Equal(1, run.Iters);
        Assert.Equal(0, run.Remaining);
        Assert.Equal(0x69, run.LastTot);
        EncStubRun shrink = RunEncStub(0x4c, 0x4000, false);
        Assert.Equal(0, shrink.Status);
        Assert.Equal(1, shrink.Sends);
        Assert.Equal(0, shrink.Remaining);
        Assert.Equal(0x4c, shrink.LastTot);
    }

    [Fact]
    public void PackedTlsEncStubNoHookRecurseGrowLength()
    {
        EncHookRun oldSmall = RunEncHookRecurse(0xc3, 8);
        Assert.True(oldSmall.Depth > 1, "b641683 sendall->stub_sd_sch must re-enter tls_enc");
        Assert.True(oldSmall.Lens[0] == 0xc3 && oldSmall.Lens[1] == 0xc3 + 0x1d, "length grew by hdr+trl");
        EncHookRun oldBig = RunEncHookRecurse(0x4010, 8);
        Assert.True(oldBig.Depth > 1);
        EncHookRun oldExact = RunEncHookRecurse(0x4000, 8);
        Assert.True(oldExact.Depth > 1);

        EncStubRun small = RunEncStub(0xc3, 0x4000, true);
        Assert.Equal(0, small.Status);
        Assert.Equal(1, small.Sends);
        Assert.Equal(1, small.Iters);
        Assert.Equal(0, small.Remaining);
        EncStubRun big = RunEncStub(0x4010, 0x4000, true);
        Assert.Equal(0, big.Status);
        Assert.Equal(2, big.Sends);
        Assert.Equal(2, big.Iters);
        Assert.Equal(0, big.Remaining);
        EncStubRun exact = RunEncStub(0x4000, 0x4000, true);
        Assert.Equal(0, exact.Status);
        Assert.Equal(1, exact.Sends);
        Assert.Equal(1, exact.Iters);
        Assert.Equal(0, exact.Remaining);

        string root = DualMode.FindRoot();
        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-pins.txt")), names);
        byte[] enc = Slice(blob, pins["tls_enc"], pins["tls_dec"]);
        int e8TlsEnc = 0;
        for (int i = 0; i + 5 <= enc.Length; i++)
        {
            if (enc[i] != 0xE8) continue;
            int rel = BitConverter.ToInt32(enc, i + 1);
            if (pins["tls_enc"] + i + 5 + rel == pins["tls_enc"]) e8TlsEnc++;
        }
        Assert.Equal(0, e8TlsEnc);
        Assert.True(IndexOf(enc, new byte[] { 0xFF, 0x15 }) >= 0);
        string encSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        int crypt = encSrc.IndexOf("define emitTlsCrypt", StringComparison.Ordinal);
        string encOnly = encSrc.Substring(crypt, encSrc.IndexOf("pin with labels, \"tls_dec\"", crypt, StringComparison.Ordinal) - crypt);
        Assert.Contains("tls_sd_raw", encOnly);
        Assert.DoesNotContain("fixes, \"rt_net_sendall\"", encOnly);
        Assert.Contains("131, 69, 160, 1, 131, 125, 160, 64", encOnly);
    }

    [Fact]
    public void PackedTlsEncSendThenRecvDoesNotPoisonDecryptHave()
    {
        int sendLen = 0x3c;
        int serverRec = 0xe0;
        int oldHave = sendLen;
        Assert.Equal(0x11c, oldHave + serverRec);
        Assert.Equal(unchecked((int)0x80090330), MixDecryptStatus(oldHave, serverRec));
        Assert.Equal(0, MixDecryptStatus(0, serverRec));

        string root = DualMode.FindRoot();
        string encSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        int crypt = encSrc.IndexOf("define emitTlsCrypt", StringComparison.Ordinal);
        string encOnly = encSrc.Substring(crypt, encSrc.IndexOf("pin with labels, \"tls_dec\"", crypt, StringComparison.Ordinal) - crypt);
        Assert.DoesNotContain("tls_dec_have", encOnly);
        Assert.DoesNotContain("tls_iobuf", encOnly);
        Assert.Contains("fixes, \"tls_plain\"", encOnly);

        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-pins.txt")), names);
        string fixesHex = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-fixes.txt")).Trim();
        int enc = pins["tls_enc"];
        int dec = pins["tls_dec"];
        int poison = 0;
        for (int i = 0; i + 16 <= fixesHex.Length; i += 16)
        {
            int at = int.Parse(fixesHex.Substring(i, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(fixesHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(fixesHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(fixesHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            if (at < enc || at >= dec || id < 0 || id >= names.Length) continue;
            if (names[id] == "tls_dec_have" || names[id] == "tls_iobuf") poison++;
        }
        Assert.Equal(0, poison);
    }

    [Fact]
    public void TlsSchannelWindowsPeClientSourceUsesVireEscapesAndCompiles()
    {
        string root = DualMode.FindRoot();
        string ps1 = File.ReadAllText(Path.Combine(root, "tools", "tls-schannel-windows.ps1"));
        Assert.Contains("tls_send with h, \"GET /health HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\n\\r\\n\"", ps1);
        Assert.DoesNotContain("HTTP/1.1`r`nHost: localhost", ps1);
        string work = Path.Combine(root, "data", "tls-pe-client-src", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string good = "define main\n  let h be tls_connect with \"127.0.0.1\", 443, \"localhost\", \"data/tls-health-cert.pem\"\n  tls_send with h, \"GET /health HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\n\\r\\n\"\n  let got be tls_recv with h, 400\n  tls_close with h\n  say got\nend\n";
            File.WriteAllText(Path.Combine(work, "good.vire"), good);
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", Rel(work, "good.vire"), Rel(work, "good.hex"), "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            string broken = "define main\n  tls_send with h, \"GET /health HTTP/1.1\r\nHost: x\"\nend\n";
            File.WriteAllText(Path.Combine(work, "broken.vire"), broken);
            DualMode.Proc bad = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", Rel(work, "broken.vire"), Rel(work, "broken.hex"), "pe" },
                root);
            Assert.True(bad.Code != 0, "raw CR/LF in a Vire string must fail to compile");
            Assert.Contains("broken string", DualMode.Norm(bad.Out + " " + bad.Err));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void PackedTlsDecStubSplitFlightFailsOn2ff2814ThenPasses()
    {
        string root = DualMode.FindRoot();
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        int decAt = peSrc.IndexOf("pin with labels, \"tls_dec\"", StringComparison.Ordinal);
        string decSrc = peSrc.Substring(decAt, peSrc.IndexOf("define emitTlsPeStubs", decAt, StringComparison.Ordinal) - decAt);
        Assert.Contains("tdc_need", decSrc);
        Assert.Contains("tdc_readmore", decSrc);
        Assert.Contains("131, 248, 5, 15, 130", decSrc);
        Assert.Contains("15, 183, 74, 3, 102, 134, 233, 141, 73, 5", decSrc);
        Assert.Contains("tdc_readmore", decSrc.Substring(decSrc.IndexOf("pin with labels, \"tdc_inc\"", StringComparison.Ordinal)));
        Assert.Contains("49, 192", decSrc.Substring(decSrc.IndexOf("pin with labels, \"tdc_fail\"", StringComparison.Ordinal)));
        Assert.DoesNotContain("emitU32 with image, 4294967295", decSrc.Substring(decSrc.IndexOf("pin with labels, \"tdc_fail\"", StringComparison.Ordinal)));
        Assert.Contains("tls_inbuf36", peSrc.Substring(peSrc.IndexOf("pin with labels, \"ths_nosend\"", StringComparison.Ordinal), 900));
        Assert.Contains("tls_inbuf52", peSrc.Substring(peSrc.IndexOf("pin with labels, \"ths_nosend\"", StringComparison.Ordinal), 900));

        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-pins.txt")), names);
        byte[] dec = Slice(blob, pins["tls_dec"], pins["stub_ac_sch"]);
        Assert.True(IndexOf(dec, new byte[] { 0x83, 0xF8, 0x05, 0x0F, 0x82 }) >= 0, "tls_dec must wait for a 5-byte TLS header");
        Assert.True(IndexOf(dec, new byte[] { 0x0F, 0xB7, 0x4A, 0x03, 0x66, 0x86, 0xE9, 0x8D, 0x49, 0x05 }) >= 0, "tls_dec must read the record length at header+3");
        byte[] recv = Slice(blob, pins["tdc_recv"], pins["tdc_have"]);
        Assert.True(IndexOf(recv, new byte[] { 0x85, 0xC0, 0x0F, 0x85 }) < 0, "2ff2814 skipped recv whenever tls_dec_have != 0");

        byte[] comboRec = Tls12Record(0x17, 40);
        byte[] comboLeft = new byte[32];
        Array.Copy(comboRec, comboLeft, 32);
        byte[] comboRest = new byte[comboRec.Length - 32];
        Array.Copy(comboRec, 32, comboRest, 0, comboRest.Length);
        DecStubRun oldCombo = RunDecStubOld(comboLeft, new byte[][] { comboRest });
        DecStubRun newCombo = RunDecStubNew(comboLeft, new byte[][] { comboRest });
        Assert.Equal(unchecked((int)0x80090330), oldCombo.DecryptStatus);
        Assert.Equal(0, newCombo.DecryptStatus);
        Assert.Equal(1, newCombo.Decrypts);
        Assert.Equal(40, newCombo.Plain.Length);

        byte[] rec = Tls12Record(0x17, 20);
        byte[] first = new byte[8];
        Array.Copy(rec, first, 8);
        byte[] rest = new byte[rec.Length - 8];
        Array.Copy(rec, 8, rest, 0, rest.Length);
        DecStubRun oldSplit = RunDecStubOld(new byte[0], new byte[][] { first, rest });
        DecStubRun newSplit = RunDecStubNew(new byte[0], new byte[][] { first, rest });
        Assert.Equal(unchecked((int)0x80090330), oldSplit.DecryptStatus);
        Assert.Equal(0, newSplit.DecryptStatus);
        Assert.Equal(1, newSplit.Decrypts);
        Assert.Equal(20, newSplit.Plain.Length);
        Assert.Equal(2, newSplit.Recvs);

        string rt = File.ReadAllText(Path.Combine(root, "src", "rt.vire"));
        int crash = rt.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        string cf = rt.Substring(crash, 500);
        Assert.Contains("106, 1, 90, 135, 16, 133, 210", cf);
        Assert.Contains("72, 133, 201, 15, 132", cf);

        byte[] net = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-net-blob.txt")));
        Assert.True(IndexOf(net, new byte[] { 0x83, 0xFA, 0x04, 0x0F, 0x8C }) >= 0, "hdrend must cmp edx,4 so len=-1 fails closed");
        Assert.True(Hdrend(new byte[] { 13, 10, 13, 10 }, -1) < 0);
        Assert.True(Hdrend(new byte[] { 13, 10, 13, 10 }, 0) < 0);
        Assert.Equal(0, Hdrend(new byte[] { 13, 10, 13, 10 }, 4));
    }

    [Fact]
    public void PackedTlsPeBlobMatchesRtTlsPeSource()
    {
        string root = DualMode.FindRoot();
        DualMode.Proc p = DualMode.RunCPython(root, "tools/pack-tls-pe.py --check");
        Assert.True(p.Code == 0, DualMode.Norm(p.Out + " " + p.Err));
        Assert.Contains("blob==pack(source) ok", p.Out);
        byte[] src = File.ReadAllBytes(Path.Combine(root, "src", "rt-tls-pe-blob.txt"));
        byte[] staged = File.ReadAllBytes(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt"));
        Assert.Equal(src, staged);
        byte[] names = File.ReadAllBytes(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt"));
        Assert.DoesNotContain((byte)13, names);
        Assert.False(names.Length >= 3 && names[0] == 0xEF && names[1] == 0xBB && names[2] == 0xBF);
        Assert.Contains("rt_tls_connect\n", Encoding.ASCII.GetString(names));
    }

    [Fact]
    public void WindowsBomCrlfTlsOverlayFailsThenByteExactStampCompiles()
    {
        string root = DualMode.FindRoot();
        string namesPath = Path.Combine(root, "data", "src", "rt-tls-pe-names.txt");
        string blobPath = Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt");
        byte[] names0 = File.ReadAllBytes(namesPath);
        byte[] blob0 = File.ReadAllBytes(blobPath);
        string work = Path.Combine(root, "data", "tls-overlay-crlf", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define main\n  tls_connect with \"127.0.0.1\", 443, \"localhost\", \"\"\nend\n");
            string srcRel = Rel(work, "guest.vire");
            string hexRel = Rel(work, "guest.hex");

            byte[] bom = new byte[] { 0xEF, 0xBB, 0xBF };
            string namesCrlf = Encoding.ASCII.GetString(names0).Replace("\n", "\r\n");
            byte[] namesWin = new byte[bom.Length + Encoding.UTF8.GetByteCount(namesCrlf)];
            Buffer.BlockCopy(bom, 0, namesWin, 0, 3);
            Buffer.BlockCopy(Encoding.UTF8.GetBytes(namesCrlf), 0, namesWin, 3, namesWin.Length - 3);
            File.WriteAllBytes(namesPath, namesWin);

            string blobText = Encoding.ASCII.GetString(blob0);
            byte[] blobWin = new byte[bom.Length + Encoding.UTF8.GetByteCount(blobText)];
            Buffer.BlockCopy(bom, 0, blobWin, 0, 3);
            Buffer.BlockCopy(Encoding.UTF8.GetBytes(blobText), 0, blobWin, 3, blobWin.Length - 3);
            File.WriteAllBytes(blobPath, blobWin);

            DualMode.Proc broken = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", srcRel, hexRel, "pe" },
                root);
            Assert.True(broken.Code != 0, "CRLF/BOM overlay must fail before the byte-exact write fix");
            Assert.Contains("map has no key", DualMode.Norm(broken.Out + " " + broken.Err));

            File.WriteAllBytes(namesPath, names0);
            DualMode.StampTlsPeBlob(blobPath, DualMode.GitShortSha(root));
            DualMode.Proc fixedPe = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", srcRel, hexRel, "pe" },
                root);
            Assert.True(fixedPe.Code == 0, DualMode.Norm(fixedPe.Out + " " + fixedPe.Err));
            Assert.Contains("compiled", DualMode.Norm(fixedPe.Out));
        }
        finally
        {
            File.WriteAllBytes(namesPath, names0);
            File.WriteAllBytes(blobPath, blob0);
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NativePeTlsGuestContainsTlsEncChunkSubAndBuildId()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "tls-artifact-pin", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define main\n  tls_connect with \"127.0.0.1\", 443, \"localhost\", \"\"\nend\n");
            string srcRel = Rel(work, "guest.vire");
            string hexRel = Rel(work, "guest.hex");
            string sha = DualMode.GitShortSha(root);
            string dataBlob = Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt");
            string srcBlob = Path.Combine(root, "src", "rt-tls-pe-blob.txt");
            string saveData = File.ReadAllText(dataBlob);
            string saveSrc = File.ReadAllText(srcBlob);
            try
            {
                DualMode.StampTlsPeBlob(dataBlob, sha);
                DualMode.StampTlsPeBlob(srcBlob, sha);
                DualMode.Proc compiled = DualMode.RunVire(
                    root,
                    new string[] { "compile-native.vire", srcRel, hexRel, "pe" },
                    root);
                Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
                byte[] pe = HexToBytes(root, hexRel);
                Assert.True(IndexOf(pe, new byte[] { 0x48, 0x01, 0x45, 0xF0, 0x29, 0x45, 0xC0 }) >= 0,
                    "compiled PE missing tls_enc ptr+=chunk remaining-=frozen chunk");
                Assert.True(IndexOf(pe, new byte[] { 0x8B, 0x45, 0xB8, 0x85, 0xC0, 0x7E }) >= 0,
                    "compiled PE missing remaining fail-closed");
                string ascii = Encoding.ASCII.GetString(pe);
                Assert.Contains("tls_bld=" + sha, ascii);
                Assert.Contains("plain_off=", ascii);
                Assert.Contains("plain_len=", ascii);
                Assert.Contains("snd ret=", ascii);
                Assert.Contains("sb ", ascii);
                Assert.Contains("rt_net_sendall", File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire")));
            }
            finally
            {
                File.WriteAllText(dataBlob, saveData);
                File.WriteAllText(srcBlob, saveSrc);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void TlsEncDecNoVolatileLiveAcrossCalls()
    {
        string root = DualMode.FindRoot();
        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe-pins.txt")), names);
        string encErr = VolatileLiveAcrossCalls(Slice(blob, pins["tls_enc"], pins["tls_dec"]), "tls_enc");
        Assert.True(encErr == null, encErr);
        string decErr = VolatileLiveAcrossCalls(Slice(blob, pins["tls_dec"], pins["stub_ac_sch"]), "tls_dec");
        Assert.True(decErr == null, decErr);
    }

    static readonly int[] VolatileRegs = new int[] { 0, 1, 2, 8, 9, 10, 11 };

    static string VolatileLiveAcrossCalls(byte[] code, string name)
    {
        bool[] ok = new bool[16];
        for (int r = 0; r < 16; r++) ok[r] = true;
        int i = 0;
        while (i < code.Length)
        {
            int start = i;
            if (code[i] == 0xC3 || code[i] == 0xC9)
            {
                i++;
                continue;
            }
            if (code[i] == 0xE8 && i + 5 <= code.Length)
            {
                KillVolatilesKeepRax(ok);
                i += 5;
                continue;
            }
            if (code[i] == 0xE9 && i + 5 <= code.Length)
            {
                i += 5;
                continue;
            }
            if (code[i] == 0xFF && i + 1 < code.Length && code[i + 1] == 0x15 && i + 6 <= code.Length)
            {
                KillVolatilesKeepRax(ok);
                i += 6;
                continue;
            }
            int rex = 0;
            if (code[i] >= 0x40 && code[i] <= 0x4F)
            {
                rex = code[i];
                i++;
                if (i >= code.Length) return name + " truncated rex @" + start;
            }
            byte op = code[i];
            if (op == 0x66 && i + 1 < code.Length)
            {
                i++;
                continue;
            }
            if (op == 0x86 && i + 1 < code.Length)
            {
                i = SkipModrm(code, i + 1, rex);
                if (i < 0) return name + " bad xchg @" + start;
                continue;
            }
            if (op == 0x0F && i + 1 < code.Length)
            {
                byte op2 = code[i + 1];
                if (op2 >= 0x80 && op2 <= 0x8F && i + 6 <= code.Length)
                {
                    i += 6;
                    continue;
                }
                if ((op2 == 0xB6 || op2 == 0xB7) && i + 2 < code.Length)
                {
                    string err = CheckModrm(code, i + 2, rex, 0x8B, ok, name, start);
                    if (err != null) return err;
                    i = SkipModrm(code, i + 2, rex);
                    if (i < 0) return name + " bad movzx @" + start;
                    continue;
                }
                return name + " unknown 0F " + op2.ToString("X2") + " @" + start;
            }
            if (op >= 0x50 && op <= 0x5F)
            {
                i++;
                continue;
            }
            if (op >= 0x70 && op <= 0x7F && i + 2 <= code.Length)
            {
                i += 2;
                continue;
            }
            if (op == 0x81 && i + 1 < code.Length)
            {
                i = SkipModrm(code, i + 1, rex);
                if (i < 0 || i + 4 > code.Length) return name + " bad 81 @" + start;
                i += 4;
                continue;
            }
            if (op == 0x3D && i + 5 <= code.Length)
            {
                if (IsVolatile(0) && !ok[0])
                    return name + " live rax after call @" + start;
                i += 5;
                continue;
            }
            if (op == 0x63 && i + 1 < code.Length)
            {
                string err = CheckModrm(code, i + 1, rex, 0x8B, ok, name, start);
                if (err != null) return err;
                i = SkipModrm(code, i + 1, rex);
                if (i < 0) return name + " bad movsxd @" + start;
                continue;
            }
            if (op >= 0xB8 && op <= 0xBF && i + 5 <= code.Length)
            {
                int dest = (op - 0xB8) + ((rex & 1) != 0 ? 8 : 0);
                ok[dest] = true;
                i += 5;
                continue;
            }
            if ((op == 0x85 || op == 0x39 || op == 0x3B || op == 0x01 || op == 0x03 || op == 0x29 || op == 0x2B
                || op == 0x89 || op == 0x8B || op == 0x8D) && i + 1 < code.Length)
            {
                string err = CheckModrm(code, i + 1, rex, op, ok, name, start);
                if (err != null) return err;
                i = SkipModrm(code, i + 1, rex);
                if (i < 0) return name + " bad modrm @" + start;
                continue;
            }
            if (op == 0xC7 && i + 1 < code.Length)
            {
                i = SkipModrm(code, i + 1, rex);
                if (i < 0 || i + 4 > code.Length) return name + " bad C7 @" + start;
                i += 4;
                continue;
            }
            if (op == 0x83 && i + 1 < code.Length)
            {
                i = SkipModrm(code, i + 1, rex);
                if (i < 0 || i >= code.Length) return name + " bad 83 @" + start;
                i++;
                continue;
            }
            if (op == 0x31 && i + 1 < code.Length)
            {
                int rm;
                int reg;
                DecodeModrm(code[i + 1], rex, out rm, out reg);
                ok[rm] = true;
                ok[reg] = true;
                i += 2;
                continue;
            }
            return name + " unknown op " + op.ToString("X2") + " rex=" + rex.ToString("X2") + " @" + start;
        }
        return null;
    }

    static void KillVolatilesKeepRax(bool[] ok)
    {
        for (int k = 0; k < VolatileRegs.Length; k++)
        {
            int r = VolatileRegs[k];
            ok[r] = r == 0;
        }
    }

    static void DecodeModrm(byte modrm, int rex, out int rm, out int reg)
    {
        rm = (modrm & 7) + ((rex & 1) != 0 ? 8 : 0);
        reg = ((modrm >> 3) & 7) + ((rex & 4) != 0 ? 8 : 0);
    }

    static string CheckModrm(byte[] code, int at, int rex, byte op, bool[] ok, string name, int start)
    {
        if (at >= code.Length) return name + " truncated @" + start;
        byte modrm = code[at];
        int mod = modrm >> 6;
        int rm;
        int reg;
        DecodeModrm(modrm, rex, out rm, out reg);
        bool readsReg = op == 0x85 || op == 0x39 || op == 0x3B || op == 0x01 || op == 0x03 || op == 0x29 || op == 0x2B
            || op == 0x89 || op == 0x31;
        bool readsRm = op == 0x85 || op == 0x39 || op == 0x3B || op == 0x01 || op == 0x03 || op == 0x29 || op == 0x2B
            || op == 0x8B;
        if (op == 0x8D) readsRm = false;
        if (readsReg && IsVolatile(reg) && !ok[reg])
            return name + " live " + RegName(reg) + " after call @" + start;
        if (mod == 3 && readsRm && IsVolatile(rm) && !ok[rm])
            return name + " live " + RegName(rm) + " after call @" + start;
        if (op == 0x89 && mod == 3)
            ok[rm] = true;
        if (op == 0x8B)
            ok[reg] = true;
        if (op == 0x8D)
            ok[reg] = true;
        if (op == 0x01 || op == 0x29)
        {
            if (mod == 3) ok[rm] = ok[rm];
        }
        if (op == 0x03 || op == 0x2B)
            ok[reg] = true;
        return null;
    }

    static bool IsVolatile(int r)
    {
        return r == 0 || r == 1 || r == 2 || r == 8 || r == 9 || r == 10 || r == 11;
    }

    static string RegName(int r)
    {
        string[] n = new string[] { "rax", "rcx", "rdx", "rbx", "rsp", "rbp", "rsi", "rdi", "r8", "r9", "r10", "r11", "r12", "r13", "r14", "r15" };
        return n[r];
    }

    static int SkipModrm(byte[] code, int at, int rex)
    {
        if (at >= code.Length) return -1;
        byte modrm = code[at];
        int mod = modrm >> 6;
        int rm = modrm & 7;
        at++;
        if (mod == 3) return at;
        bool hasSib = rm == 4;
        if (mod == 0 && rm == 5)
            return at + 4;
        if (hasSib)
        {
            if (at >= code.Length) return -1;
            byte sibB = code[at];
            at++;
            int baseReg = sibB & 7;
            if (mod == 0 && baseReg == 5)
                at += 4;
        }
        if (mod == 1) at++;
        if (mod == 2) at += 4;
        return at;
    }

    struct DecStubRun
    {
        public int DecryptStatus;
        public int Decrypts;
        public int Recvs;
        public byte[] Plain;
    }

    static byte[] Tls12Record(int type, int payload)
    {
        byte[] rec = new byte[5 + payload];
        rec[0] = (byte)type;
        rec[1] = 3;
        rec[2] = 3;
        rec[3] = (byte)(payload >> 8);
        rec[4] = (byte)payload;
        for (int i = 0; i < payload; i++) rec[5 + i] = (byte)(i + 1);
        return rec;
    }

    static int Hdrend(byte[] buf, int len)
    {
        if (len < 4) return -1;
        int last = len - 3;
        for (int i = 0; i < last; i++)
        {
            if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10) return i;
        }
        return -1;
    }

    static DecStubRun StubDecrypt(byte[] iobuf, int have)
    {
        DecStubRun r = new DecStubRun();
        r.Decrypts = 1;
        r.Plain = new byte[0];
        if (have < 5)
        {
            r.DecryptStatus = unchecked((int)0x80090330);
            return r;
        }
        int need = 5 + ((iobuf[3] << 8) | iobuf[4]);
        if (have < need)
        {
            r.DecryptStatus = unchecked((int)0x80090330);
            return r;
        }
        r.DecryptStatus = 0;
        r.Plain = new byte[need - 5];
        Array.Copy(iobuf, 5, r.Plain, 0, r.Plain.Length);
        return r;
    }

    static DecStubRun RunDecStubOld(byte[] leftover, byte[][] recvs)
    {
        byte[] iobuf = new byte[18432];
        int have = leftover.Length;
        if (have > 0) Array.Copy(leftover, 0, iobuf, 0, have);
        int ri = 0;
        if (have == 0)
        {
            Array.Copy(recvs[0], 0, iobuf, 0, recvs[0].Length);
            have = recvs[0].Length;
            ri = 1;
        }
        DecStubRun r = StubDecrypt(iobuf, have);
        r.Recvs = ri;
        return r;
    }

    static DecStubRun RunDecStubNew(byte[] leftover, byte[][] recvs)
    {
        byte[] iobuf = new byte[18432];
        int have = leftover.Length;
        if (have > 0) Array.Copy(leftover, 0, iobuf, 0, have);
        int ri = 0;
        int guards = 0;
        while (guards++ < 8)
        {
            int need = have < 5 ? 5 : 5 + ((iobuf[3] << 8) | iobuf[4]);
            if (have < 5 || have < need)
            {
                if (ri >= recvs.Length)
                    return StubDecrypt(iobuf, have);
                Array.Copy(recvs[ri], 0, iobuf, have, recvs[ri].Length);
                have += recvs[ri].Length;
                ri++;
                continue;
            }
            DecStubRun r = StubDecrypt(iobuf, have);
            r.Recvs = ri;
            return r;
        }
        DecStubRun fail = new DecStubRun();
        fail.DecryptStatus = -1;
        fail.Plain = new byte[0];
        return fail;
    }

    static int MixDecryptStatus(int leftover, int server)
    {
        if (leftover != 0) return unchecked((int)0x80090330);
        if (server < 5) return unchecked((int)0x80090330);
        return 0;
    }

    struct EncHookRun
    {
        public int Depth;
        public int[] Lens;
    }

    static EncHookRun RunEncHookRecurse(int len, int maxDepth)
    {
        List<int> lens = new List<int>();
        int n = len;
        int depth = 0;
        while (depth < maxDepth)
        {
            lens.Add(n);
            depth++;
            n = 0xd + n + 0x10;
        }
        EncHookRun r = new EncHookRun();
        r.Depth = depth;
        r.Lens = lens.ToArray();
        return r;
    }

    struct EncStubRun
    {
        public int Status;
        public int Sends;
        public int Iters;
        public int Remaining;
        public int LastTot;
    }

    static EncStubRun RunEncStub(int len, int maxMsg, bool keepPlainDataCb)
    {
        EncStubRun run = new EncStubRun();
        int remaining = len;
        int orig = len;
        int prev = remaining + 1;
        while (remaining > 0)
        {
            run.Iters++;
            if (run.Iters > 8)
            {
                run.Status = -1;
                run.Remaining = remaining;
                return run;
            }
            if (remaining >= prev)
            {
                run.Status = -1;
                run.Remaining = remaining;
                return run;
            }
            prev = remaining;
            int ecx = maxMsg == 0 ? 16384 : maxMsg;
            if (ecx == 0) { run.Status = -1; return run; }
            int chunk = remaining <= ecx ? remaining : ecx;
            if (chunk <= 0) { run.Status = -1; return run; }
            int dataAfter = keepPlainDataCb ? chunk : (chunk >= 0x4c ? 0x2f : chunk);
            int tot = 0xd + dataAfter + 0x10;
            run.Sends++;
            run.LastTot = tot;
            if (chunk > remaining) { run.Status = -1; return run; }
            remaining -= chunk;
            if (remaining > orig) { run.Status = -1; run.Remaining = remaining; return run; }
        }
        run.Status = 0;
        run.Remaining = remaining;
        return run;
    }

    static int[] EncChunks(int len, int maxmsg)
    {
        int resolved = maxmsg == 0 ? 16384 : maxmsg;
        int status;
        int[] rec = EncLoopRecords(len, resolved, out status);
        Assert.Equal(0, status);
        return rec;
    }

    static int EncLoopStatus(int len, int maxmsg, bool resolveZero)
    {
        int resolved = resolveZero ? (maxmsg == 0 ? 16384 : maxmsg) : maxmsg;
        int status;
        EncLoopRecords(len, resolved, out status);
        return status;
    }

    static int[] EncLoopRecords(int len, int resolvedMax, out int status)
    {
        List<int> rec = new List<int>();
        int remaining = len;
        if (remaining == 0)
        {
            status = 0;
            return rec.ToArray();
        }
        while (remaining > 0)
        {
            int ecx = resolvedMax;
            if (ecx == 0)
            {
                status = -1;
                return rec.ToArray();
            }
            int chunk = remaining <= ecx ? remaining : ecx;
            if (chunk == 0)
            {
                status = -1;
                return rec.ToArray();
            }
            rec.Add(chunk);
            remaining -= chunk;
        }
        status = 0;
        return rec.ToArray();
    }

    [Fact]
    public void TlsPgRedisFailPrintsHaltNonzero()
    {
        string root = DualMode.FindRoot();
        string peer = File.ReadAllText(Path.Combine(root, "tools", "pg-peercert-windows.ps1"));
        Assert.Contains("say opened at \"why\"", peer);
        Assert.Contains("halt with 1", peer);
        string wrap = File.ReadAllText(Path.Combine(root, "tools", "pg-redis-tls-windows.ps1"));
        Assert.Contains("got != \"PONG\"", wrap);
        Assert.Contains("halt with 1", wrap);
        Assert.Contains("evil.example", wrap);
        Assert.Contains("hostname mismatch must fail closed", wrap);
        Assert.Contains("untrusted CA must fail closed", wrap);
        Assert.Contains("tls_wrap with h, \"localhost\", \"\", 1", wrap);
        string pg = File.ReadAllText(Path.Combine(root, "tests", "native", "pg-tls.vire"));
        Assert.Contains("say \"FAIL \" + why", pg);
        Assert.Contains("halt with 1", pg);
        string redis = File.ReadAllText(Path.Combine(root, "tests", "native", "redis-tls.vire"));
        Assert.Contains("say \"FAIL \" + why", redis);
        Assert.Contains("halt with 1", redis);
        string redisLib = File.ReadAllText(Path.Combine(root, "src", "rt-redis.vire"));
        Assert.Contains("tls_wrap with h, name, ca, 1", redisLib);
        string work = Path.Combine(root, "data", "tls-fail-open", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "fail.vire"),
                "define fail with why\n  say \"FAIL \" + why\n  halt with 1\nend\n" +
                "define main\n  fail with \"oversize\"\nend\n");
            DualMode.Proc ran = DualMode.RunVire(root, new string[] { "fail.vire" }, work);
            Assert.True(ran.Code != 0, DualMode.Norm(ran.Out + " " + ran.Err));
            Assert.Contains("FAIL oversize", DualMode.Norm(ran.Out + ran.Err));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void PackedTlsPlainOffZeroExtendFailsOnE4649daThenPasses()
    {
        string root = DualMode.FindRoot();
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        string park = File.ReadAllText(Path.Combine(root, "src", "rt-tls.vire"));
        int take = peSrc.IndexOf("pin with labels, \"tdc_take\"", StringComparison.Ordinal);
        string takeSrc = peSrc.Substring(take, peSrc.IndexOf("pin with labels, \"tdc_recv\"", take, StringComparison.Ordinal) - take);
        Assert.Contains("68, 139, 13", takeSrc);
        Assert.Contains("76, 1, 202", takeSrc);
        Assert.DoesNotContain("72, 3, 21", takeSrc);
        Assert.DoesNotContain("72, 1, 202", takeSrc);
        int offPark = park.IndexOf("pin with labels, \"tls_plain_off\"", StringComparison.Ordinal);
        string offCell = park.Substring(offPark, park.IndexOf("pin with labels, \"tls_dec_have\"", offPark, StringComparison.Ordinal) - offPark);
        Assert.Contains("emitU32", offCell);
        Assert.DoesNotContain("emitU64", offCell);

        ulong imageBase = 0x140000000UL;
        ulong plainVa = imageBase + 0x2ac98UL;
        uint off = 0;
        uint have = 0x24;
        ulong qwordSrc = plainVa + (((ulong)have << 32) | off);
        ulong dwordSrc = plainVa + off;
        Assert.Equal(plainVa + ((ulong)have << 32), qwordSrc);
        Assert.Equal(plainVa, dwordSrc);
        Assert.NotEqual(qwordSrc, dwordSrc);
        Assert.Equal(0x14002ac98UL, dwordSrc);

        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-pins.txt")), names);
        string fixesHex = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-fixes.txt")).Trim();
        int zext = 0;
        int qword = 0;
        for (int i = 0; i + 16 <= fixesHex.Length; i += 16)
        {
            int at = int.Parse(fixesHex.Substring(i, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(fixesHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(fixesHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(fixesHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            if (id < 0 || id >= names.Length || names[id] != "tls_plain_off") continue;
            if (at >= 2 && blob[at - 2] == 0x48 && blob[at - 1] == 0x03)
                qword++;
            if (at >= 3 && blob[at - 3] == 0x44 && blob[at - 2] == 0x8B && blob[at - 1] == 0x0D)
            {
                zext++;
                Assert.True(at + 7 <= blob.Length && blob[at + 4] == 0x4C && blob[at + 5] == 0x01 && blob[at + 6] == 0xCA,
                    "mov r9d,[tls_plain_off] must be followed by add rdx,r9");
            }
        }
        Assert.Equal(0, qword);
        Assert.True(zext >= 1, "tls_plain_off copy source must zero-extend");

        string[] u32Cells = new string[]
        {
            "tls_sch", "tls_sch4", "tls_sch44", "tls_sch72",
            "tls_kspec", "tls_kfree", "tls_blob",
            "tls_plain_len", "tls_plain_off", "tls_dec_have",
            "tls_inbuf", "tls_inbuf4", "tls_inbuf16", "tls_inbuf20",
            "tls_inbuf32", "tls_inbuf36", "tls_inbuf48", "tls_inbuf52",
            "tls_outbuf", "tls_outbuf4",
            "tls_indesc", "tls_indesc4",
            "tls_outdesc", "tls_outdesc4",
            "tls_sizes", "tls_sizes4", "tls_sizes8",
            "tls_desc", "tls_desc4",
            "tls_bufs", "tls_bufs4", "tls_bufs16", "tls_bufs20",
            "tls_bufs32", "tls_bufs36", "tls_bufs48", "tls_bufs52"
        };
        HashSet<string> u32 = new HashSet<string>(u32Cells, StringComparer.Ordinal);
        List<string> bad = new List<string>();
        for (int i = 0; i + 16 <= fixesHex.Length; i += 16)
        {
            int at = int.Parse(fixesHex.Substring(i, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 2, 2), NumberStyles.HexNumber) << 8)
                + (int.Parse(fixesHex.Substring(i + 4, 2), NumberStyles.HexNumber) << 16)
                + (int.Parse(fixesHex.Substring(i + 6, 2), NumberStyles.HexNumber) << 24);
            int id = int.Parse(fixesHex.Substring(i + 8, 2), NumberStyles.HexNumber)
                + (int.Parse(fixesHex.Substring(i + 10, 2), NumberStyles.HexNumber) << 8);
            if (id < 0 || id >= names.Length || !u32.Contains(names[id])) continue;
            if (at < 2) continue;
            byte b0 = blob[at - 2];
            byte b1 = blob[at - 1];
            bool rexW = b0 == 0x48 || b0 == 0x49 || b0 == 0x4C || b0 == 0x4D;
            if (!rexW) continue;
            if (b1 == 0x8B || b1 == 0x89 || b1 == 0x03 || b1 == 0x01 || b1 == 0xC7 || b1 == 0x33 || b1 == 0x3B)
                bad.Add(names[id] + "@" + at.ToString("x", CultureInfo.InvariantCulture) + " " + b0.ToString("x2") + b1.ToString("x2"));
        }
        Assert.True(bad.Count == 0, "qword mem op on u32: " + string.Join(", ", bad));
    }

    [Fact]
    public void PackedTlsTdcTakeDoesNotClobberDestRcxFailsOn24e9899ThenPasses()
    {
        string root = DualMode.FindRoot();
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        int takeAt = peSrc.IndexOf("pin with labels, \"tdc_take\"", StringComparison.Ordinal);
        string takeSrc = peSrc.Substring(takeAt, peSrc.IndexOf("pin with labels, \"tdc_recv\"", takeAt, StringComparison.Ordinal) - takeAt);
        Assert.Contains("72, 139, 77, 240", takeSrc);
        Assert.Contains("68, 139, 13", takeSrc);
        Assert.Contains("76, 1, 202", takeSrc);
        Assert.Contains("68, 139, 69, 224", takeSrc);
        Assert.DoesNotContain("emitList with image, [139, 13]", takeSrc);
        Assert.DoesNotContain("72, 1, 202", takeSrc);

        byte[] blob = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt")));
        string[] names = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-pins.txt")), names);
        byte[] take = Slice(blob, pins["tdc_take"], pins["tdc_recv"]);
        int dest = IndexOf(take, new byte[] { 0x48, 0x8B, 0x4D, 0xF0 });
        Assert.True(dest >= 0, "tdc_take must load dest into rcx from [rbp-16]");
        int call = -1;
        for (int i = dest + 4; i < take.Length; i++)
        {
            if (take[i] == 0xE8) { call = i; break; }
        }
        Assert.True(call > dest, "call tls_copy");
        byte[] between = new byte[call - (dest + 4)];
        Array.Copy(take, dest + 4, between, 0, between.Length);
        bool ecxWrite = false;
        for (int i = 0; i + 1 < between.Length; i++)
        {
            if (between[i] == 0x8B && between[i + 1] == 0x0D && (i == 0 || between[i - 1] != 0x44))
                ecxWrite = true;
        }
        Assert.False(ecxWrite, "24e9899 wrote ecx between dest load and tls_copy");
        Assert.True(IndexOf(between, new byte[] { 0x44, 0x8B, 0x0D }) >= 0, "mov r9d,[tls_plain_off]");
        Assert.True(IndexOf(between, new byte[] { 0x4C, 0x01, 0xCA }) >= 0, "add rdx,r9");
        Assert.True(IndexOf(between, new byte[] { 0x48, 0x01, 0xCA }) < 0, "add rdx,rcx would use the clobbered dest");

        ulong destVa = 0x140017000UL;
        ulong plainVa = 0x14002ac98UL;
        TdcTakeRegs off0 = TdcTake(destVa, plainVa, 0, 16);
        Assert.Equal(destVa, off0.Rcx);
        Assert.Equal(plainVa, off0.Rdx);
        Assert.Equal(16u, off0.R8d);
        TdcTakeRegs offN = TdcTake(destVa, plainVa, 8, 4);
        Assert.Equal(destVa, offN.Rcx);
        Assert.Equal(plainVa + 8, offN.Rdx);
        TdcTakeRegs bug = TdcTake24e9899(destVa, plainVa, 0, 16);
        Assert.Equal(0UL, bug.Rcx);
        Assert.Equal(plainVa, bug.Rdx);
    }

    struct TdcTakeRegs
    {
        public ulong Rcx;
        public ulong Rdx;
        public uint R8d;
    }

    static TdcTakeRegs TdcTake(ulong dest, ulong plain, uint off, uint n)
    {
        ulong rcx = dest;
        ulong rdx = plain;
        uint r9d = off;
        rdx += r9d;
        return new TdcTakeRegs { Rcx = rcx, Rdx = rdx, R8d = n };
    }

    static TdcTakeRegs TdcTake24e9899(ulong dest, ulong plain, uint off, uint n)
    {
        ulong rcx = dest;
        ulong rdx = plain;
        rcx = off;
        rdx += rcx;
        return new TdcTakeRegs { Rcx = rcx, Rdx = rdx, R8d = n };
    }

    [Fact]
    public void NativePeTlsListenSurvivesBadHelloThenHealth()
    {
        string root = DualMode.FindRoot();
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        string sac = peSrc.Substring(peSrc.IndexOf("pin with labels, \"sac_bad\"", StringComparison.Ordinal));
        string sacOnly = sac.Substring(0, sac.IndexOf("pin with labels, \"sac_fail\"", StringComparison.Ordinal));
        Assert.Contains("sac_dropfd", sacOnly);
        Assert.DoesNotContain("tls_ep_raw", sacOnly);
        Assert.DoesNotContain("255, 37", sacOnly);
        string ps1 = File.ReadAllText(Path.Combine(root, "tools", "tls-schannel-windows.ps1"));
        int tls10 = ps1.IndexOf("tls10-fail", StringComparison.Ordinal);
        int plain = ps1.IndexOf("pe_plaintext_fail_closed", StringComparison.Ordinal);
        int getHealth = ps1.IndexOf("tls_send with h, \"GET /health", StringComparison.Ordinal);
        Assert.True(tls10 >= 0 && plain > tls10 && getHealth > plain, "harness order must stay tls10-fail, plaintext, then GET");
        Assert.DoesNotContain("TODO(VIRE-FINISH-NOW)", ps1);

        string work = Path.Combine(root, "data", "tls-badhello", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(Path.Combine(root, "data"));
        string pfx = Path.Combine(root, "data", "tls-health.pfx");
        string cer = Path.Combine(work, "tls-health-cert.pem");
        using (RSA rsa = RSA.Create(2048))
        {
            CertificateRequest req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using (X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1)))
            {
                File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx, "x"));
                File.WriteAllText(cer, cert.ExportCertificatePem());
            }
        }
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define route with method, path, body\n  if path == \"/health\"\n    return \"{\\\"ok\\\":true,\\\"service\\\":\\\"demo\\\",\\\"payments\\\":false}\"\n  end\n  return \"{\\\"error\\\":\\\"not found\\\"}\"\nend\n" +
                "define main\n  tls_listen with 0, \"data/tls-health.pfx\", \"x\"\nend\n");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", Rel(work, "guest.vire"), Rel(work, "guest.hex"), "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] pe = HexToBytes(root, Rel(work, "guest.hex"));
            byte[] packed = HexToBytesFromText(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-blob.txt")));
            string[] names = File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-names.txt")).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            Dictionary<string, int> pins = ParsePins(File.ReadAllText(Path.Combine(root, "data", "src", "rt-tls-pe-pins.txt")), names);
            byte[] sacBytes = Slice(packed, pins["sac_bad"], pins["sac_fail"]);
            Assert.True(IndexOf(sacBytes, new byte[] { 0xFF, 0x25 }) < 0, "sac_bad must not jmp ExitProcess");
            Assert.True(pins.ContainsKey("sac_dropfd"), "sac_dropfd pin");
            Assert.True(pins["sac_dropfd"] > pins["sac_bad"] && pins["sac_dropfd"] < pins["sac_fail"]);
            if (!OperatingSystem.IsWindows())
                return;
            string exe = Path.Combine(work, "guest.exe");
            File.WriteAllBytes(exe, pe);
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.WorkingDirectory = root;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.UseShellExecute = false;
            Process proc = Process.Start(psi);
            try
            {
                int port = 0;
                DateTime until = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < until && port == 0)
                {
                    if (proc.HasExited)
                        throw new InvalidOperationException("PE listen exited " + proc.ExitCode + " " + proc.StandardError.ReadToEnd());
                    if (proc.StandardOutput.Peek() >= 0)
                    {
                        string line = proc.StandardOutput.ReadLine();
                        if (line != null && line.IndexOf("listening on 127.0.0.1:", StringComparison.Ordinal) >= 0)
                            port = int.Parse(line.Substring(line.LastIndexOf(':') + 1), CultureInfo.InvariantCulture);
                    }
                    else
                        Thread.Sleep(50);
                }
                Assert.True(port > 0, "PE did not print listen port");
                using (TcpClient bad = new TcpClient())
                {
                    bad.Connect("127.0.0.1", port);
                    using (SslStream ssl = new SslStream(bad.GetStream(), false, delegate { return true; }))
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
                        Assert.True(failed, "TLS 1.0/1.1 must fail the handshake");
                    }
                }
                Assert.False(proc.HasExited, "one bad hello must not kill the listener");
                X509Certificate2 expected = X509CertificateLoader.LoadCertificateFromFile(cer);
                string want = expected.GetCertHashString();
                HttpClientHandler handler = new HttpClientHandler();
                handler.ServerCertificateCustomValidationCallback = delegate (HttpRequestMessage req, X509Certificate2 got, X509Chain chain, SslPolicyErrors errors)
                {
                    return got != null && string.Equals(got.GetCertHashString(), want, StringComparison.OrdinalIgnoreCase);
                };
                using (HttpClient client = new HttpClient(handler))
                {
                    client.Timeout = TimeSpan.FromSeconds(15);
                    string body = client.GetStringAsync("https://127.0.0.1:" + port + "/health").GetAwaiter().GetResult();
                    Assert.Contains("demo", body);
                    Assert.Contains("\"ok\":true", body);
                }
                Assert.False(proc.HasExited, "listener must still be running after health GET");
            }
            finally
            {
                try { if (!proc.HasExited) proc.Kill(); } catch (Exception) { }
                try { proc.WaitForExit(5000); } catch (Exception) { }
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NativePeTlsListenHttpClientHealth()
    {
        string root = DualMode.FindRoot();
        string peSrc = File.ReadAllText(Path.Combine(root, "src", "rt-tls-pe.vire"));
        Assert.Contains("emitU32 with image, 114716", peSrc);
        Assert.DoesNotContain("emitU32 with image, 114972", peSrc);
        Assert.DoesNotContain("emitU32 with image, 49436", peSrc);
        Assert.Contains("emitMovImm32At with image, fixes, \"tls_outdesc4\", 1", peSrc);
        Assert.DoesNotContain("emitMovImm32At with image, fixes, \"tls_bufs20\", 17", peSrc);
        Assert.Contains("rt_net_sendall", peSrc);
        string work = Path.Combine(root, "data", "tls-httpclient", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(Path.Combine(root, "data"));
        string pfx = Path.Combine(root, "data", "tls-health.pfx");
        string cer = Path.Combine(work, "tls-health-cert.pem");
        using (RSA rsa = RSA.Create(2048))
        {
            CertificateRequest req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using (X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1)))
            {
                File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx, "x"));
                File.WriteAllText(cer, cert.ExportCertificatePem());
            }
        }
        try
        {
            File.WriteAllText(Path.Combine(work, "guest.vire"),
                "define route with method, path, body\n  if path == \"/health\"\n    return \"{\\\"ok\\\":true,\\\"service\\\":\\\"demo\\\",\\\"payments\\\":false}\"\n  end\n  return \"{\\\"error\\\":\\\"not found\\\"}\"\nend\n" +
                "define main\n  tls_listen with 0, \"data/tls-health.pfx\", \"x\"\nend\n");
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", Rel(work, "guest.vire"), Rel(work, "guest.hex"), "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] pe = HexToBytes(root, Rel(work, "guest.hex"));
            Assert.Contains("AcceptSecurityContext", Encoding.ASCII.GetString(pe));
            if (!OperatingSystem.IsWindows())
                return;
            string exe = Path.Combine(work, "guest.exe");
            File.WriteAllBytes(exe, pe);
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.WorkingDirectory = root;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.UseShellExecute = false;
            Process proc = Process.Start(psi);
            try
            {
                int port = 0;
                DateTime until = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < until && port == 0)
                {
                    if (proc.HasExited)
                        throw new InvalidOperationException("PE listen exited " + proc.ExitCode + " " + proc.StandardError.ReadToEnd());
                    if (proc.StandardOutput.Peek() >= 0)
                    {
                        string line = proc.StandardOutput.ReadLine();
                        if (line != null && line.IndexOf("listening on 127.0.0.1:", StringComparison.Ordinal) >= 0)
                            port = int.Parse(line.Substring(line.LastIndexOf(':') + 1), CultureInfo.InvariantCulture);
                    }
                    else
                        Thread.Sleep(50);
                }
                Assert.True(port > 0, "PE did not print listen port");
                X509Certificate2 expected = X509CertificateLoader.LoadCertificateFromFile(cer);
                string want = expected.GetCertHashString();
                HttpClientHandler handler = new HttpClientHandler();
                handler.ServerCertificateCustomValidationCallback = delegate (HttpRequestMessage req, X509Certificate2 got, X509Chain chain, SslPolicyErrors errors)
                {
                    return got != null && string.Equals(got.GetCertHashString(), want, StringComparison.OrdinalIgnoreCase);
                };
                using (HttpClient client = new HttpClient(handler))
                {
                    client.Timeout = TimeSpan.FromSeconds(15);
                    string body = client.GetStringAsync("https://127.0.0.1:" + port + "/health").GetAwaiter().GetResult();
                    Assert.Contains("demo", body);
                    Assert.Contains("\"ok\":true", body);
                }
            }
            finally
            {
                try { if (!proc.HasExited) proc.Kill(); } catch (Exception) { }
                try { proc.WaitForExit(5000); } catch (Exception) { }
            }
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
