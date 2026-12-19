using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

static class VireDns
{
    internal const int MaxPacket = 512;
    internal const int MaxHops = 16;
    internal const int MaxName = 255;
    internal const int MaxAnswers = 32;
    internal const int TimeoutMs = 3000;
    internal const int TypeA = 1;
    internal const int TypeAaaa = 28;
    internal const int ClassIn = 1;
    const int KindRetry = 0;
    const int KindFail = 1;
    const int KindAddr = 2;
    const int KindNx = 3;
    const int KindCname = 4;

    internal static Func<string, List<string>> LookupHook;

    internal static void ResetHooks()
    {
        LookupHook = null;
    }

    internal static List<string> ResolveHost(string host, int line, int column)
    {
        if (LookupHook != null) return LookupHook(host);
        return Lookup(host, line, column);
    }

    internal static List<string> Lookup(string host, int line, int column)
    {
        if (!HostOk(host))
            throw new VireError("that name is not valid", line, column);
        List<string> found = new List<string>();
        AddHosts(found, host, ReadOsHosts());
        if (found.Count > 0) return found;
        IPEndPoint[] servers = Nameservers();
        if (servers.Length == 0)
            throw new VireError("could not resolve", line, column);
        IPEndPoint server = servers[0];
        string name = host;
        List<string> seen = new List<string>();
        for (int hop = 0; hop < 5; hop++)
        {
            if (Seen(seen, name))
                throw new VireError("could not resolve", line, column);
            seen.Add(name);
            found.Clear();
            string cname = null;
            for (int qi = 0; qi < 2; qi++)
            {
                int qtype = qi == 0 ? TypeA : TypeAaaa;
                int kind = Ask(server, name, qtype, found, ref cname);
                if (kind == KindNx)
                    throw new VireError("no such name", line, column);
            }
            if (found.Count > 0) return found;
            if (string.IsNullOrEmpty(cname) || hop == 4)
                throw new VireError("could not resolve", line, column);
            name = cname;
        }
        throw new VireError("could not resolve", line, column);
    }

    static bool Seen(List<string> seen, string name)
    {
        for (int i = 0; i < seen.Count; i++)
        {
            if (string.Equals(seen[i], name, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    static int Ask(IPEndPoint server, string name, int qtype, List<string> found, ref string cname)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            int id = NewId();
            byte[] query = BuildQuery(name, id, qtype);
            if (query == null) return KindFail;
            byte[] ans = ExchangeUdp(server, query);
            if (ans == null) continue;
            List<string> extra = new List<string>();
            string cn = null;
            int kind = Consume(ans, id, qtype, name, extra, ref cn);
            if (kind == KindRetry) continue;
            if (kind == KindAddr || kind == KindCname)
            {
                for (int i = 0; i < extra.Count && found.Count < MaxAnswers; i++)
                    found.Add(extra[i]);
                if (cn != null && cname == null) cname = cn;
            }
            return kind;
        }
        return KindFail;
    }

    static bool NameEq(string left, string right)
    {
        return left != null && right != null && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    sealed class DnsRr
    {
        public string Owner;
        public int Typ;
        public int Cls;
        public int Data;
        public int Rdlen;
    }

    static bool ReadQuestion(byte[] pkt, int len, string wantName, int wantType, out string qname, out int off)
    {
        qname = null;
        off = -1;
        int end;
        string got = ReadName(pkt, len, 12, out end);
        if (got == null || end < 0 || end > len - 4) return false;
        int typ = (pkt[end] << 8) | pkt[end + 1];
        int cls = (pkt[end + 2] << 8) | pkt[end + 3];
        if (cls != ClassIn || typ != wantType) return false;
        if (wantName != null && !NameEq(got, wantName)) return false;
        qname = got;
        off = end + 4;
        return true;
    }

    static bool ReadAnswers(byte[] pkt, int len, int off, int count, List<DnsRr> into)
    {
        int n = 0;
        while (n < count)
        {
            int end;
            string owner = ReadName(pkt, len, off, out end);
            if (owner == null || end < 0 || end > len - 10) return false;
            int rdlen = (pkt[end + 8] << 8) | pkt[end + 9];
            int data = end + 10;
            if (rdlen < 0 || data > len - rdlen) return false;
            DnsRr rr = new DnsRr();
            rr.Owner = owner;
            rr.Typ = (pkt[end] << 8) | pkt[end + 1];
            rr.Cls = (pkt[end + 2] << 8) | pkt[end + 3];
            rr.Data = data;
            rr.Rdlen = rdlen;
            into.Add(rr);
            off = data + rdlen;
            n++;
        }
        return true;
    }

    static int AcceptAnswers(byte[] pkt, int len, List<DnsRr> rrs, int qtype, string qname, List<string> into, ref string cname)
    {
        for (int i = 0; i < rrs.Count; i++)
        {
            DnsRr rr = rrs[i];
            if (rr.Cls != ClassIn || rr.Typ != 5) continue;
            if (!NameEq(rr.Owner, qname)) return -1;
            if (cname != null) return -1;
            int endOff;
            string cn = ReadName(pkt, len, rr.Data, out endOff);
            if (cn == null || endOff < rr.Data || endOff > rr.Data + rr.Rdlen) return -1;
            cname = cn;
        }
        List<string> add = new List<string>();
        for (int i = 0; i < rrs.Count; i++)
        {
            DnsRr rr = rrs[i];
            if (rr.Cls != ClassIn || rr.Typ != qtype) continue;
            bool ownerOk = NameEq(rr.Owner, qname) || (cname != null && NameEq(rr.Owner, cname));
            if (!ownerOk) return -1;
            string addr = FormatRdata(pkt, rr.Data, rr.Rdlen, rr.Typ);
            if (addr != null && add.Count < MaxAnswers) add.Add(addr);
        }
        for (int i = 0; i < add.Count && into.Count < MaxAnswers; i++) into.Add(add[i]);
        if (add.Count > 0) return KindAddr;
        if (cname != null) return KindCname;
        return KindFail;
    }

    static int Consume(byte[] pkt, int wantId, int qtype, string name, List<string> into, ref string cname)
    {
        int len = pkt.Length;
        if (len < 12 || len > MaxPacket) return KindRetry;
        int id = (pkt[0] << 8) | pkt[1];
        if (id != wantId) return KindRetry;
        int flags = (pkt[2] << 8) | pkt[3];
        if ((flags & 0x8000) == 0) return KindRetry;
        if ((flags & 0x7A00) != 0) return KindRetry;
        string qname;
        int off;
        if (!ReadQuestion(pkt, len, name, qtype, out qname, out off)) return KindFail;
        int rcode = flags & 0x000F;
        if (rcode == 3) return qtype == TypeA ? KindNx : KindFail;
        if (rcode != 0) return KindFail;
        int qd = (pkt[4] << 8) | pkt[5];
        int an = (pkt[6] << 8) | pkt[7];
        if (qd != 1 || an < 0 || an > MaxAnswers) return KindRetry;
        List<DnsRr> rrs = new List<DnsRr>();
        if (!ReadAnswers(pkt, len, off, an, rrs)) return KindRetry;
        int kind = AcceptAnswers(pkt, len, rrs, qtype, qname, into, ref cname);
        if (kind < 0) return KindFail;
        return kind;
    }

    internal static string ReadName(byte[] pkt, int len, int off, out int endOff)
    {
        endOff = -1;
        if (pkt == null || len < 0 || len > pkt.Length || off < 0 || off >= len) return null;
        StringBuilder sb = new StringBuilder();
        int hops = 0;
        int pos = off;
        int jumped = 0;
        int end = off;
        while (true)
        {
            if (pos < 0 || pos >= len) return null;
            int b = pkt[pos];
            pos++;
            if (b == 0)
            {
                if (jumped == 0) end = pos;
                break;
            }
            if ((b & 0xC0) == 0xC0)
            {
                if (pos >= len) return null;
                int ptr = ((b & 0x3F) << 8) | pkt[pos];
                pos++;
                hops++;
                if (hops > MaxHops || ptr < 0 || ptr >= len) return null;
                if (jumped == 0)
                {
                    end = pos;
                    jumped = 1;
                }
                pos = ptr;
                continue;
            }
            if ((b & 0xC0) != 0 || b > 63) return null;
            if (pos > len - b) return null;
            if (sb.Length > 0) sb.Append('.');
            if (sb.Length + b > MaxName) return null;
            for (int i = 0; i < b; i++)
            {
                int ch = pkt[pos + i];
                bool ok = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-' || ch == '_';
                if (!ok) return null;
                sb.Append((char)ch);
            }
            pos += b;
        }
        if (sb.Length == 0 || sb.Length > MaxName) return null;
        endOff = end;
        return sb.ToString();
    }

    internal static bool HostOk(string host)
    {
        if (string.IsNullOrEmpty(host) || host.Length > MaxName) return false;
        if (host[0] == '.' || host[host.Length - 1] == '.') return false;
        int lab = 0;
        for (int i = 0; i < host.Length; i++)
        {
            char c = host[i];
            if (c == '.')
            {
                if (lab == 0 || lab > 63) return false;
                lab = 0;
                continue;
            }
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-';
            if (!ok) return false;
            lab++;
        }
        return lab > 0 && lab <= 63;
    }

    internal static int NewId()
    {
        byte[] b = new byte[2];
        RandomNumberGenerator.Fill(b);
        int id = (b[0] << 8) | b[1];
        if (id == 0) id = 1;
        return id;
    }

    static int Qid(byte[] q)
    {
        if (q == null || q.Length < 2) return 0;
        return (q[0] << 8) | q[1];
    }

    internal static byte[] BuildQuery(string host, int id, int qtype)
    {
        byte[] pkt = new byte[MaxPacket];
        pkt[0] = (byte)((id >> 8) & 255);
        pkt[1] = (byte)(id & 255);
        pkt[2] = 1;
        pkt[3] = 0;
        pkt[4] = 0;
        pkt[5] = 1;
        int off = 12;
        string[] labs = host.Split('.');
        for (int i = 0; i < labs.Length; i++)
        {
            string lab = labs[i];
            if (lab.Length == 0 || lab.Length > 63) return null;
            if (off + 1 + lab.Length + 5 > MaxPacket) return null;
            pkt[off] = (byte)lab.Length;
            off++;
            for (int k = 0; k < lab.Length; k++)
                pkt[off++] = (byte)lab[k];
        }
        pkt[off++] = 0;
        pkt[off++] = (byte)((qtype >> 8) & 255);
        pkt[off++] = (byte)(qtype & 255);
        pkt[off++] = 0;
        pkt[off++] = 1;
        byte[] outp = new byte[off];
        Buffer.BlockCopy(pkt, 0, outp, 0, off);
        return outp;
    }

    internal static int SkipName(byte[] pkt, int len, int off)
    {
        int hops;
        return SkipName(pkt, len, off, out hops);
    }

    internal static int SkipName(byte[] pkt, int len, int off, out int hops)
    {
        hops = 0;
        if (pkt == null || len < 0 || len > pkt.Length) return -1;
        if (off < 0 || off >= len) return -1;
        int pos = off;
        int jumped = 0;
        int endOff = off;
        int name = 0;
        while (true)
        {
            if (pos < 0 || pos >= len) return -1;
            int b = pkt[pos];
            pos++;
            if (b == 0)
            {
                if (jumped == 0) endOff = pos;
                break;
            }
            if ((b & 0xC0) == 0xC0)
            {
                if (pos >= len) return -1;
                int ptr = ((b & 0x3F) << 8) | pkt[pos];
                pos++;
                hops++;
                if (hops > MaxHops) return -1;
                if (ptr < 0 || ptr >= len) return -1;
                if (jumped == 0)
                {
                    endOff = pos;
                    jumped = 1;
                }
                pos = ptr;
                continue;
            }
            if ((b & 0xC0) != 0) return -1;
            name += b + 1;
            if (name > MaxName) return -1;
            if (b > 63) return -1;
            if (pos > len - b) return -1;
            pos += b;
        }
        return jumped != 0 ? endOff : pos;
    }

    internal static bool ParseResponse(byte[] pkt, int len, int wantId, int wantType, List<string> into)
    {
        return ParseResponse(pkt, len, wantId, wantType, into, null);
    }

    internal static bool ParseResponse(byte[] pkt, int len, int wantId, int wantType, List<string> into, string wantName)
    {
        if (pkt == null || into == null) return false;
        if (len < 12 || len > pkt.Length || len > MaxPacket) return false;
        int id = (pkt[0] << 8) | pkt[1];
        if (id != wantId) return false;
        int flags = (pkt[2] << 8) | pkt[3];
        if ((flags & 0x8000) == 0) return false;
        if ((flags & 0x7A00) != 0) return false;
        if ((flags & 0x000F) != 0) return false;
        int qd = (pkt[4] << 8) | pkt[5];
        int an = (pkt[6] << 8) | pkt[7];
        if (qd != 1) return false;
        if (an < 0 || an > MaxAnswers) return false;
        string qname;
        int off;
        if (!ReadQuestion(pkt, len, wantName, wantType, out qname, out off)) return false;
        List<DnsRr> rrs = new List<DnsRr>();
        if (!ReadAnswers(pkt, len, off, an, rrs)) return false;
        string cname = null;
        int kind = AcceptAnswers(pkt, len, rrs, wantType, qname, into, ref cname);
        return kind >= 0;
    }

    static string FormatRdata(byte[] pkt, int off, int rdlen, int typ)
    {
        if (typ == TypeA)
        {
            if (rdlen != 4) return null;
            return pkt[off] + "." + pkt[off + 1] + "." + pkt[off + 2] + "." + pkt[off + 3];
        }
        if (typ == TypeAaaa)
        {
            if (rdlen != 16) return null;
            StringBuilder sb = new StringBuilder(39);
            for (int i = 0; i < 16; i += 2)
            {
                if (i > 0) sb.Append(':');
                sb.Append(((pkt[off + i] << 8) | pkt[off + i + 1]).ToString("x"));
            }
            return sb.ToString();
        }
        return null;
    }

    internal static void AddHosts(List<string> found, string host, string text)
    {
        if (string.IsNullOrEmpty(text) || found == null) return;
        string want = host.ToLowerInvariant();
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line.Substring(0, hash);
            line = line.Trim();
            if (line.Length == 0) continue;
            string[] parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            for (int n = 1; n < parts.Length; n++)
            {
                if (parts[n].ToLowerInvariant() == want)
                {
                    if (found.Count < MaxAnswers) found.Add(parts[0]);
                    break;
                }
            }
        }
    }

    internal static IPEndPoint[] ParseResolv(string text)
    {
        List<IPEndPoint> list = new List<IPEndPoint>();
        if (string.IsNullOrEmpty(text)) return list.ToArray();
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length < 11) continue;
            if (!line.StartsWith("nameserver", StringComparison.Ordinal)) continue;
            string rest = line.Substring(10).Trim();
            IPAddress ip;
            if (!IPAddress.TryParse(rest, out ip)) continue;
            list.Add(new IPEndPoint(ip, 53));
        }
        return list.ToArray();
    }

    static string ReadOsHosts()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts"));
            return File.ReadAllText("/etc/hosts");
        }
        catch (Exception)
        {
            return "";
        }
    }

    static IPEndPoint[] Nameservers()
    {
        string env = Environment.GetEnvironmentVariable("VIRE_DNS");
        if (!string.IsNullOrEmpty(env))
        {
            int colon = env.LastIndexOf(':');
            if (colon > 0)
            {
                IPAddress ip;
                int port;
                if (IPAddress.TryParse(env.Substring(0, colon), out ip) && int.TryParse(env.Substring(colon + 1), out port)
                    && port >= 1 && port <= 65535)
                    return new IPEndPoint[] { new IPEndPoint(ip, port) };
            }
        }
        try
        {
            if (OperatingSystem.IsWindows())
            {
                IPEndPoint win = FirstAdapterDns();
                if (win != null) return new IPEndPoint[] { win };
            }
            else
            {
                IPEndPoint[] file = ParseResolv(File.ReadAllText("/etc/resolv.conf"));
                for (int i = 0; i < file.Length; i++)
                {
                    if (file[i].Address.AddressFamily == AddressFamily.InterNetwork)
                        return new IPEndPoint[] { file[i] };
                }
            }
        }
        catch (Exception) { }
        return new IPEndPoint[0];
    }

    static IPEndPoint FirstAdapterDns()
    {
        NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
        for (int i = 0; i < nics.Length; i++)
        {
            IPAddressCollection addrs = nics[i].GetIPProperties().DnsAddresses;
            foreach (IPAddress addr in addrs)
            {
                if (addr.AddressFamily == AddressFamily.InterNetwork)
                    return new IPEndPoint(addr, 53);
            }
        }
        return null;
    }

    static byte[] ExchangeUdp(IPEndPoint server, byte[] query)
    {
        if (query == null || server == null) return null;
        using (Socket sock = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
        {
            try
            {
                sock.ReceiveTimeout = TimeoutMs;
                sock.SendTimeout = TimeoutMs;
                IPAddress local = IPAddress.Any;
                if (server.AddressFamily == AddressFamily.InterNetworkV6)
                    local = IPAddress.IsLoopback(server.Address) ? IPAddress.IPv6Loopback : IPAddress.IPv6Any;
                else if (IPAddress.IsLoopback(server.Address))
                    local = IPAddress.Loopback;
                sock.Bind(new IPEndPoint(local, 0));
                sock.Connect(server);
                if (sock.Send(query) != query.Length) return null;
                byte[] buf = new byte[MaxPacket];
                int n = sock.Receive(buf);
                if (n <= 0 || n > MaxPacket) return null;
                byte[] got = new byte[n];
                Buffer.BlockCopy(buf, 0, got, 0, n);
                return got;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
