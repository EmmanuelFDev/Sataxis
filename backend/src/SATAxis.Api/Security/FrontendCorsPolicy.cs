using Microsoft.AspNetCore.Cors.Infrastructure;
using SATAxis.Api.Middleware;

namespace SATAxis.Api.Security;

public static class FrontendCorsPolicy
{
    public static void Configure(CorsPolicyBuilder policy, string[] origins)
    {
        if (origins.Length == 0)
        {
            // La interfaz servida desde el mismo origen no necesita CORS.
            policy.SetIsOriginAllowed(_ => false);
            return;
        }

        policy.WithOrigins(origins)
            .AllowCredentials()
            .WithHeaders("Authorization", "Content-Type", "Accept", "X-Correlation-ID", "X-Requested-With", "X-SignalR-User-Agent",
                QueryCancellationMiddleware.QueryIdHeader, QueryCancellationMiddleware.TimeoutHeader, "Idempotency-Key")
            .WithExposedHeaders("Idempotency-Key", "Idempotency-Replayed")
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
            .SetPreflightMaxAge(TimeSpan.FromHours(1));
    }
}
