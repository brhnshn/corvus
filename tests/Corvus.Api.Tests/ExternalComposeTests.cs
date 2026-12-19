extern alias Hub;
extern alias AgentAssembly;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Corvus.Agent.Services;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Policy = Hub::Corvus.Shared.ComposeProjectPolicy;
using Transaction = Hub::Corvus.Shared.ComposeTransaction;
using AgentRequest = Corvus.Agent.Models.DockerRpcRequest;
using AgentResult = Corvus.Agent.Models.DockerRpcResponse;

namespace Corvus.Api.Tests;

public sealed class ExternalComposeTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("corvus-ext-");
    private string Main => Path.Combine(_dir.FullName, "main.yaml");
    private string Override => Path.Combine(_dir.FullName, "override.yml");
    private string Env => Path.Combine(_dir.FullName, ".env");
    private string Marker => Path.Combine(_dir.FullName, ".corvus-pending");
    private string Config => JsonSerializer.Serialize(new[] {
        new { name = "lab", directory = _dir.FullName, files = new[] { "main.yaml", "override.yml" } }
    });

    public ExternalComposeTests()
    {
        File.WriteAllText(Main, "services: {}");
        File.WriteAllText(Override, "services: {}");
        File.WriteAllText(Env, "keep=1");
    }

    private DockerContainerInfo Container() => new()
    {
        Id = new string('a', 64),
        Labels = new()
        {
            ["com.docker.compose.service"] = "api",
            ["com.docker.compose.project"] = "lab",
            ["com.docker.compose.project.working_dir"] = _dir.FullName,
            ["com.docker.compose.project.config_files"] = Main + "," + Override
        }
    };

    private ComposeFileService Hub(List<DockerContainerInfo> rows, string? config = null) =>
        new(new DockerService(new FakeDockerHttpClientWithContainers(rows), NullLogger<DockerService>.Instance),
            NullLogger<ComposeFileService>.Instance) { ComposePolicy = Policy.Parse(config ?? Config) };

    [Fact]
    public void RejectsPartialDuplicateAndEscapingConfigurations()
    {
        if (!OperatingSystem.IsLinux()) return;
        Assert.NotNull(Policy.Parse(Config).Find("lab"));
        Assert.False(Policy.Parse(null).Configured);
        foreach (var value in new[] {
            "", "[", "null", "{}", "[null]", Config.Replace("main.yaml", "../main.yaml"),
            Config.Replace("main.yaml", "/tmp/main.yaml"), Config.Replace("main.yaml", ".env"),
            Config.Replace("override.yml", "main.yaml"), Config.Replace("main.yaml", "file.yaml.bak"),
            Config.Replace(_dir.FullName, "/"), Config.Replace(_dir.FullName, "relative"),
            Config.Replace(_dir.FullName, _dir.FullName + "/../escape"),
            Config.Replace("lab\"", "lab\",\"extra\":true"),
            Config[..^1] + "," + Config[1..], Config[..^1] + "," + Config[1..].Replace("\"lab\"", "\"other\"")
        })
        {
            var policy = Policy.Parse(value);
            Assert.True(policy.Invalid);
            Assert.Null(policy.Find("lab"));
        }
    }

    [Fact]
    public async Task HubRequiresExactLabelsAndRevisionsIncludeEveryFile()
    {
        if (!OperatingSystem.IsLinux()) return;
        var item = Container();
        var hub = Hub([item]);
        var missing = Container();
        missing.Labels!.Remove("com.docker.compose.service");
        Assert.Equal("unsupported", Assert.Single(ComposeFileService.DescribeProjects([missing], hub.ComposePolicy)).Status);
        Assert.Equal("unsupported", Assert.Single(ComposeFileService.DescribeProjects([item], hub.ComposePolicy, false)).Status);
        var original = await hub.GetComposeFileAsync("lab");
        Assert.True(original.Exists);
        Assert.Equal(new[] { "main.yaml", "override.yml" }, original.ComposeFiles);
        Assert.Equal("main.yaml", original.FilePath);
        Assert.Equal("keep=1", original.EnvContent);
        File.WriteAllText(Override, "# external change");
        var request = new SaveComposeFileRequest { Content = "services: { }", EnvContent = "new=2", ExpectedRevision = original.Revision };
        Assert.False((await hub.SaveComposeFileAsync("lab", request)).Success);
        var fresh = await hub.GetComposeFileAsync("lab");
        request.ExpectedRevision = fresh.Revision;
        var saved = await hub.SaveComposeFileAsync("lab", request);
        Assert.True(saved.Success);
        Assert.NotEqual(fresh.Revision, saved.Revision);
        Assert.Equal("# external change", File.ReadAllText(Override));
        Assert.Equal("services: {}", File.ReadAllText(Main + ".bak"));
        Assert.Equal("keep=1", File.ReadAllText(Env + ".bak"));
        Assert.Equal("new=2", File.ReadAllText(Env));

        File.WriteAllText(Marker, Transaction.MarkerOwner(Main) + "|11");
        item.Labels!["com.docker.compose.project.config_files"] = Override + "," + Main;
        Assert.False((await hub.GetComposeFileAsync("lab")).Exists);
        Assert.True(File.Exists(Marker));
        Assert.Equal("new=2", File.ReadAllText(Env));
        var recovered = await Hub([Container()]).GetComposeFileAsync("lab");
        Assert.True(recovered.Exists);
        Assert.Equal("keep=1", recovered.EnvContent);
        Assert.False(File.Exists(Marker));
        Assert.False((await Hub([Container()], "[]").GetComposeFileAsync("lab")).Exists);
        Assert.False((await Hub([Container()], "{").GetComposeFileAsync("lab")).Exists);
    }

    [DllImport("libc", EntryPoint = "link")]
    private static extern int Link(string existing, string link);
    [DllImport("libc", EntryPoint = "mkfifo")]
    private static extern int MkFifo(string path, uint mode);

    [Fact]
    public void RejectsLinkedOrSpecialFilesAndParents()
    {
        if (!OperatingSystem.IsLinux()) return;
        var project = Policy.Parse(Config).Find("lab")!;
        project.CheckFiles();
        var alias = Path.Combine(_dir.FullName, "linked");
        Directory.CreateSymbolicLink(alias, _dir.FullName);
        Assert.Throws<IOException>(() => Policy.Parse(Config.Replace(_dir.FullName, alias)).Find("lab")!.CheckFiles());
        Assert.Equal(0, Link(Override, Override + ".copy"));
        Assert.Throws<IOException>(() => project.CheckFiles());
        File.Delete(Override + ".copy");
        foreach (var file in new[] { Main + ".bak", Env + ".bak", Marker })
        {
            File.CreateSymbolicLink(file, Override);
            Assert.Throws<IOException>(() => project.CheckFiles());
            File.Delete(file);
        }
        File.Delete(Override);
        Assert.Throws<IOException>(() => project.CheckFiles());
        Assert.Equal(0, MkFifo(Override, 384));
        Assert.Throws<IOException>(() => project.CheckFiles());
        File.Delete(Override);
        File.WriteAllBytes(Override, new byte[128 * 1024 + 1]);
        Assert.Throws<IOException>(() => project.CheckFiles());
    }

    private async Task<AgentResult> AgentAsync(AgentRequest request, string? config, params DockerContainerInfo[] items)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var path = Path.Combine(_dir.FullName, "docker.sock");
        using var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(path));
        server.Listen(1);
        try
        {
            var agent = new AgentDockerClient(path) { ComposePolicy = AgentAssembly::Corvus.Shared.ComposeProjectPolicy.Parse(config) };
            var task = agent.ExecuteRpcActionAsync(request, timeout.Token);
            using var socket = await server.AcceptAsync(timeout.Token);
            using var stream = new NetworkStream(socket);
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            Assert.StartsWith("GET /containers/json?all=1 ", await reader.ReadLineAsync(timeout.Token));
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(timeout.Token))) { }
            var body = JsonSerializer.SerializeToUtf8Bytes(items);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), timeout.Token);
            await stream.WriteAsync(body, timeout.Token);
            return await task;
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AgentRequiresOptInChecksEveryContainerAndKeepsOverridesIntact()
    {
        if (!OperatingSystem.IsLinux()) return;
        var read = new AgentRequest("managed.read", ProjectName: "lab", HasAdminSession: true);
        var inventory = new AgentRequest("managed.inventory", HasAdminSession: true);
        var item = Container();
        var unauthenticated = new AgentDockerClient("missing") {
            ComposePolicy = AgentAssembly::Corvus.Shared.ComposeProjectPolicy.Parse(Config)
        };
        var denied = await unauthenticated.ExecuteRpcActionAsync(read with { HasAdminSession = false });
        Assert.False(denied.Success);
        Assert.Equal("admin_required", denied.Message);
        Assert.False((await AgentAsync(read, null, item)).Success);
        Assert.Equal("multiple_files", Assert.Single((await AgentAsync(inventory, null, item)).Projects!).Status);
        Assert.Equal("recognized", Assert.Single((await AgentAsync(inventory, Config, item)).Projects!).Status);
        var original = await AgentAsync(read, Config, item);
        Assert.True(original.Success);
        Assert.Equal(new[] { "main.yaml", "override.yml" }, original.ComposeFiles);
        Assert.Equal("keep=1", original.EnvContent);
        var other = Container();
        other.Labels!["com.docker.compose.project.environment_file"] = "/other/.env";
        Assert.False((await AgentAsync(read, Config, item, other)).Success);
        Assert.False((await AgentAsync(read, Config)).Success);
        var save = new AgentRequest("managed.save", ProjectName: "lab", FileContent: "services: { }",
            EnvContent: "new=2", ComposeRevision: original.ComposeRevision, HasAdminSession: true);
        File.WriteAllText(Override, "# changed");
        Assert.Equal("revision", (await AgentAsync(save, Config, item)).Message);
        var fresh = await AgentAsync(read, Config, item);
        Assert.True((await AgentAsync(save with { ComposeRevision = fresh.ComposeRevision }, Config, item)).Success);
        Assert.Equal("# changed", File.ReadAllText(Override));
        Assert.Equal("keep=1", File.ReadAllText(Env + ".bak"));
        Assert.Equal("new=2", File.ReadAllText(Env));
    }

    public void Dispose() => _dir.Delete(true);
}
