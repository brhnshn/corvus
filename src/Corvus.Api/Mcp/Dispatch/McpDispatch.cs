using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Corvus.Api.Mcp.Catalog;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing.Template;

namespace Corvus.Api.Mcp;

// This feature exists only on a new, server-created context. No incoming identity
// headers, cookies, route values or raw URLs are accepted from a tool call.
internal sealed record McpPrincipal(string Owner);
internal sealed class McpDispatch(EndpointDataSource endpoints, IServiceScopeFactory scopes)
{
    private sealed record BodyFeature(bool CanHaveBody) : IHttpRequestBodyDetectionFeature;

    public async Task<McpResult> Run(McpConnection grant, McpOperation op, McpInvocation call,
        McpTerminal? terminal, CancellationToken ct, McpDownload? download = null)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (!await services.GetRequiredService<McpAccess>().CanExecuteAsync(grant, op, call.SystemId ?? "hub", call.ResourceId ?? "")) return McpResult.Error("revoked");
        using var binding = McpAccess.Bind(grant);
        var context = new DefaultHttpContext { RequestServices = services };
        var req = context.Request;
        req.Method = op.Method;
        req.Scheme = "https";
        req.Host = new HostString("corvus.internal");
        req.Headers.Origin = "https://corvus.internal";
        req.Path = PathString.FromUriComponent(call.Path);
        req.QueryString = new QueryString(call.QueryString);
        req.Headers["X-System-Id"] = call.SystemId ?? "local-host";
        if (!string.IsNullOrEmpty(call.IfMatch)) req.Headers.IfMatch = call.IfMatch;
        context.Features.Set(new McpPrincipal(grant.Owner));
        if (terminal != null) context.Features.Set<IHttpWebSocketFeature>(terminal);
        context.Features.Set<IHttpRequestBodyDetectionFeature>(new BodyFeature(call.Body != null));
        if (call.Body != null)
        {
            var bytes = Encoding.UTF8.GetBytes(call.Body);
            req.ContentLength = bytes.Length;
            req.ContentType = "application/json";
            req.Body = new MemoryStream(bytes, false);
        }
        var endpoint = Resolve(op, req);
        if (endpoint?.RequestDelegate is null) return McpResult.Error("unmapped_operation");
        context.SetEndpoint(endpoint);
        var setup = services.GetRequiredService<Services.SetupAccess>();
        if (!setup.Allowed(Services.SetupGate.Required(context),out var revoked)) return McpResult.Error("setup_denied");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct,revoked);
        if (op.Stream) timeout.CancelAfter(TimeSpan.FromSeconds(3));
        context.RequestAborted = timeout.Token;
        var response = context.Response;
        using var buffer = new McpBuffer(op.Stream ? 65536 : 8 * 1024 * 1024);
        response.Body = download == null ? buffer : download.Create();
        try
        {
            if (call.SystemId is string id && !McpTarget.Matches(id,
                services.GetRequiredService<Services.Systems.ISystemTunnelManager>().GetConnection(id)))
                return McpResult.Error("connection_changed");
            await endpoint.RequestDelegate(context);
            await response.BodyWriter.FlushAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (op.Stream && !ct.IsCancellationRequested) { }
        catch (McpBuffer.LimitReached) when (op.Stream) { }
        catch (McpBuffer.LimitReached) { return McpResult.Error("response_too_large"); }
        finally { await response.CompleteAsync(); }
        int status = response.StatusCode;
        if (status is < 200 or >= 300)
            return new McpResult(new JsonObject { ["status"]=status, ["error"]="panel_request_rejected" }, true);
        if (download != null)
        {
            await response.Body.FlushAsync(ct);
            return new(new JsonObject { ["totalBytes"]=response.Body.Length, ["next"]="job_download", ["offset"]=0 });
        }
        var data = buffer.GetBuffer().AsMemory(0,(int)buffer.Length);
        if (op.Stream)
            return new(new JsonObject { ["snapshot"] = Encoding.UTF8.GetString(data.Span), ["bounded"]=true });
        if (data.Length == 0) return new(new JsonObject { ["status"]=status });
        if (response.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
        {
            var value = op.Project(JsonElement.Parse(data.Span));
            if (op.Id == "memory_read")
            {
                var memory = JsonNode.Parse(value.GetRawText())!.AsObject();
                memory["agentOffline"] = call.SystemId != "local-host" &&
                    !services.GetRequiredService<Services.Systems.ISystemTunnelManager>().IsConnected(call.SystemId!);
                return new(memory);
            }
            return new(JsonNode.Parse(value.GetRawText()), value.ValueKind == JsonValueKind.Object &&
                value.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.False);
        }
        if (op.Id is "backup_download" or "backups_download" || response.Headers.ContentDisposition.Count > 0)
            return new(new JsonObject { ["base64"]=Convert.ToBase64String(data.Span) });
        return new(new JsonObject { ["text"]=Encoding.UTF8.GetString(data.Span) });
    }

    private RouteEndpoint? Resolve(McpOperation op, HttpRequest req)
    {
        foreach (var ep in endpoints.Endpoints.OfType<RouteEndpoint>())
        {
            var template = ep.RoutePattern.RawText?.Trim('/');
            if (template == null || !template.StartsWith("api/",StringComparison.Ordinal) ||
                !string.Equals(template, op.Route.Trim('/'), StringComparison.OrdinalIgnoreCase) ||
                ep.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(op.Method) != true) continue;
            var values = new RouteValueDictionary();
            if (!new TemplateMatcher(TemplateParser.Parse(template), new()).TryMatch(req.Path,values)) continue;
            req.RouteValues = values;
            return ep;
        }
        return null;
    }
}

internal sealed class McpBuffer(int limit) : MemoryStream
{
    internal sealed class LimitReached : IOException { }
    private void Check(int count)
    {
        if (Position + count > limit) throw new LimitReached();
    }
    public override void Write(byte[] b,int off,int count) { Check(count); base.Write(b,off,count); }
    public override void Write(ReadOnlySpan<byte> b) { Check(b.Length); base.Write(b); }
    public override void WriteByte(byte b) { Check(1); base.WriteByte(b); }
    public override Task WriteAsync(byte[] b,int off,int count,CancellationToken ct)
    { Check(count); return base.WriteAsync(b,off,count,ct); }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> b,CancellationToken ct=default)
    { Check(b.Length); return base.WriteAsync(b,ct); }
}
