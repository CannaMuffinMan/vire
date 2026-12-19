using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Xunit;

public class IlCovEhSmokeTests
{
    [Fact]
    public void IlInstrumentUsesInsertBeforeAndRetargetsExceptionHandlers()
    {
        string src = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "tools", "fuzz", "IlInstrument", "Program.cs"));
        Assert.Contains("il.InsertBefore(at, ldc)", src);
        Assert.Contains("il.InsertBefore(at, call)", src);
        Assert.Contains("RetargetHandlers", src);
        Assert.Contains("if (eh.TryStart == oldStart) eh.TryStart = probe", src);
        Assert.Contains("if (eh.TryEnd == oldStart) eh.TryEnd = probe", src);
        Assert.Contains("if (eh.HandlerStart == oldStart) eh.HandlerStart = probe", src);
        Assert.Contains("if (eh.HandlerEnd == oldStart) eh.HandlerEnd = probe", src);
        Assert.Contains("SimplifyMacros", src);
        Assert.Contains("OptimizeMacros", src);
        Assert.DoesNotContain("InstrumentEntry", src);
    }

    [Fact]
    public void InstrumentedEhMethodsDoNotThrowInvalidProgram()
    {
        string root = DualMode.FindRoot();
        string instProj = Path.Combine(root, "tools", "fuzz", "IlInstrument", "IlInstrument.csproj");
        Process build = Process.Start(new ProcessStartInfo("dotnet", "build \"" + instProj + "\" -c Release --nologo")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        });
        string bout = build.StandardOutput.ReadToEnd() + build.StandardError.ReadToEnd();
        build.WaitForExit();
        Assert.True(build.ExitCode == 0, bout);
        string vire = Path.Combine(root, "bin", "Release", "net10.0", "vire.dll");
        if (!File.Exists(vire))
        {
            Process vb = Process.Start(new ProcessStartInfo("dotnet", "build \"" + Path.Combine(root, "vire.csproj") + "\" -c Release --nologo")
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            });
            string vo = vb.StandardOutput.ReadToEnd() + vb.StandardError.ReadToEnd();
            vb.WaitForExit();
            Assert.True(vb.ExitCode == 0, vo);
        }
        string outDll = Path.Combine(root, "data", "ilcov-smoke", Guid.NewGuid().ToString("N"), "vire.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(outDll));
        string tool = Path.Combine(root, "tools", "fuzz", "IlInstrument", "bin", "Release", "net10.0", "IlInstrument.dll");
        Process smoke = Process.Start(new ProcessStartInfo("dotnet", "exec \"" + tool + "\" \"" + vire + "\" \"" + outDll + "\" --smoke")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        });
        string so = smoke.StandardOutput.ReadToEnd() + smoke.StandardError.ReadToEnd();
        smoke.WaitForExit();
        Assert.True(smoke.ExitCode == 0, so);
        Assert.Contains("ilcov-smoke ok", so);
        Assert.DoesNotContain("InvalidProgramException", so);
    }
}
