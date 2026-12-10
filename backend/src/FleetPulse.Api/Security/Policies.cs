using System.Security.Cryptography;
using System.Text;

namespace FleetPulse.Api.Security;

public static class Roles
{
    public const string Dispatcher = "fleet-dispatcher";
    public const string Viewer = "fleet-viewer";
}

public static class Policies
{
    public const string CanView = nameof(CanView);
    public const string CanDispatch = nameof(CanDispatch);
}

/// <summary>
/// Devices authenticate with a shared key in the X-Device-Key header (kept in Vault).
/// A production system would issue per-device credentials or mTLS certificates.
/// </summary>
public sealed class DeviceKeyFilter(IConfiguration config) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var expected = config["Telemetry:DeviceKey"];
        var provided = ctx.HttpContext.Request.Headers["X-Device-Key"].ToString();

        if (string.IsNullOrEmpty(expected) || !FixedTimeEquals(expected, provided))
            return Results.Problem("Missing or invalid X-Device-Key header.", statusCode: StatusCodes.Status401Unauthorized);

        return await next(ctx);
    }

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
