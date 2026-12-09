using UzukiLab.ORiN3.Exporter.Core.Configuration;

namespace UzukiLab.ORiN3.Exporter.Core.Tests;

public class DurationTests
{
    [Theory]
    [InlineData("500ms", 500)]
    [InlineData("30s", 30_000)]
    [InlineData("10m", 600_000)]
    [InlineData("1h", 3_600_000)]
    [InlineData("1.5s", 1_500)]
    public void 単位付きの時間(string text, double ms) => Assert.Equal(TimeSpan.FromMilliseconds(ms), Duration.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("30")]
    [InlineData("s")]
    [InlineData("-1s")]
    [InlineData("0s")]
    [InlineData("1d")]
    [InlineData("1 s")]
    public void 不正なら例外(string text) => Assert.Throws<FormatException>(() => Duration.Parse(text));
}
