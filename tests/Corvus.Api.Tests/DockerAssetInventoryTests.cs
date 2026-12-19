extern alias Hub;
extern alias AgentAssembly;

using System.Net.WebSockets;
using System.Text.Json;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services.Systems;
using Microsoft.AspNetCore.Http;
using Asset = Hub::Corvus.Shared.DockerAsset;
using Assets = Hub::Corvus.Shared.DockerAssets;
using AgentAssets = AgentAssembly::Corvus.Shared.DockerAssets;

namespace Corvus.Api.Tests;

public sealed class DockerAssetInventoryTests
{
    private static readonly string Id = new('a', 64);

    [Theory]
    [InlineData("volumes", "/volumes")]
    [InlineData("networks", "/networks")]
    [InlineData("images", "/images/json")]
    public void AgentAndHubProjectOnlyWhitelistedFields(string kind, string url)
    {
        Assert.Equal(url, Assets.PathFor(kind));
        byte[] data = kind switch
        {
            "volumes" => JsonSerializer.SerializeToUtf8Bytes(new
            {
                Volumes = new[] { new { Name = "store", Driver = "local", Mountpoint = "/private",
                    Options = new { password = "sensitive" } } }
            }),
            "networks" => JsonSerializer.SerializeToUtf8Bytes(new[] {
                new { Id, Name = "bridge", Driver = "bridge", Scope = "private", IPAM = new { Config = "sensitive" } }
            }),
            _ => JsonSerializer.SerializeToUtf8Bytes(new[] {
                new { Id = "sha256:" + Id, RepoTags = new[] { "sample/app:v1", "private/unused:v1" },
                    Size = 4096L, Labels = new { key = "sensitive" } }
            })
        };
        var hub = Assert.Single(Assets.Read(kind, data));
        Assert.True(Assets.Valid(kind, hub));
        var rpc = new Corvus.Agent.Models.DockerRpcResponse(true, Assets: AgentAssets.Read(kind, data));
        var json = JsonSerializer.Serialize(rpc, Corvus.Agent.Models.AgentJsonSerializerContext.Default.DockerRpcResponse);
        Assert.DoesNotContain("private", json);
        Assert.DoesNotContain("sensitive", json);
        var parsed = JsonSerializer.Deserialize(json, CorvusJsonSerializerContext.Default.DockerRpcResponse)!;
        Assert.Equal(hub, Assert.Single(parsed.Assets!));
    }

    [Fact]
    public void EmptyInventoryIsDistinctFromPartialOrMalformedResults()
    {
        Assert.Empty(Assets.Read("volumes", """{"Volumes":null,"Warnings":null}"""u8.ToArray()));
        Assert.Empty(Assets.Read("images", "[]"u8.ToArray()));
        Assert.Empty(Assets.Read("networks", "[]"u8.ToArray()));
        Assert.Null(Assets.PathFor("images/create"));
        Assert.Throws<InvalidDataException>(() => Assets.Read("volumes",
            """{"Volumes":[],"Warnings":["partial"]}"""u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => Assets.Read("networks",
            JsonSerializer.SerializeToUtf8Bytes(new object[Assets.MaxRows + 1])));
        Assert.Throws<InvalidDataException>(() => Assets.Read("images", new byte[Assets.MaxBytes + 1]));
        Assert.False(Assets.Valid("images", new Asset("sha256:" + Id, "user:password@registry", SizeBytes: 1)));
        Assert.False(Assets.Valid("volumes", new Asset("v", "v", "/private/path")));
        Assert.False(Assets.Valid("networks", new Asset("short", "net", "bridge")));
    }

    private sealed class Tunnel(DockerRpcResponse response) : ISystemTunnelManager
    {
        public bool IsConnected(string id) => id == "remote";
        public Task<DockerRpcResponse> SendDockerRequestAsync(string systemId, DockerRpcRequest request, TimeSpan? timeout = null)
        {
            Assert.Equal("remote", systemId);
            Assert.Equal(new DockerRpcRequest("inventory.volumes"), request);
            return Task.FromResult(response);
        }
        public void RegisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public void UnregisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public WebSocket? GetActiveSocket(string id) => throw new NotSupportedException();
        public Task SendRawBinaryAsync(string id, ReadOnlyMemory<byte> binary) => throw new NotSupportedException();
        public void HandleRpcResponse(string id, WebSocket socket, string correlationId, DockerRpcResponse result) => throw new NotSupportedException();
    }

    [Fact]
    public async Task RemoteAssetResponseRequiresSelectedTargetExpectedKindAndSafeFields()
    {
        var context = new DefaultHttpContext();
        Task<IResult> Get(string id, DockerRpcResponse reply) =>
            SystemsEndpoints.ReadDockerInventoryAsync(id, "volumes", context, null!, new Tunnel(reply), default);
        foreach (var (reply, status) in new (DockerRpcResponse, int)[] {
            (new(false, "ContainerId is required."), 501), (new(true), 502),
            (new(true, Assets: [new Asset("v", "name", "local")]), 502), (new(false, "secret"), 502)
        })
            Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Get("remote", reply)).StatusCode);
        Assert.Equal(503, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Get("other", new(true))).StatusCode);
        var result = await Get("remote", new(true, EnvContent: "secret", Assets: [new("v", "v", "local")]));
        var value = Assert.IsType<DockerAssetInventory>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Equal("remote", value.SystemId);
        Assert.Equal("volumes", value.Kind);
        Assert.Equal("v", Assert.Single(value.Items).Name);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        context.Request.Headers["X-System-Id"] = "other";
        var conflict = await Get("remote", new(true));
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(conflict).StatusCode);
    }
}
