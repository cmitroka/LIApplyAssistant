using CjmApply.Core.Parsing;
using Xunit;

namespace CjmApply.Core.Tests;

public class CompensationParserTests
{
    [Theory]
    [InlineData("$140,000 - $180,000", 140000, 180000)]
    [InlineData("$140K – $180K/yr", 140000, 180000)]
    [InlineData("120K/yr - 150K/yr", 120000, 150000)]
    [InlineData("Base pay $175,000", 175000, 175000)]
    [InlineData(
        "The anticipated base pay range for this position is :: $149,000 USD - $175,000 USD",
        149000,
        175000)]
    public void TryParse_RangesAndSingles(string text, int min, int max)
    {
        var range = CompensationParser.TryParse(text);
        Assert.NotNull(range);
        Assert.Equal(min, range!.Value.Min);
        Assert.Equal(max, range.Value.Max);
    }

    [Fact]
    public void TryParse_FindsPayLateInLongJd()
    {
        var prefix = new string('x', 5000);
        var text = prefix + "\nThe anticipated base pay range for this position is :: $149,000 USD - $175,000 USD\n";
        var range = CompensationParser.TryParse(text);
        Assert.NotNull(range);
        Assert.Equal(149000, range!.Value.Min);
        Assert.Equal(175000, range.Value.Max);
    }

    [Fact]
    public void TryParse_SkipsEarlyCompensationFluff_FindsRealPay()
    {
        var fluff = "We offer competitive compensation and benefits for all teammates.\n";
        var middle = new string('y', 9000);
        var pay = "The anticipated base pay range for this position is :: $149,000 USD - $175,000 USD\n";
        var range = CompensationParser.TryParse(fluff + middle + pay);
        Assert.NotNull(range);
        Assert.Equal(149000, range!.Value.Min);
        Assert.Equal(175000, range.Value.Max);
    }

    [Fact]
    public void TryParse_ReturnsNull_WhenMissing()
    {
        Assert.Null(CompensationParser.TryParse("Great culture and snacks."));
        Assert.Null(CompensationParser.TryParse(null));
    }
}
