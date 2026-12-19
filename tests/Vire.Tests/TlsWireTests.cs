using System;
using Xunit;

public class TlsWireTests
{
    [Fact]
    public void TruncatedAndOversizedRecordsFailClosed()
    {
        int type, ver, rec;
        Assert.Equal(-1, TlsWire.ParseRecord(Array.Empty<byte>(), 0, out type, out ver, out rec));
        Assert.Equal(-1, TlsWire.ParseRecord(new byte[] { 22, 3, 3, 0, 10 }, 5, out type, out ver, out rec));
        byte[] hello = new byte[] { 22, 3, 3, 0, 4, 1, 0, 0, 0 };
        Assert.Equal(5, TlsWire.ParseRecord(hello, hello.Length, out type, out ver, out rec));
        Assert.Equal(22, type);
        Assert.Equal(4, rec);
        int hsType, hsLen;
        Assert.Equal(4, TlsWire.ParseHandshake(hello, 5, rec, out hsType, out hsLen));
        Assert.Equal(1, hsType);
        Assert.Equal(0, hsLen);
        byte[] huge = new byte[] { 22, 3, 3, 0x48, 0x01 };
        Assert.Equal(-1, TlsWire.ParseRecord(huge, 5, out type, out ver, out rec));
        byte[] badType = new byte[] { 19, 3, 3, 0, 0 };
        Assert.Equal(-1, TlsWire.ParseRecord(badType, 5, out type, out ver, out rec));
    }
}
