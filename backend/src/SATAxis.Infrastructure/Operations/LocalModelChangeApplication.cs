using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Frontera transaccional posterior al registro o al último voto confirmado.</summary>
internal static class LocalModelChangeApplication
{
    internal static async Task<ModelChangeRequest> ApplyAsync(SataxisDbContext db, Guid publicId,
        byte[] expectedVersion, long actorId, bool retry,
        Func<ModelChangeRequest, CancellationToken, Task<string>> apply, CancellationToken ct,
        Func<ModelChangeRequest, CancellationToken, Task>? authorize = null,
        Func<ModelChangeRequest, CancellationToken, Task>? audit = null)
    {
        if (db.Database.CurrentTransaction is not null || db.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Confirme la solicitud y las decisiones antes de aplicar el cambio.");
        if (actorId <= 0 || expectedVersion.Length != 8 || publicId == Guid.Empty)
            throw new InvalidOperationException("La aplicación necesita solicitante, ficha y versión válidos.");

        var started = DateTimeOffset.UtcNow;
        var applying = false;
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(db, async token =>
            {
                applying = false;
                var request = await LockAsync(db, publicId, token);
                if (request.Status == ModelChangeRequestStatuses.Applied && request.AppliedAt.HasValue)
                    return request;
                if (!request.RowVersion.SequenceEqual(expectedVersion)
                    || (request.Status != ModelChangeRequestStatuses.Accepted && !(retry && request.Status == ModelChangeRequestStatuses.Failed))
                    || request.OperationVersion != 1 || request.ExecutionQueueItemId.HasValue || request.ScheduledAt.HasValue || request.AppliedAt.HasValue)
                    throw new ResourceVersionConflictException("La solicitud cambió o ya no admite aplicación directa.");

                if (authorize is not null) await authorize(request, token);
                var snapshot = request.Snapshot;
                if (snapshot is null || snapshot.EffectiveJson is not null || !Intact(request)
                    || !await ModelChangeApprovalGate.IsSatisfiedAsync(db, request, token))
                    throw new ResourceVersionConflictException("La propuesta o sus aprobaciones no habilitan este cambio.");

                await ResourcePermissionApprovalGuard.RequireExecutionWithoutApprovalAsync(db, request.PayloadJson, request.RequestedBySysUserId, token);
                var number = await NextAttemptAsync(db, request.Id, token);
                applying = true;
                await ModelChangeAdmissionGuard.RequireLocalDestinationAsync(db, request, token);
                var effective = await apply(request, token);
                using var document = JsonDocument.Parse(effective);
                if (document.RootElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
                    throw new InvalidOperationException("El resultado del cambio no conserva una fotografía válida.");
                snapshot.EffectiveJson = effective;
                snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(effective);
                snapshot.ApplicationCheckpointJson = null;
                request.AppliedAt = DateTimeOffset.UtcNow;
                request.Status = ModelChangeRequestStatuses.Applied;
                db.ModelChangeAttempts.Add(new ModelChangeAttempt
                {
                    ModelChangeRequestId = request.Id, Number = number, ActorSysUserId = actorId,
                    Executor = "Api", StartedAt = started, FinishedAt = request.AppliedAt, Result = "Applied"
                });
                await db.SaveChangesAsync(token);
                if (audit is not null) await audit(request, token);
                return request;
            }, ct, IsolationLevel.Serializable);
        }
        catch (Exception error) when (applying && error is not OperationCanceledException)
        {
            // La estrategia de EF ya agotó sus reintentos. La transacción que falló no
            // puede contener el diagnóstico. Si hubo commit incierto, releer bajo el mismo bloqueo.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await SataxisEfTransaction.ExecuteAsync(db, async token =>
            {
                var request = await LockAsync(db, publicId, token);
                if (!request.RowVersion.SequenceEqual(expectedVersion) || request.AppliedAt.HasValue) return request;
                request.Status = ModelChangeRequestStatuses.Failed;
                // Un segundo fallo también debe cambiar la versión de la ficha.
                db.Entry(request).Property(x => x.Status).IsModified = true;
                var attempt = await NextAttemptAsync(db, request.Id, token);
                db.ModelChangeAttempts.Add(new ModelChangeAttempt
                {
                    ModelChangeRequestId = request.Id, Number = attempt,
                    ActorSysUserId = actorId, Executor = "Api", StartedAt = started, FinishedAt = DateTimeOffset.UtcNow,
                    Result = "Failed", FailureCode = error is ResourceVersionConflictException or DbUpdateConcurrencyException
                        ? "VersionConflict" : "ApplicationFailed"
                });
                await CatalogRequestAttentionNotice.PublishFailureAsync(db, request, attempt, token);
                await db.SaveChangesAsync(token);
                if (audit is not null) await audit(request, token);
                return request;
            }, timeout.Token, IsolationLevel.Serializable);
        }
    }

    internal static async Task<ModelChangeRequest> LockAsync(SataxisDbContext db, Guid publicId, CancellationToken ct)
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
        // Una repetición tras commit puede llegar en la sesión que registró la propuesta.
        // La versión anterior del ChangeTracker no es evidencia del estado actual.
        var request = await db.ModelChangeRequests
            .FromSqlInterpolated($"SELECT * FROM [sataxis].[ModelChangeRequest] WITH (UPDLOCK, HOLDLOCK) WHERE [PublicId] = {publicId}")
            .SingleAsync(ct);
        await db.Entry(request).ReloadAsync(ct);
        await db.Entry(request).Reference(x => x.Snapshot).LoadAsync(ct);
        if (request.Snapshot is not null) await db.Entry(request.Snapshot).ReloadAsync(ct);
        return request;
    }

    private static async Task<int> NextAttemptAsync(SataxisDbContext db, long id, CancellationToken ct)
    {
        var attempts = db.ModelChangeAttempts.Where(x => x.ModelChangeRequestId == id);
        if (await attempts.AnyAsync(a => a.FinishedAt == null || a.Result == "Applied", ct))
            throw new ResourceVersionConflictException("La solicitud ya tiene una aplicación activa o confirmada.");
        return (await attempts.MaxAsync(x => (int?)x.Number, ct) ?? 0) + 1;
    }

    internal static bool Intact(ModelChangeRequest request)
    {
        try
        {
            using var document = JsonDocument.Parse(request.PayloadJson);
            var payload = document.RootElement;
            var count = payload.GetProperty("requiredApprovalCount").GetInt32();
            if (count < 0 || request.ApprovalStatus != (count == 0 ? ModelChangeApprovalStatuses.NotRequired : ModelChangeApprovalStatuses.Approved)
                || (count > 0) != request.ApprovedAt.HasValue
                || payload.GetProperty("entityType").GetString() != request.EntityType
                || payload.GetProperty("entityId").GetInt64() != request.EntityId
                || payload.GetProperty("operationType").GetString() != request.OperationType
                || payload.GetProperty("beforeJson").GetString() != request.Snapshot.BeforeJson
                || payload.GetProperty("afterJson").GetString() != request.Snapshot.AfterJson)
                return false;
            using var checkpoint = JsonDocument.Parse(request.Snapshot.ApplicationCheckpointJson ?? "{}");
            return checkpoint.RootElement.GetProperty("payloadHash").GetString()
                == ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(request.PayloadJson);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }
}
