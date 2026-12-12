using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Xunit;
using Xunit.Sdk;

public class GuestGetenvTests
{
    const string Fixture = "vire-l7-fixture";

    [Fact]
    public void HostPrintsTokenLengthNotValueAndMissingIsEmpty()
    {
        string root = DualMode.FindRoot();
        string prev = Environment.GetEnvironmentVariable("VIRE_API_TOKEN");
        Environment.SetEnvironmentVariable("VIRE_API_TOKEN", Fixture);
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
            Environment.SetEnvironmentVariable("VIRE_API_TOKEN", prev);
        }
    }

    [Fact]
    public void DualModePrintsTokenLengthNotValue()
    {
        string root = DualMode.FindRoot();
        string prev = Environment.GetEnvironmentVariable("VIRE_API_TOKEN");
        Environment.SetEnvironmentVariable("VIRE_API_TOKEN", Fixture);
        try
        {
            DualMode.DualRun both = DualMode.RunSource(
                "define main\n  say (length with (getenv with \"VIRE_API_TOKEN\"))\n  say (length with (getenv with \"VIRE_NO_SUCH_ENV_KEY\"))\nend\n",
                null);
            Assert.True(both.Matched, both.InterpOut + both.CompOut + both.InterpErr + both.CompErr);
            Assert.Equal(0, both.InterpCode);
            Assert.Equal(Fixture.Length + "\n0\n", DualMode.Norm(both.InterpOut));
            Assert.DoesNotContain(Fixture, DualMode.Norm(both.InterpOut));
            Assert.DoesNotContain(Fixture, DualMode.Norm(both.CompOut));
        }
        finally
        {
            Environment.SetEnvironmentVariable("VIRE_API_TOKEN", prev);
        }
    }

    [Fact]
    public void LinuxElfPrintsTokenLengthNotValue()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-getenv", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string prev = Environment.GetEnvironmentVariable("VIRE_API_TOKEN");
        Environment.SetEnvironmentVariable("VIRE_API_TOKEN", Fixture);
        try
        {
            File.Copy(Path.Combine(root, "tests", "native", "getenv-len.vire"), Path.Combine(work, "getenv-len.vire"));
            string srcRel = Rel(work, root) + "/getenv-len.vire";
            NativeProc nat = CompileAndRun(root, work, "getenv-len", srcRel, env => env["VIRE_API_TOKEN"] = Fixture);
            Assert.Equal(0, nat.Code);
            Assert.Equal(Fixture.Length + "\n0\n", DualMode.Norm(nat.Out));
            Assert.DoesNotContain(Fixture, DualMode.Norm(nat.Out));
            Assert.Equal("", DualMode.Norm(nat.Err));
        }
        finally
        {
            Environment.SetEnvironmentVariable("VIRE_API_TOKEN", prev);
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
            NativeProc nat = CompileAndRun(root, work, "getenv-big", rel, env => env["VIRE_GETENV_BIG"] = filler);
            string seen = DualMode.Norm(nat.Out + nat.Err);
            Assert.NotEqual(0, nat.Code);
            Assert.Contains("getenv value too large", seen);
            Assert.DoesNotContain(filler, seen);
            Assert.DoesNotContain("4097", DualMode.Norm(nat.Out));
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
                NativeProc nat = CompileAndRun(root, work, "getenv-name", rel, env => env[name] = "ok");
                string seen = DualMode.Norm(nat.Out + nat.Err);
                Assert.NotEqual(0, nat.Code);
                Assert.Contains("getenv name too large", seen);
                Assert.DoesNotContain("ok", DualMode.Norm(nat.Out));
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

    sealed class NativeProc
    {
        public int Code;
        public string Out;
        public string Err;
    }

    static NativeProc CompileAndRun(string root, string work, string stem, string srcRel, Action<IDictionary<string, string>> env)
    {
        string kind;
        string ext;
        if (OperatingSystem.IsWindows())
        {
            kind = "pe";
            ext = ".exe";
        }
        else if (OperatingSystem.IsLinux())
        {
            kind = "elf";
            ext = ".elf";
        }
        else
            throw SkipException.ForSkip("native getenv needs Linux ELF or Windows PE");
        string hexRel = Rel(work, root) + "/" + stem + ".hex";
        DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", srcRel, hexRel, kind }, root);
        Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
        string hex = File.ReadAllText(Path.Combine(work, stem + ".hex")).Trim();
        byte[] image = new byte[hex.Length / 2];
        for (int i = 0; i < image.Length; i++)
            image[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        string bin = Path.Combine(work, stem + ext);
        File.WriteAllBytes(bin, image);
        if (kind == "elf")
        {
            Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + bin + "\"") { UseShellExecute = false });
            chmod.WaitForExit();
        }
        ProcessStartInfo info = new ProcessStartInfo(bin)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = root
        };
        env(info.Environment);
        Process nat = Process.Start(info);
        NativeProc done = new NativeProc();
        done.Out = nat.StandardOutput.ReadToEnd();
        done.Err = nat.StandardError.ReadToEnd();
        nat.WaitForExit();
        done.Code = nat.ExitCode;
        return done;
    }
}
