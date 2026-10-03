using MultiBar.Core.Services;

namespace MultiBar.Tests;

public sealed class RestartPolicyTests
{
    private static readonly DateTime Start = new(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FirstRestarts_AreQuick()
    {
        var policy = new RestartPolicy();

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(RestartPolicy.QuickDelay, policy.NextDelay(Start.AddSeconds(i * 5)));
        }
    }

    [Fact]
    public void RepeatedFailures_SlowDown()
    {
        var policy = new RestartPolicy();
        for (int i = 0; i < 5; i++)
        {
            policy.NextDelay(Start.AddSeconds(i * 5));
        }

        Assert.Equal(RestartPolicy.SlowDelay, policy.NextDelay(Start.AddSeconds(30)));
    }

    [Fact]
    public void OldFailures_AreForgotten()
    {
        var policy = new RestartPolicy();
        for (int i = 0; i < 8; i++)
        {
            policy.NextDelay(Start.AddSeconds(i));
        }

        // A crash hours later is a new problem, not a startup loop
        Assert.Equal(RestartPolicy.QuickDelay, policy.NextDelay(Start.AddHours(3)));
    }
}

public sealed class HeartbeatMonitorTests
{
    [Fact]
    public void RegularHeartbeats_NeverHung()
    {
        var monitor = new HeartbeatMonitor(startupPolls: 5, hangPolls: 3);

        for (int i = 0; i < 100; i++)
        {
            // The bar beats every other poll
            Assert.False(monitor.Poll(heartbeat: i % 2 == 0));
        }

        Assert.True(monitor.IsResponding);
    }

    [Fact]
    public void RespondingBarThatGoesSilent_IsHungAfterHangPolls()
    {
        var monitor = new HeartbeatMonitor(startupPolls: 5, hangPolls: 3);
        monitor.Poll(heartbeat: true);

        Assert.False(monitor.Poll(heartbeat: false));
        Assert.False(monitor.Poll(heartbeat: false));
        Assert.True(monitor.Poll(heartbeat: false));
    }

    [Fact]
    public void SlowStartup_GetsMoreTime()
    {
        var monitor = new HeartbeatMonitor(startupPolls: 5, hangPolls: 3);

        for (int i = 0; i < 4; i++)
        {
            Assert.False(monitor.Poll(heartbeat: false));
        }

        Assert.False(monitor.IsResponding);
        Assert.True(monitor.Poll(heartbeat: false));
    }

    [Fact]
    public void HeartbeatResetsTheCount()
    {
        var monitor = new HeartbeatMonitor(startupPolls: 5, hangPolls: 3);
        monitor.Poll(heartbeat: true);
        monitor.Poll(heartbeat: false);
        monitor.Poll(heartbeat: false);

        Assert.False(monitor.Poll(heartbeat: true));
        Assert.False(monitor.Poll(heartbeat: false));
        Assert.False(monitor.Poll(heartbeat: false));
    }
}
