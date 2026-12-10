using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

namespace SATAxis.Api.Security;

public static class ReportRequestLimits
{
    public const string Responses = "reportviews";
    public const string Direct = "reportdirect";

    public static void Configure(RateLimiterOptions options, IConfiguration configuration)
    {
        options.AddConcurrencyLimiter(Responses, limiter =>
        {
            limiter.PermitLimit = Math.Clamp(configuration.GetValue("SATAxis:ReportViews:ConcurrentResponses", 8), 1, 16);
            limiter.QueueLimit = 64;
            limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        });
        // Compatibilidad HTTP anterior: no permitir que pedidos simultáneos
        // esquiven los cupos del Worker y acumulen generadores en la API.
        options.AddConcurrencyLimiter(Direct, limiter =>
        {
            limiter.PermitLimit = Math.Clamp(configuration.GetValue("SATAxis:ReportExports:ConcurrentDirectRequests", 1), 1, 4);
            limiter.QueueLimit = 0;
        });
    }
}
