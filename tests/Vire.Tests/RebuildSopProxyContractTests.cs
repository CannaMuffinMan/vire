using System.IO;
using Xunit;

public class RebuildSopProxyContractTests
{
    [Fact]
    public void SopCookieAndLoopbackProxyStayGeneric()
    {
        string root = DualMode.FindRoot();
        string sop = File.ReadAllText(Path.Combine(root, "src", "sop-cookie.vire"));
        Assert.Contains("define sop_issue", sop);
        Assert.Contains("define sop_verify", sop);
        Assert.Contains("ct_eq", sop);
        Assert.Contains("sop_authenticated", sop);
        Assert.DoesNotContain("AUTH_COOKIE_SECRET", sop);

        string guest = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "landing-sop.vire"));
        Assert.Contains("sop_verify", guest);
        Assert.Contains("method, path, body, head", guest);
        Assert.Contains("sop_from_header", guest);
        string landingProxy = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "landing-proxy.vire"));
        Assert.Contains("/api/upstream/echo", landingProxy);
        Assert.Contains("/api/gateway-down", landingProxy);

        string edge = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "edge-go.vire"));
        Assert.Contains("/healthz", edge);
        Assert.Contains("www.fixture.test", edge);
        Assert.Contains("127.0.0.1", edge);

        string fail = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "sop-fail.vire"));
        Assert.Contains("not gated", fail);
        Assert.Contains("not proxied", fail);
        Assert.True(File.Exists(Path.Combine(root, "tests", "rebuild", "contracts", "edge-go.json")));
    }
}
