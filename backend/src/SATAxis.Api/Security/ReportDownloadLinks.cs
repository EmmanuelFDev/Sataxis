using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Caching.Memory;

namespace SATAxis.Api.Security;

// El navegador descarga directamente a disco. El permiso protegido sólo sirve
// para POST del archivo indicado y durante un minuto. Se vuelve a validar el JWT
// con el mismo circuito que cualquier petición autenticada de la aplicación.
public sealed class ReportDownloadLinks(IDataProtectionProvider protection, TimeProvider? clock = null) : IDisposable
{
    private readonly IDataProtector _protector = protection.CreateProtector("SATAxis.ReportDownload.v1");
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly MemoryCache _deliveries = new(new MemoryCacheOptions { SizeLimit = 1024 });
    private sealed record Permission(Guid ReportId, string Bearer, string FileName, DateTimeOffset ExpiresAt, Guid DeliveryId);
    private sealed record Delivery(Guid ReportId, Guid OwnerId)
    {
        public TaskCompletionSource<int> ResponseStatus { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public sealed record DownloadLink(string Ticket, Guid DeliveryId);

    public DownloadLink Create(Guid reportId, string bearer, string fileName, Guid ownerId)
    {
        if (reportId == Guid.Empty || ownerId == Guid.Empty || string.IsNullOrWhiteSpace(bearer) || bearer.Length > 8192)
            throw new ArgumentException("No se pudo preparar el permiso de descarga.");
        var safeName = new string(fileName.Take(200).Where(character => !char.IsControl(character)
            && character is not '/' and not '\\' and not ':' and not '"' and not '<' and not '>' and not '|' and not '?' and not '*').ToArray()).Trim();
        if (safeName.Length == 0) safeName = "sataxis-reporte";
        var deliveryId = Guid.NewGuid();
        var permission = new Permission(reportId, bearer, safeName, _clock.GetUtcNow().AddMinutes(1), deliveryId);
        var ticket = _protector.Protect(JsonSerializer.Serialize(permission));
        _deliveries.Set(deliveryId, new Delivery(reportId, ownerId), new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2)
        });
        return new DownloadLink(ticket, deliveryId);
    }

    public async Task<int?> WaitForDeliveryAsync(Guid reportId, Guid deliveryId, Guid ownerId, CancellationToken ct)
    {
        if (!_deliveries.TryGetValue<Delivery>(deliveryId, out var delivery) || delivery is null
            || delivery.ReportId != reportId || delivery.OwnerId != ownerId) return null;
        try
        {
            return await delivery.ResponseStatus.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
        catch (TimeoutException)
        {
            return 0;
        }
    }

    public async Task<string?> ReadBearerAsync(HttpRequest request)
    {
        if (!IsDownload(request, out _) || request.ContentLength > 32768 || !request.HasFormContentType
            || request.ContentType?.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) != true) return null;
        try
        {
            var feature = request.HttpContext.Features.Get<IFormFeature>();
            if (feature?.Form is null)
            {
                feature = new FormFeature(request, new FormOptions { ValueCountLimit = 1, KeyLengthLimit = 16, ValueLengthLimit = 16384 });
                request.HttpContext.Features.Set(feature);
                await feature.ReadFormAsync(request.HttpContext.RequestAborted);
            }
            var permission = Read(request);
            if (permission is null) return null;
            if (_deliveries.TryGetValue<Delivery>(permission.DeliveryId, out var delivery)
                && delivery is not null && delivery.ReportId == permission.ReportId)
            {
                // El estado sólo confirma las cabeceras. El navegador conserva la transferencia.
                var response = request.HttpContext.Response;
                response.OnStarting(() =>
                {
                    var status = response.StatusCode;
                    if (status is >= 200 and < 300
                        && !response.Headers.ContentDisposition.ToString().StartsWith("attachment;", StringComparison.OrdinalIgnoreCase))
                        status = StatusCodes.Status500InternalServerError;
                    delivery.ResponseStatus.TrySetResult(status);
                    return Task.CompletedTask;
                });
            }
            return permission.Bearer;
        }
        catch (InvalidDataException) { return null; }
    }
    public string? ReadFileName(HttpRequest request) => Read(request)?.FileName;

    private Permission? Read(HttpRequest request)
    {
        if (!IsDownload(request, out var id)) return null;
        var ticket = request.HttpContext.Features.Get<IFormFeature>()?.Form?["ticket"].ToString() ?? "";
        if (ticket.Length is 0 or > 16384) return null;
        try
        {
            var permission = JsonSerializer.Deserialize<Permission>(_protector.Unprotect(ticket));
            return permission is not null && permission.ReportId == id && permission.ExpiresAt > _clock.GetUtcNow() ? permission : null;
        }
        catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or JsonException or FormatException) { return null; }
    }

    private static bool IsDownload(HttpRequest request, out Guid id)
    {
        id = Guid.Empty;
        if (!HttpMethods.IsPost(request.Method) || !request.Path.StartsWithSegments("/api/reports/runs", out var remaining)) return false;
        var segments = remaining.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments is { Length: 2 } && segments[1] == "download" && Guid.TryParse(segments[0], out id);
    }

    public void Dispose() => _deliveries.Dispose();
}
