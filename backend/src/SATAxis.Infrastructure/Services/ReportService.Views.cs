using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static readonly JsonSerializerOptions ViewJson = new(JsonSerializerDefaults.Web);
    private sealed record ViewPayload(string Purpose, string ReportCode, ReportQueryRequest Query, string DefinitionVersion,
        int Version = 1, string? CapturedTimeZone = null);

    public Task<bool> HasPendingViewAsync(int reportConcurrency, CancellationToken cancellationToken = default)
    {
        if (reportConcurrency < 1) return Task.FromResult(false);
        var now = DateTimeOffset.UtcNow;
        var cutoff = now - ReportViewContracts.Lifetime;
        return _db.ExecutionQueueItems.AsNoTracking().AnyAsync(item => item.QueueName == ExecutionQueueNames.ReportViews
            && item.RequestSource == ReportViewContracts.RequestSource && !item.IsDeleted
            && item.Status == ExecutionQueueStatuses.Queued && !item.CancelRequested && item.AvailableAt <= now && item.CreatedAt >= cutoff
            && _db.ExecutionQueueItems.Count(active => active.QueueName == ExecutionQueueNames.ReportViews
                && active.Status == ExecutionQueueStatuses.Running && !active.IsDeleted) < reportConcurrency, cancellationToken);
    }

    public async Task<ReportViewResult> RequestViewAsync(ReportViewRequest request, CancellationToken cancellationToken = default)
    {
        if (request.RequestId == Guid.Empty || request.Query is null || string.IsNullOrWhiteSpace(request.Query.ReportCode))
            throw new ArgumentException("La solicitud de vista debe identificar el reporte y la consulta.");
        if (request.Query.ReportCode.Length > 256 || request.Query.SortBy?.Length > 128)
            throw new ArgumentException("El reporte o la columna de ordenamiento supera la longitud admitida.");
        if (_queue is null) throw new InvalidOperationException("La cola de vistas de reportes no está disponible.");
        if (Encoding.UTF8.GetByteCount(request.Query.FiltersJson ?? "{}") > 32768)
            throw new ArgumentException("La configuración de la vista supera el límite de 32 KiB.");
        var actor = await RequireActiveViewActorAsync(_reportActor?.SysUserPublicId, cancellationToken);
        var filters = ParseReportFilters(request.Query.FiltersJson);
        var code = EffectiveReportCode(request.Query.ReportCode, filters).ToUpperInvariant();
        await RequireSourceReportPermissionAsync(code, _reportActor?.SysUserPublicId, cancellationToken, filters: filters);
        RequireBoundedView(code);
        ValidateScopedReportFilters(code, filters);
        var definition = await EnsureDefinitionExecutableAsync(request.Query.ReportCode, code, cancellationToken);
        var query = request.Query with
        {
            Page = Math.Max(1, request.Query.Page), PageSize = Math.Clamp(request.Query.PageSize, 1, 200),
            SortDir = string.Equals(request.Query.SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc",
            FiltersJson = JsonSerializer.Serialize(filters.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal), ViewJson)
        };
        var identity = new ViewPayload(ReportViewContracts.RequestSource, code, query, Convert.ToBase64String(definition?.RowVersion ?? []));
        var identityJson = JsonSerializer.Serialize(identity, ViewJson);
        await ExpireViewsAsync(cancellationToken);
        if (_db.Database.IsRelational())
        {
            await _db.ExecutionQueueItems.Where(item => item.RequestSource == ReportViewContracts.RequestSource
                && item.RequestedBySysUserId == actor && item.Status == ExecutionQueueStatuses.Completed && item.ResultJson != "{}")
                .OrderByDescending(item => item.FinishedAt).ThenByDescending(item => item.Id).Skip(8)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.ResultJson, "{}").SetProperty(item => item.PayloadJson, "{}"), cancellationToken);
        }
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            if (_db.Database.IsSqlServer())
            {
                // Serializa la admisión breve para proteger también el cupo global
                // y los identificadores repetidos entre usuarios distintos.
                const string resource = "ReportView:admission";
                await _db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @result int; EXEC @result=sys.sp_getapplock @Resource={resource},@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000; IF @result<0 THROW 50000,N'No se pudo reservar el cupo de consultas del usuario.',1;", ct);
            }
            var existing = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .Where(item => item.PublicId == request.RequestId).Select(item => new
                {
                    item.RequestedBySysUserId, item.RequestSource, item.PayloadJson, item.Status, item.CreatedAt, item.FinishedAt,
                    HasResult = item.ResultJson != "{}"
                }).SingleOrDefaultAsync(ct);
            if (existing is not null)
            {
                if (existing.RequestedBySysUserId != actor || existing.RequestSource != ReportViewContracts.RequestSource)
                    throw new ArgumentException("El identificador ya corresponde a otra consulta.");
                var expiredBefore = DateTimeOffset.UtcNow - ReportViewContracts.Lifetime;
                if (existing.Status == ExecutionQueueStatuses.Completed && (existing.FinishedAt < expiredBefore || !existing.HasResult)
                    || existing.Status != ExecutionQueueStatuses.Completed && existing.CreatedAt < expiredBefore)
                    return new ReportViewResult(request.RequestId, "Expired", "La consulta venció. Solicite una página nueva.");
                var previous = JsonSerializer.Deserialize<ViewPayload>(existing.PayloadJson, ViewJson);
                if (previous is null || JsonSerializer.Serialize(previous with { CapturedTimeZone = null }, ViewJson) != identityJson)
                    throw new ArgumentException("El identificador ya corresponde a otra consulta.");
                return await FindViewAsync(request.RequestId, ct) ?? throw new InvalidOperationException("La consulta ya no está disponible.");
            }
            var cutoff = DateTimeOffset.UtcNow - ReportViewContracts.Lifetime;
            var views = _db.ExecutionQueueItems.AsNoTracking().Where(item => item.QueueName == ExecutionQueueNames.ReportViews
                && item.RequestSource == ReportViewContracts.RequestSource);
            if (await views.CountAsync(item => item.RequestedBySysUserId == actor
                    && item.CreatedAt >= cutoff
                    && (item.Status == ExecutionQueueStatuses.Queued || item.Status == ExecutionQueueStatuses.Running), ct) >= 4)
                throw new ReportViewCapacityException("El usuario tiene cuatro consultas pendientes. Espere que finalicen o cancele la consulta anterior.");
            // Reservar también las páginas terminadas: sólo limitar trabajos activos
            // permitiría acumular resultados de 4 MiB entre miles de usuarios.
            if (await views.CountAsync(item => item.CreatedAt >= cutoff
                    && (item.Status == ExecutionQueueStatuses.Queued || item.Status == ExecutionQueueStatuses.Running)
                    || item.Status == ExecutionQueueStatuses.Completed && item.FinishedAt >= cutoff && item.ResultJson != "{}", ct)
                >= ReportViewContracts.MaximumRetainedPages)
                throw new ReportViewCapacityException("El cupo de páginas de consulta está completo. Reintente en unos instantes.");
            var zone = await _systemTimeZone.GetAsync(ct);
            if (filters.TryGetValue("reportTimeZone", out var requestedZone) && !string.IsNullOrWhiteSpace(requestedZone))
            {
                try { zone = TimeZoneInfo.FindSystemTimeZoneById(requestedZone.Trim()); }
                catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException)
                { throw new ArgumentException("La zona horaria del reporte no es válida.", error); }
            }
            var payload = JsonSerializer.Serialize(identity with { CapturedTimeZone = zone.Id }, ViewJson);
            await _queue.EnqueueAsync(new EnqueueExecutionRequest(ExecutionQueueTypes.ReportGeneration,
                QueueName: ExecutionQueueNames.ReportViews, PayloadJson: payload, Priority: "High", PriorityWeight: 0,
                RequestSource: ReportViewContracts.RequestSource, MaxAttempts: 1, ExplicitPublicId: request.RequestId), ct);
            return new ReportViewResult(request.RequestId, "Queued", "Consulta en espera.");
        }, cancellationToken);
    }

    public async Task<ReportViewResult?> FindViewAsync(Guid requestId, CancellationToken cancellationToken = default)
    {
        var actor = await RequireActiveViewActorAsync(_reportActor?.SysUserPublicId, cancellationToken);
        // Consultar el resultado no reserva ni modifica la tarea. Un reclamo
        // concurrente no debe bloquear la lectura de su última versión confirmada.
        // La admisión idempotente conserva su transacción y sus cupos originales.
        return _db.Database.IsSqlServer() && _db.Database.CurrentTransaction is null
            ? await SataxisEfTransaction.ExecuteReadOnlyAsync(_db,
                ct => FindViewForActorAsync(requestId, actor, ct), cancellationToken)
            : await FindViewForActorAsync(requestId, actor, cancellationToken);
    }

    private async Task<ReportViewResult?> FindViewForActorAsync(Guid requestId, long actor, CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow - ReportViewContracts.Lifetime;
        var item = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(item => item.PublicId == requestId && item.RequestedBySysUserId == actor
                && item.RequestSource == ReportViewContracts.RequestSource && !item.IsDeleted)
            .Select(item => new
            {
                item.Status, item.FinishedAt, item.CreatedAt, item.ErrorMessage, item.PayloadJson,
                ResultJson = item.Status == ExecutionQueueStatuses.Completed && item.FinishedAt >= cutoff ? item.ResultJson : "{}"
            }).SingleOrDefaultAsync(cancellationToken);
        if (item is null) return null;
        if (item.Status == ExecutionQueueStatuses.Completed && item.FinishedAt < cutoff
            || item.Status != ExecutionQueueStatuses.Completed && item.CreatedAt < cutoff
            || item.Status == ExecutionQueueStatuses.Completed && item.ResultJson == "{}")
            return new(requestId, "Expired", "La consulta venció. Solicite una página nueva.");
        var payload = await ValidateViewPayloadAsync(item.PayloadJson, cancellationToken);
        await RequireSourceReportPermissionAsync(payload.ReportCode, _reportActor?.SysUserPublicId, cancellationToken,
            filters: ParseReportFilters(payload.Query.FiltersJson));
        if (item.Status != ExecutionQueueStatuses.Completed)
            return new(requestId, item.Status, item.Status == ExecutionQueueStatuses.Failed
                ? ExecutionQueuePublicSerialization.SanitizeText(item.ErrorMessage) : "Preparando la página.");
        using var result = JsonDocument.Parse(item.ResultJson);
        if (!result.RootElement.TryGetProperty("page", out var page))
            throw new InvalidOperationException("El Worker no publicó una página válida.");
        return new(requestId, "Completed", "Página disponible.", page.Deserialize<ReportPageDto>(ViewJson));
    }

    public async Task CancelViewAsync(Guid requestId, CancellationToken cancellationToken = default)
    {
        var actor = await RequireActiveViewActorAsync(_reportActor?.SysUserPublicId, cancellationToken);
        var ownedId = await _db.ExecutionQueueItems.AsNoTracking().Where(item => item.PublicId == requestId
            && item.RequestSource == ReportViewContracts.RequestSource && item.RequestedBySysUserId == actor)
            .Select(item => (long?)item.Id).SingleOrDefaultAsync(cancellationToken);
        if (ownedId.HasValue)
            await _queue!.CancelByInternalIdAsync(ownedId.Value, "El usuario dejó de consultar esta página.", cancellationToken);
    }

    public async Task<ReportPageDto> GenerateViewAsync(Guid requestId, CancellationToken cancellationToken = default)
    {
        var item = await _db.ExecutionQueueItems.AsNoTracking().Where(item => item.PublicId == requestId
            && item.RequestSource == ReportViewContracts.RequestSource && item.Status == ExecutionQueueStatuses.Running)
            .Select(item => new { item.PayloadJson, item.RequestedBySysUserId, item.CreatedAt }).SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("La consulta ya no tiene un trabajo vigente.");
        if (item.CreatedAt < DateTimeOffset.UtcNow - ReportViewContracts.Lifetime)
            throw new InvalidOperationException("La consulta venció antes de comenzar su lectura.");
        var actorPublicId = await _db.SysUsers.IgnoreQueryFilters().Where(user => user.Id == item.RequestedBySysUserId)
            .Select(user => (Guid?)user.PublicId).SingleOrDefaultAsync(cancellationToken);
        var payload = await ValidateViewPayloadAsync(item.PayloadJson, cancellationToken);
        var filters = new Dictionary<string, string>(ParseReportFilters(payload.Query.FiltersJson), StringComparer.OrdinalIgnoreCase);
        if (payload.CapturedTimeZone is not null) filters["reportTimeZone"] = payload.CapturedTimeZone;
        var page = await QueryForActorAsync(payload.Query with { FiltersJson = JsonSerializer.Serialize(filters, ViewJson) }, actorPublicId, cancellationToken);
        if (JsonSerializer.SerializeToUtf8Bytes(page, ViewJson).Length > 4_194_304)
            throw new InvalidOperationException("La página supera el límite de 4 MiB. Reduzca su tamaño o solicite la exportación completa.");
        return page;
    }

    private async Task<long> RequireActiveViewActorAsync(Guid? actor, CancellationToken ct)
    {
        if (!actor.HasValue) throw new UnauthorizedAccessException("No se identificó al usuario que consulta el reporte.");
        return await _db.SysUsers.AsNoTracking().Where(user => user.PublicId == actor.Value && user.IsActive)
            .Select(user => (long?)user.Id).SingleOrDefaultAsync(ct)
            ?? throw new UnauthorizedAccessException("El usuario que solicitó el reporte ya no está habilitado.");
    }

    private async Task<ViewPayload> ValidateViewPayloadAsync(string json, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<ViewPayload>(json, ViewJson)
            ?? throw new InvalidOperationException("La consulta no contiene parámetros válidos.");
        if (payload.Version != 1 || payload.Purpose != ReportViewContracts.RequestSource)
            throw new InvalidOperationException("La versión de la consulta ya no está disponible.");
        RequireBoundedView(payload.ReportCode);
        var effective = EffectiveReportCode(payload.Query.ReportCode, ParseReportFilters(payload.Query.FiltersJson)).ToUpperInvariant();
        if (effective != payload.ReportCode) throw new InvalidOperationException("La consulta cambió de origen.");
        var definition = await EnsureDefinitionExecutableAsync(payload.Query.ReportCode, effective, ct);
        if (Convert.ToBase64String(definition?.RowVersion ?? []) != payload.DefinitionVersion)
            throw new InvalidOperationException("La definición del reporte cambió. Solicite una consulta nueva.");
        return payload;
    }

    private void RequireBoundedView(string code)
    {
        if (code != "PLATFORM_CHANGE_EVIDENCE" && !HasSqlProjection(code) && !IsBoundedList(code))
            throw new ArgumentException("Este reporte todavía no dispone de una vista acotada por Worker.");
    }

    private async Task ExpireViewsAsync(CancellationToken ct)
    {
        if (!_db.Database.IsRelational()) return;
        var cutoff = DateTimeOffset.UtcNow - ReportViewContracts.Lifetime;
        var now = DateTimeOffset.UtcNow;
        await _db.ExecutionQueueItems.Where(item => item.QueueName == ExecutionQueueNames.ReportViews
            && item.RequestSource == ReportViewContracts.RequestSource && item.CreatedAt < cutoff
            && (item.Status == ExecutionQueueStatuses.Queued || item.Status == ExecutionQueueStatuses.Running
                || item.Status == ExecutionQueueStatuses.Paused || item.Status == ExecutionQueueStatuses.Retry || item.Status == ExecutionQueueStatuses.Scheduled))
            .OrderBy(item => item.Id).Take(128).ExecuteUpdateAsync(set => set
                .SetProperty(item => item.CancelRequested, true).SetProperty(item => item.CancelRequestedAt, now)
                .SetProperty(item => item.CancelReason, "La consulta de página venció.")
                .SetProperty(item => item.FinishedAt, item => item.Status != ExecutionQueueStatuses.Running ? now : item.FinishedAt)
                .SetProperty(item => item.Status, item => item.Status != ExecutionQueueStatuses.Running ? ExecutionQueueStatuses.Cancelled : item.Status), ct);
        await _db.ExecutionQueueItems.Where(item => item.QueueName == ExecutionQueueNames.ReportViews
            && item.RequestSource == ReportViewContracts.RequestSource
            && (item.Status == ExecutionQueueStatuses.Completed && item.FinishedAt < cutoff
                || (item.Status == ExecutionQueueStatuses.Failed || item.Status == ExecutionQueueStatuses.Cancelled) && item.CreatedAt < cutoff)
            && (item.ResultJson != "{}" || item.PayloadJson != "{}"))
            .OrderBy(item => item.Id).Take(128).ExecuteUpdateAsync(set => set
                .SetProperty(item => item.ResultJson, "{}").SetProperty(item => item.PayloadJson, "{}"), ct);
    }

    public Task RemoveExpiredViewsAsync(CancellationToken cancellationToken = default) => ExpireViewsAsync(cancellationToken);
}
