using Corvus.Api.Models;

namespace Corvus.Api.Endpoints;

// Operations without an agent implementation must never fall back to the hub.
public sealed class LocalDockerFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (request.Headers["X-System-Id"].Concat(request.Query["systemId"])
            .Any(id => id?.Trim() != "local-host"))
        {
            return ValueTask.FromResult<object?>(Results.Json(
                new GenericApiResponse(false, "Bu işlem yalnızca yerel Docker sunucusunda kullanılabilir."),
                CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: 400));
        }
        return next(context);
    }
}
