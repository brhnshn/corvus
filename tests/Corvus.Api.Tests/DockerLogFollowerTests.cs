using System.Buffers.Binary;
using System.Net;
using System.Text;
using Corvus.Api.Endpoints;
using Corvus.Api.Services;
using Corvus.Api.Services.Docker;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

public sealed class DockerLogFollowerTests
{
    private sealed class Response(Stream body) : HttpMessageHandler
    {
        public string? Path;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Path = request.RequestUri!.PathAndQuery;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });
        }
    }

    private sealed class Fragmented(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> memory, CancellationToken ct = default) =>
            base.ReadAsync(memory[..Math.Min(memory.Length, 1)], ct);
    }

    private sealed class Idle : MemoryStream
    {
        public readonly TaskCompletionSource Reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> memory, CancellationToken ct = default)
        {
            Reading.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return 0;
        }
    }

    private sealed class Client(HttpClient http, bool tty) : DockerServiceTests.FakeDockerHttpClient, IDockerHttpClient
    {
        public Task FollowLogsAsync(string id, int tail, Func<Task> ready, Func<string, Task> emit, CancellationToken ct) =>
            DockerLogFollower.FollowAsync(http, id, tty, tail, ready, emit, ct);
    }

    private static byte[] Frame(byte channel, byte[] bytes)
    {
        var header = new byte[8];
        header[0] = channel;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), bytes.Length);
        return [.. header, .. bytes];
    }

    private static async Task<string> Run(Stream stream, bool tty, CancellationToken aborted = default)
    {
        var handler = new Response(stream);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        using var output = new MemoryStream();
        var context = new DefaultHttpContext { RequestAborted = aborted };
        context.Response.Body = output;
        await ContainersEndpoints.StreamContainerLogsAsync("example", 2000, context,
            new Client(http, tty), NullLoggerFactory.Instance, default);
        Assert.Equal("/containers/example/logs?follow=1&stdout=1&stderr=1&tail=1000", handler.Path);
        Assert.Equal("text/event-stream", context.Response.ContentType);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    [Fact]
    public async Task MultiplexPreservesDuplicatesAndSplitUtf8()
    {
        var utf = Encoding.UTF8.GetBytes("ü\n");
        byte[] bytes = [.. Frame(1, [utf[0]]), .. Frame(2, "same\nsame\n"u8.ToArray()), .. Frame(1, utf[1..])];
        var result = await Run(new Fragmented(bytes), false);
        Assert.Equal("event: ready\ndata: {}\n\nid: 1\ndata: same\n\nid: 2\ndata: same\n\nid: 3\ndata: ü\n\nevent: closed\ndata: eof\n\n", result);
    }

    [Fact]
    public async Task TtyPreservesEmptyLinesAndFinalPartialLine()
    {
        var result = await Run(new Fragmented("text\r\n\nevent: test"u8.ToArray()), true);
        Assert.Contains("id: 1\ndata: text\n\nid: 2\ndata: \n\nid: 3\ndata: event: test\n\n", result);
        Assert.EndsWith("event: closed\ndata: eof\n\n", result);
    }

    [Fact]
    public async Task OversizedOrTruncatedPayloadClosesWithError()
    {
        byte[] header = Frame(1, []);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), DockerLogFollower.MaxFrameBytes + 1);
        foreach (var bytes in new[] { header, Frame(1, new byte[DockerLogFollower.MaxLineBytes + 1]), Frame(2, [1, 2])[..9] })
            Assert.EndsWith("event: closed\ndata: error\n\n", await Run(new MemoryStream(bytes), false));
    }

    [Fact]
    public async Task AbortedClientCancelsIdleReadAndDisposesDockerStream()
    {
        using var aborted = new CancellationTokenSource();
        using var source = new Idle();
        var reader = Run(source, false, aborted.Token);
        await source.Reading.Task.WaitAsync(TimeSpan.FromSeconds(3));
        aborted.Cancel();
        Assert.Equal("event: ready\ndata: {}\n\n", await reader.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(source.CanRead);
    }
}
