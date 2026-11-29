using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

static class FuzzMain
{
    static readonly byte[] Map = new byte[65536];
    static int Prev;
    static long Execs;
    static int Findings;
    static readonly object Gate = new object();

    static int Main(string[] args)
    {
        string target = Arg(args, "--target", "http");
        int seconds = IntArg(args, "--seconds", 30);
        int jobs = IntArg(args, "--jobs", Math.Max(1, Environment.ProcessorCount));
        int seed = IntArg(args, "--seed", 20261129);
        string corpus = Arg(args, "--corpus", Path.Combine(FindRoot(), "tools", "fuzz", "corpus"));
        if (Environment.GetEnvironmentVariable("VIRE_FUZZ_SHARP") == "1")
            return RunSharp(target);
        Console.WriteLine("covfuzz target=" + target + " seconds=" + seconds + " jobs=" + jobs + " seed=" + seed);
        byte[][] seeds = LoadSeeds(target, corpus);
        DateTime until = DateTime.UtcNow.AddSeconds(seconds);
        Thread[] workers = new Thread[jobs];
        for (int j = 0; j < jobs; j++)
        {
            int job = j;
            workers[j] = new Thread(() => Worker(target, seeds, seed + job * 9973, until));
            workers[j].IsBackground = true;
            workers[j].Start();
        }
        for (int j = 0; j < jobs; j++) workers[j].Join();
        int edges = 0;
        for (int i = 0; i < Map.Length; i++) if (Map[i] != 0) edges++;
        Console.WriteLine("DONE target=" + target + " execs=" + Execs + " edges=" + edges + " findings=" + Findings + " jobs=" + jobs + " seconds=" + seconds);
        return Findings == 0 ? 0 : 1;
    }

    static int RunSharp(string target)
    {
        SharpFuzz.Fuzzer.Run(stream =>
        {
            MemoryStream ms = new MemoryStream();
            stream.CopyTo(ms);
            byte[] buf = ms.ToArray();
            Drive(target, buf);
        });
        return 0;
    }

    static void Worker(string target, byte[][] seeds, int seed, DateTime until)
    {
        uint st = (uint)seed;
        byte[] cur = seeds.Length == 0 ? new byte[] { 0 } : (byte[])seeds[0].Clone();
        while (DateTime.UtcNow < until)
        {
            st = st * 1664525u + 1013904223u;
            if (seeds.Length > 0 && (st % 8) == 0)
                cur = (byte[])seeds[(int)(st % (uint)seeds.Length)].Clone();
            cur = Mutate(ref st, cur);
            int before = CountEdges();
            try { Drive(target, cur); }
            catch (Exception ex)
            {
                if (!Expected(ex))
                {
                    Interlocked.Increment(ref Findings);
                    string dir = Path.Combine(FindRoot(), "tests", "fuzz", "findings");
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(Path.Combine(dir, target + "-" + Guid.NewGuid().ToString("n") + ".bin"), cur);
                    Console.WriteLine("FINDING " + target + " " + ex.GetType().Name + " " + ex.Message);
                }
            }
            Interlocked.Increment(ref Execs);
            _ = before;
        }
    }

    static void Drive(string target, byte[] buf)
    {
        if (buf == null) buf = Array.Empty<byte>();
        if (buf.Length > 8192)
        {
            byte[] cut = new byte[8192];
            Buffer.BlockCopy(buf, 0, cut, 0, 8192);
            buf = cut;
        }
        if (target == "lexer") DriveLexer(buf);
        else if (target == "http") DriveHttp(buf);
        else if (target == "json") DriveJson(buf);
        else if (target == "dns") DriveDns(buf);
        else if (target == "tls") DriveTls(buf);
        else if (target == "handshake") DriveHandshake(buf);
        else if (target == "redis") DriveRedis(buf);
        else if (target == "pg") DrivePg(buf);
        else if (target == "caps") DriveCaps(buf);
        else DriveHttp(buf);
    }

    static void DriveLexer(byte[] buf)
    {
        string src = Encoding.UTF8.GetString(buf);
        try
        {
            List<Token> tokens = Lexer.Tokenize(src);
            Cov(tokens.Count & 255);
            Unit unit = new Parser(tokens).Parse();
            Cov(unit == null ? 1 : 2);
            if (unit != null) Cov(unit.Funcs.Count & 31);
        }
        catch (VireError) { Cov(3); }
    }

    static void DriveHttp(byte[] buf)
    {
        HttpWire.Result r = HttpWire.ParseComplete(buf, buf.Length);
        Cov(r.Status);
        Cov((r.Path == null ? 4 : 5) ^ ((r.Path ?? "").Length & 127) << 3);
        Cov((r.Method == null ? 6 : 7) ^ ((r.Method ?? "").Length & 31) << 3);
        if (buf.Length > 0) Cov(buf[0]);
        if (r.Status == 0 && (r.Path == null || r.Path.Length == 0))
            throw new InvalidOperationException("empty path status 0");
    }

    static void DriveJson(byte[] buf)
    {
        string t = Encoding.UTF8.GetString(buf);
        try { Json.Read(t, 1); Cov(8); }
        catch (VireError) { Cov(9); }
    }

    static void DriveDns(byte[] buf)
    {
        int hops;
        int off = VireDns.SkipName(buf, buf.Length, 0, out hops);
        Cov((off < 0 ? 10 : 11) ^ (hops & 15));
        List<string> into = new List<string>();
        bool ok = VireDns.ParseResponse(buf, buf.Length, 1, VireDns.TypeA, into);
        Cov(ok ? 12 : 13);
    }

    static void DriveTls(byte[] buf)
    {
        try
        {
            VireTls.EndPoint(VireSeal.FromBytes(buf.Length == 0 ? new byte[] { 0 } : buf), 1, 1);
            Cov(14);
        }
        catch (VireError) { Cov(15); }
    }

    static void DriveHandshake(byte[] buf)
    {
        int type, ver, rec;
        int hdr = TlsWire.ParseRecord(buf, buf.Length, out type, out ver, out rec);
        Cov(hdr < 0 ? 16 : 17);
        Cov(type);
        if (hdr >= 0 && type == 22)
        {
            int hsType, hsLen;
            int hs = TlsWire.ParseHandshake(buf, hdr, rec, out hsType, out hsLen);
            Cov(hs < 0 ? 18 : 19);
            Cov(hsType);
        }
    }

    static void DriveRedis(byte[] buf)
    {
        Machine m = Redis();
        m.budget.ApplyStepLimit(50000);
        try
        {
            object got = m.Call("redis_decode_full", new List<object> { VireSeal.FromBytes(buf) }, 1);
            Cov(got == null ? 20 : 21);
        }
        catch (VireError) { Cov(22); }
    }

    static void DrivePg(byte[] buf)
    {
        Machine m = Pg();
        m.budget.ApplyStepLimit(50000);
        try
        {
            object tab = m.Call("pg_tab", new List<object>(), 1);
            object got = m.Call("pg_rows_parse", new List<object> { VireSeal.FromBytes(buf), tab }, 1);
            Cov(got == null ? 23 : 24);
        }
        catch (VireError) { Cov(25); }
    }

    static void DriveCaps(byte[] buf)
    {
        int kind = buf.Length == 0 ? 0 : buf[0] % 4;
        string src;
        if (kind == 0) src = "define main\n  while true\n  end\nend\n";
        else if (kind == 1) src = "define a\n  a\nend\ndefine main\n  a\nend\n";
        else if (kind == 2) src = "define main\n  say (read with \"../secret\")\nend\n";
        else src = "define main\n  let t be \"aa\"\n  let i be 0\n  while i < 30\n    let t be t + t\n    let i be i + 1\n  end\nend\n";
        string dir = Path.Combine(Path.GetTempPath(), "vire-fuzz-caps-" + Thread.CurrentThread.ManagedThreadId);
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        string file = Path.Combine(dir, "p.vire");
        File.WriteAllText(file, src);
        try
        {
            Budget b = new Budget();
            b.ApplyStepLimit(4000);
            Program.RunFile(file, dir, b);
            Cov(26);
        }
        catch (HaltSignal) { Cov(27); }
        catch (VireError) { Cov(28); }
    }

    static Dictionary<string, Func> redisFuncs;
    static Dictionary<string, Func> pgFuncs;
    static string redisFolder;
    static string pgFolder;

    static Machine Redis()
    {
        if (redisFuncs == null) LoadLib("src/rt-redis.vire", ref redisFolder, true);
        return new Machine(redisFuncs, redisFolder);
    }

    static Machine Pg()
    {
        if (pgFuncs == null) LoadLib("src/rt-pg.vire", ref pgFolder, false);
        return new Machine(pgFuncs, pgFolder);
    }

    static void LoadLib(string rel, ref string folder, bool isRedis)
    {
        string root = FindRoot();
        folder = Path.Combine(Path.GetTempPath(), "vire-fuzz-" + Path.GetFileName(rel));
        Directory.CreateDirectory(Path.Combine(folder, "data"));
        string path = Path.Combine(folder, "lib.vire");
        File.WriteAllText(path, File.ReadAllText(Path.Combine(root, rel)) + "\ndefine main\nend\n");
        Dictionary<string, Func> funcs = Program.Load(path, folder, new HashSet<string>());
        if (isRedis) redisFuncs = funcs;
        else pgFuncs = funcs;
    }

    static void Cov(int loc)
    {
        loc &= 65535;
        int slot = (loc ^ Prev) & 65535;
        Map[slot] = 1;
        Prev = loc >> 1;
    }

    static int CountEdges()
    {
        int n = 0;
        for (int i = 0; i < Map.Length; i++) if (Map[i] != 0) n++;
        return n;
    }

    static byte[] Mutate(ref uint st, byte[] src)
    {
        if (src.Length == 0) src = new byte[] { (byte)(st & 255) };
        byte[] d = (byte[])src.Clone();
        int flips = 1 + (int)(st % 8);
        for (int i = 0; i < flips; i++)
        {
            st = st * 1664525u + 1013904223u;
            int at = (int)(st % (uint)d.Length);
            int op = (int)(st % 4);
            if (op == 0) d[at] ^= (byte)(1 + (st % 255));
            else if (op == 1) d[at] = (byte)(st & 255);
            else if (op == 2 && d.Length < 4096)
            {
                byte[] n = new byte[d.Length + 1];
                Buffer.BlockCopy(d, 0, n, 0, d.Length);
                n[d.Length] = (byte)(st & 255);
                d = n;
            }
            else if (d.Length > 1)
            {
                byte[] n = new byte[d.Length - 1];
                Buffer.BlockCopy(d, 0, n, 0, at);
                Buffer.BlockCopy(d, at + 1, n, at, d.Length - at - 1);
                d = n;
            }
        }
        return d;
    }

    static byte[][] LoadSeeds(string target, string dir)
    {
        List<byte[]> list = new List<byte[]>();
        if (Directory.Exists(dir))
        {
            foreach (string f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f).ToLowerInvariant();
                bool take = target == "http" && name.StartsWith("http")
                    || target == "json" && name.EndsWith(".json")
                    || target == "dns" && name.Contains("dns")
                    || target == "redis" && name.Contains("redis")
                    || target == "pg" && name.Contains("pg")
                    || target == "lexer" && name.EndsWith(".vire")
                    || target == "handshake" && name.Contains("http")
                    || target == "tls"
                    || target == "caps";
                if (take) list.Add(File.ReadAllBytes(f));
            }
        }
        if (list.Count == 0) list.Add(new byte[] { 1, 2, 3 });
        return list.ToArray();
    }

    static bool Expected(Exception ex)
    {
        return ex is VireError || ex is HaltSignal || ex is ReturnSignal || ex is StopSignal || ex is SkipSignal;
    }

    static string Arg(string[] args, string key, string def)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == key) return args[i + 1];
        return def;
    }

    static int IntArg(string[] args, string key, int def)
    {
        string raw = Arg(args, key, null);
        int v;
        if (raw != null && int.TryParse(raw, out v) && v > 0) return v;
        return def;
    }

    static string FindRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            if (File.Exists(Path.Combine(dir, "vire.csproj"))) return dir;
            DirectoryInfo p = Directory.GetParent(dir);
            if (p == null) break;
            dir = p.FullName;
        }
        return Directory.GetCurrentDirectory();
    }
}
