using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class VireListen
{
    [DllImport("kernel32.dll")]
    static extern bool SetConsoleCtrlHandler(IntPtr handlerRoutine, bool add);

    public delegate object RouteCall(string method, string path, string body, string head, int line, out int maxOutput);

    const int ListenSlotsMax = 64;
    static readonly SemaphoreSlim ListenSlots = new SemaphoreSlim(ListenSlotsMax, ListenSlotsMax);

    public static void WithCancel(int port, int line, string root, RouteCall route, Func<object, string> show, Action<int> setPort, bool replyContract = false)
    {
        WithCancel(port, line, root, route, show, setPort, null, replyContract);
    }

    public static void WithCancel(int port, int line, string root, RouteCall route, Func<object, string> show, Action<int> setPort, X509Certificate2 tlsCert, bool replyContract = false)
    {
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            if (OperatingSystem.IsWindows())
                SetConsoleCtrlHandler(IntPtr.Zero, false);
            ConsoleCancelEventHandler onCancel = delegate (object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                cts.Cancel();
            };
            Console.CancelKeyPress += onCancel;
            try { Run(port, line, cts.Token, root, route, show, setPort, tlsCert, replyContract); }
            finally { Console.CancelKeyPress -= onCancel; }
        }
    }

    public static void Run(int port, int line, CancellationToken stop, string root, RouteCall route, Func<object, string> show, Action<int> setPort, bool replyContract = false)
    {
        Run(port, line, stop, root, route, show, setPort, null, replyContract);
    }

    public static void Run(int port, int line, CancellationToken stop, string root, RouteCall route, Func<object, string> show, Action<int> setPort, X509Certificate2 tlsCert, bool replyContract = false)
    {
        string envPort = Environment.GetEnvironmentVariable("PORT");
        if (!string.IsNullOrWhiteSpace(envPort)) port = Machine.RequirePort(envPort.Trim(), line);
        string bindMode = ListenHooks.OverrideEnv ? ListenHooks.BindMode : Environment.GetEnvironmentVariable("VIRE_BIND");
        string token = ListenHooks.OverrideEnv ? ListenHooks.Token : Environment.GetEnvironmentVariable("FCG_API_TOKEN");
        string blockToken = ListenHooks.OverrideEnv ? ListenHooks.BlockToken : Environment.GetEnvironmentVariable("FCG_BLOCK_TOKEN");
        string writeSecret = WriteSecret(blockToken, token);
        bool publish = string.Equals(bindMode, "public", StringComparison.Ordinal);
        if (publish && (string.IsNullOrEmpty(token) || token.Length < 16))
            throw new VireError("a public listener needs FCG_API_TOKEN of at least 16 characters", line);
        IPAddress bind = publish ? IPAddress.Any : IPAddress.Parse("127.0.0.1");
        TcpListener listener = BindListen(bind, port);
        IPEndPoint bound = (IPEndPoint)listener.LocalEndpoint;
        if (!publish && (!IPAddress.IsLoopback(bound.Address) || bound.AddressFamily != AddressFamily.InterNetwork))
        {
            listener.Stop();
            throw new VireError("listener must bind 127.0.0.1", line);
        }
        if (publish && !bound.Address.Equals(IPAddress.Any))
        {
            listener.Stop();
            throw new VireError("listener bind failed", line);
        }
        int actual = bound.Port;
        if (Machine.IsReservedListenPort(actual))
        {
            listener.Stop();
            throw new VireError("that port is reserved", line);
        }
        setPort(actual);
        Console.WriteLine("listening on " + (publish ? "0.0.0.0:" : "127.0.0.1:") + actual);
        Console.Out.Flush();
        try
        {
            using (stop.Register(delegate { try { listener.Stop(); } catch (Exception) { } }))
            while (!stop.IsCancellationRequested)
            {
                if (ListenHooks.BeforeBeginAccept != null) ListenHooks.BeforeBeginAccept();
                IAsyncResult pending;
                try { pending = listener.BeginAcceptTcpClient(null, null); }
                catch (ObjectDisposedException) { break; }
                catch (InvalidOperationException) { break; }
                if (ListenHooks.BeforeAcceptWait != null) ListenHooks.BeforeAcceptWait();
                WaitHandle[] wait = new WaitHandle[] { pending.AsyncWaitHandle, stop.WaitHandle };
                int which = WaitHandle.WaitAny(wait);
                TcpClient dropped = null;
                if (pending.IsCompleted)
                {
                    try { dropped = listener.EndAcceptTcpClient(pending); }
                    catch (ObjectDisposedException) { break; }
                    catch (SocketException) { dropped = null; }
                    catch (Exception) { dropped = null; }
                }
                if (ListenHooks.BeforeAcceptDecision != null) ListenHooks.BeforeAcceptDecision();
                if (which != 0 || stop.IsCancellationRequested)
                {
                    try { listener.Stop(); } catch (Exception) { }
                    if (dropped != null)
                    {
                        Interlocked.Increment(ref ListenHooks.CancelAcceptsEnded);
                        Interlocked.Increment(ref ListenHooks.CancelAcceptsUnclosed);
                        try
                        {
                            dropped.Close();
                            Interlocked.Decrement(ref ListenHooks.CancelAcceptsUnclosed);
                        }
                        catch (Exception) { }
                    }
                    break;
                }
                if (dropped == null) continue;
                TcpClient client = dropped;
                if (!ListenSlots.Wait(0))
                {
                    try
                    {
                        client.NoDelay = true;
                        SendApi(client.GetStream(), 503, "{\"error\":\"busy\"}", "Retry-After: 1\r\n");
                        try { client.Client.Shutdown(SocketShutdown.Send); } catch (Exception) { }
                    }
                    catch (Exception) { }
                    try { client.Close(); } catch (Exception) { }
                    continue;
                }
                ThreadPool.QueueUserWorkItem(delegate (object state)
                {
                    TcpClient held = (TcpClient)state;
                    try
                    {
                        held.NoDelay = true;
                        AnswerApi(held, line, token, writeSecret, publish, stop, root, route, show, tlsCert, replyContract);
                    }
                    catch (IOException) { }
                    catch (SocketException) { }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("vire: internal error (" + ex.GetType().Name + ")");
                    }
                    finally
                    {
                        try
                        {
                            held.Client.NoDelay = true;
                            held.Client.LingerState = new LingerOption(true, 2);
                            held.Client.Shutdown(SocketShutdown.Send);
                            held.Client.ReceiveTimeout = 50;
                            byte[] drain = new byte[256];
                            try
                            {
                                while (held.Client.Receive(drain) > 0) { }
                            }
                            catch (Exception) { }
                        }
                        catch (Exception) { }
                        try { held.Close(); } catch (Exception) { }
                        ListenSlots.Release();
                    }
                }, client);
            }
            DateTime drain = DateTime.UtcNow.AddSeconds(5);
            while (ListenSlots.CurrentCount < ListenSlotsMax && DateTime.UtcNow < drain)
                Thread.Sleep(50);
        }
        finally
        {
            try { listener.Stop(); } catch (Exception) { }
            try { if (tlsCert != null) VireTls.ReleaseListenCertificate(tlsCert); } catch (Exception) { }
        }
    }

    static TcpListener BindListen(IPAddress bind, int port)
    {
        if (port != 0)
        {
            TcpListener once = new TcpListener(bind, port);
            once.Start();
            return once;
        }
        for (int attempt = 0; attempt < 8; attempt++)
        {
            TcpListener listener = new TcpListener(bind, 0);
            listener.Start();
            int actual = ((IPEndPoint)listener.LocalEndpoint).Port;
            if (!Machine.IsReservedListenPort(actual)) return listener;
            listener.Stop();
        }
        throw new VireError("that port is reserved", 1);
    }

    static bool ReadTimed(Stream stream, byte[] buffer, ref int got, int want, DateTime deadline)
    {
        while (got < want)
        {
            int remain = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
            if (remain <= 0) return false;
            stream.ReadTimeout = Math.Max(1, remain);
            int n;
            try { n = stream.Read(buffer, got, want - got); }
            catch (IOException) { return false; }
            if (n <= 0) return false;
            got += n;
        }
        return true;
    }

    static bool ReadOnce(Stream stream, byte[] buffer, ref int got, int maxGot, DateTime deadline)
    {
        if (got >= maxGot) return false;
        int remain = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
        if (remain <= 0) return false;
        stream.ReadTimeout = Math.Max(1, remain);
        int n;
        try { n = stream.Read(buffer, got, maxGot - got); }
        catch (IOException) { return false; }
        if (n <= 0) return false;
        got += n;
        return true;
    }

    static string WriteSecret(string blockToken, string apiToken)
    {
        if (!string.IsNullOrEmpty(blockToken))
            return blockToken.Length >= 16 ? blockToken : null;
        if (!string.IsNullOrEmpty(apiToken) && apiToken.Length >= 16)
            return apiToken;
        return null;
    }

    static bool IsPublicRead(string method, string path)
    {
        if (method != "GET" && method != "HEAD") return false;
        return path == "/health" || path == "/info" || path == "/chain";
    }

    static void AnswerApi(TcpClient client, int line, string token, string writeSecret, bool publish, CancellationToken stop, string root, RouteCall route, Func<object, string> show, X509Certificate2 tlsCert, bool replyContract)
    {
        Stream stream = client.GetStream();
        try
        {
        if (tlsCert != null)
        {
            try { stream = VireTls.WrapServer(stream, tlsCert, line); }
            catch (VireError) { return; }
        }
        DateTime headerDead = DateTime.UtcNow.AddSeconds(5);
        byte[] buffer = new byte[HttpWire.MaxHeaderBlock + HttpWire.MaxRequestBody + 16];
        int got = 0;
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            if (stop.IsCancellationRequested) return;
            if (got >= HttpWire.MaxHeaderBlock)
            {
                HttpWire.Result oversized = HttpWire.ParseHeaders(buffer, got);
                SendParseFail(stream, oversized.Status == 0 ? 431 : oversized.Status, oversized);
                return;
            }
            int before = got;
            if (!ReadOnce(stream, buffer, ref got, HttpWire.MaxHeaderBlock, headerDead))
            {
                if (HttpWire.HeaderEnd(buffer, got) >= 0) break;
                SendApi(stream, 408, "{\"error\":\"timeout\"}", null);
                return;
            }
            if (got == before) { SendApi(stream, 408, "{\"error\":\"timeout\"}", null); return; }
            headerEnd = HttpWire.HeaderEnd(buffer, got);
        }
        HttpWire.Result headers = HttpWire.ParseHeaders(buffer, got);
        if (headers.Status != 0)
        {
            SendParseFail(stream, headers.Status, headers);
            return;
        }
        int bodyAt = headers.BodyAt;
        int contentLength = headers.ContentLength;
        long need64 = (long)bodyAt + contentLength;
        if (contentLength < 0 || need64 > int.MaxValue || need64 > buffer.Length)
        {
            SendApi(stream, 413, "{\"error\":\"body too large\"}", null);
            return;
        }
        int need = (int)need64;
        DateTime bodyDead = DateTime.UtcNow.AddSeconds(10);
        if (got < need)
        {
            if (!ReadTimed(stream, buffer, ref got, need, bodyDead))
            {
                SendApi(stream, got < need ? 408 : 400, "{\"error\":\"timeout\"}", null);
                return;
            }
        }
        HttpWire.Result parsed = HttpWire.FinishBody(headers, buffer, got);
        if (parsed.Status != 0)
        {
            SendApi(stream, parsed.Status, parsed.ErrorJson, null);
            return;
        }
        string method = parsed.Method;
        string path = parsed.Path;
        string head = parsed.Head;
        string body = parsed.Body;
        bool publicRead = IsPublicRead(method, path);
        bool writeBlock = method == "POST" && path == "/block";
        bool tokenOn = !string.IsNullOrEmpty(token) && token.Length >= 16;
        if (writeBlock)
        {
            if (string.IsNullOrEmpty(writeSecret) || writeSecret.Length < 16 || !Program.HeaderBearerMatches(head, writeSecret))
            {
                SendApi(stream, 401, "{\"error\":\"unauthorized\"}", null);
                return;
            }
        }
        else if (!publicRead && tokenOn && !Program.HeaderTokenMatches(head, token))
        {
            SendApi(stream, 401, "{\"error\":\"unauthorized\"}", null);
            return;
        }
        else if (!publicRead && publish && !tokenOn)
        {
            SendApi(stream, 401, "{\"error\":\"unauthorized\"}", null);
            return;
        }
        int wsIntent = WsIntent(method, head);
        if (wsIntent < 0)
        {
            SendApi(stream, 400, "{\"error\":\"bad request\"}", null);
            return;
        }
        if (wsIntent != 1 && (method == "GET" || method == "HEAD") && TrySite(stream, method, path, head, line, root))
            return;
        object result;
        int maxOutput;
        bool chain = path == "/block" || path == "/chain";
        if (chain) Monitor.Enter(ListenHooks.ChainRouteLock);
        try
        {
            if (ListenHooks.RouteException != null && path == "/boom")
                throw ListenHooks.RouteException;
            result = route(method, path, body, HttpWire.AllowlistedRequestHead(head), line, out maxOutput);
        }
        catch (VireError err)
        {
            if (IsRequestBudget(err))
                SendApi(stream, 503, "{\"error\":\"busy\"}", "Retry-After: 1\r\n");
            else
                SendApi(stream, 500, "{\"error\":\"route failed\"}", null);
            return;
        }
        catch (HaltSignal)
        {
            SendApi(stream, 500, "{\"error\":\"route failed\"}", null);
            return;
        }
        catch (Exception ex)
        {
            if (Environment.GetEnvironmentVariable("VIRE_DEBUG") == "1")
                Console.Error.WriteLine(ex.ToString());
            else
                Console.Error.WriteLine("vire: internal error (" + ex.GetType().Name + ")");
            try { SendApi(stream, 500, "{\"error\":\"route failed\"}", null); }
            catch (Exception sendError)
            {
                Console.Error.WriteLine("vire: internal error (" + sendError.GetType().Name + ")");
            }
            return;
        }
        finally
        {
            if (chain) Monitor.Exit(ListenHooks.ChainRouteLock);
        }
        string text = result as string;
        if (text == null) text = show(result);
        if (text == null) text = "null";
        if (text.Length > maxOutput) text = "{\"error\":\"response too large\"}";
        bool fcgbc = FcgbcHttp();
        int code = fcgbc ? FcgbcStatus(method, text) : StatusOf(text, 200);
        if (wsIntent == 1 && code == 101)
        {
            // 101 only after the route status. Default matches packed land_ws_send
            // (loopback splice when "port" is present; otherwise in-process echo).
            if (PortOf(text) >= 1024)
            {
                if (!TryWsHijack(stream, head, text))
                    SendApi(stream, 502, "{\"error\":\"bad gateway\"}", null);
                return;
            }
            VireWs.Answer(stream, headers);
            return;
        }
        bool refused;
        string extra = ExtraHeadersOf(text, out refused);
        if (refused)
        {
            SendApi(stream, 500, "{\"error\":\"route failed\"}", "");
            return;
        }
        if (fcgbc) extra = extra + FcgbcCors(head);
        SendApi(stream, code, text, extra, replyContract ? method : null, replyContract ? path : null);
        }
        finally
        {
            if (stream != null && !(stream is NetworkStream))
            {
                try { stream.Dispose(); } catch (Exception) { }
                try { VireTls.DeleteHandshakeAppearedKeys(); } catch (Exception) { }
            }
        }
    }

    static bool FcgbcHttp()
    {
        string v = Environment.GetEnvironmentVariable("VIRE_FCGBC_HTTP");
        return v == "1";
    }

    static int FcgbcStatus(string method, string text)
    {
        if (method == "OPTIONS") return 204;
        if (text == null) return 200;
        if (text.IndexOf("Rate limit exceeded", StringComparison.Ordinal) >= 0) return 429;
        if (text.IndexOf("mining disabled: chain rules are not executed", StringComparison.Ordinal) >= 0) return 503;
        if (text.IndexOf("wallet key operations refused", StringComparison.Ordinal) >= 0) return 503;
        if (text.IndexOf("peer broadcast refused", StringComparison.Ordinal) >= 0) return 503;
        if (text.IndexOf("refused: behavior is not proven to match the Node service", StringComparison.Ordinal) >= 0) return 503;
        if (text.IndexOf("invalid json", StringComparison.Ordinal) >= 0) return 400;
        if (text.IndexOf("Block not found", StringComparison.Ordinal) >= 0) return 404;
        if (text.IndexOf("Session not found", StringComparison.Ordinal) >= 0) return 404;
        if (text.IndexOf("contract routes are not implemented", StringComparison.Ordinal) >= 0) return 404;
        if (text.IndexOf("\"error\":\"Not found\"", StringComparison.Ordinal) >= 0) return 404;
        return StatusOf(text, 200);
    }

    static string HeaderLine(string head, string name)
    {
        if (head == null) return "";
        string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string key = line.Substring(0, colon).Trim(' ', '\t');
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return line.Substring(colon + 1).Trim(' ', '\t');
        }
        return "";
    }

    static bool FcgbcLocalOrigin(string origin)
    {
        if (origin.StartsWith("https://", StringComparison.Ordinal)) origin = origin.Substring(8);
        else if (origin.StartsWith("http://", StringComparison.Ordinal)) origin = origin.Substring(7);
        else return false;
        if (origin.IndexOf('/') >= 0) return false;
        int colon = origin.LastIndexOf(':');
        string host = origin;
        if (colon > 0) host = origin.Substring(0, colon);
        return host == "localhost" || host == "127.0.0.1";
    }

    static string FcgbcCors(string head)
    {
        string methods = "Access-Control-Allow-Methods: GET, POST, PUT, DELETE, OPTIONS\r\n";
        string headers = "Access-Control-Allow-Headers: Origin, X-Requested-With, Content-Type, Accept, Authorization, x-fcgbc-admin-secret\r\n";
        bool prod = string.Equals(Environment.GetEnvironmentVariable("NODE_ENV"), "production", StringComparison.OrdinalIgnoreCase);
        string origin = HeaderLine(head, "Origin");
        string allow = "";
        if (origin == "")
        {
            if (!prod) allow = "Access-Control-Allow-Origin: *\r\n";
        }
        else
        {
            bool listed = origin == "https://admin.forevercouchgang.space"
                || origin == "https://rpc.forevercouchgang.space"
                || origin == "https://forevercouchgang.space"
                || origin == "https://www.forevercouchgang.space"
                || origin == "https://app.forevercouchgang.space"
                || origin == "https://dev.forevercouchgang.space"
                || origin == "http://localhost:3000"
                || origin == "http://localhost:3001"
                || origin == "http://localhost:3002"
                || origin == "http://localhost:3003"
                || origin == "http://localhost:5173";
            string extra = Environment.GetEnvironmentVariable("FCGBC_CORS_ORIGINS");
            if (string.IsNullOrEmpty(extra)) extra = Environment.GetEnvironmentVariable("CORS_ORIGINS");
            if (!listed && !string.IsNullOrEmpty(extra))
            {
                string[] parts = extra.Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i].Trim() == origin) listed = true;
                }
            }
            if (listed || (!prod && FcgbcLocalOrigin(origin)))
                allow = "Access-Control-Allow-Origin: " + origin + "\r\nVary: Origin\r\n";
        }
        return allow + methods + headers;    }

    static bool IsRequestBudget(VireError err)
    {
        string msg = err.Message;
        return msg.IndexOf("request ran too long", StringComparison.Ordinal) >= 0
            || msg.IndexOf("program ran too long", StringComparison.Ordinal) >= 0
            || msg.IndexOf("while ran too long", StringComparison.Ordinal) >= 0;
    }

    static string ContentTypeOf(string text)
    {
        if (text == null) return "application/json";
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
            {
                i++;
                continue;
            }
            if (c == '{' || c == '[') return "application/json";
            if (c == '<') return "text/html; charset=utf-8";
            return "text/plain; charset=utf-8";
        }
        return "text/plain; charset=utf-8";
    }

    static int StatusOf(string text, int fallback)
    {
        if (text == null) return fallback;
        if (text.IndexOf("\"reason\":\"data_held\"", StringComparison.Ordinal) >= 0) return 503;
        if (text == "{\"enabled\":false}") return 503;
        if (text == "Authentication required.") return 401;
        int[] codes = { 507, 503, 502, 500, 431, 413, 411, 408, 405, 404, 403, 401, 400, 307, 101 };
        for (int i = 0; i < codes.Length; i++)
        {
            string needle = "\"status\":" + codes[i];
            if (text.IndexOf(needle, StringComparison.Ordinal) >= 0) return codes[i];
        }
        return fallback;
    }

    static string ExtraHeadersOf(string text, out bool refused)
    {
        refused = false;
        if (text == null) return "";
        string extra = HttpWire.AllowlistedReplyHeaders(text, out refused);
        if (refused) return "";
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
            {
                i++;
                continue;
            }
            if (c == '<') extra += "X-Payments-Enabled: off\r\n";
            break;
        }
        if (text == "Authentication required.")
            extra += "WWW-Authenticate: Basic realm=\"Protected\"\r\n";
        if (text.IndexOf("\"adsenseClientId\"", StringComparison.Ordinal) >= 0)
            extra += "X-Payments-Enabled: off\r\n";
        return extra;
    }

    internal static string ReasonOf(int code)
    {
        if (code == 200) return "OK";
        if (code == 101) return "Switching Protocols";
        if (code == 206) return "Partial Content";
        if (code == 400) return "Bad Request";
        if (code == 401) return "Unauthorized";
        if (code == 403) return "Forbidden";
        if (code == 404) return "Not Found";
        if (code == 408) return "Request Timeout";
        if (code == 411) return "Length Required";
        if (code == 413) return "Payload Too Large";
        if (code == 416) return "Range Not Satisfiable";
        if (code == 431) return "Request Header Fields Too Large";
        if (code == 500) return "Internal Server Error";
        if (code == 501) return "Not Implemented";
        if (code == 502) return "Bad Gateway";
        if (code == 503) return "Service Unavailable";
        if (code == 507) return "Insufficient Storage";
        return "OK";
    }

    static void SendParseFail(Stream stream, int status, HttpWire.Result parsed)
    {
        if (status == 404)
            SendSiteEmpty(stream, 404, "text/plain; charset=utf-8", "not found");
        else
            SendApi(stream, status, parsed != null && parsed.ErrorJson != null ? parsed.ErrorJson : "{\"error\":\"bad request\"}", null);
    }

    static void SendApi(Stream stream, int code, string body, string extra)
    {
        SendApi(stream, code, body, extra, null, null);
    }

    static void SendApi(Stream stream, int code, string body, string extra, string method, string path)
    {
        byte[] data = Encoding.UTF8.GetBytes(body ?? "");
        string extraSafe = HeaderField(extra);
        if (extra != null && extraSafe == null)
        {
            extraSafe = "";
            code = 500;
            data = Encoding.UTF8.GetBytes("{\"error\":\"route failed\"}");
        }
        string head = "HTTP/1.1 " + code + " " + ReasonOf(code) + "\r\n"
            + "Content-Type: " + ContentTypeOf(body) + "\r\n"
            + "Content-Length: " + data.Length + "\r\n"
            + "Connection: close\r\n"
            + "X-Content-Type-Options: nosniff\r\n"
            + "Cache-Control: no-store\r\n"
            + extraSafe
            + "\r\n";
        if (method != null && path != null)
            head = ApplyReplyContract(head, method, path);
        byte[] prefix = Encoding.ASCII.GetBytes(head);
        stream.Write(prefix, 0, prefix.Length);
        if (data.Length > 0) stream.Write(data, 0, data.Length);
        try { stream.Flush(); } catch (IOException) { }
    }

    static string ApplyReplyContract(string head, string method, string path)
    {
        int at = head.IndexOf("\r\nConnection: ", StringComparison.Ordinal);
        if (at < 0) return head;
        string tail = ReplyTail(head.Substring(at), method, path);
        return head.Substring(0, at) + tail;
    }

    static string ReplyTail(string tail, string method, string path)
    {
        string[] names;
        string[] rows;
        if (!ReplyContract(out names, out rows)) return tail;
        for (int i = 0; i < rows.Length; i++)
        {
            string[] part = rows[i].Split(new char[] { ' ' }, 4);
            if (part.Length != 4) continue;
            if (part[0] != method || part[1] != path) continue;
            string name = part[2];
            string value = part[3];
            if (!NameListed(names, name)) continue;
            if (!HeaderToken(name) || !HeaderValueSafe(value)) continue;
            tail = MergeTail(tail, name, value);
        }
        return tail;
    }

    static bool HeaderToken(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == ' ' || c == '\t' || c == ':' || c == '\r' || c == '\n' || c == '\0') return false;
        }
        return true;
    }

    static bool HeaderValueSafe(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\r' || c == '\n' || c == '\0') return false;
        }
        return true;
    }

    static bool NameListed(string[] names, string name)
    {
        for (int i = 0; i < names.Length; i++)
            if (names[i] == name) return true;
        return false;
    }

    static string MergeTail(string tail, string name, string value)
    {
        string needle = name + ": ";
        int from = 0;
        while (from < tail.Length)
        {
            int i = tail.IndexOf(needle, from, StringComparison.Ordinal);
            if (i < 0) break;
            if (i == 0 || tail[i - 1] == '\n')
            {
                int val = i + needle.Length;
                int cr = tail.IndexOf('\r', val);
                if (cr < 0) return tail;
                return tail.Substring(0, val) + value + tail.Substring(cr);
            }
            from = i + 1;
        }
        string line = needle + value + "\r\n";
        if (tail.EndsWith("\r\n\r\n", StringComparison.Ordinal))
            return tail.Substring(0, tail.Length - 2) + line + "\r\n";
        return tail + line;
    }

    static readonly object ReplyGate = new object();
    static string[] ReplyNames;
    static string[] ReplyRows;
    static int ReplyLoaded;

    static bool ReplyContract(out string[] names, out string[] rows)
    {
        names = ReplyNames;
        rows = ReplyRows;
        if (ReplyLoaded == 1) return names != null && names.Length > 0;
        lock (ReplyGate)
        {
            if (ReplyLoaded == 1)
            {
                names = ReplyNames;
                rows = ReplyRows;
                return names != null && names.Length > 0;
            }
            ReplyLoaded = 1;
            string path = FindReplyContract();
            if (path == null)
            {
                ReplyNames = new string[0];
                ReplyRows = new string[0];
                names = ReplyNames;
                rows = ReplyRows;
                return false;
            }
            List<string> nameList = new List<string>();
            List<string> rowList = new List<string>();
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int hash = line.IndexOf('#');
                if (hash >= 0) line = line.Substring(0, hash);
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("name ", StringComparison.Ordinal))
                {
                    string name = line.Substring(5).Trim();
                    if (HeaderToken(name)) nameList.Add(name);
                    continue;
                }
                if (line.StartsWith("route ", StringComparison.Ordinal))
                {
                    string rest = line.Substring(6).Trim();
                    string[] part = rest.Split(new char[] { ' ' }, 4);
                    if (part.Length != 4) continue;
                    if (!HeaderToken(part[0]) || !HeaderToken(part[1]) || !HeaderToken(part[2])) continue;
                    if (!HeaderValueSafe(part[3].Trim())) continue;
                    bool listed = false;
                    for (int n = 0; n < nameList.Count; n++)
                        if (nameList[n] == part[2]) listed = true;
                    if (!listed) continue;
                    rowList.Add(part[0] + " " + part[1] + " " + part[2] + " " + part[3].Trim());
                }
            }
            ReplyNames = nameList.ToArray();
            ReplyRows = rowList.ToArray();
            names = ReplyNames;
            rows = ReplyRows;
            return names.Length > 0;
        }
    }

    static string FindReplyContract()
    {
        string[] starts = new string[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
        for (int s = 0; s < starts.Length; s++)
        {
            string dir = starts[s];
            for (int n = 0; n < 8 && !string.IsNullOrEmpty(dir); n++)
            {
                string file = Path.Combine(dir, "tests", "rebuild", "contracts", "listen-reply-extra.txt");
                if (File.Exists(file)) return file;
                DirectoryInfo parent = Directory.GetParent(dir);
                dir = parent == null ? null : parent.FullName;
            }
        }
        return null;
    }

    static bool TrySite(Stream stream, string method, string url, string head, int line, string root)
    {
        string site = Path.Combine(root, "site");
        if (!Directory.Exists(site)) return false;
        string rel;
        if (!SiteRelative(url, out rel))
        {
            SendSiteEmpty(stream, 404, "text/plain", "not found");
            return true;
        }
        string type;
        long limit;
        if (!SiteType(rel, out type, out limit)) return false;
        string full;
        try { full = VirePaths.DataOrSite(root, "site/" + rel, line); }
        catch (VireError)
        {
            SendSiteEmpty(stream, 404, "text/plain", "not found");
            return true;
        }
        string siteRoot = Path.GetFullPath(Path.Combine(root, "site"));
        if (!VirePaths.InFolder(siteRoot, full))
        {
            SendSiteEmpty(stream, 404, "text/plain", "not found");
            return true;
        }
        if (!File.Exists(full) || Directory.Exists(full)) return false;
        try
        {
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            {
                SendSiteEmpty(stream, 404, "text/plain", "not found");
                return true;
            }
        }
        catch (IOException)
        {
            SendSiteEmpty(stream, 404, "text/plain", "not found");
            return true;
        }
        long length = new FileInfo(full).Length;
        if (length > limit)
        {
            SendSiteEmpty(stream, 413, "text/plain", "too large");
            return true;
        }
        long start = 0;
        long count = length;
        bool partial = false;
        bool video = type.StartsWith("video/", StringComparison.Ordinal);
        if (video)
        {
            int rangeStatus = SiteRange(head, length, out start, out count, out partial);
            if (rangeStatus == 416)
            {
                SendSiteRangeFail(stream, type, length);
                return true;
            }
        }
        long writeCount = method == "HEAD" ? 0 : count;
        using (FileStream file = File.OpenRead(full))
            SendSiteFile(stream, partial ? 206 : 200, type, file, start, count, writeCount, partial, length, video);
        return true;
    }

    static bool SiteRelative(string url, out string rel)
    {
        rel = null;
        if (url == null) return false;
        string decoded;
        try { decoded = Uri.UnescapeDataString(url); }
        catch (UriFormatException) { return false; }
        if (decoded.IndexOf('\0') >= 0) return false;
        if (decoded.IndexOf('\\') >= 0) return false;
        if (decoded.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
        if (decoded.IndexOf("://", StringComparison.Ordinal) >= 0) return false;
        while (decoded.StartsWith("/", StringComparison.Ordinal)) decoded = decoded.Substring(1);
        if (decoded.Length == 0) decoded = "index.html";
        if (decoded.IndexOf(':') >= 0) return false;
        try { VirePaths.CheckName(decoded, 1); }
        catch (VireError) { return false; }
        rel = decoded;
        return true;
    }

    static bool SiteType(string rel, out string type, out long limit)
    {
        type = null;
        limit = 1000000;
        string ext = VirePaths.NormalizedExtension(rel);
        if (ext == ".html") type = "text/html; charset=utf-8";
        else if (ext == ".css") type = "text/css; charset=utf-8";
        else if (ext == ".js") type = "text/javascript; charset=utf-8";
        else if (ext == ".svg") type = "image/svg+xml";
        else if (ext == ".json") type = "application/json; charset=utf-8";
        else if (ext == ".txt") type = "text/plain; charset=utf-8";
        else if (ext == ".mp4") { type = "video/mp4"; limit = 512000000; }
        else if (ext == ".webm") { type = "video/webm"; limit = 512000000; }
        else if (ext == ".ogv") { type = "video/ogg"; limit = 512000000; }
        return type != null;
    }

    static int SiteRange(string head, long length, out long start, out long count, out bool partial)
    {
        start = 0;
        count = length;
        partial = false;
        if (length <= 0) return 200;
        string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
        string spec = null;
        for (int i = 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
            {
                spec = lines[i].Substring(6).Trim();
                break;
            }
        }
        if (spec == null) return 200;
        if (!spec.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return 416;
        spec = spec.Substring(6);
        int dash = spec.IndexOf('-');
        if (dash < 0) return 416;
        string left = spec.Substring(0, dash).Trim();
        string right = spec.Substring(dash + 1).Trim();
        long from;
        long to;
        if (left.Length == 0)
        {
            long suffix;
            if (!long.TryParse(right, out suffix) || suffix <= 0) return 416;
            from = Math.Max(0, length - suffix);
            to = length - 1;
        }
        else
        {
            if (!long.TryParse(left, out from)) return 416;
            if (right.Length == 0) to = length - 1;
            else if (!long.TryParse(right, out to)) return 416;
        }
        if (from < 0 || to < from || from >= length) return 416;
        if (to >= length) to = length - 1;
        start = from;
        count = to - from + 1;
        partial = true;
        return 206;
    }

    static void SendSiteEmpty(Stream stream, int code, string type, string body)
    {
        byte[] data = Encoding.UTF8.GetBytes(body ?? "");
        string head = SiteHead(code, type, data.Length, "", false);
        byte[] prefix = Encoding.ASCII.GetBytes(head);
        stream.Write(prefix, 0, prefix.Length);
        if (data.Length > 0) stream.Write(data, 0, data.Length);
    }

    static void SendSiteRangeFail(Stream stream, string type, long total)
    {
        string extra = "Content-Range: bytes */" + total + "\r\n";
        string head = SiteHead(416, type, 0, extra, true);
        byte[] prefix = Encoding.ASCII.GetBytes(head);
        stream.Write(prefix, 0, prefix.Length);
    }

    static void SendSiteFile(Stream stream, int code, string type, Stream file, long start, long count, long writeCount, bool partial, long total, bool video)
    {
        string extra = "";
        if (partial) extra += "Content-Range: bytes " + start + "-" + (start + count - 1) + "/" + total + "\r\n";
        string head = SiteHead(code, type, count, extra, video);
        byte[] prefix = Encoding.ASCII.GetBytes(head);
        stream.Write(prefix, 0, prefix.Length);
        if (writeCount <= 0) return;
        file.Seek(start, SeekOrigin.Begin);
        byte[] buf = new byte[65536];
        long left = writeCount;
        while (left > 0)
        {
            int n = file.Read(buf, 0, (int)Math.Min(buf.Length, left));
            if (n <= 0) break;
            stream.Write(buf, 0, n);
            left -= n;
        }
    }

    internal static int WsIntent(string method, string head)
    {
        if (head == null) head = "";
        string upgrade = HeaderValue(head, "upgrade");
        string connection = HeaderValue(head, "connection");
        string key = HeaderValue(head, "sec-websocket-key");
        string version = HeaderValue(head, "sec-websocket-version");
        bool wantWs = HasToken(upgrade, "websocket") || key.Length > 0 || version.Length > 0;
        if (upgrade.Length > 0 && !HasToken(upgrade, "websocket")) return -1;
        if (!wantWs) return 0;
        if (method != "GET") return -1;
        if (!HasToken(upgrade, "websocket")) return -1;
        if (!HasToken(connection, "upgrade")) return -1;
        if (version.Trim() != "13") return -1;
        if (!WsKeyOk(key)) return -1;
        return 1;
    }

    static string HeaderValue(string head, string name)
    {
        string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
        string last = "";
        string want = name + ":";
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Length >= want.Length && string.Compare(line, 0, want, 0, want.Length, StringComparison.OrdinalIgnoreCase) == 0)
                last = line.Substring(want.Length).Trim();
        }
        return last;
    }

    static bool HasToken(string raw, string want)
    {
        if (raw == null || raw.Length == 0) return false;
        string[] parts = raw.Split(',');
        for (int i = 0; i < parts.Length; i++)
        {
            if (string.Equals(parts[i].Trim(), want, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static bool WsKeyOk(string raw)
    {
        if (raw == null) return false;
        string t = raw.Trim();
        if (t.Length != 24) return false;
        if (!t.EndsWith("==", StringComparison.Ordinal)) return false;
        const string abc = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        for (int i = 0; i < 22; i++)
        {
            if (abc.IndexOf(t[i]) < 0) return false;
        }
        return true;
    }

    static int PortOf(string text)
    {
        if (text == null) return 0;
        int at = text.IndexOf("\"port\":", StringComparison.Ordinal);
        if (at < 0) return 0;
        int i = at + 7;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
        if (i >= text.Length || text[i] < '0' || text[i] > '9') return 0;
        long acc = 0;
        while (i < text.Length && text[i] >= '0' && text[i] <= '9')
        {
            acc = acc * 10 + (text[i] - '0');
            if (acc > 65535) return 0;
            i++;
        }
        if (acc < 1024) return 0;
        return (int)acc;
    }

    static bool TryWsHijack(Stream client, string head, string routeText)
    {
        int port = PortOf(routeText);
        if (port < 1024 || port > 65535) return false;
        if (HeaderField(head + "\r\n") == null) return false;
        TcpClient up = new TcpClient();
        try
        {
            up.NoDelay = true;
            up.ReceiveTimeout = 5000;
            up.SendTimeout = 5000;
            IAsyncResult wait = up.BeginConnect(IPAddress.Loopback, port, null, null);
            if (!wait.AsyncWaitHandle.WaitOne(5000)) return false;
            up.EndConnect(wait);
            NetworkStream us = up.GetStream();
            byte[] req = Encoding.ASCII.GetBytes(head + "\r\n\r\n");
            us.Write(req, 0, req.Length);
            byte[] buf = new byte[4096];
            int got = 0;
            int n = 0;
            while (got < 16384)
            {
                n = us.Read(buf, got, buf.Length - got);
                if (n <= 0) return false;
                got += n;
                if (HttpWire.HeaderEnd(buf, got) >= 0) break;
            }
            int hend = HttpWire.HeaderEnd(buf, got);
            if (hend < 0) return false;
            client.Write(buf, 0, got);
            int total = got;
            int turns = 0;
            while (turns < 64 && total <= 65536)
            {
                turns++;
                int fromClient = 0;
                try { fromClient = client.Read(buf, 0, buf.Length); }
                catch (IOException) { fromClient = 0; }
                if (fromClient > 0)
                {
                    us.Write(buf, 0, fromClient);
                    total += fromClient;
                }
                int fromUp = 0;
                try { fromUp = us.Read(buf, 0, buf.Length); }
                catch (IOException) { fromUp = 0; }
                if (fromUp > 0)
                {
                    client.Write(buf, 0, fromUp);
                    total += fromUp;
                }
                if (fromClient <= 0 && fromUp <= 0) break;
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            try { up.Close(); } catch (Exception) { }
        }
    }

    static string HeaderField(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        for (int i = 0; i < value.Length; i++)
        {
            char ch = value[i];
            if (ch == '\0') return null;
            if (ch == '\r' || ch == '\n')
            {
                if (ch == '\n') return null;
                if (i + 1 >= value.Length || value[i + 1] != '\n') return null;
                i++;
                if (i + 1 < value.Length && (value[i + 1] == ' ' || value[i + 1] == '\t')) return null;
            }
        }
        if (value.IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0) return null;
        return value;
    }

    static string SiteHead(int code, string type, long length, string extra, bool acceptRanges)
    {
        string typeSafe = HeaderField(type);
        string extraSafe = HeaderField(extra);
        if (typeSafe == null || extra != null && extraSafe == null || typeSafe.IndexOf('\r') >= 0 || typeSafe.IndexOf('\n') >= 0)
        {
            typeSafe = "text/plain; charset=utf-8";
            extraSafe = "";
            code = 500;
            length = 0;
        }
        if (extraSafe == null) extraSafe = "";
        return "HTTP/1.1 " + code + " " + ReasonOf(code) + "\r\n"
            + "Content-Type: " + typeSafe + "\r\n"
            + "Content-Length: " + length + "\r\n"
            + "Connection: close\r\n"
            + "X-Content-Type-Options: nosniff\r\n"
            + "Content-Security-Policy: default-src 'self'\r\n"
            + (acceptRanges ? "Accept-Ranges: bytes\r\n" : "")
            + extraSafe
            + "\r\n";
    }
}
