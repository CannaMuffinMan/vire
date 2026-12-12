using System.IO;
using System.Text.Json;
using Xunit;

public class RebuildUnauthSidecarContractTests
{
    [Fact]
    public void EdgeGuestMatchesRecordedHealth()
    {
        string root = DualMode.FindRoot();
        string guest = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "edge-go.vire"));
        string fail = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "edge-go-fail.vire"));
        string maint = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "edge-go-maintenance.vire"));
        Assert.Contains("path == \"/healthz\"", guest);
        Assert.Contains("ok", guest);
        Assert.DoesNotContain("maintenance_mode", fail);
        Assert.Contains("maintenance_mode", maint);

        string sidecar = File.ReadAllText(Path.Combine(root, "tools", "rebuild-unauth-sidecar-diff.sh"));
        Assert.Contains("edge-go.vire", sidecar);
        Assert.Contains("edge-go-maintenance.vire", sidecar);
        Assert.True(File.Exists(Path.Combine(root, "tests", "rebuild", "contracts", "edge-go", "BLOCKED.md")));

        string health = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "contracts", "edge-go", "healthz.json"));
        using JsonDocument doc = JsonDocument.Parse(health);
        Assert.Equal(200, doc.RootElement.GetProperty("cases")[0].GetProperty("status").GetInt32());
        string ctype = doc.RootElement.GetProperty("cases")[0].GetProperty("headers").GetProperty("content-type").GetString();
        Assert.Equal("text/plain", ctype);
        Assert.DoesNotContain("charset", ctype);
    }
}
