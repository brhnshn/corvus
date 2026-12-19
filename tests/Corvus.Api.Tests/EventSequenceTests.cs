using Corvus.Api.Services;
using Xunit;

namespace Corvus.Api.Tests;

public class EventSequenceTests
{
    [Fact]
    public async Task SlowReaderCanDetectDropsAndResumeFromOrderedReplay()
    {
        var bus = new EventBroadcaster();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        bus.Broadcast("service", "{}");
        await using var slow = bus.SubscribeAsync(timeout.Token).GetAsyncEnumerator();
        Assert.True(await slow.MoveNextAsync());
        Assert.Equal(1, slow.Current.Sequence);
        for (int i = 2; i <= 251; ++i) bus.Broadcast("service", "{}");
        Assert.Equal(251, bus.CurrentSequence);
        for (int i = 52; i <= 251; ++i)
        {
            Assert.True(await slow.MoveNextAsync());
            Assert.Equal(i, slow.Current.Sequence);
        }
        await using var reconnected = bus.SubscribeAsync(timeout.Token).GetAsyncEnumerator();
        for (int i = 202; i <= 251; ++i)
        {
            Assert.True(await reconnected.MoveNextAsync());
            Assert.Equal(i, reconnected.Current.Sequence);
        }
        bus.Broadcast("service", "{}");
        Assert.True(await reconnected.MoveNextAsync());
        Assert.Equal(252, reconnected.Current.Sequence);
    }
}
