using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

static class Program
{
    static readonly HashSet<string> Types = new HashSet<string>(StringComparer.Ordinal)
    {
        "Lexer", "Parser", "Json", "HttpWire", "VireDns", "VireTls", "TlsWire", "IlCov"
    };

    static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: IlInstrument in.dll out.dll [--smoke]");
            return 2;
        }
        string src = args[0];
        string dest = args[1];
        bool smoke = false;
        for (int i = 2; i < args.Length; i++)
            if (args[i] == "--smoke") smoke = true;
        ModuleDefinition mod = ModuleDefinition.ReadModule(src, new ReaderParameters { ReadWrite = false });
        MethodReference hit = null;
        foreach (TypeDefinition t in mod.Types)
        {
            if (t.Name != "IlCov") continue;
            foreach (MethodDefinition m in t.Methods)
            {
                if (m.Name == "Hit" && m.Parameters.Count == 1)
                    hit = m;
            }
        }
        if (hit == null) throw new InvalidOperationException("IlCov.Hit missing");
        int blocks = 0;
        foreach (TypeDefinition t in mod.Types)
            blocks += InstrumentType(t, hit);
        string dir = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        mod.Write(dest);
        Console.WriteLine("instrumented blocks=" + blocks + " -> " + dest);
        if (smoke)
            Smoke(src, dest);
        return 0;
    }

    static int InstrumentType(TypeDefinition t, MethodReference hit)
    {
        int n = 0;
        if (Should(t)) n += InstrumentMethods(t, hit);
        foreach (TypeDefinition nested in t.NestedTypes)
            n += InstrumentType(nested, hit);
        return n;
    }

    static bool Should(TypeDefinition t)
    {
        if (t.Name == "IlCov") return false;
        return Types.Contains(t.Name);
    }

    static int InstrumentMethods(TypeDefinition t, MethodReference hit)
    {
        int n = 0;
        foreach (MethodDefinition m in t.Methods)
        {
            if (!m.HasBody || m.Name == "Hit") continue;
            m.Body.SimplifyMacros();
            n += InstrumentBody(m, hit);
            m.Body.MaxStackSize += 2;
            m.Body.OptimizeMacros();
        }
        return n;
    }

    static int InstrumentBody(MethodDefinition m, MethodReference hit)
    {
        ILProcessor il = m.Body.GetILProcessor();
        HashSet<Instruction> targets = new HashSet<Instruction>();
        if (m.Body.Instructions.Count > 0) targets.Add(m.Body.Instructions[0]);
        foreach (Instruction ins in m.Body.Instructions)
        {
            if (ins.Operand is Instruction dest) targets.Add(dest);
            Instruction[] many = ins.Operand as Instruction[];
            if (many != null)
            {
                for (int i = 0; i < many.Length; i++) targets.Add(many[i]);
            }
        }
        int idBase = (m.MetadataToken.ToInt32() * 131) & 65535;
        int added = 0;
        List<Instruction> list = new List<Instruction>(m.Body.Instructions);
        for (int i = 0; i < list.Count; i++)
        {
            Instruction at = list[i];
            if (!targets.Contains(at)) continue;
            if (at.OpCode.OpCodeType == OpCodeType.Prefix) continue;
            int loc = (idBase + at.Offset * 17 + added * 3) & 65535;
            Instruction ldc = il.Create(OpCodes.Ldc_I4, loc);
            Instruction call = il.Create(OpCodes.Call, hit);
            il.InsertBefore(at, ldc);
            il.InsertBefore(at, call);
            RetargetHandlers(m.Body, at, ldc);
            added++;
        }
        return added;
    }

    static void RetargetHandlers(Mono.Cecil.Cil.MethodBody body, Instruction oldStart, Instruction probe)
    {
        if (!body.HasExceptionHandlers) return;
        foreach (ExceptionHandler eh in body.ExceptionHandlers)
        {
            if (eh.TryStart == oldStart) eh.TryStart = probe;
            if (eh.TryEnd == oldStart) eh.TryEnd = probe;
            if (eh.HandlerStart == oldStart) eh.HandlerStart = probe;
            if (eh.HandlerEnd == oldStart) eh.HandlerEnd = probe;
            if (eh.FilterStart == oldStart) eh.FilterStart = probe;
        }
    }

    static void Smoke(string orig, string dll)
    {
        AssemblyLoadContext alc = new AssemblyLoadContext("ilcov-smoke", true);
        string origDir = Path.GetDirectoryName(Path.GetFullPath(orig));
        alc.Resolving += (ctx, name) =>
        {
            string cand = Path.Combine(origDir, name.Name + ".dll");
            if (File.Exists(cand)) return ctx.LoadFromAssemblyPath(cand);
            return null;
        };
        Assembly asm = alc.LoadFromAssemblyPath(Path.GetFullPath(dll));
        string[] names = { "HttpWire", "Lexer", "Parser", "VireDns", "TlsWire", "Json", "VireTls" };
        for (int i = 0; i < names.Length; i++)
        {
            Type t = asm.GetType(names[i]);
            if (t == null) continue;
            MethodInfo[] methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
            for (int j = 0; j < methods.Length; j++)
            {
                MethodInfo mi = methods[j];
                if (mi.DeclaringType != t) continue;
                if (mi.IsGenericMethod) continue;
                if ((mi.Attributes & System.Reflection.MethodAttributes.PinvokeImpl) != 0) continue;
                ParameterInfo[] ps = mi.GetParameters();
                object[] argv = new object[ps.Length];
                for (int k = 0; k < ps.Length; k++)
                {
                    Type pt = ps[k].ParameterType;
                    if (pt.IsByRef)
                    {
                        Type e = pt.GetElementType();
                        argv[k] = e.IsValueType ? Activator.CreateInstance(e) : null;
                    }
                    else if (pt == typeof(byte[])) argv[k] = new byte[] { 0x30, 0x00 };
                    else if (pt == typeof(string)) argv[k] = "{}";
                    else if (pt == typeof(int)) argv[k] = 1;
                    else if (pt == typeof(bool)) argv[k] = false;
                    else if (pt.IsValueType) argv[k] = Activator.CreateInstance(pt);
                    else argv[k] = null;
                }
                try
                {
                    object target = mi.IsStatic ? null : Activator.CreateInstance(t, true);
                    mi.Invoke(target, argv);
                }
                catch (TargetInvocationException ex)
                {
                    if (ex.InnerException is System.InvalidProgramException)
                        throw new InvalidProgramException("InvalidProgramException in " + t.Name + "." + mi.Name, ex.InnerException);
                }
                catch (Exception) { }
            }
        }
        alc.Unload();
        Console.WriteLine("ilcov-smoke ok");
    }
}
