using System.Text.Json;
using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

public partial class AgentDockerClient
{
    internal static ResourceLimits ReadLimits(byte[] inspect, string id)
    {
        using var doc = JsonDocument.Parse(inspect);
        if (doc.RootElement.GetProperty("Id").GetString() != id) throw new InvalidDataException();
        var host = doc.RootElement.GetProperty("HostConfig");
        var restart = host.GetProperty("RestartPolicy");
        var name = restart.GetProperty("Name").GetString();
        long swap = host.GetProperty("MemorySwap").GetInt64();
        return new(host.GetProperty("NanoCpus").GetInt64() / 1e9,
            host.GetProperty("Memory").GetInt64() / ResourceLimits.MiB,
            swap < 0 ? -1 : swap / ResourceLimits.MiB,
            string.IsNullOrEmpty(name) ? "no" : name, restart.GetProperty("MaximumRetryCount").GetInt32());
    }

    internal static byte[] UpdatePayload(ResourceLimits changes)
    {
        if (!changes.Valid()) throw new InvalidDataException();
        using var body = new MemoryStream();
        using (var writer = new Utf8JsonWriter(body))
        {
            writer.WriteStartObject();
            if (changes.CpuCores is double cpu)
                writer.WriteNumber("NanoCpus", (long)Math.Round(cpu * 1e9));
            if (changes.MemoryMb is long memory)
            {
                writer.WriteNumber("Memory", memory * ResourceLimits.MiB);
                if (changes.MemorySwapMb is long swap)
                    writer.WriteNumber("MemorySwap", swap < 0 ? -1 : swap * ResourceLimits.MiB);
            }
            if (changes.RestartPolicy is string policy)
            {
                writer.WriteStartObject("RestartPolicy");
                writer.WriteString("Name", policy);
                writer.WriteNumber("MaximumRetryCount", policy == "on-failure" ? changes.MaximumRetryCount ?? 0 : 0);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return body.ToArray();
    }

    internal static bool Applied(string id, byte[] payload, byte[] result, byte[] inspect)
    {
        using var update = JsonDocument.Parse(result);
        if (update.RootElement.TryGetProperty("Warnings", out var warnings) &&
            warnings.ValueKind != JsonValueKind.Null &&
            (warnings.ValueKind != JsonValueKind.Array || warnings.GetArrayLength() != 0)) return false;
        using var expected = JsonDocument.Parse(payload);
        using var actual = JsonDocument.Parse(inspect);
        if (actual.RootElement.GetProperty("Id").GetString() != id) return false;
        var host = actual.RootElement.GetProperty("HostConfig");
        foreach (var property in expected.RootElement.EnumerateObject())
        {
            if (!host.TryGetProperty(property.Name, out var value)) return false;
            if (property.Name == "RestartPolicy")
            {
                foreach (var field in property.Value.EnumerateObject())
                    if (!value.TryGetProperty(field.Name, out var item) || !JsonElement.DeepEquals(item, field.Value))
                        return false;
            }
            else if (!JsonElement.DeepEquals(value, property.Value)) return false;
        }
        return true;
    }

    private async Task<DockerRpcResponse> HandleResourcesAsync(DockerRpcRequest request, CancellationToken ct)
    {
        var id = request.ContainerId;
        if (!TerminalFrame.FullId(id) || request.ExpiresAtUnixMs == null) return new(false, "invalid");
        try
        {
            if (request.Action == "resources.read")
            {
                var limits = ReadLimits(await SendDockerHttpRawAsync("GET", $"/containers/{id}/json", ct), id!);
                return limits.Valid(snapshot: true) ? new(true, Limits: limits) : new(false, "unavailable");
            }
            if (request.Action != "resources.update" || request.Limits is not { } changes || !changes.Valid())
                return new(false, "invalid");
            var payload = UpdatePayload(changes);
            var result = await SendDockerHttpRawAsync("POST", $"/containers/{id}/update", ct, payload);
            var current = await SendDockerHttpRawAsync("GET", $"/containers/{id}/json", ct);
            return Applied(id!, payload, result, current) ? new(true) : new(false, "unconfirmed");
        }
        catch (Exception) { return new(false, "unavailable"); }
    }
}
