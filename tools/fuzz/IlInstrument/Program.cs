using System;
using System.Collections.Generic;
using System.IO;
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
            Console.WriteLine("usage: IlInstrument in.dll out.dll");
            return 2;
        }
        string src = args[0];
        string dest = args[1];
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
            if (m.Body.HasExceptionHandlers) n += InstrumentEntry(m, hit);
            else n += InstrumentBody(m, hit);
            m.Body.MaxStackSize += 2;
            m.Body.OptimizeMacros();
        }
        return n;
    }

    static int InstrumentEntry(MethodDefinition m, MethodReference hit)
    {
        if (m.Body.Instructions.Count == 0) return 0;
        ILProcessor il = m.Body.GetILProcessor();
        Instruction at = m.Body.Instructions[0];
        int loc = (m.MetadataToken.ToInt32() * 131) & 65535;
        il.InsertBefore(at, il.Create(OpCodes.Ldc_I4, loc));
        il.InsertBefore(at, il.Create(OpCodes.Call, hit));
        return 1;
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
            added++;
        }
        return added;
    }
}
