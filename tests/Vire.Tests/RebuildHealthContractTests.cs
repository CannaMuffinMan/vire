using System.IO;
using System.Text.Json;
using Xunit;

public class RebuildHealthContractTests
{
    [Fact]
    public void RecordedListenHealthMatchesGuestSource()
    {
        string root = DualMode.FindRoot();
        string guest = File.ReadAllText(Path.Combine(root, "samples/guest-health.vire"));
        string fail = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "fail-before-health.vire"));
        string net = File.ReadAllText(Path.Combine(root, "src", "rt-net.vire"));
        Assert.Contains("rt_net_statusof", net);
        Assert.Contains("StatusOf", net);

        string json = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "contracts", "listen-health.json"));
        using JsonDocument doc = JsonDocument.Parse(json);
        int n = 0;
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            n++;
            string path = c.GetProperty("path").GetString();
            string body = c.GetProperty("body").GetString();
            int status = c.GetProperty("status").GetInt32();
            if (status == 200)
            {
                Assert.Contains("path == \"" + path + "\"", guest);
                Assert.Contains(body.Replace("\"", "\\\""), guest);
            }
            else
            {
                Assert.Equal(404, status);
                Assert.Contains("status\\\":404", guest);
            }
        }
        Assert.Equal(2, n);
        Assert.DoesNotContain("service\\\":\\\"demo\\\"", fail);
        Assert.Contains("service\\\":\\\"demo\\\"", guest);
        Assert.True(File.Exists(Path.Combine(root, "tools", "rebuild-health-diff.sh")));
    }
}
