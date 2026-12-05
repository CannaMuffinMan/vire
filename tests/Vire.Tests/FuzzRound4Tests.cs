using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Xunit;

/// <summary>
/// Round-4 attack-surface fuzz. Oracles: no host crash, no hang past HangMs,
/// caps fail closed, HTTP/DNS/JSON/token parsers refuse hostile input,
/// guest Redis/PG wire decoders return need/bad/none instead of throwing.
/// </summary>
public class FuzzRound4Tests
{
    static readonly FuzzLog Log = new FuzzLog();
    static Dictionary<string, Func> redisFuncs;
    static Dictionary<string, Func> pgFuncs;
    static string redisFolder;
    static string pgFolder;

    [Fact]
    public void CapsStayPinned()
    {
        string root = FuzzCore.RepoRoot();
        Assert.Equal(5000000, Program.ProgramStepCap);
        Assert.Equal(64, new Budget().MaxCalls);
        string rt = File.ReadAllText(Path.Combine(root, "src", "rt.vire"));
        string host = File.ReadAllText(Path.Combine(root, "Vire.cs"));
        Assert.Contains("33554432", rt);
        Assert.DoesNotContain("33554433", rt);
        Assert.Contains("int itemCap = 100000;", host);
        Assert.Contains("itemCap = 1000000;", host);
        Assert.DoesNotContain("itemCap = 1000001", host);
        Assert.DoesNotContain("5000001", host);
    }

    [Fact]
    public void QueryOnlyRequestLineDoesNotParseAsOkEmptyPath()
    {
        byte[] raw = Encoding.ASCII.GetBytes("GET ?q HTTP/1.1\r\nHost: x\r\n\r\n");
        HttpWire.Result parsed = HttpWire.ParseComplete(raw, raw.Length);
        Assert.True(parsed.Status >= 400, "status " + parsed.Status);
        Assert.True(string.IsNullOrEmpty(parsed.Path) || parsed.Status >= 400);
        Assert.NotEqual(0, parsed.Status);
    }

    [Fact]
    public void EmptyRecvAndPinnedHttpCasesFailClosed()
    {
        HttpWire.Result empty = HttpWire.ParseComplete(Array.Empty<byte>(), 0);
        Assert.True(empty.Status >= 400);
        HttpWire.Result zeroGot = HttpWire.ParseComplete(new byte[16], 0);
        Assert.True(zeroGot.Status >= 400);
        byte[] chunked = Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n");
        Assert.Equal(501, HttpWire.ParseComplete(chunked, chunked.Length).Status);
        byte[] fat = Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nContent-Length: 1000001\r\n\r\n");
        Assert.Equal(413, HttpWire.ParseComplete(fat, fat.Length).Status);
        byte[] hugeLine = Encoding.ASCII.GetBytes("GET /" + new string('a', 9000) + " HTTP/1.1\r\nHost: x\r\n\r\n");
        Assert.Equal(431, HttpWire.ParseComplete(hugeLine, hugeLine.Length).Status);
    }

    [Fact]
    public void DnsPointerLoopAndTruncationFailClosed()
    {
        byte[] loop = new byte[] { 0xC0, 0x00 };
        int hops;
        Assert.Equal(-1, VireDns.SkipName(loop, loop.Length, 0, out hops));
        List<string> into = new List<string>();
        Assert.False(VireDns.ParseResponse(new byte[11], 11, 1, VireDns.TypeA, into));
        byte[] truncated = VireDns.BuildQuery("a.test", 9, VireDns.TypeA);
        Assert.False(VireDns.ParseResponse(truncated, 12, 9, VireDns.TypeA, into));
    }

    [Fact]
    public void TokenCompareRejectsPrefixAndMismatch()
    {
        string want = "sixteen-byte-tok";
        Assert.Equal(16, want.Length);
        Assert.False(Program.HeaderBearerMatches("POST /block HTTP/1.1\r\nAuthorization: Bearer sixteen-byte-to\r\n\r\n", want));
        Assert.False(Program.HeaderBearerMatches("POST /block HTTP/1.1\r\nAuthorization: Bearer " + want + "x\r\n\r\n", want));
        Assert.False(Program.HeaderBearerMatches("POST /block HTTP/1.1\r\nAuthorization: Bearer " + want + "\r\nAuthorization: Bearer " + want + "\r\n\r\n", want));
        Assert.True(Program.HeaderBearerMatches("POST /block HTTP/1.1\r\nAuthorization: Bearer " + want + "\r\n\r\n", want));
    }

    [Fact]
    public void CapsEscapeProgramsFailClosed()
    {
        string[] programs =
        {
            "define main\n  while true\n  end\nend\n",
            "define a\n  a\nend\ndefine main\n  a\nend\n",
            "define main\n  say (read with \"../secret\")\nend\n",
            "define main\n  let t be \"xx\"\n  let i be 0\n  while i < 24\n    let t be t + t\n    let i be i + 1\n  end\nend\n"
        };
        for (int i = 0; i < programs.Length; i++)
        {
            string captured;
            int code = RunGuest(programs[i], 8000, out captured);
            Assert.True(code == 0 || code == 1 || code == 2, "exit " + code + " kind " + i);
            Assert.DoesNotContain("escaped-list-cap", captured);
            Assert.DoesNotContain("internal error", captured, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void CapsEnforcementFailClosed()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vire-fuzz-caps-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "prog.vire"), "define main\nend\n");
            Machine machine = new Machine(Program.Load(Path.Combine(dir, "prog.vire"), dir, new HashSet<string>()), dir);
            List<object> list = new List<object>();
            for (int i = 0; i < 100000; i++) machine.Call("push", new List<object> { list, 1 }, 1, 1);
            VireError tooBig = Assert.Throws<VireError>(() => machine.Call("push", new List<object> { list, 1 }, 1, 1));
            Assert.Contains("too large", tooBig.Message);

            File.WriteAllText(Path.Combine(dir, "loop.vire"), "define main\n  while true\n  end\nend\n");
            string prev = Environment.GetEnvironmentVariable("VIRE_BUDGET");
            try
            {
                Environment.SetEnvironmentVariable("VIRE_BUDGET", "2000");
                string cwd = Directory.GetCurrentDirectory();
                Directory.SetCurrentDirectory(dir);
                try
                {
                    int code = Program.Execute(new string[] { "loop.vire" });
                    Assert.NotEqual(0, code);
                }
                finally { Directory.SetCurrentDirectory(cwd); }
            }
            finally { Environment.SetEnvironmentVariable("VIRE_BUDGET", prev); }

            Environment.SetEnvironmentVariable("VIRE_BUDGET", "5000001");
            try
            {
                VireError cap = Assert.Throws<VireError>(() => Program.BudgetOf("define main\nend\n"));
                Assert.Contains("5000000", cap.Message);
            }
            finally { Environment.SetEnvironmentVariable("VIRE_BUDGET", prev); }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Round4TargetsRunDeterministically()
    {
        string only = Environment.GetEnvironmentVariable("VIRE_FUZZ_ONLY") ?? "";
        if (only.Length == 0 || only == "http") RunTimed("http", FuzzCore.SeedFor("http"), DriveHttp);
        if (only.Length == 0 || only == "json") RunTimed("json", FuzzCore.SeedFor("json"), DriveJson);
        if (only.Length == 0 || only == "dns") RunTimed("dns", FuzzCore.SeedFor("dns"), DriveDns);
        if (only.Length == 0 || only == "token") RunTimed("token", FuzzCore.SeedFor("token"), DriveToken);
        if (only.Length == 0 || only == "frontend") RunTimed("frontend", FuzzCore.SeedFor("frontend"), DriveFrontend);
        if (only.Length == 0 || only == "caps") RunTimed("caps", FuzzCore.SeedFor("caps"), DriveCaps);
        if (only.Length == 0 || only == "redis") RunTimed("redis", FuzzCore.SeedFor("redis"), DriveRedis);
        if (only.Length == 0 || only == "pg") RunTimed("pg", FuzzCore.SeedFor("pg"), DrivePg);
        if (only.Length == 0 || only == "tls") RunTimed("tls", FuzzCore.SeedFor("tls"), DriveTls);
        if (only.Length == 0 || only == "handshake") RunTimed("handshake", FuzzCore.SeedFor("tls"), DriveHandshake);
        WriteRound4Report();
        foreach (FuzzFinding finding in Log.Findings)
            Console.WriteLine("FINDING " + finding.Classification + " " + finding.Path + " " + finding.RootCause);
        Assert.Empty(Log.Findings);
    }

    static void RunTimed(string target, int seed, Action<FuzzRng, FuzzStats> body)
    {
        int pid = Environment.ProcessId;
        FuzzRng rng = new FuzzRng(seed);
        FuzzStats stats = new FuzzStats();
        stats.Target = target;
        stats.Seed = seed;
        Environment.SetEnvironmentVariable("VIRE_FUZZ_LAST_SEED", seed.ToString());
        int seconds = FuzzCore.Seconds();
        int cap = seconds > 0 ? FuzzCore.MaxIters : FuzzCore.Iters();
        Stopwatch clock = Stopwatch.StartNew();
        int n = 0;
        while (n < cap)
        {
            if (seconds > 0 && clock.Elapsed.TotalSeconds >= seconds) break;
            body(rng, stats);
            n++;
            stats.Executions = n;
            Assert.Equal(pid, Environment.ProcessId);
        }
        stats.Seconds = clock.Elapsed.TotalSeconds;
        Log.Stats.Add(stats);
        Console.WriteLine(stats.ToString());
    }

    static void DriveFrontend(FuzzRng rng, FuzzStats stats)
    {
        string[] seeds = FuzzCore.LoadGrammarSeeds();
        string source = FuzzCore.GrammarMutate(rng, seeds);
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            List<Token> tokens = Lexer.Tokenize(source);
            Unit unit = new Parser(tokens).Parse();
            _ = unit;
        }
        catch (Exception ex)
        {
            Note(stats, "frontend", source, ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "frontend", source, one.ElapsedMilliseconds);
    }

    static void DriveHttp(FuzzRng rng, FuzzStats stats)
    {
        byte[] raw = NextHttp(rng);
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            HttpWire.Result parsed = HttpWire.ParseComplete(raw, raw.Length);
            Assert.True(parsed.Status == 0 || parsed.Status >= 400, "status " + parsed.Status);
            if (parsed.Status == 0)
            {
                Assert.True(parsed.ContentLength >= 0);
                Assert.True(parsed.ContentLength <= HttpWire.MaxRequestBody);
            }
        }
        catch (Exception ex)
        {
            Note(stats, "http", Encoding.ASCII.GetString(raw).Replace('\0', '?'), ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "http", "http-bytes", one.ElapsedMilliseconds);
    }

    static void DriveJson(FuzzRng rng, FuzzStats stats)
    {
        string text = NextJson(rng);
        Stopwatch one = Stopwatch.StartNew();
        try { Json.Read(text, 1); }
        catch (Exception ex) { Note(stats, "json", text, ex, one.ElapsedMilliseconds); }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "json", text, one.ElapsedMilliseconds);
    }

    static void DriveDns(FuzzRng rng, FuzzStats stats)
    {
        byte[] pkt = NextDns(rng);
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            int hops;
            int off = VireDns.SkipName(pkt, pkt.Length, 0, out hops);
            Assert.True(off == -1 || (off >= 0 && off <= pkt.Length));
            List<string> into = new List<string>();
            VireDns.ParseResponse(pkt, pkt.Length, rng.Next(65536), VireDns.TypeA, into);
            Assert.True(into.Count <= VireDns.MaxAnswers);
        }
        catch (Exception ex)
        {
            Note(stats, "dns", Convert.ToHexString(pkt), ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "dns", "dns-bytes", one.ElapsedMilliseconds);
    }

    static void DriveToken(FuzzRng rng, FuzzStats stats)
    {
        string want = "fuzz-token-16xxxx";
        string provided = MutateSecret(rng, want);
        string head = "POST /block HTTP/1.1\r\nAuthorization: Bearer " + provided + "\r\n\r\n";
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            bool match = Program.HeaderBearerMatches(head, want);
            if (provided != want) Assert.False(match);
            else Assert.True(match);
            bool tok = Program.HeaderTokenMatches("GET /x HTTP/1.1\r\nX-FCG-Token: " + provided + "\r\n\r\n", want);
            if (provided != want) Assert.False(tok);
        }
        catch (Exception ex)
        {
            Note(stats, "token", provided, ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "token", provided, one.ElapsedMilliseconds);
    }

    static void DriveCaps(FuzzRng rng, FuzzStats stats)
    {
        int kind = rng.Next(3);
        string source;
        if (kind == 0)
            source = "define main\n  say (read with \"../secret\")\nend\n";
        else if (kind == 1)
            source = "define main\n  while true\n  end\nend\n";
        else
            source = "define main\n  say (parse with \"[1,2,true\")\nend\n";
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            string captured;
            int code = RunGuest(source, kind == 1 ? 4000 : 50000, out captured);
            Assert.True(code == 0 || code == 1 || code == 2, "exit " + code);
            Assert.DoesNotContain("escaped-list-cap", captured);
            Assert.DoesNotContain("internal error", captured, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Note(stats, "caps", source, ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "caps", source, one.ElapsedMilliseconds);
    }

    static void DriveRedis(FuzzRng rng, FuzzStats stats)
    {
        EnsureRedis();
        string buf = NextResp(rng);
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            Machine machine = new Machine(redisFuncs, redisFolder);
            machine.budget.ApplyStepLimit(200000);
            object got = machine.Call("redis_decode_full", new List<object> { buf }, 1);
            Assert.NotNull(got);
        }
        catch (Exception ex)
        {
            Note(stats, "redis", buf.Replace('\0', '?'), ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "redis", "resp", one.ElapsedMilliseconds);
    }

    static void DrivePg(FuzzRng rng, FuzzStats stats)
    {
        EnsurePg();
        string payload = NextPgRow(rng);
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            Machine machine = new Machine(pgFuncs, pgFolder);
            machine.budget.ApplyStepLimit(200000);
            object tab = machine.Call("pg_tab", new List<object>(), 1);
            object got = machine.Call("pg_rows_parse", new List<object> { payload, tab }, 1);
            _ = got;
        }
        catch (Exception ex)
        {
            Note(stats, "pg", Convert.ToHexString(Encoding.Latin1.GetBytes(payload)), ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "pg", "pg-row", one.ElapsedMilliseconds);
    }

    static void DriveHandshake(FuzzRng rng, FuzzStats stats)
    {
        byte[] rec = NextHandshake(rng);
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            int type, ver, recLen;
            int hdr = TlsWire.ParseRecord(rec, rec.Length, out type, out ver, out recLen);
            if (hdr >= 0 && type == 22)
            {
                int hsType, hsLen;
                TlsWire.ParseHandshake(rec, hdr, recLen, out hsType, out hsLen);
            }
        }
        catch (Exception ex)
        {
            Note(stats, "tls", Convert.ToHexString(rec), ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "tls", "handshake", one.ElapsedMilliseconds);
    }

    static byte[] NextHandshake(FuzzRng rng)
    {
        int kind = rng.Next(4);
        if (kind == 0) return new byte[] { 22, 3, 3, 0, 4, 1, 0, 0, 0 };
        if (kind == 1) return new byte[] { 22, 3, 1, 0, 0 };
        if (kind == 2) return new byte[] { 20, 3, 3, 0, 1, 1 };
        byte[] b = new byte[5 + rng.Next(40)];
        b[0] = (byte)(20 + rng.Next(5));
        b[1] = 3;
        b[2] = (byte)(1 + rng.Next(4));
        int ln = b.Length - 5;
        b[3] = (byte)((ln >> 8) & 255);
        b[4] = (byte)(ln & 255);
        for (int i = 5; i < b.Length; i++) b[i] = (byte)rng.Next(256);
        return b;
    }

    static void DriveTls(FuzzRng rng, FuzzStats stats)
    {
        byte[] der = new byte[8 + rng.Next(64)];
        for (int i = 0; i < der.Length; i++) der[i] = (byte)rng.Next(256);
        if (rng.Next(4) == 0 && der.Length > 2) { der[0] = 0x30; der[1] = (byte)(der.Length - 2); }
        string packed = VireSeal.FromBytes(der);
        Stopwatch one = Stopwatch.StartNew();
        try
        {
            VireTls.EndPoint(packed, 1, 1);
        }
        catch (Exception ex)
        {
            Note(stats, "tls", Convert.ToHexString(der), ex, one.ElapsedMilliseconds);
        }
        if (one.ElapsedMilliseconds > FuzzCore.HangMs)
            NoteHang(stats, "tls", "der", one.ElapsedMilliseconds);
    }

    static byte[] NextHttp(FuzzRng rng)
    {
        int kind = rng.Next(8);
        if (kind == 0) return Array.Empty<byte>();
        if (kind == 1) return Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: x\r\n\r\n");
        if (kind == 2) return Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n0\r\n\r\n");
        if (kind == 3) return Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nContent-Length: 1000001\r\n\r\n");
        if (kind == 4) return Encoding.ASCII.GetBytes("GET /" + new string('x', 16 + rng.Next(184)) + " HTTP/1.1\r\nHost: x\r\n\r\n");
        if (kind == 5) return Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nHost: x\r\n\r\n");
        if (kind == 6)
        {
            string[] files = Directory.Exists(Round4Corpus()) ? Directory.GetFiles(Round4Corpus(), "http-*") : new string[0];
            if (files.Length > 0) return File.ReadAllBytes(files[rng.Next(files.Length)]);
        }
        byte[] buf = new byte[rng.Next(96)];
        for (int i = 0; i < buf.Length; i++) buf[i] = (byte)rng.Next(256);
        return buf;
    }

    static string NextJson(FuzzRng rng)
    {
        string[] corpus = { "{}", "[]", "true", "null", "{\"ok\":true}", "[1,2]", "\"" + new string('a', rng.Next(8)) + "\"" };
        int kind = rng.Next(5);
        if (kind == 0) return corpus[rng.Next(corpus.Length)];
        if (kind == 1)
        {
            char[] c = corpus[rng.Next(corpus.Length)].ToCharArray();
            if (c.Length > 0) c[rng.Next(c.Length)] = (char)(32 + rng.Next(94));
            return new string(c);
        }
        if (kind == 2) return new string('[', 1 + rng.Next(40)) + new string(']', rng.Next(40));
        StringBuilder sb = new StringBuilder();
        int n = 1 + rng.Next(79);
        for (int i = 0; i < n; i++) sb.Append((char)(1 + rng.Next(126)));
        return sb.ToString();
    }

    static byte[] NextDns(FuzzRng rng)
    {
        int kind = rng.Next(6);
        if (kind == 0) return new byte[] { 0xC0, 0x00 };
        if (kind == 1)
        {
            byte[] q = VireDns.BuildQuery("fuzz.test", 1 + rng.Next(65534), VireDns.TypeA);
            return q ?? new byte[0];
        }
        if (kind == 2)
        {
            byte[] q = VireDns.BuildQuery("fuzz.test", 7, VireDns.TypeA);
            if (q == null) return new byte[3];
            byte[] ans = new byte[q.Length + 16];
            Buffer.BlockCopy(q, 0, ans, 0, q.Length);
            ans[2] = 0x81;
            ans[3] = 0x80;
            ans[6] = 0;
            ans[7] = 1;
            ans[q.Length] = 0xC0;
            ans[q.Length + 1] = 0x0C;
            return ans;
        }
        if (kind == 3) return new byte[0];
        if (kind == 4) return new byte[VireDns.MaxPacket + 8];
        byte[] pkt = new byte[rng.Next(80)];
        for (int i = 0; i < pkt.Length; i++) pkt[i] = (byte)rng.Next(256);
        if (pkt.Length > 1 && rng.Next(2) == 0) { pkt[0] = 0xC0; pkt[1] = 0x00; }
        return pkt;
    }

    static string NextResp(FuzzRng rng)
    {
        int kind = rng.Next(7);
        if (kind == 0) return "+OK\r\n";
        if (kind == 1) return "-ERR x\r\n";
        if (kind == 2) return ":1\r\n";
        if (kind == 3) return "$3\r\nfoo\r\n";
        if (kind == 4) return "*2\r\n$3\r\nfoo\r\n$3\r\nbar\r\n";
        if (kind == 5) return "$999999\r\n";
        byte[] raw = new byte[rng.Next(40)];
        for (int i = 0; i < raw.Length; i++) raw[i] = (byte)rng.Next(256);
        return VireSeal.FromBytes(raw);
    }

    static string NextPgRow(FuzzRng rng)
    {
        int kind = rng.Next(5);
        if (kind == 0) return "\0\x01\0\0\0\x01A";
        if (kind == 1) return "\xff\xff";
        if (kind == 2) return "\0\x01\xff\xff\xff\xff";
        if (kind == 3) return "\0\x01\0\0\x10\x00" + new string('x', 8);
        byte[] raw = new byte[rng.Next(48)];
        for (int i = 0; i < raw.Length; i++) raw[i] = (byte)rng.Next(256);
        return VireSeal.FromBytes(raw);
    }

    static string MutateSecret(FuzzRng rng, string want)
    {
        int kind = rng.Next(6);
        if (kind == 0) return want;
        if (kind == 1) return want.Substring(0, want.Length - 1);
        if (kind == 2) return want + "x";
        if (kind == 3) return want.ToUpperInvariant();
        if (kind == 4) return "x" + want.Substring(1);
        char[] c = want.ToCharArray();
        c[rng.Next(c.Length)] = (char)('a' + rng.Next(26));
        return new string(c);
    }

    static void EnsureRedis()
    {
        if (redisFuncs != null) return;
        string root = FuzzCore.RepoRoot();
        redisFolder = Path.Combine(Path.GetTempPath(), "vire-fuzz-redis");
        Directory.CreateDirectory(Path.Combine(redisFolder, "data"));
        string path = Path.Combine(redisFolder, "lib.vire");
        File.WriteAllText(path, File.ReadAllText(Path.Combine(root, "src", "rt-redis.vire")) + "\ndefine main\nend\n");
        redisFuncs = Program.Load(path, redisFolder, new HashSet<string>());
    }

    static void EnsurePg()
    {
        if (pgFuncs != null) return;
        string root = FuzzCore.RepoRoot();
        pgFolder = Path.Combine(Path.GetTempPath(), "vire-fuzz-pg");
        Directory.CreateDirectory(Path.Combine(pgFolder, "data"));
        string path = Path.Combine(pgFolder, "lib.vire");
        File.WriteAllText(path, File.ReadAllText(Path.Combine(root, "src", "rt-pg.vire")) + "\ndefine main\nend\n");
        pgFuncs = Program.Load(path, pgFolder, new HashSet<string>());
    }

    static string Round4Corpus()
    {
        return Path.Combine(FuzzCore.RepoRoot(), "tools", "fuzz", "corpus");
    }

    static int RunGuest(string source, int budget, out string captured)
    {
        captured = "";
        string root = Path.Combine(Path.GetTempPath(), "vire-fuzz-r4-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(root, "data"));
        string file = Path.Combine(root, "prog.vire");
        File.WriteAllText(file, source);
        TextWriter oldOut = Console.Out;
        TextWriter oldErr = Console.Error;
        TextReader oldIn = Console.In;
        StringWriter sink = new StringWriter();
        try
        {
            Console.SetOut(sink);
            Console.SetError(sink);
            Console.SetIn(TextReader.Null);
            Budget cap = new Budget();
            cap.ApplyStepLimit(budget);
            Program.RunFile(file, root, cap);
            captured = sink.ToString();
            return 0;
        }
        catch (HaltSignal halt)
        {
            captured = sink.ToString();
            return halt.Code;
        }
        catch (VireError)
        {
            captured = sink.ToString();
            return 1;
        }
        finally
        {
            Console.SetOut(oldOut);
            Console.SetError(oldErr);
            Console.SetIn(oldIn);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    static void Note(FuzzStats stats, string target, string source, Exception ex, long ms)
    {
        if (FuzzCore.IsExpectedGuest(ex)) return;
        stats.Crashes++;
        stats.Findings++;
        string minimized = FuzzCore.MinimizeText(source ?? "", candidate =>
        {
            try
            {
                if (target == "frontend") { new Parser(Lexer.Tokenize(candidate)).Parse(); return false; }
                if (target == "json") { Json.Read(candidate, 1); return false; }
                return false;
            }
            catch (Exception replay) { return replay.GetType() == ex.GetType(); }
        });
        FuzzFinding finding = FuzzCore.SaveFinding(
            target,
            ex.GetType().Name,
            FuzzCore.Classify(ex, target),
            "Host threw " + ex.GetType().Name + " instead of fail-closed. elapsed_ms=" + ms,
            minimized,
            ex.ToString());
        Log.Add(finding);
        if (Environment.GetEnvironmentVariable("VIRE_FUZZ_FAIL_ON_FINDING") == "1")
            throw new Xunit.Sdk.XunitException(finding.Classification + " " + finding.Path + " " + ex.Message);
    }

    static void NoteHang(FuzzStats stats, string target, string source, long ms)
    {
        stats.Hangs++;
        stats.Findings++;
        Log.Add(FuzzCore.SaveFinding(
            target,
            "hang",
            "robustness",
            "Iteration exceeded " + FuzzCore.HangMs + " ms.",
            source.Length > 2000 ? source.Substring(0, 2000) : source,
            "elapsed_ms=" + ms));
    }

    static void WriteRound4Report()
    {
        string path = Path.Combine(FuzzCore.RepoRoot(), "tools", "fuzz", "LAST-RUN.md");
        StringBuilder text = new StringBuilder();
        text.AppendLine("# Round-4 fuzz last run");
        text.AppendLine();
        text.AppendLine("- utc: `" + DateTime.UtcNow.ToString("o") + "`");
        text.AppendLine("- host: `" + Environment.OSVersion + "`");
        text.AppendLine("- VIRE_FUZZ_SECONDS: `" + (Environment.GetEnvironmentVariable("VIRE_FUZZ_SECONDS") ?? "0") + "`");
        text.AppendLine("- VIRE_FUZZ_SEED: `" + (Environment.GetEnvironmentVariable("VIRE_FUZZ_SEED") ?? FuzzCore.DefaultSeed.ToString()) + "`");
        text.AppendLine();
        text.AppendLine("| Target | Seed | Executions | Seconds | Findings | Hangs | Crashes |");
        text.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        for (int i = 0; i < Log.Stats.Count; i++)
        {
            FuzzStats s = Log.Stats[i];
            text.AppendLine("| " + s.Target + " | " + s.Seed + " | " + s.Executions + " | " + s.Seconds.ToString("0.000") + " | " + s.Findings + " | " + s.Hangs + " | " + s.Crashes + " |");
        }
        text.AppendLine();
        if (Log.Findings.Count == 0) text.AppendLine("Findings: none.");
        File.WriteAllText(path, text.ToString());
    }
}
