using UzukiLab.ORiN3.Exporter.Core.Values;

namespace UzukiLab.ORiN3.Exporter.Core.Tests;

public class GrowingDegreeDaysTests
{
    private static readonly TimeZoneInfo Jst = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");
    private static DateTimeOffset At(int day, int hour) => new(2026, 11, day, hour, 0, 0, TimeSpan.FromHours(9));

    [Fact]
    public void 終わった日の平均から基準温度を引いて足す()
    {
        var g = new GrowingDegreeDays(10, new DateOnly(2026, 11, 1), Jst);
        g.Add(At(1, 6), 8); g.Add(At(1, 14), 20);   // mean 14 → 4
        g.Add(At(2, 6), 6); g.Add(At(2, 14), 10);   // mean 8 → 0 (below base)
        g.Add(At(3, 9), 30);                        // today: not counted yet
        Assert.Equal(4, g.Total(At(3, 12)));
        Assert.Equal(20, g.TodayContribution(At(3, 12)));
    }

    [Fact]
    public void 開始日より前と日付の境目は現地時間()
    {
        var g = new GrowingDegreeDays(10, new DateOnly(2026, 11, 2), Jst);
        g.Add(At(1, 23), 30);                                              // before the start date
        g.Add(new DateTimeOffset(2026, 11, 1, 15, 30, 0, TimeSpan.Zero), 20); // = Nov 2 00:30 JST
        Assert.Equal(10, g.Total(At(3, 0)));
    }

    [Fact]
    public void データの無い日は0()
    {
        var g = new GrowingDegreeDays(10, new DateOnly(2026, 11, 1), Jst);
        g.Add(At(1, 12), 15);
        g.Add(At(4, 12), 15);
        Assert.Equal(10, g.Total(At(5, 0)));
        Assert.Equal(0, g.TodayContribution(At(5, 0)));
    }

    [Fact]
    public void 保存して戻す()
    {
        var g = new GrowingDegreeDays(10, new DateOnly(2026, 11, 1), Jst);
        g.Add(At(1, 6), 8); g.Add(At(1, 14), 20);
        var restored = GrowingDegreeDays.FromJson(g.ToJson(), Jst);
        Assert.Equal(g.Total(At(2, 0)), restored.Total(At(2, 0)));
        Assert.Equal(10, restored.BaseCelsius);
        Assert.Equal(new DateOnly(2026, 11, 1), restored.Start);
    }

    [Fact]
    public void 非数は捨てる()
    {
        var g = new GrowingDegreeDays(10, new DateOnly(2026, 11, 1), Jst);
        g.Add(At(1, 6), double.NaN);
        g.Add(At(1, 7), 14);
        Assert.Equal(4, g.Total(At(2, 0)));
    }
}
