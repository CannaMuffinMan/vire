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
        DualMode.Proc run = DualMode.RunVire(root, new string[] { "sec-os-prove.vire" }, root);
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
}
