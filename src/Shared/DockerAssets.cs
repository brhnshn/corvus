using System.Text.Json;

namespace Corvus.Shared;

public sealed record DockerAsset(string Id, string Name, string? Driver = null, long? SizeBytes = null);

internal static class DockerAssets
{
    internal const int MaxRows = 1024;
    internal const int MaxBytes = 8 * 1024 * 1024;
    internal static string? PathFor(string kind) => kind switch
    {
        "images" => "/images/json",
        "networks" => "/networks",
        "volumes" => "/volumes",
        _ => null
    };

    private static bool Identifier(string? value) => value is { Length: > 0 and <= 256 } &&
        char.IsAsciiLetterOrDigit(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    private static bool Digest(string? id) => id is { Length: 64 } && id.All(char.IsAsciiHexDigit);

    internal static bool Valid(string kind, DockerAsset? item)
    {
        if (item?.Name is not { Length: > 0 and <= 380 } name) return false;
        if (kind == "images")
            return item.Id is { Length: 71 } && item.Id.StartsWith("sha256:", StringComparison.Ordinal)
                && Digest(item.Id[7..]) && item.Driver == null && item.SizeBytes >= 0 &&
                char.IsAsciiLetterOrDigit(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '/' or '-' or '_' or ':');
        if (item.SizeBytes != null || !Identifier(item.Driver) || !Identifier(name)) return false;
        return kind switch
        {
            "volumes" => item.Id == name,
            "networks" => Digest(item.Id),
            _ => false
        };
    }

    // Project a bounded subset. Raw labels, mounts, IP addresses and driver options never cross the tunnel.
    internal static DockerAsset[] Read(string kind, byte[] payload)
    {
        if (PathFor(kind) == null || payload.Length > MaxBytes) throw new InvalidDataException();
        using var document = JsonDocument.Parse(payload);
        var entries = document.RootElement;
        if (kind == "volumes")
        {
            if (entries.TryGetProperty("Warnings", out var warnings) && warnings.ValueKind != JsonValueKind.Null &&
                warnings.GetArrayLength() != 0) throw new InvalidDataException();
            entries = entries.GetProperty("Volumes");
            if (entries.ValueKind == JsonValueKind.Null) return [];
        }
        if (entries.GetArrayLength() > MaxRows) throw new InvalidDataException();
        var result = new List<DockerAsset>(entries.GetArrayLength());
        foreach (var entry in entries.EnumerateArray())
        {
            DockerAsset item;
            if (kind == "images")
            {
                var id = entry.GetProperty("Id").GetString()!;
                var name = id;
                if (entry.TryGetProperty("RepoTags", out var tags) && tags.ValueKind != JsonValueKind.Null &&
                    tags.GetArrayLength() > 0 && tags[0].GetString() is { } tag && tag != "<none>:<none>")
                    name = tag;
                item = new(id, name, SizeBytes: entry.GetProperty("Size").GetInt64());
            }
            else
            {
                var name = entry.GetProperty("Name").GetString()!;
                item = new(kind == "volumes" ? name : entry.GetProperty("Id").GetString()!, name,
                    entry.GetProperty("Driver").GetString());
            }
            if (!Valid(kind, item)) throw new InvalidDataException();
            result.Add(item);
        }
        return result.OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();
    }
}
