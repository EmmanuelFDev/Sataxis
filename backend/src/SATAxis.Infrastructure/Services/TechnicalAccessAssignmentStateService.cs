using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Mantiene una sola relación efectiva por Cuenta y objetivo, con períodos de fuente separados.
/// No ejecuta comandos de plataforma.
/// </summary>
public sealed class TechnicalAccessAssignmentStateService
{
    private const string SyntheticObservationSourceReference = "TestPlatformObserved";
    private const string SyntheticObservationClosureReason =
        "La observación sintética fue reemplazada por una observación autoritativa del Conector.";

    private static readonly string[] ModelManagedSourceTypes =
    [
        TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment,
        TechnicalAccessAssignmentSourceTypes.PersonAdditionalLaborRoleAssignment,
        TechnicalAccessAssignmentSourceTypes.PersonAgileRoleAssignment,
        TechnicalAccessAssignmentSourceTypes.EffectiveAccessOrigin
    ];

    internal static bool IsModelManagedSourceType(string sourceType) => ModelManagedSourceTypes.Contains(sourceType);

    private readonly SataxisDbContext _db;

    public TechnicalAccessAssignmentStateService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<AccountTechnicalRoleAssignment> RecordVerifiedRoleStateAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        long technicalRoleId,
        bool present,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>? justifications,
        string evidenceReference,
        CancellationToken cancellationToken = default,
        DateTimeOffset? verifiedAt = null
    )
    {
        var now = verifiedAt ?? DateTimeOffset.UtcNow;
        var current = await FindRoleAssignmentAsync(accountId, technicalRoleId, cancellationToken);
        if (current is not null && _db.Database.IsSqlServer() && _db.Entry(current).State == EntityState.Unchanged)
            await _db.Entry(current).ReloadAsync(cancellationToken);
        if (current?.LastObservedAt > now || current?.LastVerifiedAt > now)
            return current;
        var assignment = await GetOrCreateRoleAssignmentAsync(
            accountId,
            applicationConnectorAccountRecipientId,
            technicalRoleId,
            cancellationToken);
        foreach (var justification in justifications ?? [])
        {
            EnsureCategory(justification, TechnicalAccessAssignmentSourceCategories.Justification);
            if (present)
            {
                await UpsertRoleSourceAsync(assignment, justification, now, cancellationToken);
            }
            else
                await CloseRoleSourceAsync(assignment, justification, now, cancellationToken);
        }

        await RefreshRoleDesiredStateAsync(assignment, now, cancellationToken);
        assignment.ObservedState = present
            ? TechnicalAccessAssignmentStates.Present
            : TechnicalAccessAssignmentStates.Absent;
        assignment.AssignedAt = present ? assignment.AssignedAt ?? now : assignment.AssignedAt;
        assignment.LastObservedAt = now;
        assignment.LastVerifiedAt = now;
        assignment.EvidenceReference = evidenceReference?.Trim() ?? string.Empty;
        assignment.UpdatedAt = now;
        return assignment;
    }

    public async Task<AccountTechnicalPermissionAssignment> RecordVerifiedPermissionStateAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        long technicalPermissionId,
        bool present,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>? justifications,
        string evidenceReference,
        CancellationToken cancellationToken = default,
        DateTimeOffset? verifiedAt = null
    )
    {
        var now = verifiedAt ?? DateTimeOffset.UtcNow;
        var current = await FindPermissionAssignmentAsync(accountId, technicalPermissionId, cancellationToken);
        if (current is not null && _db.Database.IsSqlServer() && _db.Entry(current).State == EntityState.Unchanged)
            await _db.Entry(current).ReloadAsync(cancellationToken);
        if (current?.LastObservedAt > now || current?.LastVerifiedAt > now)
            return current;
        var assignment = await GetOrCreatePermissionAssignmentAsync(
            accountId,
            applicationConnectorAccountRecipientId,
            technicalPermissionId,
            cancellationToken);
        foreach (var justification in justifications ?? [])
        {
            EnsureCategory(justification, TechnicalAccessAssignmentSourceCategories.Justification);
            if (present)
            {
                await UpsertPermissionSourceAsync(assignment, justification, now, cancellationToken);
            }
            else
                await ClosePermissionSourceAsync(assignment, justification, now, cancellationToken);
        }

        await RefreshPermissionDesiredStateAsync(assignment, now, cancellationToken);
        assignment.ObservedState = present
            ? TechnicalAccessAssignmentStates.Present
            : TechnicalAccessAssignmentStates.Absent;
        assignment.GrantedAt = present ? assignment.GrantedAt ?? now : assignment.GrantedAt;
        assignment.LastObservedAt = now;
        assignment.LastVerifiedAt = now;
        assignment.EvidenceReference = evidenceReference?.Trim() ?? string.Empty;
        assignment.UpdatedAt = now;
        return assignment;
    }

    public async Task SynchronizeRoleJustificationsAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        long technicalRoleId,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> justifications,
        string closureReason,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var source in justifications)
        {
            EnsureCategory(source, TechnicalAccessAssignmentSourceCategories.Justification);
        }
        var now = DateTimeOffset.UtcNow;
        var assignment = await GetOrCreateRoleAssignmentAsync(accountId, applicationConnectorAccountRecipientId, technicalRoleId, cancellationToken);
        foreach (var source in justifications)
        {
            await UpsertRoleSourceAsync(assignment, source, now, cancellationToken);
        }
        foreach (var source in (await LoadRoleSourcesAsync(assignment, cancellationToken)).Where(source =>
                     IsActive(source, now)
                     && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                     && ModelManagedSourceTypes.Contains(source.SourceType)
                     && !justifications.Any(context => Matches(source, context))))
        {
            Close(source, now, closureReason);
        }
        await RefreshRoleDesiredStateAsync(assignment, now, cancellationToken);
    }

    public async Task SynchronizePermissionJustificationsAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        long technicalPermissionId,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> justifications,
        string closureReason,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var source in justifications)
        {
            EnsureCategory(source, TechnicalAccessAssignmentSourceCategories.Justification);
        }
        var now = DateTimeOffset.UtcNow;
        var assignment = await GetOrCreatePermissionAssignmentAsync(accountId, applicationConnectorAccountRecipientId, technicalPermissionId, cancellationToken);
        foreach (var source in justifications)
        {
            await UpsertPermissionSourceAsync(assignment, source, now, cancellationToken);
        }
        foreach (var source in (await LoadPermissionSourcesAsync(assignment, cancellationToken)).Where(source =>
                     IsActive(source, now)
                     && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                     && ModelManagedSourceTypes.Contains(source.SourceType)
                     && !justifications.Any(context => Matches(source, context))))
        {
            Close(source, now, closureReason);
        }
        await RefreshPermissionDesiredStateAsync(assignment, now, cancellationToken);
    }

    public async Task CloseMissingModelManagedPermissionJustificationsAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        IReadOnlySet<long> expectedTechnicalPermissionIds,
        string closureReason,
        CancellationToken cancellationToken = default
    )
    {
        var assignments = await _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountId == accountId
                        && x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId)
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var assignment in assignments.Where(x => !expectedTechnicalPermissionIds.Contains(x.TechnicalPermissionId)))
        {
            foreach (var source in (await LoadPermissionSourcesAsync(assignment, cancellationToken)).Where(source =>
                         IsActive(source, now)
                         && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                         && ModelManagedSourceTypes.Contains(source.SourceType)))
            {
                Close(source, now, closureReason);
            }
            await RefreshPermissionDesiredStateAsync(assignment, now, cancellationToken);
        }
    }

    public async Task CloseMissingModelManagedRoleJustificationsAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        IReadOnlySet<long> expectedTechnicalRoleIds,
        string closureReason,
        CancellationToken cancellationToken = default
    )
    {
        var assignments = await _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountId == accountId
                        && x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId)
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var assignment in assignments.Where(x => !expectedTechnicalRoleIds.Contains(x.TechnicalRoleId)))
        {
            foreach (var source in (await LoadRoleSourcesAsync(assignment, cancellationToken)).Where(source =>
                         IsActive(source, now)
                         && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                         && ModelManagedSourceTypes.Contains(source.SourceType)))
            {
                Close(source, now, closureReason);
            }
            await RefreshRoleDesiredStateAsync(assignment, now, cancellationToken);
        }
    }

    public async Task CloseMissingModelManagedRoleJustificationsAsync(
        IReadOnlyCollection<long> accountIds,
        IReadOnlySet<long> expectedTechnicalRoleIds,
        string closureReason,
        CancellationToken cancellationToken = default
    )
    {
        if (accountIds.Count == 0)
        {
            return;
        }
        var assignments = await _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId))
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var assignment in assignments.Where(x => !expectedTechnicalRoleIds.Contains(x.TechnicalRoleId)))
        {
            foreach (var source in (await LoadRoleSourcesAsync(assignment, cancellationToken)).Where(source =>
                         IsActive(source, now)
                         && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                         && ModelManagedSourceTypes.Contains(source.SourceType)))
            {
                Close(source, now, closureReason);
            }
            await RefreshRoleDesiredStateAsync(assignment, now, cancellationToken);
        }
    }

    public async Task CloseMissingModelManagedPermissionJustificationsAsync(
        IReadOnlyCollection<long> accountIds,
        IReadOnlySet<long> expectedTechnicalPermissionIds,
        string closureReason,
        CancellationToken cancellationToken = default
    )
    {
        if (accountIds.Count == 0)
        {
            return;
        }
        var assignments = await _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId))
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var assignment in assignments.Where(x => !expectedTechnicalPermissionIds.Contains(x.TechnicalPermissionId)))
        {
            foreach (var source in (await LoadPermissionSourcesAsync(assignment, cancellationToken)).Where(source =>
                         IsActive(source, now)
                         && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                         && ModelManagedSourceTypes.Contains(source.SourceType)))
            {
                Close(source, now, closureReason);
            }
            await RefreshPermissionDesiredStateAsync(assignment, now, cancellationToken);
        }
    }

    public async Task RecordObservedRoleAsync(
        long accountId,
        long technicalRoleId,
        TechnicalAccessAssignmentSourceContext observation,
        CancellationToken cancellationToken = default,
        DateTimeOffset? observationStartedAt = null
    )
    {
        await RecordObservedRoleStateAsync(accountId, technicalRoleId, true, observation, cancellationToken, observationStartedAt);
    }

    public async Task RecordObservedRoleStateAsync(
        long accountId,
        long technicalRoleId,
        bool present,
        TechnicalAccessAssignmentSourceContext observation,
        CancellationToken cancellationToken = default,
        DateTimeOffset? observationStartedAt = null
    )
    {
        EnsureCategory(observation, TechnicalAccessAssignmentSourceCategories.Observation);
        var now = DateTimeOffset.UtcNow;
        var current = await FindRoleAssignmentAsync(accountId, technicalRoleId, cancellationToken);
        if (current is not null && _db.Database.IsSqlServer() && _db.Entry(current).State == EntityState.Unchanged)
            await _db.Entry(current).ReloadAsync(cancellationToken);
        var assignment = await GetOrCreateRoleAssignmentAsync(accountId, null, technicalRoleId, cancellationToken);
        if (observationStartedAt.HasValue && (assignment.LastVerifiedAt > observationStartedAt.Value
            || assignment.LastObservedAt > observationStartedAt.Value))
            return;
        await RetireSyntheticRoleObservationsAsync(assignment, observation, now, cancellationToken);
        var connectorReferences = await ResolveObservationConnectorReferencesAsync(
            _db.Connectors.Where(connector => _db.TechnicalRoles.IgnoreQueryFilters().Any(
                role => role.Id == technicalRoleId && role.ConnectorId == connector.Id)), observation, cancellationToken);
        foreach (var source in (await LoadRoleSourcesAsync(assignment, cancellationToken)).Where(source =>
                     !source.IsDeleted && source.ClosedAt == null && source.ValidFrom <= now
                     && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation
                     && source.SourceType == TechnicalAccessAssignmentSourceTypes.Connector
                     && connectorReferences.Contains(source.SourceReference) && !Matches(source, observation)))
            Close(source, now, "La evidencia anterior fue reemplazada por una consulta actual del mismo Conector.");
        if (present)
        {
            await UpsertRoleSourceAsync(assignment, observation, now, cancellationToken);
        }
        else
            await CloseRoleSourceAsync(assignment, observation, now, cancellationToken);
        await RefreshRoleDesiredStateAsync(assignment, now, cancellationToken);
        var observedPresent = present || await HasActiveRoleObservationAsync(assignment, now, cancellationToken);
        assignment.ObservedState = observedPresent
            ? TechnicalAccessAssignmentStates.Present
            : TechnicalAccessAssignmentStates.Absent;
        if (present)
        {
            assignment.AssignedAt ??= now;
        }
        assignment.LastObservedAt = now;
        assignment.EvidenceReference = observation.EvidenceReference.Trim();
        assignment.UpdatedAt = now;
    }

    public async Task RecordObservedPermissionAsync(
        long accountId,
        long technicalPermissionId,
        TechnicalAccessAssignmentSourceContext observation,
        CancellationToken cancellationToken = default,
        DateTimeOffset? observationStartedAt = null
    )
    {
        await RecordObservedPermissionStateAsync(accountId, technicalPermissionId, true, observation, cancellationToken, observationStartedAt);
    }

    public async Task RecordObservedPermissionStateAsync(
        long accountId,
        long technicalPermissionId,
        bool present,
        TechnicalAccessAssignmentSourceContext observation,
        CancellationToken cancellationToken = default,
        DateTimeOffset? observationStartedAt = null
    )
    {
        EnsureCategory(observation, TechnicalAccessAssignmentSourceCategories.Observation);
        var now = DateTimeOffset.UtcNow;
        var current = await FindPermissionAssignmentAsync(accountId, technicalPermissionId, cancellationToken);
        if (current is not null && _db.Database.IsSqlServer() && _db.Entry(current).State == EntityState.Unchanged)
            await _db.Entry(current).ReloadAsync(cancellationToken);
        var assignment = await GetOrCreatePermissionAssignmentAsync(accountId, null, technicalPermissionId, cancellationToken);
        if (observationStartedAt.HasValue && (assignment.LastVerifiedAt > observationStartedAt.Value
            || assignment.LastObservedAt > observationStartedAt.Value))
            return;
        await RetireSyntheticPermissionObservationsAsync(assignment, observation, now, cancellationToken);
        var connectorReferences = await ResolveObservationConnectorReferencesAsync(
            _db.Connectors.Where(connector => _db.TechnicalPermissions.IgnoreQueryFilters().Any(
                permission => permission.Id == technicalPermissionId && permission.ConnectorId == connector.Id)), observation, cancellationToken);
        foreach (var source in (await LoadPermissionSourcesAsync(assignment, cancellationToken)).Where(source =>
                     !source.IsDeleted && source.ClosedAt == null && source.ValidFrom <= now
                     && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation
                     && source.SourceType == TechnicalAccessAssignmentSourceTypes.Connector
                     && connectorReferences.Contains(source.SourceReference) && !Matches(source, observation)))
            Close(source, now, "La evidencia anterior fue reemplazada por una consulta actual del mismo Conector.");
        if (present)
        {
            await UpsertPermissionSourceAsync(assignment, observation, now, cancellationToken);
        }
        else
            await ClosePermissionSourceAsync(assignment, observation, now, cancellationToken);
        await RefreshPermissionDesiredStateAsync(assignment, now, cancellationToken);
        var observedPresent = present || await HasActivePermissionObservationAsync(assignment, now, cancellationToken);
        assignment.ObservedState = observedPresent
            ? TechnicalAccessAssignmentStates.Present
            : TechnicalAccessAssignmentStates.Absent;
        if (present)
        {
            assignment.GrantedAt ??= now;
        }
        assignment.LastObservedAt = now;
        assignment.EvidenceReference = observation.EvidenceReference.Trim();
        assignment.UpdatedAt = now;
    }

    public async Task<TechnicalAccessRevocationDecision> EvaluateRoleRevocationAsync(
        long accountId,
        long technicalRoleId,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> sourcesBeingClosed,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var source in sourcesBeingClosed)
        {
            EnsureCategory(source, TechnicalAccessAssignmentSourceCategories.Justification);
        }
        var assignment = await FindRoleAssignmentAsync(accountId, technicalRoleId, cancellationToken);
        var shared = await SharedPhysicalAccessRequirement.FindAsync(_db, accountId, technicalRoleId, null, cancellationToken);
        if (assignment is null)
        {
            return BuildDecision(shared);
        }
        var active = (await LoadRoleSourcesAsync(assignment, cancellationToken))
            .Where(x => IsActive(x, DateTimeOffset.UtcNow)
                        && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                        && !sourcesBeingClosed.Any(context => Matches(x, context)))
            .ToArray();
        return BuildDecision(active.Select(x => x.SourceName).Concat(shared));
    }

    public async Task<TechnicalAccessRevocationDecision> EvaluatePermissionRevocationAsync(
        long accountId,
        long technicalPermissionId,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> sourcesBeingClosed,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var source in sourcesBeingClosed)
        {
            EnsureCategory(source, TechnicalAccessAssignmentSourceCategories.Justification);
        }
        var assignment = await FindPermissionAssignmentAsync(accountId, technicalPermissionId, cancellationToken);
        var shared = await SharedPhysicalAccessRequirement.FindAsync(_db, accountId, null, technicalPermissionId, cancellationToken);
        if (assignment is null)
        {
            return BuildDecision(shared);
        }
        var active = (await LoadPermissionSourcesAsync(assignment, cancellationToken))
            .Where(x => IsActive(x, DateTimeOffset.UtcNow)
                        && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                        && !sourcesBeingClosed.Any(context => Matches(x, context)))
            .ToArray();
        return BuildDecision(active.Select(x => x.SourceName).Concat(shared));
    }

    public async Task CloseRoleJustificationAsync(
        long accountId,
        long technicalRoleId,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> sources,
        string reason,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var source in sources)
        {
            EnsureCategory(source, TechnicalAccessAssignmentSourceCategories.Justification);
        }
        var assignment = await FindRoleAssignmentAsync(accountId, technicalRoleId, cancellationToken);
        if (assignment is null)
        {
            return;
        }
        var now = DateTimeOffset.UtcNow;
        foreach (var source in sources)
        {
            await CloseRoleSourceAsync(assignment, source with { Reason = reason }, now, cancellationToken);
        }
        await RefreshRoleDesiredStateAsync(assignment, now, cancellationToken);
    }

    public async Task ClosePermissionJustificationAsync(
        long accountId,
        long technicalPermissionId,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> sources,
        string reason,
        CancellationToken cancellationToken = default
    )
    {
        foreach (var source in sources)
        {
            EnsureCategory(source, TechnicalAccessAssignmentSourceCategories.Justification);
        }
        var assignment = await FindPermissionAssignmentAsync(accountId, technicalPermissionId, cancellationToken);
        if (assignment is null)
        {
            return;
        }
        var now = DateTimeOffset.UtcNow;
        foreach (var source in sources)
        {
            await ClosePermissionSourceAsync(assignment, source with { Reason = reason }, now, cancellationToken);
        }
        await RefreshPermissionDesiredStateAsync(assignment, now, cancellationToken);
    }

    public async Task RetireMissingConnectorObservationsAsync(
        long technicalPlatformId,
        string connectorSourceReference,
        IReadOnlySet<string> currentKeys,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<long>? scopedAccountIds = null,
        DateTimeOffset? observationStartedAt = null
    )
    {
        var now = DateTimeOffset.UtcNow;
        var accountIds = scopedAccountIds?.Distinct().ToArray();
        var roleSources = await (
            from source in _db.AccountTechnicalRoleAssignmentSources.IgnoreQueryFilters()
            join assignment in _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters()
                on source.AccountTechnicalRoleAssignmentId equals assignment.Id
            join account in _db.Accounts.IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where !source.IsDeleted && !assignment.IsDeleted && !account.IsDeleted
                  && account.TechnicalPlatformId == technicalPlatformId
                  && (accountIds == null || accountIds.Contains(assignment.AccountId))
                  && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation
                  && source.SourceType == TechnicalAccessAssignmentSourceTypes.Connector
                  && source.SourceReference == connectorSourceReference
            select new { Source = source, Assignment = assignment }).ToListAsync(cancellationToken);
        // Una verificación posterior puede cambiar el estado sin reabrir la fuente histórica del Conector.
        foreach (var period in roleSources
            .Where(x => !currentKeys.Contains($"R|{x.Assignment.AccountId}|{x.Assignment.TechnicalRoleId}"))
            .GroupBy(x => x.Assignment.Id))
        {
            var assignment = period.First().Assignment;
            if (observationStartedAt.HasValue && (assignment.LastVerifiedAt > observationStartedAt.Value
                || assignment.LastObservedAt > observationStartedAt.Value))
                continue;
            foreach (var item in period.Where(x => x.Source.ClosedAt == null))
                Close(item.Source, now, "El Conector ya no observó la membresía.");
            await RefreshRoleDesiredStateAsync(assignment, now, cancellationToken);
            if (!await HasActiveRoleObservationAsync(assignment, now, cancellationToken))
            {
                assignment.ObservedState = TechnicalAccessAssignmentStates.Absent;
                assignment.LastObservedAt = now;
            }
        }

        var permissionSources = await (
            from source in _db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters()
            join assignment in _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters()
                on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
            join account in _db.Accounts.IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where !source.IsDeleted && !assignment.IsDeleted && !account.IsDeleted
                  && account.TechnicalPlatformId == technicalPlatformId
                  && (accountIds == null || accountIds.Contains(assignment.AccountId))
                  && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation
                  && source.SourceType == TechnicalAccessAssignmentSourceTypes.Connector
                  && source.SourceReference == connectorSourceReference
            select new { Source = source, Assignment = assignment }).ToListAsync(cancellationToken);
        foreach (var period in permissionSources
            .Where(x => !currentKeys.Contains($"P|{x.Assignment.AccountId}|{x.Assignment.TechnicalPermissionId}"))
            .GroupBy(x => x.Assignment.Id))
        {
            var assignment = period.First().Assignment;
            if (observationStartedAt.HasValue && (assignment.LastVerifiedAt > observationStartedAt.Value
                || assignment.LastObservedAt > observationStartedAt.Value))
                continue;
            foreach (var item in period.Where(x => x.Source.ClosedAt == null))
                Close(item.Source, now, "El Conector ya no observó la asignación.");
            await RefreshPermissionDesiredStateAsync(assignment, now, cancellationToken);
            if (!await HasActivePermissionObservationAsync(assignment, now, cancellationToken))
            {
                assignment.ObservedState = TechnicalAccessAssignmentStates.Absent;
                assignment.LastObservedAt = now;
            }
        }
    }

    public async Task SynchronizeJustificationScopeAsync(
        string sourceType,
        string sourceRoutePrefix,
        IReadOnlyCollection<TechnicalAccessSourceTarget> expectedTargets,
        bool closeMissing,
        string closureReason,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(sourceType))
        {
            throw new ArgumentException("Debe indicar el tipo de fuente justificante.", nameof(sourceType));
        }
        if (string.IsNullOrWhiteSpace(sourceRoutePrefix))
        {
            throw new ArgumentException("Debe indicar el prefijo de ruta de la fuente justificante.", nameof(sourceRoutePrefix));
        }

        var normalizedType = sourceType.Trim();
        var normalizedPrefix = sourceRoutePrefix.Trim();
        var now = DateTimeOffset.UtcNow;
        var expectedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in expectedTargets)
        {
            EnsureCategory(target.Source, TechnicalAccessAssignmentSourceCategories.Justification);
            if (!target.Source.SourceType.Equals(normalizedType, StringComparison.Ordinal)
                || !target.Source.SourceRouteKey.StartsWith(normalizedPrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("La fuente justificante no pertenece al alcance que se intenta sincronizar.");
            }
            if (target.AccountId <= 0 || target.TargetId <= 0)
            {
                throw new InvalidOperationException("El alcance justificante contiene una Cuenta u objetivo técnico inválido.");
            }

            var key = ScopedSourceKey(
                target.TargetKind,
                target.AccountId,
                target.TargetId,
                target.Source.SourceReference,
                target.Source.SourceRouteKey);
            if (!expectedKeys.Add(key))
            {
                continue;
            }

            if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole)
            {
                var assignment = await GetOrCreateRoleAssignmentAsync(
                    target.AccountId,
                    target.ApplicationConnectorAccountRecipientId,
                    target.TargetId,
                    cancellationToken);
                await UpsertRoleSourceAsync(assignment, target.Source, now, cancellationToken);
                await RefreshRoleDesiredStateAsync(assignment, now, cancellationToken);
            }
            else if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission)
            {
                var assignment = await GetOrCreatePermissionAssignmentAsync(
                    target.AccountId,
                    target.ApplicationConnectorAccountRecipientId,
                    target.TargetId,
                    cancellationToken);
                await UpsertPermissionSourceAsync(assignment, target.Source, now, cancellationToken);
                await RefreshPermissionDesiredStateAsync(assignment, now, cancellationToken);
            }
            else
            {
                throw new InvalidOperationException($"El tipo de objetivo técnico '{target.TargetKind}' no es válido.");
            }
        }

        if (!closeMissing)
        {
            return;
        }

        var roleSources = await (
            from source in _db.AccountTechnicalRoleAssignmentSources.IgnoreQueryFilters()
            join assignment in _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters()
                on source.AccountTechnicalRoleAssignmentId equals assignment.Id
            where !source.IsDeleted && !assignment.IsDeleted
                  && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                  && source.SourceType == normalizedType
                  && source.SourceRouteKey.StartsWith(normalizedPrefix)
                  && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
                  && source.ClosedAt == null
            select new { Source = source, Assignment = assignment }).ToListAsync(cancellationToken);
        foreach (var item in roleSources.Where(item => !expectedKeys.Contains(ScopedSourceKey(
                     TechnicalRoleResolvedKinds.TechnicalRole,
                     item.Assignment.AccountId,
                     item.Assignment.TechnicalRoleId,
                     item.Source.SourceReference,
                     item.Source.SourceRouteKey))))
        {
            // El reloj ya quitó su efecto. El ejecutor de vencimientos conserva
            // el cierre y su comprobante para autorizar la retirada prevista.
            if (!item.Source.ValidUntil.HasValue || item.Source.ValidUntil > now)
                Close(item.Source, now, closureReason);
            await RefreshRoleDesiredStateAsync(item.Assignment, now, cancellationToken);
        }

        var permissionSources = await (
            from source in _db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters()
            join assignment in _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters()
                on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
            where !source.IsDeleted && !assignment.IsDeleted
                  && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                  && source.SourceType == normalizedType
                  && source.SourceRouteKey.StartsWith(normalizedPrefix)
                  && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
                  && source.ClosedAt == null
            select new { Source = source, Assignment = assignment }).ToListAsync(cancellationToken);
        foreach (var item in permissionSources.Where(item => !expectedKeys.Contains(ScopedSourceKey(
                     TechnicalRoleResolvedKinds.TechnicalPermission,
                     item.Assignment.AccountId,
                     item.Assignment.TechnicalPermissionId,
                     item.Source.SourceReference,
                     item.Source.SourceRouteKey))))
        {
            if (!item.Source.ValidUntil.HasValue || item.Source.ValidUntil > now)
                Close(item.Source, now, closureReason);
            await RefreshPermissionDesiredStateAsync(item.Assignment, now, cancellationToken);
        }
    }

    internal async Task<bool> HasDueJustificationsAsync(DateTimeOffset now, CancellationToken ct)
        => await DueRoleJustifications(now).AsNoTracking().AnyAsync(ct)
            || await DuePermissionJustifications(now).AsNoTracking().AnyAsync(ct);

    private IQueryable<AccountTechnicalRoleAssignmentSource> DueRoleJustifications(DateTimeOffset now)
        => _db.AccountTechnicalRoleAssignmentSources.IgnoreQueryFilters().Where(source => !source.IsDeleted
            && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
            && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
            && source.ClosedAt == null && source.ValidUntil.HasValue && source.ValidUntil <= now);

    private IQueryable<AccountTechnicalPermissionAssignmentSource> DuePermissionJustifications(DateTimeOffset now)
        => _db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters().Where(source => !source.IsDeleted
            && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
            && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
            && source.ClosedAt == null && source.ValidUntil.HasValue && source.ValidUntil <= now);

    public async Task<IReadOnlyDictionary<(long PersonId, long AccountId), PolicyAccessReconciliationScope>> ExpireDueJustificationsAsync(
        DateTimeOffset now,
        int maximumSources,
        CancellationToken cancellationToken = default
    )
    {
        var scopes = new Dictionary<(long PersonId, long AccountId), PolicyAccessReconciliationScope>();
        var dueRoleSources = await (
            from source in DueRoleJustifications(now)
            join assignment in _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters()
                on source.AccountTechnicalRoleAssignmentId equals assignment.Id
            join account in _db.Accounts.IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where !assignment.IsDeleted && !account.IsDeleted
            orderby source.ValidUntil, source.Id
            select new { Source = source, Assignment = assignment, account.PersonId })
            .Take(maximumSources)
            .ToListAsync(cancellationToken);
        foreach (var item in dueRoleSources)
        {
            Close(item.Source, now, "La vigencia de la fuente justificante finalizó.");
            await RefreshRoleDesiredStateAsync(item.Assignment, now, cancellationToken);
            if (item.PersonId.HasValue)
            {
                var key = (item.PersonId.Value, item.Assignment.AccountId);
                scopes.TryGetValue(key, out var previous);
                scopes[key] = new([], (previous?.TechnicalRoleIds ?? []).Append(item.Assignment.TechnicalRoleId).Distinct().ToArray(),
                    previous?.TechnicalPermissionIds ?? [], true, [item.Assignment.AccountId])
                {
                    ExpiredRoleSourceIds = (previous?.ExpiredRoleSourceIds ?? []).Append(item.Source.Id).ToArray(),
                    ExpiredPermissionSourceIds = previous?.ExpiredPermissionSourceIds ?? []
                };
            }
        }

        var remainingCapacity = Math.Max(0, maximumSources - dueRoleSources.Count);
        var duePermissionSources = await (
                from source in DuePermissionJustifications(now)
                join assignment in _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters()
                    on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
                join account in _db.Accounts.IgnoreQueryFilters() on assignment.AccountId equals account.Id
                where !assignment.IsDeleted && !account.IsDeleted
                orderby source.ValidUntil, source.Id
                select new { Source = source, Assignment = assignment, account.PersonId })
            .Take(remainingCapacity)
            .ToListAsync(cancellationToken);
        foreach (var item in duePermissionSources)
        {
            Close(item.Source, now, "La vigencia de la fuente justificante finalizó.");
            await RefreshPermissionDesiredStateAsync(item.Assignment, now, cancellationToken);
            if (item.PersonId.HasValue)
            {
                var key = (item.PersonId.Value, item.Assignment.AccountId);
                scopes.TryGetValue(key, out var previous);
                scopes[key] = new([], previous?.TechnicalRoleIds ?? [],
                    (previous?.TechnicalPermissionIds ?? []).Append(item.Assignment.TechnicalPermissionId).Distinct().ToArray(),
                    true, [item.Assignment.AccountId])
                {
                    ExpiredRoleSourceIds = previous?.ExpiredRoleSourceIds ?? [],
                    ExpiredPermissionSourceIds = (previous?.ExpiredPermissionSourceIds ?? []).Append(item.Source.Id).ToArray()
                };
            }
        }

        if (dueRoleSources.Count > 0 || duePermissionSources.Count > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        return scopes;
    }

    private async Task<AccountTechnicalRoleAssignment> GetOrCreateRoleAssignmentAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        long technicalRoleId,
        CancellationToken cancellationToken
    )
    {
        var assignment = await FindRoleAssignmentAsync(accountId, technicalRoleId, cancellationToken);
        if (assignment?.IsDeleted == true)
        {
            throw new InvalidOperationException("La asignación técnica Cuenta-Rol fue eliminada y no puede reutilizarse.");
        }
        if (assignment is null)
        {
            assignment = new AccountTechnicalRoleAssignment
            {
                AccountId = accountId,
                ApplicationConnectorAccountRecipientId = applicationConnectorAccountRecipientId,
                TechnicalRoleId = technicalRoleId
            };
            _db.AccountTechnicalRoleAssignments.Add(assignment);
        }
        else if (applicationConnectorAccountRecipientId.HasValue)
        {
            assignment.ApplicationConnectorAccountRecipientId = applicationConnectorAccountRecipientId;
        }
        return assignment;
    }

    private async Task<AccountTechnicalPermissionAssignment> GetOrCreatePermissionAssignmentAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        long technicalPermissionId,
        CancellationToken cancellationToken
    )
    {
        var assignment = await FindPermissionAssignmentAsync(accountId, technicalPermissionId, cancellationToken);
        if (assignment?.IsDeleted == true)
        {
            throw new InvalidOperationException("La asignación técnica Cuenta-Permiso fue eliminada y no puede reutilizarse.");
        }
        if (assignment is null)
        {
            assignment = new AccountTechnicalPermissionAssignment
            {
                AccountId = accountId,
                ApplicationConnectorAccountRecipientId = applicationConnectorAccountRecipientId,
                TechnicalPermissionId = technicalPermissionId
            };
            _db.AccountTechnicalPermissionAssignments.Add(assignment);
        }
        else if (applicationConnectorAccountRecipientId.HasValue)
        {
            assignment.ApplicationConnectorAccountRecipientId = applicationConnectorAccountRecipientId;
        }
        return assignment;
    }

    private async Task<AccountTechnicalRoleAssignment?> FindRoleAssignmentAsync(
        long accountId,
        long technicalRoleId,
        CancellationToken cancellationToken
    )
    {
        return _db.AccountTechnicalRoleAssignments.Local.FirstOrDefault(x => x.AccountId == accountId && x.TechnicalRoleId == technicalRoleId)
           ?? await _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters()
               .FirstOrDefaultAsync(x => x.AccountId == accountId && x.TechnicalRoleId == technicalRoleId, cancellationToken);
    }

    private async Task<AccountTechnicalPermissionAssignment?> FindPermissionAssignmentAsync(
        long accountId,
        long technicalPermissionId,
        CancellationToken cancellationToken
    )
    {
        return _db.AccountTechnicalPermissionAssignments.Local.FirstOrDefault(x => x.AccountId == accountId && x.TechnicalPermissionId == technicalPermissionId)
           ?? await _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters()
               .FirstOrDefaultAsync(x => x.AccountId == accountId && x.TechnicalPermissionId == technicalPermissionId, cancellationToken);
    }

    private async Task UpsertRoleSourceAsync(
        AccountTechnicalRoleAssignment assignment,
        TechnicalAccessAssignmentSourceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        ValidateContext(context);
        if (context.ValidUntil.HasValue && context.ValidUntil <= now)
        {
            await CloseRoleSourceAsync(assignment, context, now, cancellationToken);
            return;
        }
        var source = (await LoadRoleSourcesAsync(assignment, cancellationToken))
            .FirstOrDefault(x => !x.IsDeleted && x.ClosedAt == null && Matches(x, context));
        if (source is null)
        {
            source = new AccountTechnicalRoleAssignmentSource
            {
                AccountTechnicalRoleAssignment = assignment,
                AccountTechnicalRoleAssignmentId = assignment.Id,
                SourceCategory = context.SourceCategory.Trim(),
                SourceType = context.SourceType.Trim(),
                SourceReference = context.SourceReference.Trim(),
                SourceRouteKey = context.SourceRouteKey?.Trim() ?? string.Empty,
                ValidFrom = now
            };
            _db.AccountTechnicalRoleAssignmentSources.Add(source);
        }
        Update(source, context, now);
    }

    private async Task UpsertPermissionSourceAsync(
        AccountTechnicalPermissionAssignment assignment,
        TechnicalAccessAssignmentSourceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        ValidateContext(context);
        if (context.ValidUntil.HasValue && context.ValidUntil <= now)
        {
            await ClosePermissionSourceAsync(assignment, context, now, cancellationToken);
            return;
        }
        var source = (await LoadPermissionSourcesAsync(assignment, cancellationToken))
            .FirstOrDefault(x => !x.IsDeleted && x.ClosedAt == null && Matches(x, context));
        if (source is null)
        {
            source = new AccountTechnicalPermissionAssignmentSource
            {
                AccountTechnicalPermissionAssignment = assignment,
                AccountTechnicalPermissionAssignmentId = assignment.Id,
                SourceCategory = context.SourceCategory.Trim(),
                SourceType = context.SourceType.Trim(),
                SourceReference = context.SourceReference.Trim(),
                SourceRouteKey = context.SourceRouteKey?.Trim() ?? string.Empty,
                ValidFrom = now
            };
            _db.AccountTechnicalPermissionAssignmentSources.Add(source);
        }
        Update(source, context, now);
    }

    private async Task CloseRoleSourceAsync(
        AccountTechnicalRoleAssignment assignment,
        TechnicalAccessAssignmentSourceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        foreach (var source in (await LoadRoleSourcesAsync(assignment, cancellationToken))
                     .Where(x => !x.IsDeleted && x.ClosedAt == null && Matches(x, context)))
        {
            if (source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                && source.ValidUntil.HasValue && source.ValidUntil <= now && source.ValidUntil == context.ValidUntil)
                continue;
            Close(source, now, context.Reason);
        }
    }

    private async Task ClosePermissionSourceAsync(
        AccountTechnicalPermissionAssignment assignment,
        TechnicalAccessAssignmentSourceContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        foreach (var source in (await LoadPermissionSourcesAsync(assignment, cancellationToken))
                     .Where(x => !x.IsDeleted && x.ClosedAt == null && Matches(x, context)))
        {
            if (source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                && source.ValidUntil.HasValue && source.ValidUntil <= now && source.ValidUntil == context.ValidUntil)
                continue;
            Close(source, now, context.Reason);
        }
    }

    private static async Task<HashSet<string>> ResolveObservationConnectorReferencesAsync(
        IQueryable<Connector> connectors, TechnicalAccessAssignmentSourceContext observation, CancellationToken cancellationToken)
    {
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!IsAuthoritativeConnectorObservation(observation)) return references;
        var connector = await connectors.AsNoTracking().Select(x => new { x.PublicId, x.Code })
            .SingleOrDefaultAsync(cancellationToken);
        if (connector is null) return references;
        references.Add(connector.PublicId.ToString("D"));
        references.Add($"Connector:{connector.Code}");
        // Sólo un productor identificado como el Conector del objetivo puede reemplazar sus alias.
        if (!references.Contains(observation.SourceReference)) references.Clear();
        return references;
    }

    private async Task RetireSyntheticRoleObservationsAsync(
        AccountTechnicalRoleAssignment assignment,
        TechnicalAccessAssignmentSourceContext observation,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (!IsAuthoritativeConnectorObservation(observation))
        {
            return;
        }
        foreach (var source in (await LoadRoleSourcesAsync(assignment, cancellationToken)).Where(IsOpenSyntheticObservation))
        {
            Close(source, now, SyntheticObservationClosureReason);
        }
    }

    private async Task RetireSyntheticPermissionObservationsAsync(
        AccountTechnicalPermissionAssignment assignment,
        TechnicalAccessAssignmentSourceContext observation,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (!IsAuthoritativeConnectorObservation(observation))
        {
            return;
        }
        foreach (var source in (await LoadPermissionSourcesAsync(assignment, cancellationToken)).Where(IsOpenSyntheticObservation))
        {
            Close(source, now, SyntheticObservationClosureReason);
        }
    }

    private async Task RefreshRoleDesiredStateAsync(
        AccountTechnicalRoleAssignment assignment,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var sources = await LoadRoleSourcesAsync(assignment, cancellationToken);
        var justifications = sources.Where(x => IsActive(x, now)
                                                && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification).ToArray();
        var observations = sources.Where(x => IsActive(x, now)
                                              && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation).ToArray();
        assignment.DesiredState = justifications.Length > 0
            ? TechnicalAccessAssignmentStates.Present
            : TechnicalAccessAssignmentStates.Absent;
        assignment.SourceSummary = BuildSourceSummary(justifications.Length > 0 ? justifications.Select(x => x.SourceName) : observations.Select(x => x.SourceName));
        assignment.UpdatedAt = now;
    }

    private async Task RefreshPermissionDesiredStateAsync(
        AccountTechnicalPermissionAssignment assignment,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var sources = await LoadPermissionSourcesAsync(assignment, cancellationToken);
        var justifications = sources.Where(x => IsActive(x, now)
                                                && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification).ToArray();
        var observations = sources.Where(x => IsActive(x, now)
                                              && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation).ToArray();
        assignment.DesiredState = justifications.Length > 0
            ? TechnicalAccessAssignmentStates.Present
            : TechnicalAccessAssignmentStates.Absent;
        assignment.SourceSummary = BuildSourceSummary(justifications.Length > 0 ? justifications.Select(x => x.SourceName) : observations.Select(x => x.SourceName));
        assignment.UpdatedAt = now;
    }

    private async Task<IReadOnlyList<AccountTechnicalRoleAssignmentSource>> LoadRoleSourcesAsync(
        AccountTechnicalRoleAssignment assignment,
        CancellationToken cancellationToken
    )
    {
        List<AccountTechnicalRoleAssignmentSource> persisted = assignment.Id <= 0
            ? []
            : await _db.AccountTechnicalRoleAssignmentSources.IgnoreQueryFilters()
                .Where(x => x.AccountTechnicalRoleAssignmentId == assignment.Id)
                .ToListAsync(cancellationToken);
        return persisted.Concat(_db.AccountTechnicalRoleAssignmentSources.Local.Where(x =>
                ReferenceEquals(x.AccountTechnicalRoleAssignment, assignment)
                || assignment.Id > 0 && x.AccountTechnicalRoleAssignmentId == assignment.Id))
            .Distinct()
            .ToArray();
    }

    private async Task<IReadOnlyList<AccountTechnicalPermissionAssignmentSource>> LoadPermissionSourcesAsync(
        AccountTechnicalPermissionAssignment assignment,
        CancellationToken cancellationToken
    )
    {
        List<AccountTechnicalPermissionAssignmentSource> persisted = assignment.Id <= 0
            ? []
            : await _db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters()
                .Where(x => x.AccountTechnicalPermissionAssignmentId == assignment.Id)
                .ToListAsync(cancellationToken);
        return persisted.Concat(_db.AccountTechnicalPermissionAssignmentSources.Local.Where(x =>
                ReferenceEquals(x.AccountTechnicalPermissionAssignment, assignment)
                || assignment.Id > 0 && x.AccountTechnicalPermissionAssignmentId == assignment.Id))
            .Distinct()
            .ToArray();
    }

    private async Task<bool> HasActiveRoleObservationAsync(
        AccountTechnicalRoleAssignment assignment,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        return (await LoadRoleSourcesAsync(assignment, cancellationToken)).Any(x =>
            IsActive(x, now) && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation);
    }

    private async Task<bool> HasActivePermissionObservationAsync(
        AccountTechnicalPermissionAssignment assignment,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        return (await LoadPermissionSourcesAsync(assignment, cancellationToken)).Any(x =>
            IsActive(x, now) && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation);
    }

    private static string ScopedSourceKey(
        string targetKind,
        long accountId,
        long targetId,
        string sourceReference,
        string sourceRouteKey
    )
    {
        return string.Join('|', targetKind, accountId, targetId, sourceReference.Trim(), sourceRouteKey.Trim());
    }

    private static TechnicalAccessRevocationDecision BuildDecision(
        IEnumerable<string> activeSourceNames
    )
    {
        var activeSources = activeSourceNames.ToArray();
        var names = activeSources.Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new TechnicalAccessRevocationDecision(activeSources.Length == 0, activeSources.Length, names);
    }

    private static bool IsActive(
        AccountTechnicalRoleAssignmentSource source,
        DateTimeOffset now
    )
    {
        return !source.IsDeleted
           && source.ClosedAt is null
           && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
           && source.ValidFrom <= now
           && (!source.ValidUntil.HasValue || source.ValidUntil > now);
    }

    private static bool IsActive(
        AccountTechnicalPermissionAssignmentSource source,
        DateTimeOffset now
    )
    {
        return !source.IsDeleted
           && source.ClosedAt is null
           && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
           && source.ValidFrom <= now
           && (!source.ValidUntil.HasValue || source.ValidUntil > now);
    }

    private static bool IsAuthoritativeConnectorObservation(
        TechnicalAccessAssignmentSourceContext observation
    )
    {
        return observation.SourceType.Equals(TechnicalAccessAssignmentSourceTypes.Connector, StringComparison.Ordinal)
           && !observation.SourceReference.Equals(SyntheticObservationSourceReference, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOpenSyntheticObservation(
        AccountTechnicalRoleAssignmentSource source
    )
    {
        return !source.IsDeleted
           && source.ClosedAt is null
           && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation
           && source.SourceType == TechnicalAccessAssignmentSourceTypes.Connector
           && source.SourceReference.Equals(SyntheticObservationSourceReference, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOpenSyntheticObservation(
        AccountTechnicalPermissionAssignmentSource source
    )
    {
        return !source.IsDeleted
           && source.ClosedAt is null
           && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation
           && source.SourceType == TechnicalAccessAssignmentSourceTypes.Connector
           && source.SourceReference.Equals(SyntheticObservationSourceReference, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Matches(
        AccountTechnicalRoleAssignmentSource source,
        TechnicalAccessAssignmentSourceContext context
    )
    {
        return source.SourceCategory == context.SourceCategory
           && source.SourceType == context.SourceType
           && source.SourceReference == context.SourceReference
           && source.SourceRouteKey == (context.SourceRouteKey ?? string.Empty);
    }

    private static bool Matches(
        AccountTechnicalPermissionAssignmentSource source,
        TechnicalAccessAssignmentSourceContext context
    )
    {
        return source.SourceCategory == context.SourceCategory
           && source.SourceType == context.SourceType
           && source.SourceReference == context.SourceReference
           && source.SourceRouteKey == (context.SourceRouteKey ?? string.Empty);
    }

    private static void Update(
        AccountTechnicalRoleAssignmentSource source,
        TechnicalAccessAssignmentSourceContext context,
        DateTimeOffset now
    )
    {
        source.SourceName = context.SourceName.Trim();
        source.Reason = context.Reason?.Trim() ?? string.Empty;
        source.RequestedTechnicalRoleId = context.RequestedTechnicalRoleId;
        source.ResolutionFingerprint = context.ResolutionFingerprint?.Trim() ?? string.Empty;
        source.ResolutionPathsJson = context.ResolutionPathsJson?.Trim() ?? string.Empty;
        source.ValidUntil = context.ValidUntil;
        source.Status = TechnicalAccessAssignmentSourceStatuses.Active;
        source.CorrelationId = context.CorrelationId;
        source.EvidenceReference = context.EvidenceReference?.Trim() ?? string.Empty;
        source.UpdatedAt = now;
    }

    private static void Update(
        AccountTechnicalPermissionAssignmentSource source,
        TechnicalAccessAssignmentSourceContext context,
        DateTimeOffset now
    )
    {
        source.SourceName = context.SourceName.Trim();
        source.Reason = context.Reason?.Trim() ?? string.Empty;
        source.RequestedTechnicalRoleId = context.RequestedTechnicalRoleId;
        source.ResolutionFingerprint = context.ResolutionFingerprint?.Trim() ?? string.Empty;
        source.ResolutionPathsJson = context.ResolutionPathsJson?.Trim() ?? string.Empty;
        source.ValidUntil = context.ValidUntil;
        source.Status = TechnicalAccessAssignmentSourceStatuses.Active;
        source.CorrelationId = context.CorrelationId;
        source.EvidenceReference = context.EvidenceReference?.Trim() ?? string.Empty;
        source.UpdatedAt = now;
    }

    private static void Close(
        AccountTechnicalRoleAssignmentSource source,
        DateTimeOffset now,
        string reason
    )
    {
        source.ClosedAt = now;
        source.ClosureReason = string.IsNullOrWhiteSpace(reason) ? "La fuente dejó de estar vigente." : reason.Trim();
        source.Status = source.ValidUntil.HasValue && source.ValidUntil <= now
            ? TechnicalAccessAssignmentSourceStatuses.Expired
            : TechnicalAccessAssignmentSourceStatuses.Closed;
        source.UpdatedAt = now;
    }

    private static void Close(
        AccountTechnicalPermissionAssignmentSource source,
        DateTimeOffset now,
        string reason
    )
    {
        source.ClosedAt = now;
        source.ClosureReason = string.IsNullOrWhiteSpace(reason) ? "La fuente dejó de estar vigente." : reason.Trim();
        source.Status = source.ValidUntil.HasValue && source.ValidUntil <= now
            ? TechnicalAccessAssignmentSourceStatuses.Expired
            : TechnicalAccessAssignmentSourceStatuses.Closed;
        source.UpdatedAt = now;
    }

    private static string BuildSourceSummary(
        IEnumerable<string> sourceNames
    )
    {
        var summary = string.Join(" · ", sourceNames
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        return summary.Length <= 1024 ? summary : summary[..1024];
    }

    private static void EnsureCategory(
        TechnicalAccessAssignmentSourceContext context,
        string category
    )
    {
        ValidateContext(context);
        if (!context.SourceCategory.Equals(category, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"La fuente debe ser de categoría {category}.");
        }
    }

    private static void ValidateContext(
        TechnicalAccessAssignmentSourceContext context
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.SourceCategory is not (TechnicalAccessAssignmentSourceCategories.Justification or TechnicalAccessAssignmentSourceCategories.Observation))
        {
            throw new InvalidOperationException("La categoría de la fuente de acceso no es válida.");
        }
        if (string.IsNullOrWhiteSpace(context.SourceType))
        {
            throw new InvalidOperationException("La fuente de acceso debe indicar su tipo.");
        }
        if (string.IsNullOrWhiteSpace(context.SourceReference))
        {
            throw new InvalidOperationException("La fuente de acceso debe indicar una referencia causal estable.");
        }
        if (string.IsNullOrWhiteSpace(context.SourceName))
        {
            throw new InvalidOperationException("La fuente de acceso debe indicar un nombre visible.");
        }
    }
}
