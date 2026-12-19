using Corvus.Shared;
using Corvus.Api.Models;

namespace Corvus.Api.Services;

// Compose stack yeniden dağıtımı ve güvenli compose dosya yolu çözümleme
public partial class ComposeFileService
{
    // İmaj çekme dahil compose up için üst sınır; aşılırsa süreç ağacı sonlandırılır
    private static readonly TimeSpan DeployTimeout = TimeSpan.FromMinutes(10);

    public async Task<ComposeDeployResult> DeployComposeAsync(string projectName, CancellationToken cancellationToken = default, string? expectedRevision = null)
    {
        if (string.IsNullOrWhiteSpace(projectName))
        {
            return new ComposeDeployResult { Success = false, Error = "Proje adı boş olamaz." };
        }

        var plan = await ResolvePlanAsync(projectName, cancellationToken);
        if (plan == null)
            return new ComposeDeployResult { Error = "Compose yapılandırması eksik veya tutarsız." };

        try
        {
            using var lease = await EnterPlanAsync(plan, cancellationToken);
            if (string.IsNullOrWhiteSpace(expectedRevision) || expectedRevision != plan.Revision())
                return new ComposeDeployResult { Error = "Proje değişti. Dosyaları yeniden yükleyin." };

            // Detect CLI support before attempting the mutation. A failed up must
            // never trigger a second deployment through the legacy executable.
            var command = await HostTools.Current.Compose.WaitAsync(cancellationToken);
            if (command == ComposeCommand.None)
                return new ComposeDeployResult { Success = false, Error = "Docker Compose bulunamadı." };
            var psi = PrepareCommand(plan.Name, plan.WorkingDir, plan.Files, command);
            ConfigureDockerTarget(psi, _dockerEndpoint);
            if (plan.Allowed != null)
            {
                foreach (var key in psi.Environment.Keys.Where(k => k.StartsWith("COMPOSE_", StringComparison.Ordinal) ||
                    k.StartsWith("CORVUS_", StringComparison.Ordinal)).ToArray()) psi.Environment.Remove(key);
                psi.Environment.Remove("NODE_KEY");
            }
            var proc = System.Diagnostics.Process.Start(psi);
            if (proc == null)
            {
                return new ComposeDeployResult { Success = false, Error = "Docker Compose işlemi başlatılamadı." };
            }

            using (proc)
            {
                // stdout ve stderr eşzamanlı okunur (sıralı okuma boru tamponu dolunca kilitlenir); takılan süreç süre aşımında öldürülür
                var output = await Corvus.Api.Utils.ProcessOutputReader.ReadToEndAsync(proc, DeployTimeout, cancellationToken);
                string stdOut = output.StdOut;
                string stdErr = output.StdErr;

                string fullOutput = string.IsNullOrWhiteSpace(stdErr)
                    ? stdOut
                    : (string.IsNullOrWhiteSpace(stdOut) ? stdErr : $"{stdOut}\n{stdErr}").Trim();

                if (plan.Allowed != null) fullOutput = string.Empty;
                if (output.TimedOut)
                {
                    string timeoutMessage = $"Docker Compose işlemi {DeployTimeout.TotalMinutes:0} dakika içinde tamamlanmadı ve sonlandırıldı.";
                    return new ComposeDeployResult
                    {
                        Success = false,
                        Output = fullOutput,
                        ExitCode = -1,
                        Error = string.IsNullOrWhiteSpace(fullOutput) ? timeoutMessage : $"{timeoutMessage}\n{fullOutput}"
                    };
                }

                bool success = proc.ExitCode == 0;
                if (success)
                {
                    _dockerService.InvalidateContainersCache();
                }

                return new ComposeDeployResult
                {
                    Success = success,
                    Output = fullOutput,
                    ExitCode = proc.ExitCode,
                    Error = success ? null : plan.Allowed != null ? "Compose işlemi başarısız." : fullOutput
                };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Compose deploy hatası: {Project}", Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(projectName));
            return new ComposeDeployResult
            {
                Success = false,
                ExitCode = -1,
                Error = plan.Allowed != null ? "Dağıtım yürütülemedi." : $"Dağıtım yürütülemedi: {ex.Message}"
            };
        }
    }

    internal static void ConfigureDockerTarget(System.Diagnostics.ProcessStartInfo psi, string? endpoint)
    {
        var target = Docker.DockerEndpoint.Resolve(endpoint);
        // The CLI gives the active context precedence over DOCKER_HOST and ignores
        // DOCKER_SOCKET. Pin the CLI to the same daemon used for discovery.
        psi.Environment.Remove("DOCKER_CONTEXT");
        if (target is { IsTcp: true })
        {
            var host = target.TcpHost!;
            if (host.Contains(':') && !host.StartsWith('[')) host = $"[{host}]";
            psi.Environment["DOCKER_HOST"] = $"tcp://{host}:{target.TcpPort}";
        }
        else if (OperatingSystem.IsWindows())
        {
            // Automatic discovery may switch pipes between connections.
            if (target?.PipeName is not { } pipe)
                throw new InvalidOperationException("Windows Compose için DOCKER_HOST ile açık bir npipe:// veya tcp:// hedefi belirtin.");
            psi.Environment["DOCKER_HOST"] = Docker.DockerEndpoint.PipePrefix + pipe;
        }
        else
        {
            var socket = target?.UnixSocketPath ?? "/var/run/docker.sock";
            if (!Path.IsPathFullyQualified(socket))
                throw new InvalidOperationException("Docker soketinin tam yolu gerekli.");
            psi.Environment["DOCKER_HOST"] = "unix://" + socket;
        }
    }

    internal static System.Diagnostics.ProcessStartInfo PrepareCommand(string name, string workingDir, string[] files, ComposeCommand command = ComposeCommand.Plugin)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(command == ComposeCommand.Plugin ? "docker" : "docker-compose")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (command == ComposeCommand.Plugin) psi.ArgumentList.Add("compose");
        foreach (var arg in new[] { "-p", name, "--project-directory", workingDir })
            psi.ArgumentList.Add(arg);
        foreach (var path in files)
        {
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add(path);
        }
        psi.ArgumentList.Add("up");
        psi.ArgumentList.Add("-d");
        return psi;
    }

    internal ComposeProjectPolicy ComposePolicy { get; init; } = ComposeProjectPolicy.Current;

    private async Task<IDisposable> EnterPlanAsync(Plan plan, CancellationToken ct)
    {
        if (plan.Allowed is not { } allowed)
            return await ComposeTransaction.EnterAsync(plan.Files[0], plan.Env, ct);

        // Neither the project label nor the earlier inventory snapshot is authority to recover a file.
        var lease = await ComposeTransaction.EnterAsync(allowed.Yaml, allowed.Env, ct, async token =>
        {
            _dockerService.InvalidateContainersCache();
            var containers = await _dockerService.GetContainersAsync(token);
            var entries = containers.Select(Definition).Where(c => c.Name == allowed.Name).ToArray();
            if (entries.Length == 0 || !entries.All(allowed.Matches)) throw new IOException("Project identity changed.");
            allowed.CheckFiles();
        });
        try
        {
            allowed.CheckFiles();
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private sealed record Plan(string Name, string WorkingDir, string[] Files, AllowedComposeProject? Allowed = null)
    {
        public string Env => Path.Combine(WorkingDir, ".env");
        public string Revision() => ComposeTransaction.Revision(Files.Append(Env));
    }

    private async Task<Plan?> ResolvePlanAsync(string projectName, CancellationToken ct)
    {
        if (ComposePolicy.Configured)
        {
            var allowed = ComposePolicy.Find(projectName);
            return allowed == null ? null : new Plan(projectName, allowed.Directory, allowed.Files, allowed);
        }
        var containers = await _dockerService.GetContainersAsync(ct);
        var definitions = containers.Select(Definition).Where(c => c.Name == projectName)
            .Select(c => (c.Directory, c.Files, c.EnvironmentFile)).Distinct().ToList();
        if (definitions.Count != 1) return null;
        var (dir, files, env) = definitions[0];
        var plan = ResolvePaths(projectName, dir, files);
        return plan != null && (env == null || env == plan.Env) ? plan : null;
    }

    private static ComposeDefinition Definition(DockerContainerInfo container)
    {
        const string key = ComposeDefinition.ProjectLabel;
        var labels = container.Labels;
        var env = labels?.GetValueOrDefault(key + ".environment_file");
        return new(labels?.GetValueOrDefault(key), labels?.GetValueOrDefault(key + ".working_dir"),
            labels?.GetValueOrDefault(key + ".config_files"), string.IsNullOrEmpty(env) ? null : env,
            !string.IsNullOrWhiteSpace(labels?.GetValueOrDefault("com.docker.compose.service")));
    }

    internal static ComposeProjectSummary[] DescribeProjects(IEnumerable<DockerContainerInfo> containers, ComposeProjectPolicy? policy = null, bool hasAdminSession = true)
    {
        policy ??= ComposeProjectPolicy.Current;
        var projects = ComposeDefinition.Describe(containers.Select(Definition), definition =>
        {
            try
            {
                if (policy.Configured)
                {
                    if (policy.Invalid || !hasAdminSession) return "unsupported";
                    var allowed = policy.Find(definition.Name!);
                    if (allowed == null) return "external";
                    if (!allowed.Matches(definition)) return "inconsistent";
                    allowed.CheckFiles();
                    return "recognized";
                }
                // Metadata only. EnterAsync can recover an interrupted write, so never acquire a lease here.
                var plan = ResolvePaths(definition.Name!, definition.Directory, definition.Files);
                if (plan == null) return "unavailable";
                return definition.EnvironmentFile == null || definition.EnvironmentFile == plan.Env
                    ? "recognized" : "unsupported";
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
            {
                return "unavailable";
            }
        });
        // The legacy Hub can infer missing labels. Configured roots always need complete identity evidence.
        return policy.Configured
            ? projects.Select(p => p.Status == "missing_metadata" ? p with { Status = "unsupported" } : p).ToArray()
            : projects;
    }

    private static Plan? ResolvePaths(string projectName, string? dir, string? config)
    {
        var paths = config?.Split(',', StringSplitOptions.TrimEntries) ?? [];
        if (string.IsNullOrWhiteSpace(dir) && paths.Length > 0 && Path.IsPathFullyQualified(paths[0]))
            dir = Path.GetDirectoryName(paths[0]);
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir) || !Directory.Exists(dir)) return null;
        if (string.IsNullOrWhiteSpace(config))
        {
            string[] defaults = ["compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml"];
            paths = defaults.Where(n => File.Exists(Path.Combine(dir, n))).ToArray();
            if (paths.Length != 1) return null;
        }
        if (paths.Any(p => string.IsNullOrWhiteSpace(p) || Path.GetExtension(p).ToLowerInvariant() is not (".yml" or ".yaml")))
            return null;
        var files = paths.Select(p => Path.GetFullPath(p, dir)).ToArray();
        return files.All(File.Exists) ? new Plan(projectName, dir, files) : null;
    }
}
