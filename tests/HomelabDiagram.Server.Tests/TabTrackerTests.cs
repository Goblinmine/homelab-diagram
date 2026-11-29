using HomelabDiagram.Server;
using Microsoft.Extensions.Time.Testing;

namespace HomelabDiagram.Server.Tests;

public class TabTrackerTests
{
    private static (TabTracker Tabs, FakeTimeProvider Time, Func<int> Stops) Make()
    {
        var time = new FakeTimeProvider();
        var stops = 0;
        var tabs = new TabTracker(time, () => stops++, TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(2));
        return (tabs, time, () => stops);
    }

    [Fact]
    public void Stops_ten_seconds_after_the_last_tab_closes()
    {
        var (tabs, time, stops) = Make();
        tabs.Connected();
        tabs.Connected();
        tabs.Disconnected();
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(0, stops());
        tabs.Disconnected();
        time.Advance(TimeSpan.FromSeconds(9));
        Assert.Equal(0, stops());
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(1, stops());
    }

    [Fact]
    public void A_reload_within_the_grace_period_keeps_it_running()
    {
        var (tabs, time, stops) = Make();
        tabs.Connected();
        tabs.Disconnected();
        time.Advance(TimeSpan.FromSeconds(3));
        tabs.Connected();
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(0, stops());
        Assert.Equal(1, tabs.Open);
    }

    [Fact]
    public void Stops_when_no_tab_ever_connects()
    {
        var (_, time, stops) = Make();
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(0, stops());
        time.Advance(TimeSpan.FromMinutes(1.1));
        Assert.Equal(1, stops());
    }

    [Fact]
    public void Stops_only_once()
    {
        var (tabs, time, stops) = Make();
        tabs.Connected();
        tabs.Disconnected();
        time.Advance(TimeSpan.FromSeconds(11));
        tabs.Connected();
        tabs.Disconnected();
        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(1, stops());
    }
}
