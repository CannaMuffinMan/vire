using System;
using System.Diagnostics;
using System.IO;
using Xunit;

public class GuestGetenvTests
{
    const string Fixture = "vire-l7-fixture";

    [Fact]
    public void HostPrintsTokenLengthNotValueAndMissingIsEmpty()
    {
        string root = DualMode.FindRoot();
        string prev = Environment.GetEnvironmentVariable("FCG_API_TOKEN");
        Environment.SetEnvironmentVariable("FCG_API_TOKEN", Fixture);
        try
        {
            DualMode.Proc host = DualMode.RunVire(root, new string[] { "tests/native/getenv-len.vire" }, root);
            Assert.Equal(0, host.Code);
            Assert.Equal(Fixture.Length + "\n0\n", DualMode.Norm(host.Out));
            Assert.DoesNotContain(Fixture, DualMode.Norm(host.Out));
            Assert.DoesNotContain(Fixture, DualMode.Norm(host.Err));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FCG_API_TOKEN", prev);
        }
    }

    [Fact]
    public void DualModePrintsTokenLengthNotValue()
    {
        string root = DualMode.FindRoot();
        string prev = Environment.GetEnvironmentVariable("FCG_API_TOKEN");
        Environment.SetEnvironmentVariable("FCG_API_TOKEN", Fixture);
        try
        {
            DualMode.DualRun both = DualMode.RunSource(
                "define main\n  say (length with (getenv with \"FCG_API_TOKEN\"))\n  say (length with (getenv with \"VIRE_NO_SUCH_ENV_KEY\"))\nend\n",
                null);
            Assert.True(both.Matched, both.InterpOut + both.CompOut + both.InterpErr + both.CompErr);
            Assert.Equal(0, both.InterpCode);
            Assert.Equal(Fixture.Length + "\n0\n", DualMode.Norm(both.InterpOut));
            Assert.DoesNotContain(Fixture, DualMode.Norm(both.InterpOut));
            Assert.DoesNotContain(Fixture, DualMode.Norm(both.CompOut));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FCG_API_TOKEN", prev);
        }
    }

    [Fact]
    public void LinuxElfPrintsTokenLengthNotValue()
    {
        if (!OperatingSystem.IsLinux())
            return;
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-getenv", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string prev = Environment.GetEnvironmentVariable("FCG_API_TOKEN");
        Environment.SetEnvironmentVariable("FCG_API_TOKEN", Fixture);
        try
        {
            string srcRel = Rel(work, root) + "/getenv-len.vire";
            string hexRel = Rel(work, root) + "/getenv-len.hex";
            File.Copy(Path.Combine(root, "tests", "native", "getenv-len.vire"), Path.Combine(work, "getenv-len.vire"));
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", srcRel, hexRel, "elf" }, root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            string hex = File.ReadAllText(Path.Combine(work, "getenv-len.hex")).Trim();
            byte[] elf = new byte[hex.Length / 2];
            for (int i = 0; i < elf.Length; i++)
                elf[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            string elfPath = Path.Combine(work, "getenv-len.elf");
            File.WriteAllBytes(elfPath, elf);
            Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"") { UseShellExecute = false });
            chmod.WaitForExit();
            ProcessStartInfo ninfo = new ProcessStartInfo(elfPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = root
            };
            ninfo.Environment["FCG_API_TOKEN"] = Fixture;
            Process nat = Process.Start(ninfo);
            string nout = nat.StandardOutput.ReadToEnd();
            string nerr = nat.StandardError.ReadToEnd();
            nat.WaitForExit();
            Assert.Equal(0, nat.ExitCode);
            Assert.Equal(Fixture.Length + "\n0\n", DualMode.Norm(nout));
            Assert.DoesNotContain(Fixture, DualMode.Norm(nout));
            Assert.Equal("", DualMode.Norm(nerr));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FCG_API_TOKEN", prev);
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void ValueOver4096HostReturnsLengthAndNativeHalts()
    {
        string root = DualMode.FindRoot();
        string filler = new string('x', 4097);
        string prev = Environment.GetEnvironmentVariable("VIRE_GETENV_BIG");
        Environment.SetEnvironmentVariable("VIRE_GETENV_BIG", filler);
        try
        {
            string src = "define main\n  say (length with (getenv with \"VIRE_GETENV_BIG\"))\nend\n";
            string work = Path.Combine(root, "data", "native-getenv", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
            File.WriteAllText(Path.Combine(work, "getenv-big.vire"), src);
            string rel = Rel(work, root) + "/getenv-big.vire";
            DualMode.Proc host = DualMode.RunVire(root, new string[] { rel }, root);
            Assert.Equal(0, host.Code);
            Assert.Equal("4097\n", DualMode.Norm(host.Out));
            Assert.DoesNotContain(filler, DualMode.Norm(host.Out + host.Err));
            if (!OperatingSystem.IsLinux())
                return;
            string hexRel = Rel(work, root) + "/getenv-big.hex";
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", rel, hexRel, "elf" }, root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            string hex = File.ReadAllText(Path.Combine(work, "getenv-big.hex")).Trim();
            byte[] elf = new byte[hex.Length / 2];
            for (int i = 0; i < elf.Length; i++)
                elf[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            string elfPath = Path.Combine(work, "getenv-big.elf");
            File.WriteAllBytes(elfPath, elf);
            Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"") { UseShellExecute = false });
            chmod.WaitForExit();
            ProcessStartInfo ninfo = new ProcessStartInfo(elfPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = root
            };
            ninfo.Environment["VIRE_GETENV_BIG"] = filler;
            Process nat = Process.Start(ninfo);
            string nout = nat.StandardOutput.ReadToEnd();
            string nerr = nat.StandardError.ReadToEnd();
            nat.WaitForExit();
            string seen = DualMode.Norm(nout + nerr);
            Assert.NotEqual(0, nat.ExitCode);
            Assert.Contains("getenv value too large", seen);
            Assert.DoesNotContain(filler, seen);
            Assert.DoesNotContain("4097", DualMode.Norm(nout));
            }
            finally
            {
                try { Directory.Delete(work, true); } catch (IOException) { }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("VIRE_GETENV_BIG", prev);
        }
    }

    [Fact]
    public void NameOver4095HostReturnsValueAndNativeHalts()
    {
        string root = DualMode.FindRoot();
        string name = new string('n', 4096);
        string prev = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, "ok");
        try
        {
            string src = "define main\n  say (getenv with \"" + name + "\")\nend\n";
            string work = Path.Combine(root, "data", "native-getenv", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                File.WriteAllText(Path.Combine(work, "getenv-name.vire"), src);
                string rel = Rel(work, root) + "/getenv-name.vire";
                DualMode.Proc host = DualMode.RunVire(root, new string[] { rel }, root);
                Assert.Equal(0, host.Code);
                Assert.Equal("ok\n", DualMode.Norm(host.Out));
                if (!OperatingSystem.IsLinux())
                    return;
                string hexRel = Rel(work, root) + "/getenv-name.hex";
                DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", rel, hexRel, "elf" }, root);
                Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
                string hex = File.ReadAllText(Path.Combine(work, "getenv-name.hex")).Trim();
                byte[] elf = new byte[hex.Length / 2];
                for (int i = 0; i < elf.Length; i++)
                    elf[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                string elfPath = Path.Combine(work, "getenv-name.elf");
                File.WriteAllBytes(elfPath, elf);
                Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"") { UseShellExecute = false });
                chmod.WaitForExit();
                ProcessStartInfo ninfo = new ProcessStartInfo(elfPath)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    WorkingDirectory = root
                };
                ninfo.Environment[name] = "ok";
                Process nat = Process.Start(ninfo);
                string nout = nat.StandardOutput.ReadToEnd();
                string nerr = nat.StandardError.ReadToEnd();
                nat.WaitForExit();
                string seen = DualMode.Norm(nout + nerr);
                Assert.NotEqual(0, nat.ExitCode);
                Assert.Contains("getenv name too large", seen);
                Assert.DoesNotContain("ok", DualMode.Norm(nout));
            }
            finally
            {
                try { Directory.Delete(work, true); } catch (IOException) { }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, prev);
        }
    }

    static string Rel(string path, string root)
    {
        return Path.GetRelativePath(root, path).Replace('\\', '/');
    }
}
