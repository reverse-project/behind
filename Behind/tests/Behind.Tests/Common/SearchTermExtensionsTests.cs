namespace Behind.Tests.Common;

public class SearchTermExtensionsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ToSearchTerm_BlankValue_ReturnsNone(string? value)
    {
        Assert.Equal(None, value.ToOption().ToSearchTerm(10));
    }

    [Fact]
    public void ToSearchTerm_TrimsTheValue()
    {
        Assert.Equal(Some("ada"), "  ada ".ToOption().ToSearchTerm(10));
    }

    [Fact]
    public void ToSearchTerm_TruncatesToTheMaximumLength()
    {
        Assert.Equal(Some("abc"), "abcdef".ToOption().ToSearchTerm(3));
    }
}
