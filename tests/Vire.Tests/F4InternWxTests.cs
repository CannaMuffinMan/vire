using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Xunit;

public class F4InternWxTests
{
    const string BeforeSha = "8536c95071e79338315182d742d17497b017db2b";
    static readonly byte[] InternA = new byte[] { 1, 0, 0, 0, 0, 0, 0, 0, (byte)'A', 0, 0, 0, 0, 0, 0, 0 };

    [Fact]
    public void InternTabWasInRwDataOnPeCompactThenLivesInRxText()
    {
        string root = DualMode.FindRoot();
        string old = GitShow(root, BeforeSha + ":src/rt.vire");
        int oldIntern = old.IndexOf("pin with labels, \"intern_tab\"", StringComparison.Ordinal);
        int oldFrame = old.IndexOf("pin with labels, \"frame_base\"", StringComparison.Ordinal);
        Assert.True(oldIntern > oldFrame, "fail-before intern_tab after frame_base on " + BeforeSha);
        Console.WriteLine("f4_intern_fail_before intern_after_frame_base sha=" + BeforeSha);

        string rt = File.ReadAllText(Path.Combine(root, "src", "rt.vire"));
        int intern = rt.IndexOf("pin with labels, \"intern_tab\"", StringComparison.Ordinal);
        int frame = rt.IndexOf("pin with labels, \"frame_base\"", StringComparison.Ordinal);
        Assert.True(intern >= 0 && intern < frame, "pass-after intern_tab before frame_base");
        Console.WriteLine("f4_intern_pass_after intern_before_frame_base");

        string more = File.ReadAllText(Path.Combine(root, "src", "rt-more-emit.vire"));
        int ok = more.IndexOf("pin with labels, \"path_ok\"", StringComparison.Ordinal);
        string slice = more.Substring(ok, 900);
        Assert.Contains("rt_alloc", slice);
        Assert.Contains("rt_memcpy", slice);

        string ps1 = File.ReadAllText(Path.Combine(root, "tools", "native-sec-windows.ps1"));
        Assert.Contains("f4_intern_tab_vq FAIL_BEFORE", ps1);
        Assert.Contains("f4_intern_tab_vq PASS_AFTER", ps1);
        Assert.Contains("VirtualQueryEx", ps1);
        Assert.Contains("8536c95071e79338315182d742d17497b017db2b", ps1);
        Assert.Contains("PAGE_EXECUTE_READ", ps1);
    }

    [Fact]
    public void InternBytesSitInNonWritablePeSectionAndWxHolds()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "f4-intern-wx", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(
                Path.Combine(root, "tests", "native", "intern-chars.vire"),
                Path.Combine(work, "intern-chars.vire"));
            string srcRel = ("data/f4-intern-wx/" + Path.GetFileName(work) + "/intern-chars.vire").Replace('\\', '/');
            string hexRel = ("data/f4-intern-wx/" + Path.GetFileName(work) + "/intern-chars.hex").Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", srcRel, hexRel, "pe" },
                root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] pe = HexToBytes(File.ReadAllText(Path.Combine(root, hexRel.Replace('/', Path.DirectorySeparatorChar))).Trim());
            Assert.Equal((byte)'M', pe[0]);
            Assert.Equal((byte)'Z', pe[1]);
            int internOff = IndexOf(pe, InternA);
            Assert.True(internOff >= 0, "intern A cell missing");
            int e = BitConverter.ToInt32(pe, 0x3c);
            ushort nsec = BitConverter.ToUInt16(pe, e + 6);
            ushort soh = BitConverter.ToUInt16(pe, e + 20);
            int sec = e + 24 + soh;
            uint internChars = 0;
            string internName = "";
            uint textChars = 0;
            uint dataChars = 0;
            for (int i = 0; i < nsec; i++)
            {
                int off = sec + i * 40;
                string name = SectionName(pe, off);
                uint chars = BitConverter.ToUInt32(pe, off + 36);
                int rp = BitConverter.ToInt32(pe, off + 20);
                int rs = BitConverter.ToInt32(pe, off + 16);
                if (name == ".text") textChars = chars;
                if (name == ".data") dataChars = chars;
                if (internOff >= rp && internOff < rp + rs)
                {
                    internChars = chars;
                    internName = name;
                }
            }
            Console.WriteLine("f4_wx_probe intern_section=" + internName + " ch=" + internChars.ToString("X8", CultureInfo.InvariantCulture));
            Assert.Equal(".text", internName);
            Assert.Equal(0x60000020u, internChars);
            Assert.Equal(0, (int)(internChars & 0x80000000));
            Assert.Equal(0x60000020u, textChars);
            Assert.Equal(0xC0000040u, dataChars);
            Assert.Equal(0, (int)(textChars & 0x80000000));
            Assert.Equal(0, (int)(dataChars & 0x20000000));
            Console.WriteLine("f4_wx_probe text_rx data_rw intern_not_writable");
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static string GitShow(string root, string spec)
    {
        var info = new ProcessStartInfo
        {
            FileName = "git",
            Arguments = "show " + spec,
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using Process proc = Process.Start(info);
        string body = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30000);
        Assert.Equal(0, proc.ExitCode);
        return body;
    }

    static string SectionName(byte[] pe, int off)
    {
        char[] buf = new char[8];
        int n = 0;
        while (n < 8 && pe[off + n] != 0)
        {
            buf[n] = (char)pe[off + n];
            n++;
        }
        return new string(buf, 0, n);
    }

    static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i <= hay.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }

    static byte[] HexToBytes(string hex)
    {
        byte[] buf = new byte[hex.Length / 2];
        for (int i = 0; i < buf.Length; i++)
            buf[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return buf;
    }
}
