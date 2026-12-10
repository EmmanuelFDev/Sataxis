using Microsoft.AspNetCore.Http;

namespace SATAxis.Api.Security;

public static class SignalRHubQueryToken
{
    public static string? Read(HttpRequest request)
    {
        var path = request.Path;
        if (!path.StartsWithSegments("/api/hubs/executionqueue", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWithSegments("/api/hubs/governedoperations", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = request.Query["access_token"].ToString();
        return string.IsNullOrEmpty(token) ? null : token;
    }
}
