using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Xunit;

static class DualMode
{
    public static string TestKeyB64()
    {
        byte[] key = new byte[32];
        for (int i = 0; i < key.Length; i++) key[i] = (byte)(i + 3);
        return Convert.ToBase64String(key);
    }

    public static string FindRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            if (File.Exists(Path.Combine(dir, "vire.csproj")) && File.Exists(Path.Combine(dir, "tests.vire")))
                return dir;
            DirectoryInfo parent = Directory.GetParent(dir);
            if (parent == null) break;
            dir = parent.FullName;
        }
        throw new InvalidOperationException("could not find the vire repo root");
    }

    public static DualRun RunSource(string sourceText, string[] extraFiles)
    {
        string root = FindRoot();
        string work = Path.Combine(root, "data", "conformance", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(Path.Combine(work, "data"));
        try
        {
            string dest = Path.Combine(work, "prog.vire");
            File.WriteAllText(dest, sourceText);
            if (extraFiles != null)
            {
                for (int i = 0; i < extraFiles.Length; i += 2)
                {
                    string rel = extraFiles[i];
                    string body = extraFiles[i + 1];
                    string full = Path.Combine(work, rel.Replace('/', Path.DirectorySeparatorChar));
                    string parent = Path.GetDirectoryName(full);
                    if (parent != null) Directory.CreateDirectory(parent);
                    File.WriteAllText(full, body);
                }
            }
            return CompareFile(root, dest, work);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    public static DualRun CompareFile(string root, string source, string work)
    {
        try
        {
        string destName = Path.GetFileName(source);
        Proc interp = RunVire(root, new string[] { destName }, work);
        string relDir = Path.Combine("data", "conformance", Path.GetFileName(work));
        string relSrc = Path.Combine(relDir, destName).Replace('\\', '/');
        string relVc = Path.Combine(relDir, Path.ChangeExtension(destName, ".vc")).Replace('\\', '/');
        Proc compile = RunVire(root, new string[] { "compiler.vire", relSrc, relVc }, root);
        if (compile.Code != 0)
        {
            return new DualRun(false, interp.Code, compile.Code, interp.Out, compile.Out, interp.Err, compile.Err);
        }
        Proc compiled = RunVire(root, new string[] { "run", relVc }, root);
        bool matched = interp.Code == compiled.Code
            && Norm(interp.Out) == Norm(compiled.Out)
            && Norm(interp.Err) == Norm(compiled.Err);
        return new DualRun(matched, interp.Code, compiled.Code, interp.Out, compiled.Out, interp.Err, compiled.Err);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    public static string Norm(string text)
    {
        return (text ?? "").Replace("\r\n", "\n");
    }

    public static Proc RunVire(string root, string[] args, string cwd)
    {
        string dll = typeof(Program).Assembly.Location;
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrEmpty(dotnet)) dotnet = "dotnet";
        ProcessStartInfo info = new ProcessStartInfo();
        info.FileName = dotnet;
        StringBuilder argv = new StringBuilder();
        argv.Append("exec \"").Append(dll).Append("\"");
        bool hostCompiler = args.Length > 0 && IsHostCompilerProgramName(args[0]);
        if (hostCompiler) argv.Append(" \"--compiler\"");
        foreach (string arg in args)
            argv.Append(" \"").Append(arg.Replace("\"", "\\\"")).Append("\"");
        info.Arguments = argv.ToString();
        info.WorkingDirectory = cwd;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        info.Environment["VIRE_SEAL_KEY"] = TestKeyB64();
        if (hostCompiler) info.Environment.Remove("VIRE_BUDGET");
        else info.Environment["VIRE_BUDGET"] = "5000000";
        Process process = Process.Start(info);
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(120000), "vire process timed out");
        return new Proc(process.ExitCode, stdout, stderr);
    }

    static bool IsHostCompilerProgramName(string path)
    {
        string name = Path.GetFileName(path);
        return name.Equals("compiler.vire", StringComparison.OrdinalIgnoreCase)
            || name.Equals("compile-native.vire", StringComparison.OrdinalIgnoreCase);
    }

    public sealed class DualRun
    {
        public bool Matched;
        public int InterpCode;
        public int CompCode;
        public string InterpOut;
        public string CompOut;
        public string InterpErr;
        public string CompErr;

        public DualRun(bool matched, int interpCode, int compCode, string interpOut, string compOut, string interpErr, string compErr)
        {
            Matched = matched;
            InterpCode = interpCode;
            CompCode = compCode;
            InterpOut = interpOut;
            CompOut = compOut;
            InterpErr = interpErr;
            CompErr = compErr;
        }
    }

    public static string GitShortSha(string root)
    {
        ProcessStartInfo info = new ProcessStartInfo();
        info.FileName = "git";
        info.Arguments = "-C \"" + root + "\" rev-parse --short=7 HEAD";
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        Process p = Process.Start(info);
        string stdout = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(15000);
        if (stdout.Length < 7) return (stdout + "unknown").Substring(0, 7);
        return stdout.Substring(0, 7);
    }

    public static void StampTlsPeBlob(string hexPath, string sha7)
    {
        string hex = File.ReadAllText(hexPath).Trim().Replace("\r", "").Replace("\n", "").Replace("\uFEFF", "");
        byte[] blob = new byte[hex.Length / 2];
        for (int i = 0; i < blob.Length; i++)
            blob[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        byte[] needle = Encoding.ASCII.GetBytes("tls_bld=");
        int at = -1;
        for (int i = 0; i + needle.Length <= blob.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (blob[i + j] != needle[j]) { ok = false; break; }
            }
            if (ok) { at = i; break; }
        }
        Assert.True(at >= 0, "tls_bld= missing in " + hexPath);
        byte[] sha = Encoding.ASCII.GetBytes(sha7);
        for (int j = 0; j < 7; j++) blob[at + 8 + j] = sha[j];
        blob[at + 15] = 10;
        StringBuilder outHex = new StringBuilder(blob.Length * 2);
        for (int i = 0; i < blob.Length; i++) outHex.Append(blob[i].ToString("x2"));
        byte[] ascii = Encoding.ASCII.GetBytes(outHex.ToString());
        File.WriteAllBytes(hexPath, ascii);
    }

    public static string ResolveCPython(string root)
    {
        string[][] tries = new string[][]
        {
            new string[] { "py", "-3" },
            new string[] { "python" },
            new string[] { "python3" }
        };
        StringBuilder log = new StringBuilder();
        for (int t = 0; t < tries.Length; t++)
        {
            string file = tries[t][0];
            string pre = tries[t].Length > 1 ? tries[t][1] + " " : "";
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = file;
                info.Arguments = pre + "--version";
                info.RedirectStandardOutput = true;
                info.RedirectStandardError = true;
                info.UseShellExecute = false;
                info.WorkingDirectory = root;
                Process p = Process.Start(info);
                string stdout = (p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd());
                p.WaitForExit(15000);
                string path = "";
                try { path = p.StartInfo.FileName; } catch (Exception) { }
                log.Append(file).Append(" ").Append(pre).Append("=> ").Append(stdout.Replace("\n", " ").Trim()).Append("; ");
                if (p.ExitCode != 0) continue;
                if (stdout.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (stdout.IndexOf("Python was not found", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (stdout.IndexOf("Python 3.", StringComparison.Ordinal) < 0) continue;
                return pre.Length > 0 ? file + " " + tries[t][1] : file;
            }
            catch (Exception ex)
            {
                log.Append(file).Append(" ").Append(pre).Append("=> ").Append(ex.GetType().Name).Append("; ");
            }
        }
        throw new InvalidOperationException("no CPython 3.x (tried py -3, python, python3; reject WindowsApps): " + log);
    }

    public static Proc RunCPython(string root, string scriptArgs)
    {
        string how = ResolveCPython(root);
        ProcessStartInfo info = new ProcessStartInfo();
        int sp = how.IndexOf(' ');
        if (sp > 0)
        {
            info.FileName = how.Substring(0, sp);
            info.Arguments = how.Substring(sp + 1) + " " + scriptArgs;
        }
        else
        {
            info.FileName = how;
            info.Arguments = scriptArgs;
        }
        info.WorkingDirectory = root;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        Process p = Process.Start(info);
        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(60000), "python timed out");
        return new Proc(p.ExitCode, stdout, stderr);
    }

    public sealed class Proc
    {
        public int Code;
        public string Out;
        public string Err;
        public Proc(int code, string stdout, string stderr)
        {
            Code = code;
            Out = stdout;
            Err = stderr;
        }
    }
}
