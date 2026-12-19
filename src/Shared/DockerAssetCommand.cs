using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Corvus.Shared;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DockerAssetCommand(string Kind, string Operation, string Target,
    string? Confirmation = null, bool AcceptDataLoss = false, string? Container = null)
{
    private static bool FullId(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
    private static bool Name(string name) => name.Length is >= 2 and <= 128 && char.IsAsciiLetterOrDigit(name[0])
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    // Resolve explicit tags on Docker Hub only. Never accept URLs, credentials or arbitrary registry hosts.
    private static bool Image(string value) => Regex.IsMatch(value,
        @"\A(?:[a-z0-9]+(?:[_-][a-z0-9]+)*/)?[a-z0-9]+(?:[._-][a-z0-9]+)*:[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    internal bool Valid()
    {
        if (Target is not { Length: > 0 and <= 255 } ||
            AcceptDataLoss != (Kind == "volumes" && Operation == "delete") ||
            (Operation == "delete" ? Confirmation != Target : Confirmation != null) ||
            (Operation is "connect" or "disconnect" ? !FullId(Container) : Container != null)) return false;
        return (Kind, Operation) switch
        {
            ("images", "pull") => Image(Target),
            ("images", "delete") => Target.StartsWith("sha256:", StringComparison.Ordinal) && FullId(Target[7..]),
            ("volumes", "create" or "delete") => Name(Target),
            ("networks", "create") => Name(Target) && Target is not ("bridge" or "none" or "host" or "ingress" or "docker_gwbridge"),
            ("networks", "delete" or "connect" or "disconnect") => FullId(Target),
            _ => false
        };
    }

    internal async Task<int> RunAsync(HttpClient http, CancellationToken ct)
    {
        if (!Valid()) return 400;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Operation == "pull" ? 180 : 20));
        ct = timeout.Token;
        if (Kind != "images")
        {
            using var list = await http.GetAsync(DockerAssets.PathFor(Kind), HttpCompletionOption.ResponseHeadersRead, ct);
            list.EnsureSuccessStatusCode();
            await list.Content.LoadIntoBufferAsync(DockerAssets.MaxBytes, ct);
            var rows = DockerAssets.Read(Kind, await list.Content.ReadAsByteArrayAsync(ct));
            if (Operation == "create")
            {
                if (rows.Any(x => x.Name == Target)) return 409;
            }
            else
            {
                var row = rows.SingleOrDefault(x => x.Id == Target);
                if (row == null) return 404;
                if (Kind == "volumes" ? row.Driver != "local" :
                    row.Driver != "bridge" || row.Name is "bridge" or "host" or "none" or "docker_gwbridge" or "ingress")
                    return 403;
            }
        }

        using var request = BuildRequest();
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            return (int)response.StatusCode switch
            {
                400 => 400, 404 => 404, 409 => 409, 403 when Kind == "networks" && Operation == "delete" => 409,
                401 or 403 => 403, 429 => 429, _ => 502
            };
        if (Operation == "pull")
        {
            // A pull can report failure within an HTTP 200 newline-delimited progress stream.
            await response.Content.LoadIntoBufferAsync(DockerAssets.MaxBytes, ct);
            using var reader = new StringReader(await response.Content.ReadAsStringAsync(ct));
            bool status = false;
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var record = JsonDocument.Parse(line);
                var entry = record.RootElement;
                if (entry.TryGetProperty("error", out _) || entry.TryGetProperty("errorDetail", out _)) return 502;
                status = (!entry.TryGetProperty("id", out var id) || string.IsNullOrEmpty(id.GetString()))
                    && entry.TryGetProperty("status", out var state) && state.GetString() is { } message
                    && MatchesPulledImage(message);
            }
            return status ? 204 : 502;
        }
        return 204;
    }

    private bool MatchesPulledImage(string message)
    {
        const string downloaded = "Status: Downloaded newer image for ";
        const string current = "Status: Image is up to date for ";
        var reference = message.StartsWith(downloaded, StringComparison.Ordinal) ? message[downloaded.Length..]
            : message.StartsWith(current, StringComparison.Ordinal) ? message[current.Length..] : "";
        if (reference.StartsWith("docker.io/", StringComparison.Ordinal)) reference = reference["docker.io/".Length..];
        static string Qualified(string image) => image.Contains('/') ? image : "library/" + image;
        return Qualified(reference) == Qualified(Target);
    }

    private HttpRequestMessage BuildRequest()
    {
        if (Operation == "delete")
            return new(HttpMethod.Delete, $"/{Kind}/{Target}" + (Kind == "images" ? "?noprune=true" : ""));
        if (Operation == "pull")
        {
            var parts = Target.Split(':');
            return new(HttpMethod.Post, $"/images/create?fromImage=docker.io/{parts[0]}&tag={parts[1]}");
        }
        var path = Operation == "create" ? $"/{Kind}/create" : $"/networks/{Target}/{Operation}";
        using var payload = new MemoryStream();
        using (var json = new Utf8JsonWriter(payload))
        {
            json.WriteStartObject();
            if (Operation == "create")
            {
                json.WriteString("Name", Target);
                json.WriteString("Driver", Kind == "networks" ? "bridge" : "local");
                if (Kind == "networks") json.WriteBoolean("CheckDuplicate", true);
            }
            else json.WriteString("Container", Container);
            json.WriteEndObject();
        }
        return new(HttpMethod.Post, path) { Content = new ByteArrayContent(payload.ToArray())
            { Headers = { ContentType = new("application/json") } } };
    }
}
