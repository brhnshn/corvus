namespace Corvus.Shared;

// Only these three fields cross the tunnel. Docker labels can contain arbitrary paths and secrets.
public sealed record ComposeProjectSummary(string Name, int Containers, string Status);

internal sealed record ComposeDefinition(string? Name, string? Directory, string? Files,
    string? EnvironmentFile = null, bool HasService = true)
{
    internal const string ProjectLabel = "com.docker.compose.project";
    internal const int MaxProjects = 2048;

    internal static bool ValidName(string? name) =>
        name is { Length: > 0 and <= 128 } && char.IsAsciiLetterOrDigit(name[0]) &&
        name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_');

    internal static ComposeProjectSummary[] Describe(IEnumerable<ComposeDefinition> containers,
        Func<ComposeDefinition, string> inspect)
    {
        var groups = containers.Where(c => ValidName(c.Name)).GroupBy(c => c.Name!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal).Take(MaxProjects + 1).ToArray();
        if (groups.Length > MaxProjects) throw new InvalidDataException("Too many Compose projects.");
        return groups.Select(group =>
        {
            var definition = group.First();
            var status = group.Any(entry => entry != definition) ? "inconsistent" :
                !definition.HasService || string.IsNullOrWhiteSpace(definition.Directory) ||
                string.IsNullOrWhiteSpace(definition.Files) ? "missing_metadata" : inspect(definition);
            return new ComposeProjectSummary(group.Key, group.Count(), status);
        }).ToArray();
    }
}
