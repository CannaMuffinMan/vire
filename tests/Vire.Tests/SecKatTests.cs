using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Xunit;

public class SecKatTests
{
    [Fact]
    public void Sha512AndHmacMatchNistAndRfc4231()
    {
        string root = DualMode.FindRoot();
        DualMode.Proc run = DualMode.RunVire(root, new string[] { "sec-sha-prove.vire" }, root);
        Assert.True(run.Code == 0, run.Err + run.Out);
        string norm = DualMode.Norm(run.Out);
        Assert.Contains("FIPS 180-4 empty PASS", norm);
        Assert.Contains("FIPS 180-4 abc PASS", norm);
        Assert.Contains("RFC 4231 case 1 PASS", norm);
        Assert.Contains("SHA512 PROVE pass", norm);
    }

    [Fact]
    public void Ed25519MatchesRfc8032AndRejectsTamper()
    {
        string root = DualMode.FindRoot();
        DualMode.Proc run = DualMode.RunVire(root, new string[] { "sec-ed-prove.vire" }, root);
        Assert.True(run.Code == 0, run.Err + run.Out);
        string norm = DualMode.Norm(run.Out);
        Assert.Contains("RFC 8032 sign PASS", norm);
        Assert.Contains("RFC 8032 verify PASS", norm);
        Assert.Contains("RFC 8032 vector 2 PASS", norm);
        Assert.Contains("tamper PASS", norm);
        Assert.Contains("ED25519 PROVE pass", norm);
    }

    [Fact]
    public void GuardPrimitivesRejectReplayTrailAndTruncation()
    {
        string root = DualMode.FindRoot();
        DualMode.Proc run = DualMode.RunVire(root, new string[] { "sec-guard-prove.vire" }, root);
        Assert.True(run.Code == 0, run.Err + run.Out);
        Assert.Contains("GUARD PROVE pass", DualMode.Norm(run.Out));
    }

    [Fact]
    public void OsRandomReturnsDistinctBytes()
    {
        string root = DualMode.FindRoot();
        DualMode.Proc run = DualMode.RunVire(root, new string[] { "samples/sec-os-prove.vire" }, root);
        Assert.True(run.Code == 0, run.Err + run.Out);
        Assert.Contains("OS RANDOM pass", DualMode.Norm(run.Out));
    }

    [Fact]
    public void ScramNonceIsNotAFunctionOfTheNames()
    {
        string root = DualMode.FindRoot();
        DualMode.Proc run = DualMode.RunVire(root, new string[] { "sec-pg-prove.vire" }, root);
        Assert.True(run.Code == 0, run.Err + run.Out);
        Assert.Contains("PG NONCE pass", DualMode.Norm(run.Out));
    }

    [Fact]
    public void CidMatchesIpldVectorsAndRefusesABadGateway()
    {
        string root = DualMode.FindRoot();
        DualMode.Proc run = DualMode.RunVire(root, new string[] { "sec-cid-prove.vire" }, root);
        Assert.True(run.Code == 0, run.Err + run.Out);
        Assert.Contains("CID PROVE pass", DualMode.Norm(run.Out));
        DualMode.Proc floats = DualMode.RunVire(root, new string[] { "sec-cid-float-prove.vire" }, root);
        Assert.True(floats.Code == 0, floats.Err + floats.Out);
        Assert.Contains("CID FLOAT pass", DualMode.Norm(floats.Out));
    }

    [Fact]
    public void CidFetchDropsBytesWhenTheHashDoesNotMatch()
    {
        int port = PortGuard.GetFreeLoopbackPort();
        TcpListener listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        PortGuard.AssertAllowedPort(((IPEndPoint)listener.LocalEndpoint).Port);
        port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Thread server = new Thread(() => ServeRaw(listener));
        server.IsBackground = true;
        server.Start();
        string previous = Environment.GetEnvironmentVariable("VIRE_CID_URL");
        StringWriter sink = new StringWriter();
        TextWriter stdout = Console.Out;
        try
        {
            VireNet.IsTestOrigin = host => host == "ssrf.test.vire";
            VireNet.ResolveHost = host => new IPAddress[] { IPAddress.Parse("127.0.0.1") };
            Environment.SetEnvironmentVariable("VIRE_CID_URL", "http://ssrf.test.vire:" + port + "/block");
            string root = DualMode.FindRoot();
            Dictionary<string, Func> funcs = Program.Load(Path.Combine(root, "sec-cid-fetch-prove.vire"), root, new HashSet<string>());
            Machine machine = new Machine(funcs, root);
            machine.UseBudget(5000000);
            Console.SetOut(sink);
            machine.Run();
        }
        finally
        {
            Console.SetOut(stdout);
            Environment.SetEnvironmentVariable("VIRE_CID_URL", previous);
            VireNet.ResetHooks();
            listener.Stop();
            server.Join(1000);
        }
        Assert.Contains("CID FETCH pass", sink.ToString());
    }

    static void ServeRaw(TcpListener listener)
    {
        byte[] body = new byte[] { 0, 255, 1 };
        byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 3\r\nConnection: close\r\n\r\n");
        for (int i = 0; i < 4; i++)
        {
            try
            {
                using (TcpClient client = listener.AcceptTcpClient())
                using (NetworkStream stream = client.GetStream())
                {
                    byte[] buf = new byte[1024];
                    while (stream.Read(buf, 0, buf.Length) > 0 && stream.DataAvailable) { }
                    stream.Write(head, 0, head.Length);
                    stream.Write(body, 0, body.Length);
                    stream.Flush();
                }
            }
            catch (Exception) { return; }
        }
    }
}
