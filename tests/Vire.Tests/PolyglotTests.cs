using System;
using System.Diagnostics;
using System.IO;
using Xunit;

public class PolyglotTests
{
    [Fact]
    public void RegistryMatchesTypeScriptAndJavaScriptOnly()
    {
        Assert.NotNull(VireFrontends.Find("mod.ts"));
        Assert.NotNull(VireFrontends.Find("mod.JS"));
        Assert.Null(VireFrontends.Find("mod.py"));
        Assert.Null(VireFrontends.Find("mod.tsx"));
        Assert.Null(VireFrontends.Find("mod.d.ts"));
        Assert.Equal("typescript", VireFrontends.Find("mod.ts").Name);
    }

    [Fact]
    public void LoweredModuleParsesAsVire()
    {
        string vire = new TsJsFrontend().Lower(SampleTs(), "math.ts");
        Unit unit = new Parser(Lexer.Tokenize(vire)).Parse();
        Assert.True(unit.Funcs.ContainsKey("add"));
        Assert.True(unit.Funcs.ContainsKey("greet"));
        Assert.True(unit.Funcs.ContainsKey("scaled"));
        Assert.False(unit.Funcs.ContainsKey("hidden"));
        Assert.Contains("define add with a, b", vire);
        Assert.Contains("math__hidden", vire);
    }

    [Fact]
    public void MixedPackageMatchesInterpreterAndBytecode()
    {
        DualMode.DualRun both = DualMode.RunSource(ProgramText(), Extras());
        Assert.True(both.Matched, Dump(both));
        Assert.Equal(0, both.InterpCode);
        string text = DualMode.Norm(both.InterpOut);
        Assert.Contains("n=42\n", text);
        Assert.Contains("hi ada\n", text);
        Assert.Contains("1815\n", text);
        Assert.Contains("7\n", text);
        Assert.Contains("20\n", text);
        Assert.Contains("8\n", text);
    }

    [Fact]
    public void NativeImageMatchesInterpreter()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "polyglot", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(work, "data"));
        try
        {
            File.WriteAllText(Path.Combine(work, "prog.vire"), ProgramText());
            string[] extra = Extras();
            for (int i = 0; i < extra.Length; i += 2)
                File.WriteAllText(Path.Combine(work, extra[i]), extra[i + 1]);
            File.WriteAllText(Path.Combine(work, "data", "note.txt"), "sandbox-ok");
            string rel = Path.GetRelativePath(root, Path.Combine(work, "prog.vire")).Replace('\\', '/');
            DualMode.Proc host = DualMode.RunVire(root, new string[] { rel }, root);
            Assert.Equal(0, host.Code);
            string want = DualMode.Norm(host.Out);

            string elfRel = Path.ChangeExtension(rel, ".elf");
            DualMode.Proc elfCompile = DualMode.RunVire(root, new string[] { "compile-native.vire", rel, elfRel, "elf" }, root);
            Assert.True(elfCompile.Code == 0, elfCompile.Out + elfCompile.Err);
            byte[] elf = File.ReadAllBytes(Path.Combine(root, elfRel.Replace('/', Path.DirectorySeparatorChar)));
            Assert.Equal(0x7f, elf[0]);
            Assert.Equal((byte)'E', elf[1]);
            Assert.Equal((byte)'L', elf[2]);
            Assert.Equal((byte)'F', elf[3]);

            string hexRel = Path.ChangeExtension(rel, ".elf.hex");
            DualMode.Proc hexCompile = DualMode.RunVire(root, new string[] { "compile-native.vire", rel, hexRel, "elf" }, root);
            Assert.True(hexCompile.Code == 0, hexCompile.Out + hexCompile.Err);
            string hexText = File.ReadAllText(Path.Combine(root, hexRel.Replace('/', Path.DirectorySeparatorChar))).Trim();
            Assert.StartsWith("7f454c46", hexText);

            string peRel = Path.ChangeExtension(rel, ".pe");
            DualMode.Proc peCompile = DualMode.RunVire(root, new string[] { "compile-native.vire", rel, peRel, "pe" }, root);
            Assert.True(peCompile.Code == 0, peCompile.Out + peCompile.Err);
            byte[] pe = File.ReadAllBytes(Path.Combine(root, peRel.Replace('/', Path.DirectorySeparatorChar)));
            Assert.Equal((byte)'M', pe[0]);
            Assert.Equal((byte)'Z', pe[1]);

            if (OperatingSystem.IsLinux())
            {
                string path = Path.Combine(root, elfRel.Replace('/', Path.DirectorySeparatorChar));
                TryExec(path);
                DualMode.Proc native = Run(path, work);
                Assert.Equal(0, native.Code);
                Assert.Equal(want, DualMode.Norm(native.Out));
            }
            if (OperatingSystem.IsWindows())
            {
                string path = Path.Combine(work, "prog.exe");
                File.WriteAllBytes(path, pe);
                DualMode.Proc native = Run(path, work);
                Assert.Equal(0, native.Code);
                Assert.Equal(want, DualMode.Norm(native.Out));
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void ForeignReadStaysInTheSandbox()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "polyglot-read", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(work, "data"));
        File.WriteAllText(Path.Combine(work, "data", "note.txt"), "sandbox-ok");
        File.WriteAllText(Path.Combine(work, "io.ts"),
            "export function peek(): string {\n  return read(\"data/note.txt\");\n}\n");
        File.WriteAllText(Path.Combine(work, "prog.vire"),
            "use \"io.ts\"\ndefine main\n  say peek\nend\n");
        try
        {
            DualMode.Proc host = DualMode.RunVire(root, new string[] { Path.GetFileName(work) == "" ? "prog.vire" : Rel(root, work, "prog.vire") }, root);
            Assert.Equal(0, host.Code);
            Assert.Contains("sandbox-ok", host.Out);
            File.WriteAllText(Path.Combine(work, "bad.ts"),
                "export function peek(): string {\n  return read(\"../note.txt\");\n}\n");
            File.WriteAllText(Path.Combine(work, "prog.vire"),
                "use \"bad.ts\"\ndefine main\n  say peek\nend\n");
            DualMode.Proc blocked = DualMode.RunVire(root, new string[] { Rel(root, work, "prog.vire") }, root);
            Assert.NotEqual(0, blocked.Code);
            Assert.DoesNotContain("sandbox-ok", blocked.Out);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void SyntaxAndTypeErrorsNameTheForeignFile()
    {
        AssertFail("export function add( {\n", "math.ts", "expected a parameter");
        AssertFail("export function add(a: number): number {\n  return \"no\";\n}\n", "math.ts", "return is string");
        AssertFail("export function add(a: number): number {\n  return a + ;\n}\n", "math.ts", "expected a value");
        AssertFail("export class Box {}\n", "box.ts", "class");
        AssertFail("export function f(n: number): number { return n ?? 0; }\n", "box.ts", "nullish");
        AssertFail("export function f(): number { return eval(\"1\"); }\n", "box.ts", "eval");
        AssertFail("import { a } from \"../secret.ts\";\nexport function f(): number { return 1; }\n", "box.ts", "cannot use ..");
        AssertFail("import { a } from \"data/evil.ts\";\nexport const n = 1;\n", "box.ts", "data and site");
        AssertFail("import { a } from \"././secret.ts\";\nexport const n = 1;\n", "box.ts", "cannot use .");
        string deep = "export const n = " + new string('(', 300) + "1" + new string(')', 300) + ";\n";
        AssertFail(deep, "deep.ts", "nested too deeply");
        AssertFail("export const n = 0x10;\n", "num.ts", "hexadecimal");
        AssertFail("export const n = 9007199254740993;\n", "num.ts", "too large");
        AssertFail("/* never closed\n", "c.ts", "block comment");
    }

    [Fact]
    public void QuoteInjectionStaysInsideTheString()
    {
        string vire = new TsJsFrontend().Lower(
            "export function f(): string { return \"end\\ndefine main\\nsay 1\"; }\n",
            "q.ts");
        Unit unit = new Parser(Lexer.Tokenize(vire)).Parse();
        Assert.True(unit.Funcs.ContainsKey("f"));
        Assert.False(unit.Funcs.ContainsKey("main"));
        Assert.Contains("\\n", vire);
    }

    [Fact]
    public void PipelinesRejectTheSameTypeError()
    {
        DualMode.DualRun both = DualMode.RunSource(
            "use \"bad.ts\"\ndefine main\n  say \"no\"\nend\n",
            new string[] { "bad.ts", "export function add(a: number): number {\n  return \"no\";\n}\n" });
        Assert.NotEqual(0, both.InterpCode);
        Assert.NotEqual(0, both.CompCode);
        Assert.Contains("bad.ts:2:", both.InterpErr);
        Assert.Contains("return is string", both.InterpErr);
        string compiled = both.CompOut + both.CompErr;
        Assert.Contains("bad.ts:2:", compiled);
        Assert.Contains("return is string", compiled);
    }

    [Fact]
    public void UseOfPythonStaysClosed()
    {
        DualMode.DualRun both = DualMode.RunSource(
            "use \"mod.py\"\ndefine main\n  say \"no\"\nend\n",
            new string[] { "mod.py", "print(1)\n" });
        Assert.NotEqual(0, both.InterpCode);
        Assert.NotEqual(0, both.CompCode);
        Assert.Contains(".vire", both.InterpErr);
        Assert.DoesNotContain("print", both.InterpOut);
    }

    static void AssertFail(string source, string file, string piece)
    {
        VireError err = Assert.Throws<VireError>(() => new TsJsFrontend().Lower(source, file));
        Assert.Contains(file + ":", err.Message);
        Assert.True(err.Line >= 1, err.Message);
        Assert.True(err.Column >= 1, err.Message);
        if (piece != null) Assert.Contains(piece, err.Message);
    }

    static string ProgramText()
    {
        return "use \"math.ts\"\nuse \"format.js\"\n\ndefine twice with n\n  return n * 2\nend\n\ndefine main\n  say label with (add with 20, 22)\n  say greet with \"ada\"\n  say year with {\"name\": \"ada\", \"year\": 1815}\n  say scaled with 3\n  say wrap with 10\n  say at1 with [7, 8, 9]\n  say scale with 4\nend\n";
    }

    static string SampleTs()
    {
        return "function hidden(n: number): number {\n  return n + 1;\n}\n\nexport function add(a: number, b: number): number {\n  return a + b;\n}\n\nexport function greet(name: string): string {\n  return `hi ${name}`;\n}\n\nexport function year(person: { name: string, year: number }): number {\n  if (person.year < 0) {\n    return 0;\n  } else {\n    return person.year;\n  }\n}\n\nexport function scaled(n: number): number {\n  return twice(n) + hidden(0);\n}\n\nexport function wrap(n: number): number {\n  return add(n + 1, n - 1);\n}\n\nexport function at1(items: number[]): number {\n  return items[0 + 1];\n}\n\nexport function scale(n: number): number {\n  let x = n;\n  x *= 2 + 3;\n  return x;\n}\n";
    }

    static string[] Extras()
    {
        return new string[]
        {
            "math.ts",
            SampleTs(),
            "format.js",
            "export function label(n) {\n  let parts = [\"n\", \"=\"];\n  let i = 0;\n  let out = \"\";\n  while (i < length(parts)) {\n    out = out + parts[i];\n    i = i + 1;\n  }\n  return out + text(n);\n}\n"
        };
    }

    static string Rel(string root, string work, string name)
    {
        return Path.GetRelativePath(root, Path.Combine(work, name)).Replace('\\', '/');
    }

    static void TryExec(string path)
    {
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        catch (PlatformNotSupportedException) { }
    }

    static DualMode.Proc Run(string path, string cwd)
    {
        ProcessStartInfo info = new ProcessStartInfo();
        info.FileName = path;
        info.WorkingDirectory = cwd;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        Process process = Process.Start(info);
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(30000), "native polyglot timed out");
        return new DualMode.Proc(process.ExitCode, stdout, stderr);
    }

    static string Dump(DualMode.DualRun both)
    {
        return "interp " + both.InterpCode + " " + both.InterpOut + " " + both.InterpErr
            + " comp " + both.CompCode + " " + both.CompOut + " " + both.CompErr;
    }
}
