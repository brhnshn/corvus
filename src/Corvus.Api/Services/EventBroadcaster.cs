using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Corvus.Api.Models;

namespace Corvus.Api.Services;

public interface IEventBroadcaster
{
    long CurrentSequence => 0;
    void Broadcast(string eventType, string payloadJson);
    IAsyncEnumerable<ServerEventDto> SubscribeAsync(CancellationToken cancellationToken);
}

public class EventBroadcaster : IEventBroadcaster
{
    private readonly ConcurrentDictionary<Guid, Channel<ServerEventDto>> _subscribers = new();
    private readonly LinkedList<ServerEventDto> _replayBuffer = new();
    private readonly object _bufferLock = new();
    private const int MaxReplayBufferSize = 50;
    private long _sequence;
    public long CurrentSequence { get { lock (_bufferLock) return _sequence; } }

    public void Broadcast(string eventType, string payloadJson)
    {
        lock (_bufferLock)
        {
            var evt = new ServerEventDto(eventType, payloadJson, DateTime.UtcNow.ToString("o"), ++_sequence);
            if (_replayBuffer.Count >= MaxReplayBufferSize)
            {
                _replayBuffer.RemoveFirst();
            }
            _replayBuffer.AddLast(evt);

            foreach (var sub in _subscribers.Values)
            {
                sub.Writer.TryWrite(evt);
            }
        }
    }

    public async IAsyncEnumerable<ServerEventDto> SubscribeAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var subId = Guid.NewGuid();
        var channel = Channel.CreateBounded<ServerEventDto>(new BoundedChannelOptions(200)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = false,
            SingleReader = true
        });

        lock (_bufferLock)
        {
            foreach (var evt in _replayBuffer)
            {
                channel.Writer.TryWrite(evt);
            }
            _subscribers.TryAdd(subId, channel);
        }

        try
        {
            await foreach (var evt in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return evt;
            }
        }
        finally
        {
            _subscribers.TryRemove(subId, out _);
            channel.Writer.TryComplete();
        }
    }
}
