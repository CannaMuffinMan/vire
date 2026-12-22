using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using Xunit;

public class NativeJsonPeTests
{
    const string FailBefore = "6e969fc2e9c94f537bad69b948e56670096c2a1b";

    [Fact]
    public void FuzzJsonMapAndParseArrayReprosAreTracked()
    {
        string root = DualMode.FindRoot();
        Assert.True(File.Exists(Path.Combine(root, "tests", "fuzz", "findings", "native-pe-json-map.vire")));
        Assert.True(File.Exists(Path.Combine(root, "tests", "fuzz", "findings", "native-pe-parse-array.vire")));
        string more = File.ReadAllText(Path.Combine(root, "src", "rt-more-emit.vire"));
        Assert.Contains("72, 137, 208", more);
        string blob = File.ReadAllText(Path.Combine(root, "src", "rt-net-json-blob.txt")).Trim();
        Assert.Contains("4c8b024c01c148894808", blob);
        Assert.Contains("4889c1b23a", blob);
        Assert.StartsWith("488b4df8", blob);
        Assert.DoesNotContain("4801c848894108", blob);
        Assert.Contains("cl_emptybody", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
        Assert.Contains("GetFullPath", File.ReadAllText(Path.Combine(root, "tools", "native-json-parse-windows.ps1")));
        string fuzzYml = File.ReadAllText(Path.Combine(root, ".github", "workflows", "fuzz.yml"));
        Assert.Contains("fetch-depth: 0", fuzzYml);
        GitResult cat = RunGit(root, "cat-file", "-e", FailBefore + "^{commit}");
        Assert.True(cat.Code == 0, "git cat-file fail-before pin " + FailBefore + " exit " + cat.Code + " " + cat.Err);
        GitResult show = RunGit(root, "show", FailBefore + ":src/rt-more.vire");
        Assert.True(show.Code == 0, "git show fail-before pin " + FailBefore + " exit " + show.Code + " " + show.Err);
        Assert.NotEqual(more, show.Out);
    }

    [Fact]
    public void NativePeJsonMapAndParseArrayCompileNativeEmitsMzHex()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-json-pe-compile", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(
                Path.Combine(root, "tests", "fuzz", "findings", "native-pe-json-map.vire"),
                Path.Combine(work, "json-map.vire"));
            File.Copy(
                Path.Combine(root, "tests", "fuzz", "findings", "native-pe-parse-array.vire"),
                Path.Combine(work, "parse-array.vire"));
            string dir = Rel(work, root);
            CompilePe(root, dir + "/json-map.vire", dir + "/json-map.hex");
            CompilePe(root, dir + "/parse-array.vire", dir + "/parse-array.hex");
            string mapHex = File.ReadAllText(Path.Combine(work, "json-map.hex")).Trim();
            string arrHex = File.ReadAllText(Path.Combine(work, "parse-array.hex")).Trim();
            Assert.StartsWith("4d5a", mapHex, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("4d5a", arrHex, StringComparison.OrdinalIgnoreCase);
            Assert.True(mapHex.Length > 1000);
            Assert.True(arrHex.Length > 1000);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NativePeJsonMapEncodesAndParseArrayExitsClean()
    {
        if (!OperatingSystem.IsLinux())
            return;
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-json-pe", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(
                Path.Combine(root, "tests", "fuzz", "findings", "native-pe-json-map.vire"),
                Path.Combine(work, "json-map.vire"));
            File.Copy(
                Path.Combine(root, "tests", "fuzz", "findings", "native-pe-parse-array.vire"),
                Path.Combine(work, "parse-array.vire"));
            File.WriteAllText(
                Path.Combine(work, "parse-round.vire"),
                "define main\n  say (json with (parse with \"[1,true,null]\"))\nend\n");
            string dir = Rel(work, root);
            CompilePe(root, dir + "/json-map.vire", dir + "/json-map.hex");
            CompilePe(root, dir + "/parse-array.vire", dir + "/parse-array.hex");
            CompilePe(root, dir + "/parse-round.vire", dir + "/parse-round.hex");
            string mapOut = Emu(root, Path.Combine(work, "json-map.hex"));
            string parseOut = Emu(root, Path.Combine(work, "parse-array.hex"));
            string roundOut = Emu(root, Path.Combine(work, "parse-round.hex"));
            Assert.Contains("EXIT 0", mapOut);
            Assert.Contains("FAULTS []", mapOut);
            Assert.Contains("{\"a\":2}", mapOut.Replace(" ", ""));
            Assert.Contains("EXIT 0", parseOut);
            Assert.Contains("FAULTS []", parseOut);
            Assert.Contains("EXIT 0", roundOut);
            Assert.Contains("FAULTS []", roundOut);
            Assert.Contains("[1,true,null]", DualMode.Norm(roundOut));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NativeLinuxElfJsonParseAndListenDoNotSegfault()
    {
        if (!OperatingSystem.IsLinux())
            return;
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-json-elf", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "parse-obj.vire"), "define main\n  say (json with (parse with \"{\\\"a\\\":1}\"))\nend\n");
            string dir = Path.GetRelativePath(root, work).Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/parse-obj.vire", dir + "/parse-obj.hex" }, root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] elf = HexToBytes(root, dir + "/parse-obj.hex");
            string elfPath = Path.Combine(work, "parse-obj.elf");
            File.WriteAllBytes(elfPath, elf);
            ProcessStartInfo chmod = new ProcessStartInfo();
            chmod.FileName = "chmod";
            chmod.Arguments = "+x \"" + elfPath + "\"";
            chmod.UseShellExecute = false;
            Process.Start(chmod).WaitForExit();
            ProcessStartInfo run = new ProcessStartInfo();
            run.FileName = elfPath;
            run.WorkingDirectory = root;
            run.RedirectStandardOutput = true;
            run.RedirectStandardError = true;
            run.UseShellExecute = false;
            Process proc = Process.Start(run);
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            Assert.True(proc.WaitForExit(15000), "elf timed out");
            Assert.True(proc.ExitCode == 0, stdout + stderr);
            Assert.Contains("{\"a\":1}", DualMode.Norm(stdout).Replace(" ", ""));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NativeListenParseGuestCompilesWithPackedJsonFixes()
    {
        string root = DualMode.FindRoot();
        string net = File.ReadAllText(Path.Combine(root, "src", "rt-net.vire"));
        Assert.Contains("land_parse_tag", net);
        string blob = File.ReadAllText(Path.Combine(root, "src", "rt-net-blob.txt")).Trim();
        Assert.Contains("0fb61180fa7d", blob);
        const string couchPost = "POST /p HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: 7\r\n\r\n{\"a\":1}";
        Assert.Equal(114, System.Text.Encoding.ASCII.GetByteCount(couchPost));
        string work = Path.Combine(root, "data", "native-listen-parse", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "tests", "rebuild", "guests", "listen-parse.vire"), Path.Combine(work, "listen-parse.vire"));
            string dir = Path.GetRelativePath(root, work).Replace('\\', '/');
            DualMode.Proc pe = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/listen-parse.vire", dir + "/listen-parse.pe.hex", "pe" }, root);
            Assert.True(pe.Code == 0, DualMode.Norm(pe.Out + pe.Err));
            byte[] image = HexToBytes(root, dir + "/listen-parse.pe.hex");
            Assert.Equal(0x4d, image[0]);
            Assert.Equal(0x5a, image[1]);
            Assert.Contains("0fb61180fa7d", Convert.ToHexString(image).ToLowerInvariant());
            Assert.Contains("0fb61180fa3a", Convert.ToHexString(image).ToLowerInvariant());
            DualMode.Proc elf = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/listen-parse.vire", dir + "/listen-parse.elf.hex", "elf" }, root);
            Assert.True(elf.Code == 0, DualMode.Norm(elf.Out + elf.Err));
            byte[] elfImage = HexToBytes(root, dir + "/listen-parse.elf.hex");
            if (OperatingSystem.IsLinux())
            {
                string elfPath = Path.Combine(work, "listen-parse.elf");
                File.WriteAllBytes(elfPath, elfImage);
                Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"") { UseShellExecute = false });
                chmod.WaitForExit();
                ProcessStartInfo psi = new ProcessStartInfo(elfPath)
                {
                    WorkingDirectory = root,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.Environment["VIRE_HEADLESS"] = "1";
                psi.Environment.Remove("VIRE_BUDGET");
                Process p = Process.Start(psi);
                DateTime dead = DateTime.UtcNow.AddSeconds(15);
                int port = 0;
                while (DateTime.UtcNow < dead)
                {
                    if (p.HasExited) throw new InvalidOperationException("elf exited " + p.ExitCode);
                    string line = p.StandardOutput.ReadLine();
                    if (line == null) continue;
                    if (line.Contains("listening on 127.0.0.1:"))
                    {
                        port = int.Parse(line.Substring(line.LastIndexOf(':') + 1));
                        break;
                    }
                }
                Assert.True(port > 0, "listen port");
                using (TcpClient tcp = new TcpClient())
                {
                    tcp.Connect("127.0.0.1", port);
                    tcp.ReceiveTimeout = 5000;
                    byte[] sent = System.Text.Encoding.ASCII.GetBytes(couchPost);
                    Assert.Equal(114, sent.Length);
                    tcp.GetStream().Write(sent, 0, sent.Length);
                    byte[] got = new byte[4096];
                    int n = tcp.GetStream().Read(got, 0, got.Length);
                    string resp = System.Text.Encoding.ASCII.GetString(got, 0, n);
                    Assert.DoesNotContain("\"error\":\"bad\"", resp);
                    Assert.StartsWith("HTTP/1.1 200 ", resp);
                    int hdr = resp.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    Assert.True(hdr >= 0, resp);
                    string body = resp.Substring(hdr + 4);
                    Assert.Equal("{\"a\":1}", body.TrimEnd('\0'));
                }
                try { if (!p.HasExited) p.Kill(); } catch { }
                p.WaitForExit(5000);
                p.Dispose();
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
        Assert.Equal(5000000, Program.ProgramStepCap);
    }

    static string Rel(string work, string root)
    {
        return Path.GetRelativePath(root, work).Replace('\\', '/');
    }

    struct GitResult
    {
        public int Code;
        public string Out;
        public string Err;
    }

    static GitResult RunGit(string root, params string[] args)
    {
        ProcessStartInfo info = new ProcessStartInfo();
        info.FileName = "git";
        info.WorkingDirectory = root;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        foreach (string arg in args)
            info.ArgumentList.Add(arg);
        using (Process proc = Process.Start(info))
        {
            GitResult result = new GitResult();
            result.Out = proc.StandardOutput.ReadToEnd();
            result.Err = proc.StandardError.ReadToEnd();
            Assert.True(proc.WaitForExit(30000), "git timed out");
            result.Code = proc.ExitCode;
            return result;
        }
    }

    static void CompilePe(string root, string src, string hex)
    {
        DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", src, hex, "pe" }, root);
        Assert.Equal(0, compiled.Code);
        Assert.Contains("compiled", DualMode.Norm(compiled.Out));
    }

    static string Emu(string root, string hexPath)
    {
        ProcessStartInfo info = new ProcessStartInfo();
        info.FileName = "python3";
        info.Arguments = "\"" + Path.Combine(root, "tools", "native-pe-emu.py") + "\" \"" + hexPath + "\"";
        info.WorkingDirectory = root;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        Process process = Process.Start(info);
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(60000), "emu timed out");
        Assert.True(process.ExitCode == 0, stdout + stderr);
        return stdout;
    }
    static byte[] HexToBytes(string root, string rel)
    {
        string hex = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))).Trim();
        byte[] buf = new byte[hex.Length / 2];
        for (int i = 0; i < buf.Length; i++)
            buf[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return buf;
    }
}
