using System.IO;
using System.Text.Json;
using Xunit;

public class RebuildLandingContractTests
{
    [Fact]
    public void LocationAndHtmlRuntimeStayCovered()
    {
        string root = DualMode.FindRoot();
        string net = File.ReadAllText(Path.Combine(root, "src", "rt-net.vire"));
        Assert.Contains("txt_hdrs_html", net);
        Assert.Contains("emitLandingHttp", net);
        Assert.Contains("txt_hdrs_auth", net);
        string listen = File.ReadAllText(Path.Combine(root, "VireListen.cs"));
        Assert.Contains("text/html; charset=utf-8", listen);
        Assert.Contains("ExtraHeadersOf", listen);
        Assert.Contains("data_held", listen);
        Assert.Contains("307", listen);

        string guest = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "location-field-go.vire"));
        Assert.Contains("location", guest);
        string json = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "contracts", "location-field-go.json"));
        using JsonDocument doc = JsonDocument.Parse(json);
        int redirects = 0;
        int bare = 0;
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            Assert.Equal(307, c.GetProperty("status").GetInt32());
            if (c.TryGetProperty("noLocation", out JsonElement no) && no.GetBoolean())
                bare++;
            else
            {
                redirects++;
                Assert.False(string.IsNullOrEmpty(c.GetProperty("headers").GetProperty("location").GetString()));
            }
        }
        Assert.True(redirects >= 3);
        Assert.Equal(1, bare);
        Assert.True(File.Exists(Path.Combine(root, "tools", "portal-location-diff.sh")));
        Assert.True(File.Exists(Path.Combine(root, "tools", "portal-location-windows.ps1")));
    }
}
