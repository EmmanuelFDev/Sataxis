using System.Globalization;

namespace SATAxis.Api.Middleware;

/// <summary>Marca consultas POST sin efectos persistentes, además de las lecturas GET.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class CancellableQueryAttribute : Attribute { }

public sealed class QueryCancellationRequest : IDisposable
{
    private readonly CancellationTokenSource _deadline;
    private readonly CancellationTokenSource _linked;
    public CancellationToken Token { get; }
    public CancellationToken ConnectionAborted { get; }
    public bool ClientCancelled { get; private set; }
    public bool TimedOut => _deadline.IsCancellationRequested && !ClientCancelled && !ConnectionAborted.IsCancellationRequested;

    public QueryCancellationRequest(CancellationToken connectionAborted, TimeSpan timeout)
    {
        ConnectionAborted = connectionAborted;
        _deadline = new CancellationTokenSource(timeout);
        _linked = CancellationTokenSource.CreateLinkedTokenSource(connectionAborted, _deadline.Token);
        Token = _linked.Token;
    }

    public void CancelFromClient()
    {
        ClientCancelled = true;
        try { _linked.Cancel(); }
        catch (ObjectDisposedException) { /* La consulta terminó al mismo tiempo que su cancelación. */ }
    }

    public void Dispose() { _linked.Dispose(); _deadline.Dispose(); }
}

public sealed class QueryCancellationMiddleware(RequestDelegate next)
{
    public const string QueryIdHeader = "X-SATAxis-Query-Id";
    public const string TimeoutHeader = "X-SATAxis-Query-Timeout-Ms";

    public async Task InvokeAsync(HttpContext context)
    {
        var isQuery = context.Request.Path.StartsWithSegments("/api")
            && !context.Request.Path.StartsWithSegments("/api/hubs")
            && (HttpMethods.IsGet(context.Request.Method)
                || context.GetEndpoint()?.Metadata.GetMetadata<CancellableQueryAttribute>() is not null);
        if (!isQuery) { await next(context); return; }

        var milliseconds = 60_000;
        if (int.TryParse(context.Request.Headers[TimeoutHeader], NumberStyles.None,
            CultureInfo.InvariantCulture, out var requested))
            milliseconds = Math.Clamp(requested, 1_000, 300_000);
        var original = context.RequestAborted;
        using var request = new QueryCancellationRequest(original, TimeSpan.FromMilliseconds(milliseconds));
        context.Features.Set(request);
        context.RequestAborted = request.Token;
        try { await next(context); }
        finally { context.RequestAborted = original; context.Features.Set<QueryCancellationRequest>(null); }
    }
}
