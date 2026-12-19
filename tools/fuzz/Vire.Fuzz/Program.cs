using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

static class FuzzMain
{
    static long Execs;
    static int Findings;
    static int Grown;
    static readonly object Gate = new object();

    static int Main(string[] args)
    {
        string target = Arg(args, "--target", "http");
        int seconds = IntArg(args, "--seconds", 30);
        int jobs = IntArg(args, "--jobs", Math.Max(1, Environment.ProcessorCount));
        int seed = IntArg(args, "--seed", 20261129);
        string root = FindRoot();
        string corpus = Arg(args, "--corpus", Path.Combine(root, "tools", "fuzz", "corpus"));
        string grownDir = Path.Combine(root, "tools", "fuzz", "corpus", "grown", target);
        Directory.CreateDirectory(grownDir);
        List<byte[]> seeds = new List<byte[]>(LoadSeeds(target, corpus));
        byte[][] dict = LoadDict(Path.Combine(root, "tools", "fuzz", "dict", target + ".dict"));
        IlCov.Reset();
        for (int i = 0; i < seeds.Count; i++)
        {
            try { Drive(target, seeds[i]); } catch (Exception ex) { if (!Expected(ex)) throw; }
        }
        int before = IlCov.Count();
        Console.WriteLine("ilcov target=" + target + " edges_before=" + before + " corpus_in=" + seeds.Count + " dict=" + dict.Length + " seconds=" + seconds + " jobs=" + jobs);
        DateTime until = DateTime.UtcNow.AddSeconds(seconds);
        Thread[] workers = new Thread[jobs];
        for (int j = 0; j < jobs; j++)
        {
            int job = j;
            workers[j] = new Thread(() => Worker(target, seeds, dict, grownDir, seed + job * 9973, until));
            workers[j].IsBackground = true;
            workers[j].Start();
        }
        for (int j = 0; j < jobs; j++) workers[j].Join();
        int after = IlCov.Count();
        int corpusOut = seeds.Count;
        Console.WriteLine("DONE target=" + target + " execs=" + Execs + " edges_before=" + before + " edges_after=" + after + " corpus_in=" + LoadSeeds(target, corpus).Length + " corpus_out=" + corpusOut + " grown=" + Grown + " findings=" + Findings + " jobs=" + jobs + " seconds=" + seconds);
        return Findings == 0 ? 0 : 1;
    }

    static void Worker(string target, List<byte[]> seeds, byte[][] dict, string grownDir, int seed, DateTime until)
    {
        uint st = (uint)seed;
        byte[] cur = seeds.Count == 0 ? new byte[] { 0 } : (byte[])seeds[0].Clone();
        while (DateTime.UtcNow < until)
        {
            st = st * 1664525u + 1013904223u;
            int n;
            lock (Gate) n = seeds.Count;
            if (n > 0 && (st % 8) == 0)
            {
                lock (Gate) cur = (byte[])seeds[(int)(st % (uint)n)].Clone();
            }
            cur = Mutate(ref st, cur, dict);
            int before = IlCov.Count();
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
            int after = IlCov.Count();
            if (after > before && cur.Length > 0 && cur.Length < 8192)
            {
                lock (Gate)
                {
                    if (seeds.Count < 400)
                    {
                        seeds.Add((byte[])cur.Clone());
                        Interlocked.Increment(ref Grown);
                        if (Grown < 80)
                            File.WriteAllBytes(Path.Combine(grownDir, after.ToString("D5") + "-" + Grown + ".bin"), cur);
                    }
                }
            }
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
            Unit unit = new Parser(tokens).Parse();
            if (unit != null) _ = unit.Funcs.Count;
        }
        catch (VireError) { }
    }

    static void DriveHttp(byte[] buf)
    {
        HttpWire.Result h = HttpWire.ParseHeaders(buf, buf.Length);
        _ = h.Status;
        HttpWire.Result r = HttpWire.ParseComplete(buf, buf.Length);
        if (r.Status == 0 && (r.Path == null || r.Path.Length == 0))
            throw new InvalidOperationException("empty path status 0");
    }

    static void DriveJson(byte[] buf)
    {
        string t = Encoding.UTF8.GetString(buf);
        try { Json.Read(t, 1); } catch (VireError) { }
    }

    static void DriveDns(byte[] buf)
    {
        int hops;
        VireDns.SkipName(buf, buf.Length, 0, out hops);
        List<string> into = new List<string>();
        VireDns.ParseResponse(buf, buf.Length, 1, VireDns.TypeA, into);
    }

    static void DriveTls(byte[] buf)
    {
        try { VireTls.EndPoint(VireSeal.FromBytes(buf.Length == 0 ? new byte[] { 0 } : buf), 1, 1); }
        catch (VireError) { }
        try { VireTls.Rfc5929EndPoint(buf); } catch (Exception) { }
    }

    static void DriveHandshake(byte[] buf)
    {
        int type, ver, rec;
        int hdr = TlsWire.ParseRecord(buf, buf.Length, out type, out ver, out rec);
        if (hdr >= 0 && type == 22)
        {
            int hsType, hsLen;
            TlsWire.ParseHandshake(buf, hdr, rec, out hsType, out hsLen);
        }
        try { VireTls.EndPoint(VireSeal.FromBytes(buf.Length == 0 ? new byte[] { 48 } : buf), 1, 1); }
        catch (VireError) { }
    }

    static Dictionary<string, Func> redisFuncs;
    static Dictionary<string, Func> pgFuncs;
    static string redisFolder;
    static string pgFolder;

    static void DriveRedis(byte[] buf)
    {
        Machine m = Redis();
        m.budget.ApplyStepLimit(50000);
        try { m.Call("redis_decode_full", new List<object> { VireSeal.FromBytes(buf) }, 1); }
        catch (VireError) { }
    }

    static void DrivePg(byte[] buf)
    {
        Machine m = Pg();
        m.budget.ApplyStepLimit(50000);
        try
        {
            object tab = m.Call("pg_tab", new List<object>(), 1);
            m.Call("pg_rows_parse", new List<object> { VireSeal.FromBytes(buf), tab }, 1);
        }
        catch (VireError) { }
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
        }
        catch (HaltSignal) { }
        catch (VireError) { }
    }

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

    static byte[] Mutate(ref uint st, byte[] src, byte[][] dict)
    {
        if (src.Length == 0) src = new byte[] { (byte)(st & 255) };
        byte[] d = (byte[])src.Clone();
        int flips = 1 + (int)(st % 8);
        for (int i = 0; i < flips; i++)
        {
            st = st * 1664525u + 1013904223u;
            if (dict.Length > 0 && (st % 5) == 0)
            {
                byte[] tok = dict[(int)(st % (uint)dict.Length)];
                int at = (int)(st % (uint)(d.Length + 1));
                byte[] n = new byte[Math.Min(4096, d.Length + tok.Length)];
                int left = Math.Min(at, d.Length);
                Buffer.BlockCopy(d, 0, n, 0, left);
                int tk = Math.Min(tok.Length, n.Length - left);
                Buffer.BlockCopy(tok, 0, n, left, tk);
                int rest = n.Length - left - tk;
                if (rest > 0 && left < d.Length)
                    Buffer.BlockCopy(d, left, n, left + tk, Math.Min(rest, d.Length - left));
                d = n;
                continue;
            }
            int atb = (int)(st % (uint)d.Length);
            int op = (int)(st % 4);
            if (op == 0) d[atb] ^= (byte)(1 + (st % 255));
            else if (op == 1) d[atb] = (byte)(st & 255);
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
                Buffer.BlockCopy(d, 0, n, 0, atb);
                Buffer.BlockCopy(d, atb + 1, n, atb, d.Length - atb - 1);
                d = n;
            }
        }
        return d;
    }

    static byte[] Unescape(string inner)
    {
        List<byte> b = new List<byte>();
        for (int i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '\\' && i + 1 < inner.Length)
            {
                char n = inner[i + 1];
                if (n == 'x' && i + 3 < inner.Length)
                {
                    b.Add(Convert.ToByte(inner.Substring(i + 2, 2), 16));
                    i += 3;
                    continue;
                }
                if (n == 'r') { b.Add(13); i++; continue; }
                if (n == 'n') { b.Add(10); i++; continue; }
                if (n == 't') { b.Add(9); i++; continue; }
                if (n == '"') { b.Add(34); i++; continue; }
            }
            if (inner[i] <= 255) b.Add((byte)inner[i]);
        }
        return b.ToArray();
    }

    static byte[][] LoadDict(string path)
    {
        List<byte[]> list = new List<byte[]>();
        if (!File.Exists(path)) return list.ToArray();
        foreach (string line in File.ReadAllLines(path))
        {
            int q = line.IndexOf('"');
            int r = line.LastIndexOf('"');
            if (q < 0 || r <= q) continue;
            string inner = line.Substring(q + 1, r - q - 1);
            list.Add(Unescape(inner));
        }
        return list.ToArray();
    }

    static byte[][] LoadSeeds(string target, string dir)
    {
        List<byte[]> list = new List<byte[]>();
        AddFiles(list, dir, target);
        string grown = Path.Combine(dir, "grown", target);
        AddFiles(list, grown, target);
        string valid = Path.Combine(dir, "valid");
        if (target == "lexer" && Directory.Exists(valid))
        {
            string[] files = Directory.GetFiles(valid, "*.vire");
            int cap = Math.Min(40, files.Length);
            for (int i = 0; i < cap; i++) list.Add(File.ReadAllBytes(files[i]));
        }
        AddFixtureSeeds(list, target);
        if (list.Count == 0) list.Add(new byte[] { 1, 2, 3 });
        return list.ToArray();
    }

    static void AddFixtureSeeds(List<byte[]> list, string target)
    {
        if (target == "dns")
        {
            list.Add(new byte[] { 0xC0, 0x00 });
            list.Add(new byte[] { 0x40, 0 });
            list.Add(new byte[] { 0x80, 0 });
            byte[] q = VireDns.BuildQuery("ok.example", 0x1111, VireDns.TypeA);
            if (q != null) list.Add(q);
            byte[] loop = new byte[] { 0xC0, 0x00 };
            list.Add(loop);
        }
        if (target == "http")
        {
            list.Add(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: x\r\n\r\n"));
            list.Add(Encoding.ASCII.GetBytes("GET ?q HTTP/1.1\r\nHost: x\r\n\r\n"));
            list.Add(Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n0\r\n\r\n"));
            list.Add(Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nContent-Length: 1000001\r\n\r\n"));
        }
        if (target == "tls" || target == "handshake")
        {
            list.Add(new byte[] { 0x30, 0x00 });
            list.Add(new byte[] { 21, 3, 3, 0, 2, 2, 40 });
            list.Add(new byte[] { 22, 3, 3, 0, 4, 1, 0, 0, 0 });
            list.Add(new byte[] { 22, 3, 3, 0x48, 0x01 });
            list.Add(new byte[] { 22, 3, 0, 0, 0 });
            list.Add(new byte[] { 22, 3, 3, 0, 3, 1, 0, 10 });
        }
        if (target == "redis")
        {
            list.Add(Encoding.ASCII.GetBytes("+OK\r\n"));
            list.Add(Encoding.ASCII.GetBytes("-ERR x\r\n"));
            list.Add(Encoding.ASCII.GetBytes(":1\r\n"));
            list.Add(Encoding.ASCII.GetBytes("$3\r\nfoo\r\n"));
            list.Add(Encoding.ASCII.GetBytes("*2\r\n$3\r\nfoo\r\n$3\r\nbar\r\n"));
            list.Add(Encoding.ASCII.GetBytes("$999999\r\n"));
        }
        if (target == "pg")
        {
            list.Add(new byte[] { 0, 1, 0, 0, 0, 1, (byte)'A' });
            list.Add(new byte[] { 0xff, 0xff });
            list.Add(new byte[] { 0, 1, 0xff, 0xff, 0xff, 0xff });
            list.Add(new byte[] { 0, 1, 0, 0, 0x10, 0x00, (byte)'x', (byte)'x' });
        }
    }

    static void AddFiles(List<byte[]> list, string dir, string target)
    {
        if (!Directory.Exists(dir)) return;
        foreach (string f in Directory.GetFiles(dir))
        {
            string name = Path.GetFileName(f).ToLowerInvariant();
            bool take = target == "http" && (name.StartsWith("http") || name.EndsWith(".bin"))
                || target == "json" && (name.EndsWith(".json") || name.EndsWith(".bin"))
                || target == "dns" && (name.Contains("dns") || name.EndsWith(".bin"))
                || target == "redis" && (name.Contains("redis") || name.EndsWith(".bin"))
                || target == "pg" && (name.Contains("pg") || name.EndsWith(".bin"))
                || target == "lexer" && (name.EndsWith(".vire") || name.EndsWith(".bin"))
                || target == "handshake" && (name.Contains("http") || name.Contains("tls") || name.EndsWith(".bin"))
                || target == "tls"
                || target == "caps";
            if (take) list.Add(File.ReadAllBytes(f));
        }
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
