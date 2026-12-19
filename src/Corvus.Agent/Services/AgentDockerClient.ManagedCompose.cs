using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Corvus.Agent.Models;
using Corvus.Shared;

namespace Corvus.Agent.Services;

public partial class AgentDockerClient
{
    private const string ProjectLabel = ComposeDefinition.ProjectLabel;
    private const int MaxComposeBytes = AllowedComposeProject.MaxBytes;
    internal ComposeProjectPolicy ComposePolicy { get; init; } = ComposeProjectPolicy.Current;

    private static string? Label(JsonElement container, string key) =>
        container.TryGetProperty("Labels", out var labels) && labels.ValueKind == JsonValueKind.Object
        && labels.TryGetProperty(key, out var value) ? value.GetString() : null;

    private static ComposeDefinition Definition(JsonElement item) => new(
        Label(item, ProjectLabel), Label(item, ProjectLabel + ".working_dir"),
        Label(item, ProjectLabel + ".config_files"), Label(item, ProjectLabel + ".environment_file"),
        !string.IsNullOrWhiteSpace(Label(item, "com.docker.compose.service")));

    private static bool MatchesDefinition(ComposeDefinition definition, string dir) =>
        definition.Directory == dir && definition.Files == Path.Combine(dir, "compose.yaml") &&
        definition.HasService && (string.IsNullOrEmpty(definition.EnvironmentFile) ||
        definition.EnvironmentFile == Path.Combine(dir, ".env"));

    internal static ComposeProjectSummary[] DescribeProjects(JsonElement containers, string baseDirectory, ComposeProjectPolicy? policy = null, bool hasAdminSession = true) =>
        ComposeDefinition.Describe(containers.EnumerateArray().Select(Definition), definition =>
        {
            if (!OperatingSystem.IsLinux()) return "unsupported";
            if (policy?.Invalid == true) return "unsupported";
            try
            {
                var allowed = policy?.Find(definition.Name!);
                if (allowed != null)
                {
                    if (!hasAdminSession) return "unsupported";
                    if (!allowed.Matches(definition)) return "inconsistent";
                    allowed.CheckFiles();
                    return "recognized";
                }
                if (definition.Files!.Contains(',')) return "multiple_files";
                var dir = Path.Combine(baseDirectory, "stacks", definition.Name!);
                if (!MatchesDefinition(definition, dir)) return "external";
                CheckStack(dir);
                return "recognized";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "unavailable";
            }
        });

    internal static bool MatchesProject(JsonElement containers, string project, string dir, AllowedComposeProject? allowed = null)
    {
        bool found = false;
        foreach (var item in containers.EnumerateArray())
        {
            if (Label(item, ProjectLabel) != project) continue;
            var definition = Definition(item);
            if (!(allowed?.Matches(definition) ?? MatchesDefinition(definition, dir))) return false;
            found = true;
        }
        return found;
    }

    internal static void CheckStack(string dir) =>
        new AllowedComposeProject(Path.GetFileName(dir), dir, [Path.Combine(dir, "compose.yaml")]).CheckFiles();

    private async Task<DockerRpcResponse> HandleComposeRpcActionAsync(string action, DockerRpcRequest request, CancellationToken ct)
    {
        if (action == "managed.inventory")
        {
            try
            {
                using var inventory = JsonDocument.Parse(await SendDockerHttpRawAsync("GET", "/containers/json?all=1", ct));
                return new(true, Projects: DescribeProjects(inventory.RootElement, AppContext.BaseDirectory, ComposePolicy, request.HasAdminSession));
            }
            catch (Exception) when (!ct.IsCancellationRequested) { return new(false, "unavailable"); }
        }
        string project = request.ProjectName ?? "";
        if (!OperatingSystem.IsLinux() || !ProjectNameRegex.IsMatch(project)
            || action is not ("managed.read" or "managed.save" or "managed.up"))
            return new(false, "unsupported");
        if (ComposePolicy.Invalid) return new(false, "unavailable");
        var allowed = ComposePolicy.Find(project);
        if (allowed != null && !request.HasAdminSession) return new(false, "admin_required");
        string dir = allowed?.Directory ?? Path.Combine(AppContext.BaseDirectory, "stacks", project);
        string[] files = allowed?.Files ?? [Path.Combine(dir, "compose.yaml")];
        string yaml = files[0];
        string env = Path.Combine(dir, ".env");
        void Check()
        {
            if (allowed != null) allowed.CheckFiles();
            else CheckStack(dir);
        }
        string Revision() => ComposeTransaction.Revision(files.Append(env));
        bool applying = false;
        try
        {
            using var lease = await ComposeTransaction.EnterAsync(yaml, env, ct, async token =>
            {
                using var inventory = JsonDocument.Parse(await SendDockerHttpRawAsync("GET", "/containers/json?all=1", token));
                if (!MatchesProject(inventory.RootElement, project, dir, allowed)) throw new InvalidDataException("Unmanaged project.");
                Check();
            });
            Check();
            string revision = Revision();
            if (action == "managed.read")
            {
                var utf8 = new UTF8Encoding(false, true);
                string content = await File.ReadAllTextAsync(yaml, utf8, ct);
                string? variables = File.Exists(env) ? await File.ReadAllTextAsync(env, utf8, ct) : null;
                if (Revision() != revision || content.Length + (variables?.Length ?? 0) > MaxComposeBytes)
                    return new(false, "reload");
                return new(true, ComposeRevision: revision, FileContent: content, EnvContent: variables,
                    ComposeFiles: allowed?.Files.Select(path => Path.GetFileName(path)!).ToArray());
            }
            if (request.ComposeRevision != revision) return new(false, "revision");
            if (action == "managed.save")
            {
                if (string.IsNullOrWhiteSpace(request.FileContent) ||
                    request.FileContent.Split('\n').Any(line => line.TrimStart(' ').StartsWith('\t')) ||
                    Encoding.UTF8.GetByteCount(request.FileContent) + (request.EnvContent is null
                        ? (File.Exists(env) ? new FileInfo(env).Length : 0) : Encoding.UTF8.GetByteCount(request.EnvContent)) > MaxComposeBytes)
                    return new(false, "invalid");
                await ComposeTransaction.SaveAsync(yaml, env, request.FileContent, request.EnvContent, ct);
                return new(true, ComposeRevision: Revision());
            }

            var psi = new ProcessStartInfo("docker")
            {
                WorkingDirectory = dir, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "--host", "unix://" + _socketPath, "compose", "--project-directory", dir, "-p", project }
            };
            foreach (var path in files)
            {
                psi.ArgumentList.Add("-f");
                psi.ArgumentList.Add(path);
            }
            if (File.Exists(env))
            {
                psi.ArgumentList.Add("--env-file");
                psi.ArgumentList.Add(env);
            }
            psi.ArgumentList.Add("up");
            psi.ArgumentList.Add("-d");
            ConfigureComposeEndpoint(psi);
            foreach (var key in psi.Environment.Keys.Where(k => k.StartsWith("COMPOSE_", StringComparison.Ordinal)).ToArray())
                psi.Environment.Remove(key);
            psi.Environment.Remove(ComposeProjectPolicy.Variable);
            psi.Environment.Remove("CORVUS_NODE_KEY");
            psi.Environment.Remove("NODE_KEY");
            ct.ThrowIfCancellationRequested();
            using var proc = Process.Start(psi) ?? throw new IOException();
            applying = true;
            var result = await ProcessOutputReader.ReadToEndAsync(proc, ComposeUpTimeout, ct);
            if (result.TimedOut) return new(false, "uncertain");
            // Third-party Compose diagnostics may interpolate secrets. Expose only the outcome for opted-in paths.
            if (allowed != null) return proc.ExitCode == 0 ? new(true) : new(false, "failed");
            var output = (result.StdOut + "\n" + result.StdErr).Trim();
            return new(proc.ExitCode == 0, output[..Math.Min(output.Length, 65536)]);
        }
        catch (Exception)
        {
            return new(false, applying ? "uncertain" : "unavailable");
        }
    }
}
