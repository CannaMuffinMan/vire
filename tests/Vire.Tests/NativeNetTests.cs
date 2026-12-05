using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Xunit;

public class NativeNetTests
{
    [Fact]
    public void CompilerSourcesIncludeNetRuntimeAndOptInListen()
    {
        string root = DualMode.FindRoot();
        string net = File.ReadAllText(Path.Combine(root, "src", "rt-net.vire"));
        string staged = File.ReadAllText(Path.Combine(root, "data", "src", "rt-net.vire"));
        Assert.Equal(net, staged);
        Assert.Contains("emitNetRuntime", net);
        Assert.Contains("rt_listen", net);
        Assert.Contains("rt_json", net);
        Assert.Contains("rt_parse", net);
        Assert.Contains("hu_fold", net);
        Assert.Contains("hu_frame", net);
        Assert.Contains("rt_net_hdrunsafe", net);
        Assert.Contains("txt_hdrs_plain", net);
        Assert.Contains("txt_hdrs_html", net);
        Assert.Contains("rt_net_ctype", net);
        Assert.Contains("rt_net_statusof", net);
        Assert.Contains("emitLandingHttp", net);
        Assert.Contains("txt_st502", net);
        Assert.Contains("ss_timeval", File.ReadAllText(Path.Combine(root, "src", "rt-linux.vire")));
        string blob = File.ReadAllText(Path.Combine(root, "src", "rt-net-blob.txt")).Trim();
        Assert.True(blob.Length % 2 == 0);
        Assert.Equal("e9", blob.Substring(0x62d * 2, 2));
        Assert.Equal("e9", blob.Substring(5845 * 2, 2));
        Assert.Contains("483b4808", blob.Substring(5632 * 2, 8));
        string r4 = File.ReadAllText(Path.Combine(root, "src", "rt-net-r4-blob.txt")).Trim();
        Assert.Contains("41b880000000", r4);
        Assert.Contains("c745b001000100", r4);
        Assert.Contains("c744242004000000", r4);
        Assert.DoesNotContain("c745b001000000c745b4", r4);
        Assert.DoesNotContain("6a404158", r4);
        Assert.Equal("48", r4.Substring(0x49a7 * 2, 2));
        Assert.Equal("e8", r4.Substring(0xd3b * 2, 2));
        Assert.Equal("0f8524050000", blob.Substring(0x2768 * 2, 12));
        Assert.Contains("land_block_eax", net);
        Assert.Contains("land_parse_tag", net);
        Assert.Contains("land_sock_fini", net);
        Assert.Contains("emitPackedListenFixes", net);
        Assert.Contains("636f6e74656e742d6c656e6774683a", blob);
        Assert.Contains("7472616e736665722d656e636f64696e673a", blob);
        Assert.DoesNotContain("CreateFileA", net);
        Assert.DoesNotContain("GetProcAddress", net);
        Assert.DoesNotContain("LoadLibraryA", net);
        string native = File.ReadAllText(Path.Combine(root, "compile-native.vire"));
        Assert.Contains("use \"src/rt-net.vire\"", native);
        Assert.Contains("use \"src/rt-ws.vire\"", native);
        Assert.Contains("nm == \"json\"", native);
        Assert.Contains("nm == \"listen\"", native);
        Assert.Contains("nm == \"ws_listen\"", native);
        string ws = File.ReadAllText(Path.Combine(root, "src", "rt-ws.vire"));
        Assert.Equal(ws, File.ReadAllText(Path.Combine(root, "data", "src", "rt-ws.vire")));
        Assert.Contains("emitWsRuntime", ws);
        Assert.Contains("rt_sha1", ws);
        Assert.Contains("258EAFA5-E914-47DA-95CA-C5AB0DC85B11", ws);
        Assert.Contains("nm == \"connect\"", native);
        Assert.Contains("nm == \"resolve\"", native);
        Assert.Contains("rt_resolve", File.ReadAllText(Path.Combine(root, "src", "rt-dns.vire")));
        Assert.Contains("openNetImage", native);
        string pe = File.ReadAllText(Path.Combine(root, "src", "pe.vire"));
        Assert.Contains("iat_cn", pe);
        Assert.Contains("\"connect\"", pe);
        Assert.Contains("openNetImage", pe);
        Assert.Contains("let buf be emitU8 with buf, (codeOf with (raw at i))", pe);
        Assert.DoesNotContain("let buf be emitU8 with buf, (ord with (raw at i))", pe);
        string guest = File.ReadAllText(Path.Combine(root, "guest-health.vire"));
        Assert.Contains("path == \"/health\"", guest);
        Assert.Contains("path == \"/api/health\"", guest);
        Assert.Contains("path == \"/info\"", guest);
        Assert.Contains("path == \"/connect\"", guest);
        Assert.Contains("service", guest);
        Assert.Contains("fcgcpa", guest);
        Assert.Contains("payments", guest);
        Assert.Contains("ws2_32.dll", pe);
        Assert.Contains("GetTickCount", pe);
        Assert.DoesNotContain("\"LoadLibraryA\"", pe);
        Assert.DoesNotContain("\"GetProcAddress\"", pe);
        Assert.DoesNotContain("\"CreateProcessA\"", pe);
    }

    [Fact]
    public void DnsResolveGuestCompilesWithRtResolveLabel()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-dns", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "tests", "native", "dns-resolve.vire"), Path.Combine(work, "dns-resolve.vire"));
            string srcRel = ("data/native-dns/" + Path.GetFileName(work) + "/dns-resolve.vire").Replace('\\', '/');
            string hexRel = ("data/native-dns/" + Path.GetFileName(work) + "/dns-resolve.hex").Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", srcRel, hexRel }, root);
            string text = DualMode.Norm(compiled.Out + " " + compiled.Err);
            Assert.True(compiled.Code == 0, text);
            Assert.Contains("compiled", text);
            Assert.DoesNotContain("map has no key rt_resolve", text);
            Assert.True(File.Exists(Path.Combine(root, hexRel.Replace('/', Path.DirectorySeparatorChar))));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void DnsResolveGuestPeShapeParksStubAndKeepsLinuxFlagOutsideR4Blob()
    {
        string root = DualMode.FindRoot();
        string rtNet = File.ReadAllText(Path.Combine(root, "src", "rt-net.vire"));
        Assert.Contains("if nm != \"linux_flag\"", rtNet);
        Assert.Contains("route_nparams == 0", rtNet);
        Assert.Contains("(route_nparams == 4) or (route_nparams == 0)", rtNet);
        string work = Path.Combine(root, "data", "native-dns-pe", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "tests", "native", "dns-resolve.vire"), Path.Combine(work, "dns-resolve.vire"));
            string srcRel = ("data/native-dns-pe/" + Path.GetFileName(work) + "/dns-resolve.vire").Replace('\\', '/');
            string hexRel = ("data/native-dns-pe/" + Path.GetFileName(work) + "/dns-resolve.hex").Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", srcRel, hexRel, "pe" }, root);
            string text = DualMode.Norm(compiled.Out + " " + compiled.Err);
            Assert.True(compiled.Code == 0, text);
            byte[] pe = HexToPe(root, hexRel);
            Assert.Equal(0x4d, pe[0]);
            Assert.Equal(0x5a, pe[1]);
            string ascii = Encoding.ASCII.GetString(pe);
            Assert.Contains("ws2_32", ascii);
            Assert.Contains("GetTickCount", ascii);
            Assert.Contains("data/vire-dns", ascii);
            Assert.Contains("that name is not valid", ascii);
            Assert.DoesNotContain("GetAddrInfo", ascii);
            Assert.DoesNotContain("getaddrinfo", ascii);
            string dns = File.ReadAllText(Path.Combine(root, "src", "rt-dns.vire"));
            Assert.Contains("sin_family +0, sin_port +2, sin_addr +4", dns);
            Assert.Contains("ai_addr 32, ai_next 40", dns);
            Assert.Contains("198, 69, 176, 2", dns);
            Assert.Contains("102, 137, 69, 178", dns);
            Assert.Contains("137, 69, 180", dns);
            Assert.Contains("Preserve rbx: octet index is ebx", dns);
            Assert.Contains("emitDnsProRbx", dns);
            Assert.Contains("136, 0, 0, 0, 83", dns);
            Assert.Contains("65, 184, 7, 0, 0, 0", dns);
            Assert.True(IndexOf(pe, new byte[] { 0x41, 0xb8, 7, 0, 0, 0 }) >= 0, "PE resolve must CreateFileA with FILE_SHARE 7");
            Assert.True(IndexOf(pe, new byte[] { 0x53, 0x48, 0x89, 0x4d, 0xf8 }) >= 0, "PE dns_hostok must push rbx");
            Assert.True(IndexOf(pe, new byte[] { 0x48, 0x81, 0xec, 0x88, 0, 0, 0, 0x53, 0x48, 0x89, 0x4d, 0xf8 }) >= 0, "PE dns rbx frame must sub rsp,0x88");
            Assert.True(IndexOf(pe, new byte[] { 0x48, 0x81, 0xec, 0x80, 0, 0, 0, 0x53, 0x48, 0x89, 0x4d, 0xf8 }) < 0, "PE dns hostok/fmta must not keep sub rsp,0x80");
            byte[] nsPro = new byte[] { 0x55, 0x48, 0x89, 0xe5, 0x48, 0x81, 0xec, 0x88, 0, 0, 0, 0x53, 0x48, 0x8b, 0x05 };
            int ns = IndexOf(pe, nsPro);
            Assert.True(ns >= 0, "PE dns_ns prologue");
            Assert.Equal(0x90, pe[ns + 22]);
            Assert.Equal(0xe9, pe[ns + 23]);
            Assert.True(IndexOf(pe, new byte[] { 0xc6, 0x45, 0xb4, 0x7f, 0xc6, 0x45, 0xb5, 0, 0xc6, 0x45, 0xb6, 0, 0xc6, 0x45, 0xb7, 1 }) >= 0, "PE dns_udp must bind 127.0.0.1");
            Assert.True(IndexOf(pe, new byte[] { 0xc6, 0x45, 0xb4, 0, 0xc6, 0x45, 0xb5, 0, 0xc6, 0x45, 0xb6, 0, 0xc6, 0x45, 0xb7, 0 }) < 0, "PE dns_udp must not bind INADDR_ANY");
            Assert.Contains("VIRE_DNS", ascii);
            Assert.Contains("dns_ns_env", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("Continuation of dns_ns", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_x_sk", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_x_rv", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_x_id", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_r_after", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_r_save", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_r_body", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_x_en", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_pre_sk", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.DoesNotContain("dns_udp_wrap", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("dns_x_pz", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("say \"R1\"", File.ReadAllText(Path.Combine(root, "tests", "native", "dns-resolve-ok.vire")));
            Assert.Contains("say \"R2\"", File.ReadAllText(Path.Combine(root, "tests", "native", "dns-resolve-ok.vire")));
            Assert.Contains("say (length with xs)", File.ReadAllText(Path.Combine(root, "tests", "native", "dns-resolve-ok.vire")));
            Assert.Contains("say (xs at 0)", File.ReadAllText(Path.Combine(root, "tests", "native", "dns-resolve-ok.vire")));
            Assert.Contains("dns_fail_print", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            Assert.Contains("xor r8d,r8d", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
            string peSrc = File.ReadAllText(Path.Combine(root, "src", "pe.vire"));
            Assert.Contains("dns_ns_cf", peSrc);
            Assert.Contains("dns_r_save", peSrc);
            Assert.DoesNotContain("dns_udp_wrap", peSrc);
            Assert.DoesNotContain("has with labels, \"dns_u_no\"", peSrc);
            string failExit = File.ReadAllText(Path.Combine(root, "src", "rt.vire"));
            int fe = failExit.IndexOf("pin with labels, \"rt_fail_exit\"", StringComparison.Ordinal);
            Assert.True(fe >= 0);
            Assert.Contains("iat_gs", failExit.Substring(fe, 900));
            string stub = File.ReadAllText(Path.Combine(root, "tools", "VireProof", "ProofNet.cs"));
            Assert.Contains("-1744830452", stub);
            Assert.Contains("File.Move(tmp, mapPath, true)", stub);
            Assert.Contains("SocketError.ConnectionReset", stub);
            Assert.Contains("dns_stub_recv", stub);
            Assert.True(IndexOf(pe, new byte[] { 0x44, 0x89, 0x4d, 0xe0, 0x8b, 0x45, 0x30, 0x89, 0x45, 0xd8 }) >= 0, "PE dns_udp 5th arg must be [rbp+0x30]");
            Assert.True(IndexOf(pe, new byte[] { 0x44, 0x89, 0x4d, 0xe0, 0x8b, 0x45, 0x28, 0x89, 0x45, 0xd8 }) < 0, "PE dns_udp must not read [rbp+0x28] (r9 home) as port");
            Assert.True(IndexOf(pe, new byte[] { 0x89, 0x45, 0xf0, 0x89, 0x55, 0xe8, 0x31, 0xc0, 0x90, 0x90, 0x90, 0x90 }) >= 0, "PE resolve must not GetTickCount with leftover rcx");
            string r4 = File.ReadAllText(Path.Combine(root, "src", "rt-net-r4-blob.txt")).Trim();
            Assert.Contains("488b05000000004885c00f84", r4);
            Assert.Contains("44894de08b45308945d8", r4);
            Assert.DoesNotContain("44894de08b45288945d8", r4);
            Assert.Contains("89c281e2c000000081fac0000000", r4);
            Assert.DoesNotContain("89c181e1c000000081f9c0000000", r4);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void HostCompileOfHealthGuestImportsWs2AllowlistOnly()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-net", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "guest-health.vire"), Path.Combine(work, "guest-health.vire"));
            string srcRel = ("data/native-net/" + Path.GetFileName(work) + "/guest-health.vire").Replace('\\', '/');
            string hexRel = ("data/native-net/" + Path.GetFileName(work) + "/guest-health.hex").Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", srcRel, hexRel }, root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            Assert.Contains("compiled", DualMode.Norm(compiled.Out));
            byte[] pe = HexToPe(root, hexRel);
            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(0x7f, pe[0]);
                Assert.Equal((byte)'F', pe[3]);
                byte[] okCrlfElf = new byte[] { 5, 0, 0, 0, 0, 0, 0, 0, 0x20, 0x4F, 0x4B, 0x0D, 0x0A, 0 };
                Assert.True(IndexOf(pe, okCrlfElf) >= 0, "parked txt_sp_ok must be CR LF");
                byte[] jsonCt = Encoding.ASCII.GetBytes("Content-Type: application/json\r\n");
                byte[] jsonCtCharset = Encoding.ASCII.GetBytes("Content-Type: application/json; charset=utf-8");
                Assert.True(IndexOf(pe, jsonCt) >= 0, "parked JSON Content-Type must match Go writeJSON (no charset)");
                Assert.True(IndexOf(pe, jsonCtCharset) < 0, "parked JSON Content-Type must not add charset=utf-8");
                byte[] plainCt = Encoding.ASCII.GetBytes("Content-Type: text/plain; charset=utf-8\r\n");
                Assert.True(IndexOf(pe, plainCt) >= 0, "parked text/plain Content-Type keeps charset=utf-8");
                return;
            }
            string ascii = Encoding.ASCII.GetString(pe);
            HashSet<string> imports = PeImports.Names(pe);
            Assert.Contains("ws2_32.dll", ascii.ToLowerInvariant());
            byte[] okCrlf = new byte[] { 5, 0, 0, 0, 0, 0, 0, 0, 0x20, 0x4F, 0x4B, 0x0D, 0x0A, 0 };
            byte[] okUs = new byte[] { 5, 0, 0, 0, 0, 0, 0, 0, 0x20, 0x4F, 0x4B, 0x1F, 0x1F, 0 };
            Assert.True(IndexOf(pe, okCrlf) >= 0, "parked txt_sp_ok must be CR LF");
            Assert.True(IndexOf(pe, okUs) < 0, "parked txt_sp_ok must not use 0x1F");
            Assert.Contains("\r\nConnection: close\r\n", ascii);
            Assert.Contains("Content-Type: application/json\r\n", ascii);
            Assert.DoesNotContain("Content-Type: application/json; charset=utf-8", ascii);
            Assert.Contains("Content-Type: text/plain; charset=utf-8\r\n", ascii);
            Assert.Contains("WSAStartup", imports);
            Assert.Contains("GetTickCount", imports);
            Assert.DoesNotContain("LoadLibraryA", imports);
            Assert.DoesNotContain("GetProcAddress", imports);
            Assert.DoesNotContain("CreateProcessA", imports);
            Assert.DoesNotContain("VirtualProtect", imports);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void HelloAndJsonOnlyKeepKernel32Iat()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-net", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "hello.vire"), "define main\n  say \"hello from vire\"\nend\n");
            File.WriteAllText(Path.Combine(work, "json.vire"), "define main\n  say (json with {\"ok\": true})\nend\n");
            string helloSrc = Rel(work, "hello.vire");
            string helloHex = Rel(work, "hello.hex");
            string jsonSrc = Rel(work, "json.vire");
            string jsonHex = Rel(work, "json.hex");
            DualMode.Proc hello = DualMode.RunVire(root, new string[] { "compile-native.vire", helloSrc, helloHex }, root);
            DualMode.Proc json = DualMode.RunVire(root, new string[] { "compile-native.vire", jsonSrc, jsonHex }, root);
            Assert.Equal(0, hello.Code);
            Assert.Equal(0, json.Code);
            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(0x7f, HexToPe(root, helloHex)[0]);
                Assert.Equal(0x7f, HexToPe(root, jsonHex)[0]);
                return;
            }
            HashSet<string> helloImp = PeImports.Names(HexToPe(root, helloHex));
            HashSet<string> jsonImp = PeImports.Names(HexToPe(root, jsonHex));
            AssertStockKernel32(helloImp);
            AssertStockKernel32(jsonImp);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NonAllowlistedResolveIsInexpressible()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-net", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "bad.vire"), "define main\n  LoadLibraryA with \"kernel32.dll\"\n  GetProcAddress with 0, \"CreateProcessA\"\nend\n");
            string src = Rel(work, "bad.vire");
            string hex = Rel(work, "bad.hex");
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", src, hex }, root);
            Assert.NotEqual(0, compiled.Code);
            string text = DualMode.Norm(compiled.Out + " " + compiled.Err);
            Assert.Contains("there is no definition named", text);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void GuestStringCreateProcessDoesNotEnterIat()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-net", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "say.vire"), "define main\n  say \"CreateProcessA\"\nend\n");
            string src = Rel(work, "say.vire");
            string hex = Rel(work, "say.hex");
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", src, hex }, root);
            Assert.Equal(0, compiled.Code);
            byte[] pe = HexToPe(root, hex);
            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(0x7f, pe[0]);
                Assert.Contains("CreateProcessA", Encoding.ASCII.GetString(pe));
                return;
            }
            HashSet<string> imports = PeImports.Names(pe);
            Assert.DoesNotContain("CreateProcessA", imports);
            Assert.DoesNotContain("LoadLibraryA", imports);
            Assert.Contains("CreateProcessA", Encoding.ASCII.GetString(pe));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static void AssertStockKernel32(HashSet<string> imports)
    {
        Assert.Contains("GetStdHandle", imports);
        Assert.Contains("WriteFile", imports);
        Assert.Contains("ExitProcess", imports);
        Assert.DoesNotContain("LoadLibraryA", imports);
        Assert.DoesNotContain("GetProcAddress", imports);
        Assert.DoesNotContain("CreateProcessA", imports);
        Assert.DoesNotContain("GetTickCount", imports);
        Assert.DoesNotContain("WSAStartup", imports);
        Assert.DoesNotContain("socket", imports);
    }

    static string Rel(string work, string name)
    {
        string root = DualMode.FindRoot();
        string rel = Path.GetRelativePath(root, Path.Combine(work, name)).Replace('\\', '/');
        return rel;
    }

    static byte[] HexToPe(string root, string hexRel)
    {
        string hex = File.ReadAllText(Path.Combine(root, hexRel.Replace('/', Path.DirectorySeparatorChar))).Trim();
        byte[] pe = new byte[hex.Length / 2];
        for (int i = 0; i < pe.Length; i++)
            pe[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return pe;
    }

    static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Length; i++)
        {
            int k = 0;
            while (k < needle.Length && hay[i + k] == needle[k]) k++;
            if (k == needle.Length) return i;
        }
        return -1;
    }
}

static class PeImports
{
    public static HashSet<string> Names(byte[] pe)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        int peOff = BitConverter.ToInt32(pe, 60);
        int magic = BitConverter.ToUInt16(pe, peOff + 24);
        int dirOff = magic == 0x20b ? peOff + 24 + 112 : peOff + 24 + 96;
        int importRva = BitConverter.ToInt32(pe, dirOff + 8);
        if (importRva == 0)
            return names;
        int importOff = RvaToOff(pe, peOff, importRva);
        for (int desc = importOff; desc + 20 <= pe.Length; desc += 20)
        {
            int lookup = BitConverter.ToInt32(pe, desc);
            int nameRva = BitConverter.ToInt32(pe, desc + 12);
            int iat = BitConverter.ToInt32(pe, desc + 16);
            if (lookup == 0 && nameRva == 0 && iat == 0)
                break;
            int thunkRva = lookup != 0 ? lookup : iat;
            int thunk = RvaToOff(pe, peOff, thunkRva);
            int stride = magic == 0x20b ? 8 : 4;
            for (int t = thunk; t + stride <= pe.Length; t += stride)
            {
                long entry = stride == 8 ? BitConverter.ToInt64(pe, t) : BitConverter.ToUInt32(pe, t);
                if (entry == 0)
                    break;
                if ((entry & (stride == 8 ? unchecked((long)0x8000000000000000) : 0x80000000)) != 0)
                    continue;
                int hint = RvaToOff(pe, peOff, (int)(entry & 0x7fffffff));
                names.Add(ReadZ(pe, hint + 2));
            }
        }
        return names;
    }

    static int RvaToOff(byte[] pe, int peOff, int rva)
    {
        int nsec = BitConverter.ToUInt16(pe, peOff + 6);
        int opt = BitConverter.ToUInt16(pe, peOff + 20);
        int sec = peOff + 24 + opt;
        for (int i = 0; i < nsec; i++)
        {
            int s = sec + i * 40;
            int vs = BitConverter.ToInt32(pe, s + 8);
            int va = BitConverter.ToInt32(pe, s + 12);
            int raw = BitConverter.ToInt32(pe, s + 20);
            int size = vs > 0 ? vs : BitConverter.ToInt32(pe, s + 16);
            if (rva >= va && rva < va + size)
                return raw + (rva - va);
        }
        throw new InvalidDataException("rva " + rva);
    }

    static string ReadZ(byte[] pe, int off)
    {
        int n = 0;
        while (off + n < pe.Length && pe[off + n] != 0)
            n++;
        return Encoding.ASCII.GetString(pe, off, n);
    }
}
