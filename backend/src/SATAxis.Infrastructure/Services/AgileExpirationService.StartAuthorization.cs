using System.Text.Json;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileExpirationService
{
    internal async Task RegisterAuthorizedStartAsync(string sourceType, long sourceId, CancellationToken ct, long? authorizingTaskId = null)
    {
        await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var now = DateTimeOffset.UtcNow;
            var candidate = (await LoadCandidatesAsync(token)).Activations.SingleOrDefault(x =>
                x.SourceType == sourceType && x.SourceId == sourceId && x.ActivationAt > now);
            if (candidate is not null) await RegisterAuthorizedStartAsync(candidate, now, token, authorizingTaskId);
        }, ct, IsolationLevel.Serializable);
    }

    private static string StartAuthorizationType(ActivationCandidate candidate) =>
        $"AgileStartAuthorization:{candidate.SourceType}:{candidate.ActivationAt.UtcDateTime.Ticks}";

    private async Task<bool> RegisterAuthorizedStartAsync(ActivationCandidate candidate, DateTimeOffset now, CancellationToken ct,
        long? authorizingTaskId = null)
    {
        var type = StartAuthorizationType(candidate);
        var existing = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().Where(x => !x.IsDeleted
            && x.EntityType == type && x.EntityId == candidate.SourceId && x.RequestSource == "SATAxis.AgileValidityAuthorization")
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (existing is not null && !authorizingTaskId.HasValue) return false;
        var authorizingTask = await ReadAppliedScheduleAuthorizationAsync(candidate.SourceType, candidate.SourceId,
            candidate.ActivationAt, true, authorizingTaskId, ct);
        if (authorizingTaskId.HasValue && authorizingTask is null) return false;
        if (existing is not null && ReadScheduleAuthorization(existing.PayloadJson) == authorizingTask?.PublicId) return false;
        await SataxisEfTransaction.ExecuteAsync(_db, async _ =>
        {
        var scopes = await ReadValidityScopesAsync(candidate.SourceType, candidate.SourceId, candidate.ActivationAt,
            starting: true, ct);
        var personIds = scopes.Keys.Order().ToArray();
        var registration = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = type, EntityId = candidate.SourceId, OperationType = ExecutionOperationTypes.Activate,
            RequestSource = "SATAxis.AgileValidityAuthorization", Status = ExecutionQueueStatuses.Completed,
            RequestedBySysUserId = authorizingTask?.RequestedBySysUserId,
            CorrelationId = authorizingTask?.CorrelationId ?? Guid.NewGuid().ToString("N"),
            AvailableAt = candidate.ActivationAt, StartedAt = now, FinishedAt = now, ProgressPercent = 100,
            ProgressMessage = "Se registraron la fecha y los destinos del inicio futuro; los accesos todavía no se ejecutaron.",
            PayloadJson = JsonSerializer.Serialize(new { sourceType = candidate.SourceType, activationAt = candidate.ActivationAt,
                personIds, authorizationSource = "EffectiveValidity", authorizingTaskPublicId = authorizingTask?.PublicId }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(type, candidate.SourceId, scopes).Write("{}")
        };
        registration = await ExecutionQueueModelRegistration.RegisterNewAsync(_db, registration, personIds, null, "{}", ct);
        await TemporalAccessDestinationBinding.CaptureAsync(_db, registration, ct);
        if (authorizingTask is not null && AgileAssignmentAccountChoices.Read(authorizingTask) is { } choices
            && choices.EffectiveStart == candidate.ActivationAt && choices.Decisions.Count > 0)
        {
            var activationType = ActivationType(candidate);
            var current = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(item => !item.IsDeleted && item.EntityId == candidate.SourceId && item.EntityType == activationType
                    && item.RequestSource == "SATAxis.AgileValidity")
                .OrderByDescending(item => item.Id).FirstOrDefaultAsync(ct);
            var activations = new Dictionary<(string EntityType, long SourceId), ExecutionQueueItem>();
            if (current is not null) activations.Add((activationType, candidate.SourceId), current);
            await EnsureActivationTaskAsync(candidate, activations, now, ct, authorizingTask);
        }
        }, ct, IsolationLevel.ReadCommitted);
        return true;
    }
}
