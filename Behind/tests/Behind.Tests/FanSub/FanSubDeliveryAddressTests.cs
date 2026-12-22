using Behind.FanSub.Common;

namespace Behind.Tests.FanSub;

public sealed class FanSubDeliveryAddressTests
{
    [Theory]
    [InlineData("https://example.test/downloads/release.zip")]
    [InlineData("HTTP://example.test/subtitles.ass?version=1")]
    public void AcceptsWebDownloads(string address)
    {
        Assert.True(FanSubDeliveryAddress.IsWebAddress(address));
        Assert.False(FanSubDeliveryAddress.IsMagnetAddress(address));
    }

    [Theory]
    [InlineData("magnet:?xt=urn:btih:0123456789012345678901234567890123456789")]
    [InlineData("MAGNET:?xt=urn:btih:0123456789012345678901234567890123456789&dn=Episode%201")]
    public void AcceptsMagnetLinks(string address)
    {
        Assert.True(FanSubDeliveryAddress.IsMagnetAddress(address));
        Assert.False(FanSubDeliveryAddress.IsWebAddress(address));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///tmp/release.zip")]
    [InlineData("https://user:password@example.test/release.zip")]
    [InlineData("https://example.test/a b")]
    [InlineData("https://example.test/\r\nheader")]
    [InlineData("magnet:?")]
    [InlineData("magnet:?#fragment")]
    [InlineData("magnet:?&=")]
    [InlineData("magnet://example.test/?xt=example")]
    public void RejectsUnsupportedOrMalformedAddresses(string? address)
    {
        Assert.False(FanSubDeliveryAddress.IsWebAddress(address));
        Assert.False(FanSubDeliveryAddress.IsMagnetAddress(address));
    }
}
