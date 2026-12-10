using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Caching.Memory;

namespace SATAxis.Api.Middleware;

/// <summary>La cancelación explícita atraviesa proxies que demoran el cierre de la conexión original.</summary>
public sealed class QueryCancellationRegistry : IDisposable
{
    private readonly ConcurrentDictionary<(string Owner, Guid Id), QueryCancellationRequest> _active = new();
    private readonly MemoryCache _cancelled = new(new MemoryCacheOptions { SizeLimit = 4096 });

    public bool Register(string owner, Guid id, QueryCancellationRequest request)
    {
        var key = (owner, id);
        if (!_active.TryAdd(key, request)) return false;
        // La cancelación puede llegar antes de que MVC comience la lectura.
        if (_cancelled.TryGetValue(key, out _)) request.CancelFromClient();
        return true;
    }

    public void Complete(string owner, Guid id) => _active.TryRemove((owner, id), out _);

    public void Cancel(string owner, Guid id)
    {
        var key = (owner, id);
        _cancelled.Set(key, true, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2), Size = 1 });
        if (_active.TryGetValue(key, out var request)) request.CancelFromClient();
    }

    public static string? Owner(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true
        ? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") : null;

    public void Dispose() => _cancelled.Dispose();
}

/// <summary>Registra después de autenticar y antes de enlazar CancellationToken en los controladores.</summary>
public sealed class QueryCancellationFilter(QueryCancellationRegistry registry) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        var request = http.Features.Get<QueryCancellationRequest>();
        var rawId = http.Request.Headers[QueryCancellationMiddleware.QueryIdHeader];
        var owner = QueryCancellationRegistry.Owner(http.User);
        if (request is null || owner is null || rawId.Count == 0) { await next(); return; }
        if (rawId.Count != 1 || !Guid.TryParse(rawId[0], out var id) || id == Guid.Empty)
        {
            context.Result = new BadRequestObjectResult(new { message = "El identificador de la consulta no es válido." });
            return;
        }
        if (!registry.Register(owner, id, request))
        {
            context.Result = new BadRequestObjectResult(new { message = "El identificador de la consulta ya está en uso." });
            return;
        }
        try { request.Token.ThrowIfCancellationRequested(); await next(); }
        finally { registry.Complete(owner, id); }
    }
}
