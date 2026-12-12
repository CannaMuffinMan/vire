using System.IO;
using Xunit;

public class RebuildPortalContractTests
{
    [Fact]
    public void StaticPathsRejectDotDotAndMapIndex()
    {
        string root = DualMode.FindRoot();
        string lib = File.ReadAllText(Path.Combine(root, "src", "dist-static.vire"));
        string src = string.Join("\n", new string[]
        {
            "use \"dist-static.vire\"",
            "define main",
            "  if dist_has_bad with \"/a/../b\"",
            "    say \"bad\"",
            "  else",
            "    say \"ok\"",
            "  end",
            "  say (dist_rel with \"/\")",
            "  say (dist_rel with \"/about\")",
            "  let escaped be dist_rel with \"/a/../b\"",
            "  if escaped == none",
            "    say \"none\"",
            "  else",
            "    say escaped",
            "  end",
            "end",
            ""
        });
        DualMode.DualRun both = DualMode.RunSource(src, new string[] { "dist-static.vire", lib });
        Assert.True(both.Matched, both.InterpOut + both.CompOut + both.InterpErr + both.CompErr);
        Assert.Equal(0, both.InterpCode);
        Assert.Equal("bad\nindex.html\nabout.html\nnone\n", DualMode.Norm(both.InterpOut));

        string listen = File.ReadAllText(Path.Combine(root, "VireListen.cs"));
        Assert.Contains("405", listen);
        Assert.Contains("txt_st405", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
        string jwt = File.ReadAllText(Path.Combine(root, "src", "portal-jwt.vire"));
        Assert.Contains("jwt_hs256_verify", jwt);
        Assert.DoesNotContain("JWT_SECRET", jwt);
        Assert.Contains("cookie_line_end", File.ReadAllText(Path.Combine(root, "src", "rt-crypto.vire")));
        Assert.True(File.Exists(Path.Combine(root, "data", "rebuild-dist", "index.html")));
        Assert.Contains("GuestArgsFromCommandLine", File.ReadAllText(Path.Combine(root, "Vire.cs")));
        Assert.Contains("GetFileName(program)", File.ReadAllText(Path.Combine(root, "Vire.cs")));
    }
}
