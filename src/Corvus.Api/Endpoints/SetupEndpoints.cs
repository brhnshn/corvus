using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Corvus.Api.Services.Auth;

namespace Corvus.Api.Endpoints;

public static class SetupEndpoints
{
    public static void MapSetupEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/setup");
        group.MapGet("/status", Status);
        group.MapPost("/claim", Claim);
        var admin = group.MapGroup("").AddEndpointFilter<CorvusAuthFilter>().RequireAdmin();
        admin.MapGet("/checks", async (HttpContext ctx, SetupProbe probe, CancellationToken ct) =>
            !Admin(ctx) ? Results.StatusCode(403) : Results.Json(await probe.Run(ct), CorvusJsonSerializerContext.Default.SetupChecks));
        admin.MapPut("/policy", Save);
        admin.MapPost("/complete", (SetupComplete body, HttpContext ctx, SetupAccess access) =>
            !Admin(ctx) ? Results.StatusCode(403) : Result(access.Save(body.Revision,6,null,ctx.User.Identity!.Name!)));
    }

    private static bool Admin(HttpContext ctx) => ctx.User.IsInRole("admin") &&
        ctx.User.Identity?.Name != null && HostTerminalEndpoints.ValidTarget(ctx.Request,"local-host");

    private static async Task<IResult> Status(HttpContext ctx, SetupAccess access, IAuthService auth)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var state = access.Status;
        if (state.Policy != null && auth.IsAuthEnabled)
        {
            var user = auth.CheckProxyAuthHeader(ctx.Request.Headers,ForwardedHeadersTrust.GetPeerAddress(ctx));
            if (string.IsNullOrEmpty(user))
            {
                var session = await auth.ValidateSessionTokenAsync(ctx.Request.Cookies["corvus_session"]);
                if (session.IsValid) user = session.Username;
            }
            if (!string.IsNullOrEmpty(user) && await auth.GetUserRoleAsync(user) == "admin") return Result(state);
        }
        return Result(new SetupStatus(state.NeedsClaim,false,0,0,null));
    }

    private static IResult Claim(SetupClaim body, HttpContext ctx, SetupAccess access,
        IAuthService auth, ILoginRateLimiter limiter)
    {
        var key = "setup:" + ctx.Connection.RemoteIpAddress;
        if (!auth.IsAuthEnabled || !access.Status.NeedsClaim) return Results.StatusCode(409);
        if (limiter.IsRateLimited(key)) return Results.StatusCode(429);
        if (!access.Claim(body))
        {
            limiter.RecordFailure(key);
            return Results.BadRequest();
        }
        limiter.Reset(key);
        return Results.Json(new GenericApiResponse(true,null),CorvusJsonSerializerContext.Default.GenericApiResponse);
    }

    private static async Task<IResult> Save(SetupUpdate body, HttpContext ctx, SetupAccess access,
        SetupProbe probe, CancellationToken ct)
    {
        if (!Admin(ctx)) return Results.StatusCode(403);
        if (body.Policy == null || body.Step is < 2 or > 5) return Results.BadRequest();
        var state = access.Status;
        if (state.Policy == null || state.Revision != body.Revision) return Results.Conflict();
        var added = body.Policy.Flags & ~state.Policy.Flags;
        if (added != HostFeature.None)
        {
            var checks = await probe.Run(ct);
            var ready = new SetupPolicy(checks.Docker,checks.Systemd,checks.Terminal,checks.Files);
            if ((added & ~ready.Flags) != 0) return Results.StatusCode(422);
        }
        return Result(access.Save(body.Revision,body.Step,body.Policy,ctx.User.Identity!.Name!));
    }

    private static IResult Result(SetupStatus? state) => state == null ? Results.Conflict() :
        Results.Json(state,CorvusJsonSerializerContext.Default.SetupStatus);
}
