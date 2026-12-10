using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

// Alcance de admisión del modelo, no un recurso nuevo de ejecución del Worker.
internal sealed record ModelChangeAdmissionScope(string EntityType, long EntityId, bool Writes,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Projection = null);
internal sealed record ModelChangeAdmissionEvidence(int Version, IReadOnlyList<ModelChangeAdmissionScope> Scopes);
internal sealed record ModelChangeAdmissionReference(string EntityType, Guid PublicId, bool Writes = false);

internal static partial class ModelChangeAdmissionGuard
{
    internal const string ConflictMessage = "Existe un cambio pendiente que afecta a este recurso. Resuélvalo antes de registrar otro cambio.";
    internal const string DirectorySelectionType = nameof(SystemParameter) + "/ExternalDirectoryTechnicalConnectionId";
    internal const string ApplicationContentsType = nameof(BusinessApplication) + "/TechnicalDefinitions";
    internal const string ConnectionPlatformType = nameof(TechnicalConnection) + "/Platform";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Pending = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];

    internal static async Task<ModelChangeAdmissionEvidence> RequireProposalAsync(SataxisDbContext db,
        PrepareEntityAccessChangeTaskRequest request, CancellationToken ct, bool supportsDelta = false)
    {
        var proposal = Proposal.From(request) with { SupportsDelta = supportsDelta };
        if (request.InternalAdmissionOriginTaskIds?.Count > 0
            && !(request.EntityType == nameof(Person) && request.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && request.OperationVariant == ApplicationConnectorAccountRecipientAccessService.AccountCreationVariant
                && request.GovernanceEntityType == nameof(Account) && request.InternalParentExecutionQueueItemId is not null)
            && !(request.EntityType is nameof(Person) or nameof(Account) && request.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                && request.OperationType == ExecutionOperationTypes.SynchronizeAccess && request.OperationVariant == ManualBusinessActionService.Variant))
            throw new ResourceVersionConflictException("El cambio no admite orígenes adicionales de recuperación.");
        var scopes = await ReadScopesAsync(db, proposal, ct);
        var origin = request.InternalParentExecutionQueueItemId
            ?? db.ApplicationDefinitionExecution?.TaskId ?? db.PersonDefinitionExecution?.TaskId;
        await RequireAsync(db, proposal, scopes, origin,
            (request.ModelDependencyTaskIds ?? []).Concat(request.InternalAdmissionOriginTaskIds ?? []).Distinct().ToArray(), ct);
        return new(1, scopes);
    }

    // Sólo se invoca en entradas de edición; los aplicadores conservan sus checkpoints.
    internal static async Task RequireWriteAsync(SataxisDbContext db, string entityType, long id,
        CancellationToken ct, UpdateIntent? intent = null, long? originTaskId = null)
    {
        if (id <= 0) return;
        // Autoridades internas ya validadas por el aplicador del agregado.
        var application = db.ApplicationDefinitionExecution;
        var person = db.PersonDefinitionExecution;
        if (application is { Applying: true, TaskId: null } || person is { Applying: true, TaskId: null }) return;
        var proposal = new Proposal(entityType, id, "", ExecutionOperationTypes.UpdateAttributes,
            null, "{}", "{}", null, [], intent);
        var scopes = new ScopeSet();
        scopes.Write(entityType, id);
        await AddOwnershipAsync(db, scopes, entityType, id, ct);
        await RequireAsync(db, proposal, ProjectScopes(proposal, scopes.All), originTaskId ?? application?.TaskId ?? person?.TaskId, [], ct);
    }

    internal static Task RequireDefinitionAsync<T>(SataxisDbContext db, string entityType, long id,
        T before, T after, CancellationToken ct, UpdateIntent? intent = null, string? dependencies = null) => RequireDefinitionCoreAsync(db,
            new(entityType, id, "", ExecutionOperationTypes.UpdateAttributes, "AdmissionDefinition",
                JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), dependencies, [], intent), ct);

    private static async Task RequireDefinitionCoreAsync(SataxisDbContext db, Proposal proposal, CancellationToken ct)
        => await RequireAsync(db, proposal, await ReadScopesAsync(db, proposal, ct), null, [], ct);

    internal static Task RequireApplicationAsync(SataxisDbContext db, long id, string definition,
        CancellationToken ct, UpdateIntent? intent) => RequireDefinitionCoreAsync(db,
            new(nameof(BusinessApplication), id, "", ExecutionOperationTypes.UpdateAttributes,
                BusinessApplicationManagementService.ModelVariant, "{}", definition, "{}", [], intent), ct);

    internal static async Task RequireConnectionMoveAsync(SataxisDbContext db, long id, CancellationToken ct)
    {
        var scope = new ScopeSet(); scope.Write(nameof(TechnicalConnection), id); scope.Write(ConnectionPlatformType, id);
        await AddConnectionAccountsAsync(db, scope, id, ct);
        await RequireAsync(db, new(nameof(TechnicalConnection), id, "", ExecutionOperationTypes.UpdateAttributes,
            null, "{}", "{}", null, [], null), scope.All, null, [], ct);
    }

    internal static async Task RequireDirectorySelectionAsync(SataxisDbContext db, string? before, string after, CancellationToken ct)
    {
        var ids = new[] { Guid.TryParse(before, out var previous) ? previous : Guid.Empty,
            Guid.TryParse(after, out var next) ? next : Guid.Empty }.Where(x => x != Guid.Empty).Distinct().ToArray();
        var scope = new ScopeSet();
        foreach (var id in await db.TechnicalConnections.IgnoreQueryFilters().Where(x => ids.Contains(x.PublicId))
            .Select(x => x.Id).ToArrayAsync(ct)) scope.Write(DirectorySelectionType, id);
        await RequireAsync(db, new(nameof(SystemParameter), 0, "", ExecutionOperationTypes.UpdateAttributes,
            null, "{}", "{}", null, [], null), scope.All, null, [], ct);
    }

    private static async Task RequireAsync(SataxisDbContext db, Proposal proposal,
        IReadOnlyList<ModelChangeAdmissionScope> requested, long? originId, IReadOnlyList<Guid> explicitDependencies,
        CancellationToken ct)
    {
        if (requested.Count == 0) return;
        // La lectura y el registro/escritura deben compartir la reserva exterior.
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
        var applicationClaims = ApplicationClaims(proposal);
        await RequireCompatibleRequestsAsync(db, proposal, requested, applicationClaims, ct);
        await RequireDestinationAsync(db, proposal, requested, ct);
        var queue = ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters();
        var active = await queue.Where(x => !x.IsDeleted && Pending.Contains(x.Status)
            && (GovernedExecutionQueueJobTypes.All.Contains(x.JobType)
                || x.ParentExecutionQueueItemId.HasValue && (x.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation
                    || x.JobType == ExecutionQueueTypes.LogicalAccountRequirement || x.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
                    || x.JobType == ExecutionQueueTypes.AccessRemediationExecution || x.JobType == ExecutionQueueTypes.AccessRemediationObservation)))
            .ToListAsync(ct);
        // Una composición puede haber cerrado o agregado una tarea en esta misma
        // transacción. No volver a usar su estado anterior leído de SQL.
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>()
            .Where(x => x.State is EntityState.Modified or EntityState.Added or EntityState.Deleted))
        {
            var task = entry.Entity;
            active.RemoveAll(x => task.Id > 0 ? x.Id == task.Id : ReferenceEquals(x, task));
            if (entry.State != EntityState.Deleted && !task.IsDeleted && Pending.Contains(task.Status)
                && !(task.Status == ExecutionQueueStatuses.Failed && task.JobType == ExecutionQueueTypes.AccessModelReconciliation
                    && task.RequestSource == ApplicationConnectorAccountRecipientAccessService.DirectScopedReconciliationSource)
                && (GovernedExecutionQueueJobTypes.Contains(task.JobType) || OperationalChild(task))) active.Add(task);
        }
        if (active.Count == 0 && !originId.HasValue) return;

        var known = active.Where(x => x.Id > 0).ToDictionary(x => x.Id);
        var parents = active.Where(x => x.ParentExecutionQueueItemId.HasValue).Select(x => x.ParentExecutionQueueItemId!.Value).ToHashSet();
        if (originId.HasValue) parents.Add(originId.Value);
        while (parents.Count > 0)
        {
            var ids = parents.Where(id => !known.ContainsKey(id)).ToArray();
            if (ids.Length == 0) break;
            var rows = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, ids).AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted).ToListAsync(ct);
            parents.Clear();
            foreach (var row in rows)
            {
                known[row.Id] = row;
                if (row.ParentExecutionQueueItemId.HasValue && !known.ContainsKey(row.ParentExecutionQueueItemId.Value))
                    parents.Add(row.ParentExecutionQueueItemId.Value);
            }
        }
        var own = new HashSet<long>();
        var next = originId;
        while (next.HasValue && known.TryGetValue(next.Value, out var parent))
        {
            if (!own.Add(next.Value)) throw new ResourceVersionConflictException("La operación de origen conserva una relación circular y requiere revisión.");
            next = parent.ParentExecutionQueueItemId;
        }
        if (originId.HasValue && (!own.Contains(originId.Value) || next.HasValue))
            throw new ResourceVersionConflictException("No se encontró la operación de origen del cambio derivado.");

        var terminalContinuations = await ReadTerminalContinuationsAsync(db, proposal, known, ct);
        terminalContinuations.UnionWith(await ReadUnstartedMovementContinuationsAsync(db, proposal, known, ct));
        terminalContinuations.UnionWith(await ReadUnstartedAssignmentContinuationsAsync(db, proposal, known, ct));
        terminalContinuations.UnionWith(await ReadPlannedReplacementAsync(db, proposal, known, ct));
        var candidates = new List<(ExecutionQueueItem Task, ModelChangeAdmissionEvidence? Evidence, Proposal? Legacy)>();
        foreach (var task in known.Values.Concat(active.Where(x => x.Id <= 0)))
        {
            // Esta continuación registra acceso ya planificado, no una propuesta de Persona.
            // Su ascendencia se conserva: una raíz sin recuperar sigue ocupando el modelo.
            if (task.Status == ExecutionQueueStatuses.Completed && !task.EntitySequence.HasValue
                && task.JobType == ExecutionQueueTypes.AccessModelReconciliation && task.EntityType == nameof(Person)
                && task.RequestSource == FormalLogicalAccountCause.ContinuationSource
                && task.OperationVersion == FormalLogicalAccountCause.Version
                && task.ParentExecutionQueueItemId is long registrationId
                && known.TryGetValue(registrationId, out var registration)
                && registration.JobType == ExecutionQueueTypes.LogicalAccountRequirement
                && registration.RequestSource == FormalLogicalAccountCause.RegistrationSource)
            {
                var visited = new HashSet<long>();
                var ancestorId = task.ParentExecutionQueueItemId;
                while (ancestorId.HasValue)
                {
                    if (!visited.Add(ancestorId.Value) || !known.TryGetValue(ancestorId.Value, out var ancestor))
                        throw new ResourceVersionConflictException("La continuación de Cuenta no conserva una ascendencia completa y válida. Revise su tarea.");
                    ancestorId = ancestor.ParentExecutionQueueItemId;
                }
                continue;
            }
            if (own.Contains(task.Id) || terminalContinuations.Contains(task.Id) || !GovernedExecutionQueueJobTypes.Contains(task.JobType)
                || string.IsNullOrWhiteSpace(task.EntityType) || task.EntityId is not > 0
                || task.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected
                || OperationalRecoveryMetadata.IsRecovered(task.ResultJson, task.PublicId)) continue;
            if (explicitDependencies.Contains(task.PublicId)) continue; // Composición y recuperación validan estos orígenes al congelar y aplicar.
            ModelChangeAdmissionEvidence? evidence;
            try { evidence = ReadEvidence(task); }
            catch (ResourceVersionConflictException) when (!PotentiallyRelevant(task.EntityType, requested)) { continue; }
            if (evidence is null && !PotentiallyRelevant(task.EntityType, requested)) continue;
            candidates.Add((task, evidence, evidence is null ? ReadProposal(task) : null));
        }
        var legacy = candidates.Any(x => x.Legacy is not null)
            ? await LegacyScopeReadContext.CreateAsync(db, candidates.Where(x => x.Legacy is not null).Select(x => x.Legacy!).ToArray(), requested, ct)
            : null;
        var independentReferences = IndependentAppliedReferences(proposal);
        var appliedReferences = independentReferences.Count == 0 ? []
            : await ReadAppliedReferenceRootsAsync(db, candidates.Select(x => x.Task), ct);
        var consumed = await ConsumedPopulationReferencesAsync(db, candidates.Where(x => x.Evidence is not null)
            .Select(x => x.Task), known.Values.Concat(active.Where(x => x.Id <= 0)), ct);
        var accountPlans = await ResolvedAccountPlansAsync(db, proposal, candidates.Where(x => x.Evidence is not null)
            .Select(x => x.Task), known.Values.Concat(active.Where(x => x.Id <= 0)), ct);
        var publication = proposal.EntityType == nameof(SecurityMatrix) && proposal.OperationType == ExecutionOperationTypes.PublishVersion
            ? PublicationKey(proposal) : null;
        var matrixDependency = PotentiallyRelevant(nameof(SecurityMatrix), requested);
        foreach (var (task, evidence, pending) in candidates)
        {
            var previous = evidence?.Scopes ?? await ReadScopesAsync(db, pending!, ct, legacy);
            if (task.Status != ExecutionQueueStatuses.Completed && task.EntityType == nameof(BusinessApplication)
                && task.EntityId != proposal.EntityId && applicationClaims is { Count: > 0 }
                && applicationClaims.Overlaps(ApplicationClaims(pending ?? ReadProposal(task)) ?? []))
                throw new ResourceVersionConflictException(ConflictMessage, "IncompatibleProposal",
                    new(task.PublicId, "model", task.Status));
            if (matrixDependency && task.EntityType == nameof(SecurityMatrix) && task.OperationType == ExecutionOperationTypes.PublishVersion)
            {
                var priorPublication = pending ?? ReadProposal(task);
                if (publication is not null && publication == PublicationKey(priorPublication))
                    throw new ResourceVersionConflictException(ConflictMessage, "IncompatibleProposal",
                        new(task.PublicId, "model", task.Status));
                // La evidencia anterior no incluía la versión anidada ni las bases que se reemplazan.
                if (evidence is not null && !previous.Any(x => x.EntityType == nameof(SecurityMatrixVersion)))
                    previous = previous.Concat(await ReadScopesAsync(db, priorPublication, ct)).Distinct().ToArray();
            }
            foreach (var current in requested)
            {
                if (!previous.Any(prior => prior.EntityType == current.EntityType && prior.EntityId == current.EntityId
                        && Conflicts(prior, current)
                        && !(consumed.Contains(task.Id) && ConsumedRead(prior, proposal))
                        && !(accountPlans.Contains(task.Id) && !prior.Writes
                            && current.EntityType == proposal.EntityType && current.EntityId == proposal.EntityId)
                        && (prior.Writes || !appliedReferences.Contains(task.Id)
                            || task.EntityType == nameof(Person) && current.EntityType != nameof(LaborRole)
                            || !independentReferences.Contains((current.EntityType, current.EntityId))))) continue;
                if (current.EntityType == proposal.EntityType && current.EntityId == proposal.EntityId
                    && task.EntityType == proposal.EntityType && task.EntityId == proposal.EntityId && CanShare(task, proposal)) continue;
                throw new ResourceVersionConflictException(ConflictMessage, "IncompatibleProposal",
                    new(task.PublicId, "model", task.Status == ExecutionQueueStatuses.Completed ? "Continuation" : task.Status));
            }
        }
    }

    private static HashSet<(string EntityType, long EntityId)> IndependentAppliedReferences(Proposal proposal)
    {
        // Las continuaciones de Unidad y de Rol adicional reconcilian destinos
        // ya capturados. Una etiqueta de catálogo no modifica esos destinos.
        if (proposal.EntityType == nameof(BusinessApplication)
            && proposal.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
            && proposal.OperationVariant == BusinessApplicationManagementService.ModelVariant
            && proposal.ModelDefinitionJson is { } definition)
            return BusinessApplicationManagementService.ReadIndependentTechnicalDescriptions(definition).ToHashSet();

        if (proposal.OperationType != ExecutionOperationTypes.UpdateAttributes
            || proposal.UpdateIntent is not { ChangedProperties.Count: > 0 } intent) return [];
        var independent = proposal.EntityType switch
        {
            nameof(Position) or nameof(LaborRole) => proposal.OperationVariant == LocalDescriptiveModelChange.Variant
                && intent.ChangedProperties.All(field => field is "name" or "description"),
            nameof(TechnicalRole) or nameof(TechnicalPermission) => proposal.OperationVariant is
                LocalDescriptiveModelChange.Variant or TechnicalAccessModelService.ModelProposalVariant
                && BusinessApplicationManagementService.IsTechnicalDescriptionOnly(intent),
            _ => false
        };
        return independent ? [(proposal.EntityType, proposal.EntityId)] : [];
    }

    private static async Task<HashSet<long>> ReadAppliedReferenceRootsAsync(SataxisDbContext db,
        IEnumerable<ExecutionQueueItem> candidates, CancellationToken ct)
    {
        var roots = candidates.Where(HasCompletedReferenceVariant)
            .ToDictionary(task => task.Id, task => (task.EntityType, task.EntityId));
        if (roots.Count == 0) return [];

        var ids = roots.Keys.ToArray();
        var checkpoints = await db.AccessChangeEntitySnapshots.AsNoTracking().Where(row => !row.IsDeleted
                && ids.Contains(row.ExecutionQueueItemId)
                && row.AppliedAt.HasValue && !row.RevertedAt.HasValue)
            .Select(row => new { row.ExecutionQueueItemId, row.EntityType, row.EntityId }).ToArrayAsync(ct);
        return checkpoints.Where(row => roots[row.ExecutionQueueItemId] == (row.EntityType, (long?)row.EntityId))
            .Select(row => row.ExecutionQueueItemId).ToHashSet();
    }

    private static bool HasCompletedReferenceVariant(ExecutionQueueItem task)
        => task.Status == ExecutionQueueStatuses.Completed && HasReferenceVariant(task);

    private static bool HasReferenceVariant(ExecutionQueueItem task)
    {
        var expected = (task.EntityType, task.JobType, task.OperationType) switch
        {
            (nameof(OrganizationUnit), ExecutionQueueTypes.AccessModelReconciliation, _) =>
                OrganizationTreeAdministrationService.ModelOperationVariant,
            (nameof(Person), ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.AssignRelation) =>
                PersonDefinitionModelCommand.AdditionalRole,
            _ => null
        };
        if (expected is null) return false;
        using var payload = JsonDocument.Parse(task.PayloadJson);
        return payload.RootElement.TryGetProperty("operationVariant", out var variant) && variant.ValueKind == JsonValueKind.String
            && variant.GetString() == expected;
    }

    internal static bool Conflicts(ModelChangeAdmissionScope previous, ModelChangeAdmissionScope current)
        // Crear dos miembros distintos es compatible. Congelar la colección y
        // cambiar sus miembros no lo es; sus filas conservan además su propio guard.
        => IndependentProjection(previous, current) || IndependentProjection(current, previous)
            ? false : current.EntityType == ApplicationContentsType
            ? previous.Writes != current.Writes : previous.Writes || current.Writes;

    private static bool OperationalChild(ExecutionQueueItem task) => task.ParentExecutionQueueItemId.HasValue
        && task.JobType is ExecutionQueueTypes.AccessModelPersonReconciliation or ExecutionQueueTypes.LogicalAccountRequirement
            or ExecutionQueueTypes.ResolveLogicalAccountRequirement or ExecutionQueueTypes.AccessRemediationExecution
            or ExecutionQueueTypes.AccessRemediationObservation;

    private static async Task<IReadOnlyList<ModelChangeAdmissionScope>> ReadScopesAsync(SataxisDbContext db, Proposal proposal, CancellationToken ct,
        LegacyScopeReadContext? legacy = null)
    {
        try { return await ScopesAsync(db, proposal, ct, legacy); }
        catch (JsonException)
        {
            throw new ResourceVersionConflictException("Una propuesta no conserva una definición de alcance válida. Revise su tarea.");
        }
    }

    private static ModelChangeAdmissionEvidence? ReadEvidence(ExecutionQueueItem task)
        => ReadEvidence(task.PayloadJson, task.EntityType, task.EntityId);

    private static ModelChangeAdmissionEvidence? ReadEvidence(string payload, string entityType, long? entityId)
    {
        try
        {
            var evidence = JsonSerializer.Deserialize<AdmissionPayload>(payload, Json)?.ModelAdmission;
            if (evidence is null) return null;
            if (evidence.Version != 1 || evidence.Scopes is null || evidence.Scopes.Count == 0
                || evidence.Scopes.Any(x => x is null || string.IsNullOrWhiteSpace(x.EntityType) || x.EntityId <= 0)
                || !evidence.Scopes.Any(x => x.EntityType == entityType && x.EntityId == entityId))
                throw new JsonException();
            return evidence;
        }
        catch (JsonException)
        {
            throw new ResourceVersionConflictException("Una propuesta pendiente conserva un contrato de bloqueo no válido. Revise su tarea.");
        }
    }

    private static bool CanShare(ExecutionQueueItem pending, Proposal proposal) => proposal.EntityType switch
    {
        nameof(Person) => pending.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && ApplicationConnectorAccountRecipientAccessService.AllowsIndependentNotes(pending.PayloadJson, proposal.UpdateIntent),
        nameof(OrganizationUnit) => IndependentResponsibilityChange.CanShare(pending, proposal.UpdateIntent,
            OrganizationTreeAdministrationService.ModelOperationVariant, OrganizationTreeAdministrationService.UnitOwnerFields),
        nameof(BusinessApplication) => IndependentResponsibilityChange.CanShare(pending, proposal.UpdateIntent,
            BusinessApplicationManagementService.ModelVariant, BusinessApplicationManagementService.ModelOwnerFields),
        _ => false
    };

    private static Proposal ReadProposal(ExecutionQueueItem task)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<Proposal>(task.PayloadJson, Json)
                ?? throw new JsonException();
            return payload with { EntityType = task.EntityType!, EntityId = task.EntityId!.Value, JobType = task.JobType,
                OperationType = task.OperationType };
        }
        catch (JsonException)
        {
            throw new ResourceVersionConflictException("Una propuesta pendiente no conserva un alcance válido. Revise su tarea.");
        }
    }

    private sealed record AdmissionPayload(ModelChangeAdmissionEvidence? ModelAdmission);
    private sealed record Proposal(string EntityType, long EntityId, string JobType, string OperationType,
        string? OperationVariant, string? BeforeJson, string? AfterJson, string? ModelDefinitionJson,
        IReadOnlyList<long>? PersonIds, UpdateIntent? UpdateIntent, string? LinkedUserCommandJson = null, bool SupportsDelta = true)
    {
        internal static Proposal From(PrepareEntityAccessChangeTaskRequest request) => new(request.EntityType, request.EntityId,
            request.JobType, request.OperationType, request.OperationVariant, request.BeforeJson, request.AfterJson,
            request.ModelDefinitionJson, request.PersonIds, request.UpdateIntent, request.LinkedUserCommandJson);
    }

    private sealed partial class ScopeSet
    {
        private readonly Dictionary<(string, long), bool> _values = [];
        internal void Read(string type, long id) { if (id > 0) _values.TryAdd((type, id), false); }
        internal void Write(string type, long id) { if (id > 0) _values[(type, id)] = true; }
        internal void Merge(IEnumerable<ModelChangeAdmissionScope> scopes)
        { foreach (var scope in scopes) if (scope.Writes) Write(scope.EntityType, scope.EntityId); else Read(scope.EntityType, scope.EntityId); }
        internal IReadOnlyList<ModelChangeAdmissionScope> All => _values.OrderBy(x => x.Key.Item1, StringComparer.Ordinal)
            .ThenBy(x => x.Key.Item2).Select(x => new ModelChangeAdmissionScope(x.Key.Item1, x.Key.Item2, x.Value)).ToArray();
    }
}
