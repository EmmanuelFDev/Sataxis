using System.Data;
using System.Diagnostics;
using System.Data.Common;
using System.DirectoryServices.Protocols;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Agile;
using SATAxis.Application.Configuration;
using SATAxis.Application.Common;
using SATAxis.Application.Connectors;
using SATAxis.Application.Diagnostics;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services.Sap;
using static SATAxis.Infrastructure.Services.AccessImpactSnapshotJsonReader;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService : IAccessImpactService, IExternalAccountResolutionTestService, IAccessRemediationObservationExecutor
{
    private static readonly HttpClient SharedRestClient = new(new HttpClientHandler { AllowAutoRedirect = false });
    private static readonly Regex TemplateTokenRegex = new(@"\{\{\s*(?<name>[A-Za-z0-9_.-]+)\s*\}\}", RegexOptions.Compiled);
    private static readonly string[] ActiveStatuses = ["", "Active", "Activo", "Approved", "Aprobado"];
    private static readonly string[] AgileAssignmentReconciliationStatuses =
        ["Activo", "Active", "Temporal", "Pendiente de baja", "Baja fallida"];
    private static readonly string[] SensitivePayloadKeyFragments =
    [
        "password", "passwd", "pwd", "secret", "token", "authorization", "apikey",
        "accesskey", "privatekey", "credential", "connectionstring", "dsn"
    ];
    private static readonly string[] ActiveRemediationTaskStatuses =
    [
        AccessRemediationStatuses.Created,
        AccessRemediationStatuses.PendingApproval,
        AccessRemediationStatuses.Approved,
        AccessRemediationStatuses.PendingExecution,
        AccessRemediationStatuses.Running,
        AccessRemediationStatuses.VerificationPending
    ];

    internal sealed record TechnicalAccessRuntimeCommand(
        long Id,
        string Code,
        string TargetKind,
        long TargetId,
        long ConnectorId,
        string QueryCommandTemplate,
        string GrantCommandTemplate,
        string RevokeCommandTemplate,
        string VerificationCommandTemplate,
        string RollbackCommandTemplate,
        string ExecutionMode,
        int? TimeoutSeconds,
        int? MaxRetries,
        string IdempotencyMode
    )
    {
        public string AccessDefinitionFingerprint { get; init; } = "";
        public string AuthorizationFingerprint { get; init; } = "";
    }

    internal sealed record PlatformEvidenceTarget(
        Person Person,
        long AccessRemediationTaskId,
        ExecutionQueueEvidenceContext? QueueContext,
        string? EvidenceOperation = null,
        string? ApprovedAuthority = null
    );

    private sealed record TechnicalRoleExecutionPlan(
        TechnicalRoleResolution Resolution,
        IReadOnlyDictionary<long, TechnicalRole> Roles,
        IReadOnlyDictionary<long, TechnicalPermission> Permissions
    );

    private sealed record EffectiveRoleGovernancePolicy(
        IReadOnlyList<Guid> PolicyIds,
        string Name,
        bool RequiresJustification,
        int RequiredApprovalCount,
        bool RequiresEvidence,
        IReadOnlyList<ApprovalLevelDefinition>? ApprovalLevels = null
    );

    private sealed record GovernedRoleTaskValidation(
        string? Error,
        bool Obsolete,
        TechnicalRoleExecutionPlan? Plan,
        TechnicalRoleResolvedTarget? Target
    );

    private sealed record CommandLineExecutionDefinition(
        string Executable,
        string[]? Arguments,
        string? WorkingDirectory,
        int[]? SuccessExitCodes
    );

    internal sealed record ExternalProcessResult(
        int ExitCode,
        string StandardOutput,
        string StandardError,
        bool TimedOut
    );

    private sealed record AccessRemediationExecutionIdentity(
        string RemediationType,
        string RecommendedAction,
        string EffectiveOperationHash,
        string AssignmentSourcesSnapshotJson,
        long? AccountId,
        long? BusinessApplicationId,
        long? ApplicationConnectorAccountRecipientId,
        long? ConnectorId,
        long? AccountTechnicalConnectionId,
        long? TechnicalRoleId,
        long? TechnicalPermissionId,
        bool IsAutomatic,
        bool IsDryRunOnly,
        string Operation
    );

    private sealed record AccessRemediationConcurrencyResolution(
        string ErrorCode,
        string Message,
        bool Retryable,
        string Phase,
        string Decision
    );

    private sealed record AccessRemediationQueueOwner(
        long Id,
        Guid PublicId,
        string WorkerName
    );

    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService? _modelTasks;
    private readonly IEffectiveAccessCalculationService _effectiveAccess;
    private readonly IApplicationConnectorAccountRecipientAccessService? _applicationConnectorAccountRecipientAccess;
    private readonly IConfigurationSecretProtector _secrets;
    private readonly HttpClient _restClient;
    private readonly IAccessGovernancePolicyService? _governancePolicies;
    private readonly TechnicalAccessAssignmentStateService _assignmentState;
    private readonly ExternalOperationErrorDiagnostics? _externalErrors;
    private readonly Sap.SapRoleClient _sapRoleClient;
    private readonly ICurrentSysUserService? _currentSysUser;

    public AccessImpactService(
        SataxisDbContext db,
        IAuditWriter audit,
        IEffectiveAccessCalculationService effectiveAccess,
        IConfigurationSecretProtector secrets,
        IApplicationConnectorAccountRecipientAccessService? applicationConnectorAccountRecipientAccess = null,
        HttpClient? restClient = null,
        IAccessGovernancePolicyService? governancePolicies = null,
        TechnicalAccessAssignmentStateService? assignmentState = null,
        ExternalOperationErrorDiagnostics? externalErrors = null,
        Sap.SapRoleClient? sapRoleClient = null,
        IAccessChangeTaskApplicationService? modelTasks = null,
        ICurrentSysUserService? currentSysUser = null
    )
    {
        _db = db;
        _modelTasks = modelTasks;
        _currentSysUser = currentSysUser;
        _audit = audit;
        _effectiveAccess = effectiveAccess;
        _applicationConnectorAccountRecipientAccess = applicationConnectorAccountRecipientAccess;
        _secrets = secrets;
        _restClient = restClient ?? SharedRestClient;
        _governancePolicies = governancePolicies;
        _assignmentState = assignmentState ?? new TechnicalAccessAssignmentStateService(db);
        _externalErrors = externalErrors;
        _sapRoleClient = sapRoleClient ?? new Sap.SapRoleClient();
    }

    public async Task<AccessImpactResultDto?> AssignLaborRoleAsync(
        Guid personId,
        Guid laborRoleId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var ids = await (
            from person in _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending)
            from laborRole in _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective()
            where person.PublicId == personId && !person.IsDeleted && !person.CreationPending
                  && laborRole.PublicId == laborRoleId
            select new { PersonId = person.Id, LaborRoleId = laborRole.Id })
            .FirstOrDefaultAsync(cancellationToken);
        return ids is null
            ? null
            : await AssignLaborRoleByInternalIdAsync(ids.PersonId, ids.LaborRoleId, request, cancellationToken);
    }

    public Task<AccessImpactResultDto?> AssignLaborRoleByInternalIdAsync(long personId, long laborRoleId,
        AccessImpactRequest request, CancellationToken cancellationToken = default)
    {
        if (_db.PersonDefinitionExecution is null && request.Execute && !request.DryRun)
        {
            if (request.InternalOriginExecutionQueueItemId.HasValue)
                return ContinueAppliedLaborRoleAsync(personId, laborRoleId, request, cancellationToken);
            if (_modelTasks is null) throw new InvalidOperationException("El servicio de gobierno de asignaciones es obligatorio.");
            return AssignAdditionalRoleModelAsync(personId, laborRoleId, request, cancellationToken);
        }
        return ApplyLaborRoleDefinitionAsync(personId, laborRoleId, request, cancellationToken);
    }

    private async Task<AccessImpactResultDto?> ApplyLaborRoleDefinitionAsync(
        long personId,
        long laborRoleId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default,
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null
    )
    {
        request = Normalize(request);
        var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending).FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted && !x.CreationPending, cancellationToken);
        if (person is null)
        {
            return null;
        }
        var laborRole = await _db.LaborRoles.IgnoreQueryFilters().OperationallyEffective().FirstOrDefaultAsync(x => x.Id == laborRoleId, cancellationToken);
        if (laborRole is null)
        {
            return null;
        }

        if (!request.Execute || request.DryRun)
            return BuildResult(true, "Se simuló el alta del Rol Laboral sin modificar la asignación ni los accesos.",
                Array.Empty<AccessImpactOperationDto>(),
                new Dictionary<string, object?> { ["personId"] = person.Id, ["laborRoleId"] = laborRole.Id, ["generatedTasks"] = 0 });

        if (_db.PersonDefinitionExecution is { } authority && authority.PersonId != person.Id)
            throw new InvalidOperationException("El Rol Laboral no pertenece al guardado completo de Identidad.");
        var now = _db.PersonDefinitionExecution?.EffectiveAt ?? DateTimeOffset.UtcNow;
        var previousAssignments = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PersonId == person.Id && x.LaborRoleId == laborRole.Id)
            .ToListAsync(cancellationToken);
        var currentAssignmentIds = previousAssignments
            .Where(x => !x.IsDeleted
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                        && (!x.ValidTo.HasValue || x.ValidTo > now))
            .Select(x => x.Id)
            .ToArray();
        if (currentAssignmentIds.Length > 1)
        {
            return BuildResult(
                false,
                "Existen múltiples asignaciones vigentes para la misma Identidad y Rol Laboral. Deben resolverse antes de continuar.",
                Array.Empty<AccessImpactOperationDto>(),
                new Dictionary<string, object?>
                {
                    ["personId"] = person.Id,
                    ["laborRoleId"] = laborRole.Id,
                    ["assignmentIds"] = currentAssignmentIds
                });
        }

        var currentAssignmentId = currentAssignmentIds.Select(x => (long?)x).SingleOrDefault();

        var assignment = currentAssignmentId.HasValue
            ? await _db.PersonAdditionalLaborRoleAssignments.FirstAsync(x => x.Id == currentAssignmentId.Value, cancellationToken)
            : null;
        if (assignment is null)
        {
            await AdditionalLaborRoleModelRegistration.RequireAvailablePeriodAsync(_db, person.Id, laborRole.Id, now, cancellationToken);
            assignment = new PersonAdditionalLaborRoleAssignment
            {
                PersonId = person.Id,
                LaborRoleId = laborRole.Id,
                ValidFrom = now,
                AssignmentSource = "Identidades / impacto automático",
                Status = "Active",
                Notes = request.Reason ?? string.Empty
            };
            _db.PersonAdditionalLaborRoleAssignments.Add(assignment);
        }
        else
            return BuildResult(true, "La asignación del Rol Laboral ya estaba vigente; no se generaron nuevas acciones de acceso.",
                Array.Empty<AccessImpactOperationDto>(), new Dictionary<string, object?> {
                    ["personId"] = person.PublicId, ["laborRoleId"] = laborRole.PublicId,
                    ["assignmentId"] = assignment.PublicId, ["generatedTasks"] = 0 });

        await _db.SaveChangesAsync(cancellationToken);
        if (_db.PersonDefinitionExecution is { Applying: false })
            return BuildResult(true, "Se validó la definición del Rol Laboral.", [], new Dictionary<string, object?>());
        var reconciliationScope = _db.PersonDefinitionExecution?.AccessScope
            ?? await new PolicyAccessReconciliationScopeService(_db)
                .ForAdditionalLaborRoleAsync(person.Id, assignment.Id, laborRole.Id, cancellationToken);
        var continuation = await PersonDefinitionContinuation.EnqueueAsync(_db, nameof(PersonAdditionalLaborRoleAssignment),
            assignment.Id, person.Id, now, reconciliationScope, request.Reason ?? string.Empty,
            _db.PersonDefinitionExecution?.TaskId, cancellationToken, accountDecisions: accountDecisions);
        await _audit.WriteAsync("LaborRoleAssignedWithGovernedImpact", nameof(PersonAdditionalLaborRoleAssignment), assignment.PublicId,
            newValues: new { person = person.EmployeeNumber, laborRole = laborRole.Code, TaskId = continuation.PublicId },
            cancellationToken: cancellationToken, module: "IAM", category: "Identidades",
            message: "Se aplicó el Rol Laboral y se programó su reconciliación técnica acotada.");
        return BuildResult(true, "Se asignó el Rol Laboral; sus accesos continúan mediante sus políticas de operación.", [],
            new Dictionary<string, object?> { ["personId"] = person.PublicId, ["laborRoleId"] = laborRole.PublicId,
                ["assignmentId"] = assignment.PublicId, ["executionQueueItemId"] = continuation.PublicId });
    }

    public async Task<AccessImpactResultDto?> RemoveLaborRoleAssignmentAsync(
        Guid personId,
        Guid assignmentId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var ids = await (
            from assignment in _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            join person in _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending) on assignment.PersonId equals person.Id
            where person.PublicId == personId && !person.IsDeleted
                  && assignment.PublicId == assignmentId && !assignment.IsDeleted
            select new { PersonId = person.Id, AssignmentId = assignment.Id })
            .FirstOrDefaultAsync(cancellationToken);
        return ids is null
            ? null
            : await RemoveLaborRoleAssignmentByInternalIdAsync(ids.PersonId, ids.AssignmentId, request, cancellationToken);
    }

    private async Task<AccessImpactResultDto?> ApplyAdditionalLaborRoleRemovalByInternalIdAsync(
        long personId,
        long assignmentId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    )
    {
        request = Normalize(request);
        if (_applicationConnectorAccountRecipientAccess is null)
            throw new InvalidOperationException("El servicio de Cuentas receptoras es obligatorio para reconciliar asignaciones y conservar su autoridad de acceso.");
        var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending).FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
        if (person is null)
        {
            return null;
        }
        var assignment = await _db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == assignmentId && x.PersonId == person.Id && !x.IsDeleted, cancellationToken);
        if (assignment is null)
        {
            return null;
        }
        if (request.Execute && !request.DryRun) await _db.Entry(assignment).ReloadAsync(cancellationToken);
        var laborRole = await _db.LaborRoles.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == assignment.LaborRoleId && !x.IsDeleted, cancellationToken);
        if (laborRole is null)
        {
            return null;
        }

        var assignmentIdToDelete = assignment.Id;
        var assignmentPublicId = assignment.PublicId;
        var assignmentSnapshot = new
        {
            assignment.Id,
            assignment.PublicId,
            assignment.PersonId,
            assignment.LaborRoleId,
            assignment.PersonOrganizationalAssignmentId,
            assignment.ValidFrom,
            assignment.ValidTo,
            assignment.AssignmentSource,
            assignment.SourceMatrixVersionId,
            assignment.AssignmentReason,
            assignment.Status,
            assignment.Notes,
            assignment.CreatedAt,
            assignment.UpdatedAt,
            assignment.IsDeleted,
            assignment.DeletedAt
        };

        if (!request.Execute || request.DryRun)
        {
            await _audit.WriteAsync(
                "LaborRoleRemovalSimulatedWithGovernedImpact",
                nameof(PersonAdditionalLaborRoleAssignment),
                assignmentPublicId,
                oldValues: assignmentSnapshot,
                newValues: new { person = person.EmployeeNumber, laborRole = laborRole.Code, deleted = false },
                cancellationToken: cancellationToken,
                module: "IAM",
                category: "Identidades",
                message: "Se simuló la baja del Rol Laboral sin modificar el acceso gobernado");
            return BuildResult(true,
                $"Se calculó la baja del rol laboral {laborRole.Name}; la asignación se conservó porque no se solicitó ejecución.",
                Array.Empty<AccessImpactOperationDto>(),
                new Dictionary<string, object?> { ["personId"] = person.Id, ["laborRoleId"] = laborRole.Id, ["assignmentId"] = assignmentIdToDelete, ["deleted"] = false, ["generatedTasks"] = 0 });
        }

        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var reconciliationScope = request.ReconciliationScope ?? await new PolicyAccessReconciliationScopeService(_db)
                .ForAdditionalLaborRoleAsync(person.Id, assignmentIdToDelete, laborRole.Id, ct);
            var deletedAssignments = await _db.HardDeleteAsync<PersonAdditionalLaborRoleAssignment>(new[] { assignmentIdToDelete }, ct);
            if (deletedAssignments != 1)
            {
                throw new DbUpdateConcurrencyException("La asignación adicional de Rol Laboral cambió antes de aplicar su baja.");
            }
            var reconciliation = await _applicationConnectorAccountRecipientAccess.ReconcilePolicyAccountsByInternalIdAsync(
                person.Id,
                request.Reason ?? string.Empty,
                ct,
                internalOriginExecutionQueueItemId: request.InternalOriginExecutionQueueItemId,
                reconciliationScope: reconciliationScope with { ReconcileRemovedTargets = true,
                    GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = [] },
                operationReasonContext: request.InternalOperationReasonContext);
            await _audit.WriteAsync("LaborRoleRemovedWithGovernedImpact", nameof(PersonAdditionalLaborRoleAssignment), assignmentPublicId,
                oldValues: assignmentSnapshot,
                newValues: new { person = person.EmployeeNumber, laborRole = laborRole.Code, reconciliation, deleted = true },
                cancellationToken: ct, module: "IAM", category: "Identidades",
                message: "Rol laboral eliminado y tareas técnicas gobernadas generadas");
            return BuildResult(true,
                $"Rol laboral {laborRole.Name} eliminado. {reconciliation.Message}",
                Array.Empty<AccessImpactOperationDto>(),
                new Dictionary<string, object?> { ["personId"] = person.Id, ["laborRoleId"] = laborRole.Id, ["assignmentId"] = assignmentIdToDelete, ["deleted"] = true, ["generatedTasks"] = reconciliation.GeneratedTasks }) with { Reconciliation = reconciliation };
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<AccessImpactResultDto?> ApplyPositionModelAsync(
        Guid personId,
        Guid? positionId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var internalPersonId = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending)
            .Where(x => x.PublicId == personId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!internalPersonId.HasValue)
        {
            return null;
        }

        long? internalPositionId = null;
        if (positionId.HasValue)
        {
            internalPositionId = await _db.Positions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.PublicId == positionId.Value && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (!internalPositionId.HasValue)
            {
                return null;
            }
        }

        return await ApplyPositionModelByInternalIdAsync(internalPersonId.Value, internalPositionId, request, cancellationToken);
    }

    public async Task<AccessImpactResultDto?> ApplyPositionModelByInternalIdAsync(
        long personId,
        long? positionId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    )
    {
        request = Normalize(request);
        var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending).FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
        if (person is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var assignmentQuery =
            from assignment in _db.PersonOrganizationalAssignments.IgnoreQueryFilters().OperationallyEffectiveAt(_db, now)
            join unitPosition in _db.OrganizationUnitPositions.IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals unitPosition.Id
            join position in _db.Positions.IgnoreQueryFilters() on unitPosition.PositionId equals position.Id
            where !unitPosition.IsDeleted
                  && !position.IsDeleted
                  && assignment.PersonId == person.Id
                  && (!positionId.HasValue || positionId <= 0 || unitPosition.PositionId == positionId)
            orderby assignment.IsPrimary descending, assignment.Id descending
            select new { Assignment = assignment, Position = position };
        var resolved = await assignmentQuery.FirstOrDefaultAsync(cancellationToken);
        if (_applicationConnectorAccountRecipientAccess is null)
            throw new InvalidOperationException("No está disponible el servicio de Cuentas receptoras; no se puede reconciliar el acceso con autoridad y alcance completos.");

        var modelPosition = resolved?.Position;
        if (modelPosition is null && positionId is > 0)
        {
            modelPosition = await _db.Positions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == positionId
                    && _db.PersonOrganizationalAssignments.IgnoreQueryFilters().Any(assignment =>
                        assignment.PersonId == person.Id && _db.OrganizationUnitPositions.IgnoreQueryFilters()
                            .Any(pair => pair.Id == assignment.OrganizationUnitPositionId && pair.PositionId == x.Id)),
                    cancellationToken);
        }
        if (modelPosition is null)
            return BuildResult(false, "La Identidad no tiene una asignación vigente ni histórica de la Posición indicada.",
                Array.Empty<AccessImpactOperationDto>(), new Dictionary<string, object?> { ["personId"] = person.Id });

        if (request.InternalOriginExecutionQueueItemId is long originId)
        {
            var origin = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == originId, cancellationToken)
                ?? throw new InvalidOperationException("No se encontró el trabajo que define el alcance de la Posición.");
            if (origin.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation && origin.ParentExecutionQueueItemId is long parentId)
                origin = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                    .SingleOrDefaultAsync(x => x.Id == parentId, cancellationToken)
                    ?? throw new InvalidOperationException("No se encontró el trabajo padre que define el alcance de la Posición.");
            var checkpoint = await ModelReconciliationCheckpointReader.ReadAsync(_db, origin, cancellationToken);
            if (checkpoint is not null)
            {
                if (!checkpoint.PopulationResolved || checkpoint.EntityType != origin.EntityType || checkpoint.EntityId != origin.EntityId
                    || !checkpoint.PersonScopes.TryGetValue(person.Id, out var persistedScope))
                    throw new InvalidOperationException("El alcance persistido no corresponde a la operación de la Posición y su Identidad.");
                request = request with { ReconciliationScope = persistedScope };
            }
            else if (origin.JobType == ExecutionQueueTypes.PositionModelApplication)
            {
                throw new InvalidOperationException("La operación de Posición no conserva su alcance aplicado; no puede reconciliar accesos sin esa evidencia.");
            }
        }
        var reconciliation = await _applicationConnectorAccountRecipientAccess.ReconcilePolicyAccountsByInternalIdAsync(
            person.Id,
            request.Reason ?? "Cambio del modelo de la Posición",
            cancellationToken,
            internalOriginExecutionQueueItemId: request.InternalOriginExecutionQueueItemId,
            reconciliationScope: request.ReconciliationScope ?? await new PolicyAccessReconciliationScopeService(_db)
                .ForPositionAsync(person.Id, modelPosition.Id, cancellationToken),
            operationReasonContext: request.InternalOperationReasonContext);
        await _audit.WriteAsync("OrganizationalAssignmentModelAppliedWithGovernedImpact", nameof(Position), modelPosition.PublicId,
            newValues: new { person = person.EmployeeNumber, position = modelPosition.Code, reconciliation },
            cancellationToken: cancellationToken, module: "IAM", category: "Identidades",
            message: "Se evaluó el alcance de la Posición y se registró el trabajo técnico derivado.");
        return BuildResult(true,
            $"Alcance de la Posición {modelPosition.Name} evaluado. {reconciliation.Message}",
            Array.Empty<AccessImpactOperationDto>(),
            new Dictionary<string, object?> { ["personId"] = person.PublicId, ["positionId"] = modelPosition.PublicId,
                ["generatedTasks"] = reconciliation.GeneratedTasks }) with { Reconciliation = reconciliation };
    }

    public async Task<AccessImpactResultDto?> ReconcilePersonAccessByInternalIdAsync(
        long personId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    )
    {
        request = Normalize(request);
        var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
            .FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
        if (person is null)
        {
            return null;
        }

        if (_applicationConnectorAccountRecipientAccess is null)
            throw new InvalidOperationException("No está disponible el servicio de Cuentas receptoras; no se puede reconciliar el acceso con autoridad y alcance completos.");

        if (request.InternalOriginExecutionQueueItemId.HasValue)
        {
            var originQueue = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == request.InternalOriginExecutionQueueItemId.Value)
                .SingleOrDefaultAsync(cancellationToken);
            var scopeOriginQueue = originQueue;
            if (string.Equals(
                    originQueue?.JobType,
                    ExecutionQueueTypes.AccessModelPersonReconciliation,
                    StringComparison.OrdinalIgnoreCase)
                && originQueue?.ParentExecutionQueueItemId is long parentExecutionQueueItemId)
            {
                scopeOriginQueue = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.Id == parentExecutionQueueItemId)
                    .SingleOrDefaultAsync(cancellationToken)
                    ?? throw new InvalidOperationException("No se encontró el trabajo padre que define el alcance de la reconciliación individual.");
            }
            var checkpoint = scopeOriginQueue is null ? null
                : await ModelReconciliationCheckpointReader.ReadAsync(_db, scopeOriginQueue, cancellationToken);
            if (checkpoint is { PopulationResolved: false } && scopeOriginQueue?.EntityType is nameof(LaborRole) or nameof(Position) or nameof(OrganizationUnitPosition) or nameof(OrganizationUnit))
                throw new InvalidOperationException("El cambio de modelo formal todavía no confirmó su aplicación y población; no puede reconciliar sus accesos.");
            if (checkpoint is { PopulationResolved: false }
                && scopeOriginQueue?.EntityType is nameof(PositionLaborRole) or nameof(OrganizationUnitPositionLaborRole))
                throw new InvalidOperationException("La baja formal todavía no confirmó su aplicación y población; no puede reconciliar sus accesos.");
            using var scopePayload = JsonDocument.Parse(scopeOriginQueue?.PayloadJson ?? "{}");
            if (scopeOriginQueue?.EntityType == nameof(Account) && scopeOriginQueue.EntityId is > 0
                && scopePayload.RootElement.TryGetProperty("operationVariant", out var ownershipVariant)
                && ownershipVariant.GetString() == AccountIdentityApplicationService.OperationVariant)
            {
                // Mantener la comprobación de titularidad vigente aunque los destinos ya estén congelados.
                request = request with { ReconciliationScope = await new PolicyAccessReconciliationScopeService(_db)
                    .ForAccountOwnershipChangeAsync(person.Id, scopeOriginQueue.EntityId.Value, scopeOriginQueue.PayloadJson, cancellationToken) };
            }
            if (checkpoint is not null)
            {
                if (checkpoint.EntityType != scopeOriginQueue?.EntityType || checkpoint.EntityId != scopeOriginQueue.EntityId)
                    throw new InvalidOperationException("El alcance persistido no corresponde al origen de la reconciliación.");
                if (!checkpoint.PersonScopes.TryGetValue(person.Id, out var persistedScope))
                    throw new InvalidOperationException("La Identidad no está incluida en el alcance persistido de la reconciliación.");
                request = request with { ReconciliationScope = persistedScope };
            }
            else if (scopeOriginQueue?.JobType == ExecutionQueueTypes.RoleModelApplication
                     && request.ReconciliationScope?.RequestedTechnicalRoleIds.Count == 1)
            {
                request = request with { ReconciliationScope = await new PolicyAccessReconciliationScopeService(_db)
                    .ForTechnicalRoleAsync(person.Id, request.ReconciliationScope.RequestedTechnicalRoleIds.Single(), cancellationToken) };
            }
            else if (scopeOriginQueue?.EntityType == nameof(LaborRole))
            {
                request = request with { ReconciliationScope = await new PolicyAccessReconciliationScopeService(_db)
                    .ForLaborRoleChangeAsync(person.Id, scopeOriginQueue.PayloadJson, cancellationToken) };
            }
            else if (scopeOriginQueue is not null
                     && (scopeOriginQueue.EntityType == nameof(AccessPolicyException)
                         || scopeOriginQueue.EntityType.StartsWith("AccessPolicyExceptionExpiration:", StringComparison.Ordinal)))
            {
                request = request with { ReconciliationScope = AccessPolicyExceptionImpactService.ReadScope(scopeOriginQueue.PayloadJson, person.Id) };
            }
            else if (scopeOriginQueue?.EntityType == nameof(PositionLaborRole))
            {
                throw new InvalidOperationException("El cambio de Roles Laborales de la Posición no conserva su alcance; no puede ampliarse al modelo completo.");
            }
            else if (scopeOriginQueue?.EntityType == nameof(OrganizationUnit)
                     && scopeOriginQueue.EntityId is > 0)
            {
                throw new InvalidOperationException("El cambio de Unidad Organizativa no conserva sus destinos; no puede ampliar el alcance al ejecutarse.");
            }
            else if (scopeOriginQueue?.EntityType == nameof(OrganizationUnitPosition)
                     && scopeOriginQueue.EntityId is > 0)
            {
                using var payload = JsonDocument.Parse(scopeOriginQueue.PayloadJson);
                using var after = JsonDocument.Parse(payload.RootElement.GetProperty("afterJson").GetString()!);
                if (after.RootElement.EnumerateObject().Any(x => x.Name.Equals("LaborRoleIds", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("El cambio contextual de Roles Laborales no conserva su alcance; no puede reconciliar toda la combinación.");
                request = request with { ReconciliationScope = await new PolicyAccessReconciliationScopeService(_db)
                    .ForOrganizationUnitPositionAsync(person.Id, scopeOriginQueue.EntityId.Value, cancellationToken) };
            }
            else if (scopeOriginQueue?.EntityId is > 0
                     && (scopeOriginQueue.EntityType.StartsWith("AgileActivation:", StringComparison.Ordinal)
                         || scopeOriginQueue.EntityType.StartsWith("AgileValidityExtension:", StringComparison.Ordinal)
                         || scopeOriginQueue.EntityType.StartsWith("AgileExpiration:", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("La tarea de vigencia Agile no conserva su alcance; no puede recalcularlo al ejecutarse.");
            }
        }
        if (request.InternalOriginExecutionQueueItemId.HasValue && request.ReconciliationScope is null
            && request.AffectedTechnicalPermissionIds is null)
            throw new InvalidOperationException("El cambio no conserva un alcance resoluble. Debe declarar sus destinos o utilizar el flujo explícito de sincronización completa.");
        var reconciliation = await _applicationConnectorAccountRecipientAccess.ReconcilePolicyAccountsByInternalIdAsync(
            person.Id,
            request.Reason ?? "Reconciliación de acceso de Identidad",
            cancellationToken,
            request.RemovedTechnicalPermissionIds,
            request.InternalOriginExecutionQueueItemId,
            request.AffectedTechnicalPermissionIds,
            request.ReconciliationScope,
            request.SynchronizePhysicalState,
            request.SynchronizationSelection,
            request.InternalOperationReasonContext);
        return BuildResult(
            !request.SynchronizePhysicalState || reconciliation.Outcome != "NeedsAttention",
            reconciliation.Message,
            Array.Empty<AccessImpactOperationDto>(),
            new Dictionary<string, object?>
            {
                ["personId"] = person.PublicId,
                ["generatedTasks"] = reconciliation.GeneratedTasks,
                ["management"] = "ApplicationConnectorAccountRecipient"
            }) with { Reconciliation = reconciliation };
    }

    public async Task ApplyLaborRoleModelChangeByInternalIdAsync(
        long laborRoleId,
        string afterJson,
        long? executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (laborRoleId <= 0 || executionQueueItemId is not > 0)
        {
            throw new InvalidOperationException("La tarea no identifica el Rol Laboral que debe aplicar.");
        }

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(afterJson) ? "{}" : afterJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("La propuesta del Rol Laboral no es válida.");
        }
        var proposed = document.RootElement;
        var desiredTechnicalRolePublicIds = ReadSnapshotPublicIds(proposed, "TechnicalRoleIds");
        var desiredTechnicalPermissionPublicIds = ReadSnapshotPublicIds(proposed, "TechnicalPermissionIds");
        var desiredStatus = ReadSnapshotString(proposed, "Status", "Active").Trim();
        var desiredIsActive = ActiveStatuses.Contains(desiredStatus, StringComparer.OrdinalIgnoreCase);
        var laborRolePublicId = Guid.Empty;

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var populationCheckpoint = new ModelPopulationReconciliationCheckpointService(_db);
            var (modelTask, modelCheckpoint) = await populationCheckpoint.ReadCommandAsync(executionQueueItemId.Value, nameof(LaborRole), laborRoleId, ct);
            using var modelPayload = JsonDocument.Parse(modelTask.PayloadJson);
            var update = GovernedModelUpdateIntent.Require<PutLaborRoleModelRequest>(
                modelTask, modelCheckpoint, modelPayload.RootElement, "reason");
            ModelChangeOperations.RequireCoverage(modelPayload.RootElement,
                ModelChangeOperations.ForUpdate(update.Intent, desiredIsActive ? "Active" : "Inactive",
                    nameof(PutLaborRoleModelRequest.TechnicalRoleIds), nameof(PutLaborRoleModelRequest.TechnicalPermissionIds)), modelTask.OperationType);
            GovernedModelUpdateIntent.RequireSameJson(afterJson, modelCheckpoint.AfterJson);
            if (modelCheckpoint.AppliedAt.HasValue)
            {
                ModelPopulationReconciliationCheckpointService.RequireAppliedScope(modelTask, modelCheckpoint);
                return;
            }
            await ModelChangeApprovalGate.RequireAsync(_db, modelTask.Id, ct);
            var baseRowVersion = update.Version;
            var laborRole = await _db.LaborRoles.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == laborRoleId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("No se encontró el Rol Laboral que debe aplicar el Worker.");
            laborRolePublicId = laborRole.PublicId;
            if (baseRowVersion is null)
            {
                var creation = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, modelTask.Id,
                    nameof(LaborRole), laborRoleId, ExecutionQueueTypes.LaborRoleModelApplication,
                    modelCheckpoint.AfterJson, [ExecutionOperationTypes.Create], ct);
                creation.RequireOperations([ExecutionOperationTypes.Create]);
                var reservedVersion = await _db.LaborRoles.AsNoTracking().Where(x => x.Id == laborRoleId)
                    .Select(x => x.RowVersion).SingleAsync(ct);
                creation.RequireVersion(reservedVersion);
                creation.RequireVersion(laborRole.RowVersion);
            }
            if (baseRowVersion is not null)
            {
                var freshVersion = await _db.LaborRoles.AsNoTracking().Where(role => role.Id == laborRoleId)
                    .Select(role => role.RowVersion).SingleAsync(ct);
                UpdateVersion.RequireMatch(baseRowVersion, freshVersion);
                _db.Entry(laborRole).Property(role => role.RowVersion).OriginalValue =
                    UpdateVersion.RequireMatch(baseRowVersion, laborRole.RowVersion);
            }
            else if (!string.Equals(laborRole.Status, "Pending", StringComparison.OrdinalIgnoreCase)
                || await _db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters().AnyAsync(x => x.LaborRoleId == laborRoleId && !x.IsDeleted, ct)
                || await _db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().AnyAsync(x => x.LaborRoleId == laborRoleId && !x.IsDeleted, ct))
                throw new InvalidOperationException("El borrador del Rol Laboral cambió antes de aplicar su alta.");

            var wasActive = ActiveStatuses.Contains(laborRole.Status, StringComparer.OrdinalIgnoreCase);
            var existingTechnicalRoleIds = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.LaborRoleId == laborRoleId && !x.IsDeleted).Select(x => x.TechnicalRoleId).ToArrayAsync(ct);
            var existingTechnicalPermissionIds = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.LaborRoleId == laborRoleId && !x.IsDeleted).Select(x => x.TechnicalPermissionId).ToArrayAsync(ct);
            var technicalRoles = await _db.TechnicalRoles.IgnoreQueryFilters()
                .Where(x => desiredTechnicalRolePublicIds.Contains(x.PublicId) && !x.IsDeleted)
                .ToListAsync(ct);
            if (technicalRoles.Count != desiredTechnicalRolePublicIds.Count
                || (desiredIsActive && technicalRoles.Any(x => (!wasActive || !existingTechnicalRoleIds.Contains(x.Id))
                    && !ActiveStatuses.Contains(x.Status, StringComparer.OrdinalIgnoreCase))))
            {
                throw new InvalidOperationException("Uno o más Roles Técnicos de la propuesta ya no están disponibles.");
            }

            var technicalPermissions = await _db.TechnicalPermissions.IgnoreQueryFilters()
                .Where(x => desiredTechnicalPermissionPublicIds.Contains(x.PublicId) && !x.IsDeleted)
                .ToListAsync(ct);
            if (technicalPermissions.Count != desiredTechnicalPermissionPublicIds.Count
                || (desiredIsActive && technicalPermissions.Any(x => (!wasActive || !existingTechnicalPermissionIds.Contains(x.Id))
                    && !ActiveStatuses.Contains(x.Status, StringComparer.OrdinalIgnoreCase))))
            {
                throw new InvalidOperationException("Uno o más Permisos Técnicos de la propuesta ya no están disponibles.");
            }

            var permissionResourceIds = technicalPermissions.Select(x => x.TechnicalAccessResourceId).Distinct().ToArray();
            var permissionResources = await _db.TechnicalAccessResources.IgnoreQueryFilters()
                .Where(x => permissionResourceIds.Contains(x.Id) && !x.IsDeleted)
                .ToDictionaryAsync(x => x.Id, ct);
            if (permissionResources.Count != permissionResourceIds.Length)
            {
                throw new InvalidOperationException("Un recurso requerido por la propuesta del Rol Laboral ya no está disponible.");
            }
            if (technicalPermissions.Any(permission =>
                    permissionResources[permission.TechnicalAccessResourceId].BusinessApplicationId.HasValue
                    && permissionResources[permission.TechnicalAccessResourceId].BusinessApplicationId != permission.BusinessApplicationId))
            {
                throw new InvalidOperationException("Un Permiso Técnico ya no coincide con la Aplicación de su recurso.");
            }

            await populationCheckpoint.ResolveAsync(modelTask, modelCheckpoint, ct);
            laborRole.Code = ReadSnapshotString(proposed, "Code", laborRole.Code).Trim();
            laborRole.Name = ReadSnapshotString(proposed, "Name", laborRole.Name).Trim();
            laborRole.Description = ReadSnapshotString(proposed, "Description", laborRole.Description).Trim();
            laborRole.Criticality = ReadSnapshotString(proposed, "Criticality", laborRole.Criticality).Trim();
            laborRole.Status = desiredStatus;
            laborRole.UpdatedAt = DateTimeOffset.UtcNow;

            var desiredTechnicalRoleIds = technicalRoles.Select(x => x.Id).ToHashSet();
            var currentRoleRequirements = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.LaborRoleId == laborRoleId)
                .ToListAsync(ct);
            var currentRolesById = currentRoleRequirements
                .Where(x => !x.IsDeleted && desiredTechnicalRoleIds.Contains(x.TechnicalRoleId))
                .GroupBy(x => x.TechnicalRoleId)
                .ToDictionary(group => group.Key, group => group.OrderByDescending(x => x.Id).First().Id);
            var roleRequirementIdsToDelete = currentRoleRequirements
                .Where(x => !x.IsDeleted && (!desiredTechnicalRoleIds.Contains(x.TechnicalRoleId)
                            || (currentRolesById.TryGetValue(x.TechnicalRoleId, out var keptId) && keptId != x.Id)))
                .Select(x => x.Id)
                .ToArray();
            await _db.HardDeleteAsync<LaborRoleTechnicalRoleRequirement>(roleRequirementIdsToDelete, ct);
            var keptRoleRequirementIds = currentRolesById.Values.ToArray();
            var keptRoleRequirements = await _db.LaborRoleTechnicalRoleRequirements
                .Where(x => keptRoleRequirementIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.TechnicalRoleId, ct);
            foreach (var technicalRole in technicalRoles)
            {
                if (keptRoleRequirements.ContainsKey(technicalRole.Id))
                {
                    continue;
                }
                _db.LaborRoleTechnicalRoleRequirements.Add(new LaborRoleTechnicalRoleRequirement
                {
                    LaborRoleId = laborRoleId,
                    TechnicalRoleId = technicalRole.Id
                });
            }

            var desiredTechnicalPermissionIds = technicalPermissions.Select(x => x.Id).ToHashSet();
            var currentPermissionRequirements = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.LaborRoleId == laborRoleId)
                .ToListAsync(ct);
            var currentPermissionsById = currentPermissionRequirements
                .Where(x => !x.IsDeleted && desiredTechnicalPermissionIds.Contains(x.TechnicalPermissionId))
                .GroupBy(x => x.TechnicalPermissionId)
                .ToDictionary(group => group.Key, group => group.OrderByDescending(x => x.Id).First().Id);
            var permissionRequirementIdsToDelete = currentPermissionRequirements
                .Where(x => !x.IsDeleted && (!desiredTechnicalPermissionIds.Contains(x.TechnicalPermissionId)
                            || (currentPermissionsById.TryGetValue(x.TechnicalPermissionId, out var keptId) && keptId != x.Id)))
                .Select(x => x.Id)
                .ToArray();
            await _db.HardDeleteAsync<LaborRoleTechnicalPermissionRequirement>(permissionRequirementIdsToDelete, ct);
            var keptPermissionRequirementIds = currentPermissionsById.Values.ToArray();
            var keptPermissionRequirements = await _db.LaborRoleTechnicalPermissionRequirements
                .Where(x => keptPermissionRequirementIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.TechnicalPermissionId, ct);
            foreach (var technicalPermission in technicalPermissions)
            {
                if (keptPermissionRequirements.ContainsKey(technicalPermission.Id))
                {
                    continue;
                }
                _db.LaborRoleTechnicalPermissionRequirements.Add(new LaborRoleTechnicalPermissionRequirement
                {
                    LaborRoleId = laborRoleId,
                    TechnicalPermissionId = technicalPermission.Id
                });
            }

            await _db.SaveChangesAsync(ct);
            var appliedReason = OperationReasonContinuation.FromPayload(modelTask.PayloadJson, modelTask.PublicId)
                ?? throw new InvalidOperationException("La tarea de Rol Laboral no conserva la procedencia de Motivo.");
            await _audit.WriteOperationChangeAsync(
                "ApplyLaborRoleModelChange",
                nameof(LaborRole),
                laborRolePublicId,
                JsonNode.Parse(modelCheckpoint.BeforeJson)!.AsObject(),
                JsonNode.Parse(proposed.GetRawText())!.AsObject(),
                new { LaborRoleId = laborRoleId, ExecutionQueueItemId = executionQueueItemId, Intent = update.Intent },
                appliedReason.Reason, appliedReason.Context, ct,
                module: "Organización formal",
                category: "Modelo de acceso",
                severity: "Information",
                eventType: "LaborRoleModelChangeApplied",
                message: "El Worker aplicó el Rol Laboral y su composición técnica en una transacción corta; la reconciliación de Identidades continúa fuera de esta transacción.");
            modelCheckpoint.AppliedAt = DateTimeOffset.UtcNow;
            modelCheckpoint.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(afterJson);
            await _db.SaveChangesAsync(ct);
            await FormalCatalogNotice.CaptureAsync(_db, laborRole,
                update.Version is null ? [ExecutionOperationTypes.Create]
                    : ModelChangeOperations.ForUpdate(update.Intent, desiredIsActive ? "Active" : "Inactive",
                        nameof(PutLaborRoleModelRequest.TechnicalRoleIds), nameof(PutLaborRoleModelRequest.TechnicalPermissionIds)),
                ModelPopulationReconciliationCheckpointService.RequireAppliedScope(modelTask, modelCheckpoint).PersonScopes.Keys.ToArray(),
                ct, modelTask.Id);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    public Task PrepareAgileActivationCheckpointByInternalIdAsync(
        string entityType,
        long internalEntityId,
        string afterJson,
        long internalExecutionQueueItemId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(entityType) || internalEntityId <= 0
            || internalExecutionQueueItemId <= 0)
            throw new InvalidOperationException(
                "La activación Agile no identifica la entidad y la tarea cuyo alcance debe conservar.");
        return SataxisEfTransaction.ExecuteAsync(_db,
            ct => new AgileReconciliationCheckpointService(_db)
                .CaptureAsync(internalExecutionQueueItemId, entityType, internalEntityId, afterJson, ct),
            cancellationToken,
            IsolationLevel.Serializable);
    }

    public async Task<IReadOnlyList<long>> ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
        long agileStructureRoleConfigurationId,
        string afterJson,
        long? executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (agileStructureRoleConfigurationId <= 0)
        {
            throw new InvalidOperationException("La tarea no identifica la configuración del Rol Agile en la estructura que debe aplicar.");
        }

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(afterJson) ? "{}" : afterJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("La propuesta de la configuración del Rol Agile en la estructura no es válida.");
        }
        var proposed = document.RootElement;
        var snapshotId = ReadSnapshotLong(proposed, "Id", agileStructureRoleConfigurationId);
        if (snapshotId != agileStructureRoleConfigurationId)
        {
            throw new InvalidOperationException("La propuesta no corresponde con la configuración del Rol Agile en la estructura de la tarea.");
        }

        IReadOnlyList<long> affectedPersons = Array.Empty<long>();
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var command = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, executionQueueItemId,
                nameof(AgileStructureRoleConfiguration), agileStructureRoleConfigurationId,
                ExecutionQueueTypes.AgileStructureModelApplication, afterJson,
                [ExecutionOperationTypes.AssignRelation, ExecutionOperationTypes.UpdateAttributes,
                    ExecutionOperationTypes.ChangeTechnicalComposition, ExecutionOperationTypes.Activate,
                    ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.RemoveRelation], ct);
            if (command.Applied)
            {
                affectedPersons = command.PersonIds;
                return;
            }
            var configuration = await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == agileStructureRoleConfigurationId, ct)
                ?? throw new InvalidOperationException("No se encontró la configuración del Rol Agile en la estructura que debe aplicar el Worker.");
            await _db.Entry(configuration).ReloadAsync(ct);
            command.RequireVersion(configuration.RowVersion);
            if (executionQueueItemId.HasValue && _applicationConnectorAccountRecipientAccess is not null)
                await new AgileReconciliationCheckpointService(_db)
                    .CaptureAsync(executionQueueItemId.Value, "AgileStructureRoleConfiguration", agileStructureRoleConfigurationId, afterJson, ct);
            var affectedPersonIds = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.AgileRoleId == configuration.AgileRoleId
                            && AgileAssignmentReconciliationStatuses.Contains(x.Status)
                            && ((configuration.TribeId.HasValue && x.TribeId == configuration.TribeId)
                                || (configuration.SquadId.HasValue && x.SquadId == configuration.SquadId)
                                || (configuration.ChapterId.HasValue && x.ChapterId == configuration.ChapterId)
                                || (configuration.GuildId.HasValue && x.GuildId == configuration.GuildId)))
                .Select(x => x.PersonId)
                .Distinct()
                .OrderBy(x => x)
                .ToArrayAsync(ct);
            affectedPersons = affectedPersonIds;
            var removed = ReadSnapshotBoolean(proposed, "IsDeleted", false)
                || ReadSnapshotString(proposed, "Status", string.Empty).Equals("Retirado", StringComparison.OrdinalIgnoreCase);
            command.RequireRemovalDirection(removed);
            if (removed)
            {
                await ClosePersonAgileRoleAssignmentsAsync(
                    configuration.StructureType,
                    configuration.StructureId,
                    configuration.AgileRoleId,
                    executionQueueItemId,
                    "La configuración del Rol Agile en la estructura fue retirada.",
                    ct);
                var rolesToDelete = await _db.AgileStructureRoleTechnicalRoles
                    .Where(x => x.AgileStructureRoleConfigurationId == agileStructureRoleConfigurationId)
                    .ToListAsync(ct);
                var permissionsToDelete = await _db.AgileStructureRoleTechnicalPermissions
                    .Where(x => x.AgileStructureRoleConfigurationId == agileStructureRoleConfigurationId)
                    .ToListAsync(ct);
                _db.AgileStructureRoleTechnicalRoles.RemoveRange(rolesToDelete);
                _db.AgileStructureRoleTechnicalPermissions.RemoveRange(permissionsToDelete);
                configuration.Status = "Retirado";
                configuration.IsDeleted = true;
                configuration.DeletedAt = DateTimeOffset.UtcNow;
                configuration.ExecutionQueueItemId = executionQueueItemId;
                configuration.UpdatedAt = DateTimeOffset.UtcNow;
            }
            else
            {
                if (configuration.IsDeleted)
                {
                    throw new InvalidOperationException("Una configuración del Rol Agile eliminada no puede restaurarse; debe crearse una nueva configuración.");
                }

                var type = ReadSnapshotString(proposed, "StructureType", configuration.StructureType);
                var agileRoleId = ReadSnapshotLong(proposed, "AgileRoleId", configuration.AgileRoleId);
                var tribeId = ReadSnapshotNullableLong(proposed, "TribeId");
                var squadId = ReadSnapshotNullableLong(proposed, "SquadId");
                var chapterId = ReadSnapshotNullableLong(proposed, "ChapterId");
                var guildId = ReadSnapshotNullableLong(proposed, "GuildId");
                var structureCount = new long?[] { tribeId, squadId, chapterId, guildId }.Count(x => x.HasValue);
                if (structureCount != 1 || agileRoleId <= 0)
                {
                    throw new InvalidOperationException("La propuesta debe contener un Rol Agile y una única estructura concreta.");
                }
                if (!type.Equals(configuration.StructureType, StringComparison.OrdinalIgnoreCase) || agileRoleId != configuration.AgileRoleId
                    || tribeId != configuration.TribeId || squadId != configuration.SquadId
                    || chapterId != configuration.ChapterId || guildId != configuration.GuildId)
                {
                    throw new InvalidOperationException("La tarea no puede cambiar la identidad de la configuración del Rol Agile en la estructura.");
                }

                var proposedStatus = ReadSnapshotString(proposed, "Status", configuration.Status);
                var technicalRoleIds = ReadSnapshotIds(proposed, "TechnicalRoleIds");
                var technicalPermissionIds = ReadSnapshotIds(proposed, "TechnicalPermissionIds");
                var currentRoles = await _db.AgileStructureRoleTechnicalRoles
                    .Where(x => x.AgileStructureRoleConfigurationId == agileStructureRoleConfigurationId)
                    .ToListAsync(ct);
                var currentPermissions = await _db.AgileStructureRoleTechnicalPermissions
                    .Where(x => x.AgileStructureRoleConfigurationId == agileStructureRoleConfigurationId)
                    .ToListAsync(ct);
                if (command.OperationType != ExecutionOperationTypes.AssignRelation)
                    command.RequireOperations(ModelChangeOperations.ForChanges(
                        configuration.ValidFrom != ReadSnapshotDate(proposed, "ValidFrom")
                            || configuration.ValidTo != ReadSnapshotDate(proposed, "ValidTo"),
                        !currentRoles.Select(x => x.TechnicalRoleId).ToHashSet().SetEquals(technicalRoleIds)
                            || !currentPermissions.Select(x => x.TechnicalPermissionId).ToHashSet().SetEquals(technicalPermissionIds),
                        !configuration.Status.Equals(proposedStatus, StringComparison.OrdinalIgnoreCase),
                        proposedStatus == "Activo" ? "Active" : "Inactive"));

                configuration.TribeId = tribeId;
                configuration.SquadId = squadId;
                configuration.ChapterId = chapterId;
                configuration.GuildId = guildId;
                configuration.ValidFrom = ReadSnapshotDate(proposed, "ValidFrom");
                configuration.ValidTo = ReadSnapshotDate(proposed, "ValidTo");
                AgileStructureRoleConfigurationStatuses.EnsureValid(proposedStatus);
                var activating = string.Equals(proposedStatus, "Activo", StringComparison.Ordinal);
                var wasActive = string.Equals(configuration.Status, "Activo", StringComparison.Ordinal);
                configuration.Status = proposedStatus;
                configuration.ExecutionQueueItemId = executionQueueItemId;
                configuration.UpdatedAt = DateTimeOffset.UtcNow;

                var roleIdsRequiringActivation = wasActive
                    ? technicalRoleIds.Except(currentRoles.Select(x => x.TechnicalRoleId)).ToArray() : technicalRoleIds;
                var permissionIdsRequiringActivation = wasActive
                    ? technicalPermissionIds.Except(currentPermissions.Select(x => x.TechnicalPermissionId)).ToArray() : technicalPermissionIds;
                if (activating && (await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().CountAsync(x => technicalRoleIds.Contains(x.Id) && !x.IsDeleted, ct) != technicalRoleIds.Count
                    || await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().CountAsync(x => technicalPermissionIds.Contains(x.Id) && !x.IsDeleted, ct) != technicalPermissionIds.Count))
                    throw new InvalidOperationException("Un Rol o Permiso Técnico aprobado ya no existe para la configuración Agile.");
                if (activating && (await _db.TechnicalRoles.AsNoTracking().CountAsync(x => roleIdsRequiringActivation.Contains(x.Id)
                        && !x.IsDeleted && x.Status == "Active", ct) != roleIdsRequiringActivation.Count
                    || await _db.TechnicalPermissions.AsNoTracking().CountAsync(x => permissionIdsRequiringActivation.Contains(x.Id)
                        && !x.IsDeleted && x.Status == "Active", ct) != permissionIdsRequiringActivation.Count))
                    throw new InvalidOperationException("Un Rol o Permiso Técnico aprobado ya no está disponible para la configuración Agile.");
                _db.AgileStructureRoleTechnicalRoles.RemoveRange(currentRoles);
                _db.AgileStructureRoleTechnicalPermissions.RemoveRange(currentPermissions);
                foreach (var technicalRoleId in technicalRoleIds)
                {
                    _db.AgileStructureRoleTechnicalRoles.Add(new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = agileStructureRoleConfigurationId, TechnicalRoleId = technicalRoleId });
                }
                foreach (var technicalPermissionId in technicalPermissionIds)
                {
                    _db.AgileStructureRoleTechnicalPermissions.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = agileStructureRoleConfigurationId, TechnicalPermissionId = technicalPermissionId });
                }
            }
            await _db.SaveChangesAsync(ct);

            var appliedReason = command.OperationReason;
            await _audit.WriteOperationReasonAsync(
                "ApplyAgileStructureRoleConfigurationChange",
                nameof(AgileStructureRoleConfiguration),
                configuration.PublicId,
                null,
                new
                {
                    AgileStructureRoleConfigurationId = agileStructureRoleConfigurationId,
                    ExecutionQueueItemId = executionQueueItemId,
                    Removed = removed,
                    AffectedPersons = affectedPersonIds.Length
                },
                appliedReason.Reason, appliedReason.Context, ct,
                module: "Organización Agile",
                category: "Modelo de acceso",
                severity: "Information",
                eventType: "AgileStructureRoleConfigurationChangeApplied",
                message: $"El Worker aplicó la configuración del Rol Agile en una transacción corta; {affectedPersonIds.Length} Identidad(s) quedaron listas para reconciliar fuera de esta transacción.");
            await command.CompleteAsync(_db, affectedPersons, ct);
            await AgileCatalogNotice.CaptureConfigurationAsync(_db, configuration, executionQueueItemId!.Value, affectedPersons.ToArray(), ct);
            await new AgileExpirationService(_db).RefreshSourceScheduleAsync(nameof(AgileStructureRoleConfiguration), agileStructureRoleConfigurationId, ct, executionQueueItemId);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
        return affectedPersons;
    }

    public async Task ApplyPersonAgileLifecycleByInternalIdAsync(
        long personId,
        string action,
        long? executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (!action.Equals("Deactivate", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("La tarea de ciclo de vida Agile de Identidad sólo admite la desactivación.");
        }

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
                .FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("No se encontró la Identidad que debe desactivar el Worker.");
            var noticeBeforeValues = NotificationCatalogContext.Values(_db, person);
            OperationReasonContinuation? appliedReason = null;
            PersonLinkedUserLifecycle? linkedUser = null;
            if (executionQueueItemId.HasValue)
            {
                var queueItem = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == executionQueueItemId.Value && !x.IsDeleted, ct);
                if (queueItem is null
                    || queueItem.EntityId != person.Id
                    || !string.Equals(queueItem.EntityType, nameof(Person), StringComparison.Ordinal)
                    || !string.Equals(queueItem.OperationType, ExecutionOperationTypes.Deactivate, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("La tarea gobernada no corresponde a la desactivación solicitada de la Identidad.");
                }
                appliedReason = OperationReasonContinuation.FromPayload(queueItem.PayloadJson, queueItem.PublicId)
                    ?? throw new InvalidOperationException("La tarea de desactivación no conserva la procedencia de Motivo.");
                linkedUser = PersonLinkedUserLifecycle.Read(queueItem.PayloadJson);
            }

            var (checkpoint, proposal) = executionQueueItemId.HasValue
                ? await GovernedUpdateCheckpoint.ReadAsync<PersonUpdateSnapshot>(
                    _db, executionQueueItemId.Value, nameof(Person), person.Id, PersonUpdateSnapshot.ContractName, null, ct)
                : (null, null);
            if (checkpoint?.AppliedAt.HasValue == true) return;
            if (proposal is not null)
            {
                await PersonProfileModelCommand.RequireApprovalAsync(_db, executionQueueItemId!.Value, checkpoint!, proposal, ct);
                GovernedUpdateCheckpoint.RequireOriginalVersion(person.RowVersion, proposal.RowVersion);
                await GovernedProfileUpdateValidation.ValidateAsync(_db, person, proposal, ct);
                if (string.IsNullOrWhiteSpace(proposal.EmploymentStatus)
                    || string.Equals(proposal.EmploymentStatus, "Active", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(proposal.EmploymentStatus, "Activo", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("La propuesta no corresponde a una desactivación de Identidad.");
                await PersonLinkedUserLifecycle.ApplyAsync(_db, _audit, person, linkedUser, ct);
                var linkedUserError = await SysUserIdentityProfileSynchronization.ApplyAsync(_db, person.Id, proposal.Email,
                    string.Join(' ', new[] { proposal.FirstName, proposal.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))), ct);
                if (linkedUserError is not null) throw new InvalidOperationException(linkedUserError);
                await PersonEmploymentTermination.ApplyAsync(_db, _audit, person,
                    JsonSerializer.Deserialize<PersonUpdateSnapshot>(checkpoint!.BeforeJson)!, proposal,
                    executionQueueItemId!.Value, ct);
                proposal.ApplyTo(person);
            }
            var now = DateTimeOffset.UtcNow;
            person.EmploymentStatus = proposal?.EmploymentStatus ?? "Inactive";
            person.UpdatedAt = now;
            if (checkpoint is not null) checkpoint.AppliedAt = now;
            await _db.SaveChangesAsync(ct);
            object? oldValues = checkpoint is null ? null : JsonSerializer.Deserialize<JsonElement>(checkpoint.BeforeJson);
            var newValues = new
            {
                person.EmploymentStatus,
                Proposal = proposal,
                ExecutionQueueItemId = executionQueueItemId,
                PreservedAgileAssignments = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                    .CountAsync(x => !x.IsDeleted && x.PersonId == personId
                                     && x.Status != "Removido" && x.Status != "Removed", ct)
            };
            var message = PersonEmploymentStatuses.IsTerminated(person.EmploymentStatus)
                ? "El Worker aplicó la baja definitiva de la Identidad y finalizó sus asignaciones, conservando la historia."
                : "El Worker desactivó la Identidad y conservó sus asignaciones Agile para una eventual reactivación con recálculo vigente.";
            if (appliedReason is not null)
                await _audit.WriteOperationReasonAsync("Deactivate", nameof(Person), person.PublicId,
                    oldValues, newValues, appliedReason.Reason, appliedReason.Context, ct,
                    module: "IAM", category: "Identidades", message: message);
            else
                await _audit.WriteAsync("Deactivate", nameof(Person), person.PublicId,
                    oldValues: oldValues, newValues: newValues, cancellationToken: ct,
                    module: "IAM", category: "Identidades", message: message);
            var noticeOperations = proposal is null ? new[] { ExecutionOperationTypes.Deactivate }
                : PersonProfileModelCommand.Operations(JsonSerializer.Deserialize<PersonUpdateSnapshot>(checkpoint!.BeforeJson)!, proposal);
            await FormalCatalogNotice.CaptureAsync(_db, person, noticeOperations,
                executionQueueItemId.HasValue ? [person.Id] : [], ct, executionQueueItemId, beforeValues: noticeBeforeValues);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    public async Task ApplyAgileRoleChangeByInternalIdAsync(
        long agileRoleId,
        string afterJson,
        long? executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (agileRoleId <= 0)
        {
            throw new InvalidOperationException("La tarea no identifica el Rol Agile que debe aplicar.");
        }

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(afterJson) ? "{}" : afterJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("La propuesta del Rol Agile no es válida.");
        }
        var proposed = document.RootElement;
        var removed = !proposed.EnumerateObject().Any() || ReadSnapshotBoolean(proposed, "IsDeleted", false);
        if (!removed && ReadSnapshotLong(proposed, "InternalId", agileRoleId) != agileRoleId)
        {
            throw new InvalidOperationException("La propuesta no corresponde con el Rol Agile de la tarea.");
        }

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var entity = await _db.AgileRoles.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == agileRoleId, ct)
                ?? throw new InvalidOperationException("No se encontró el Rol Agile que debe aplicar el Worker.");
            var checkpoint = await AgileModelUpdateCheckpoint.ReadAsync(_db, nameof(AgileRole), agileRoleId, afterJson, executionQueueItemId, ct);
            if (checkpoint?.Applied == true) return;
            if (executionQueueItemId.HasValue && _applicationConnectorAccountRecipientAccess is not null)
                await new AgileReconciliationCheckpointService(_db)
                    .CaptureAsync(executionQueueItemId.Value, "AgileRole", agileRoleId, afterJson, ct);
            var now = DateTimeOffset.UtcNow;
            if (entity.IsDeleted && !removed)
            {
                throw new InvalidOperationException("El Rol Agile fue eliminado y no puede restaurarse; debe crearse uno nuevo.");
            }
            if (removed)
            {
                await ClosePersonAgileRoleAssignmentsAsync(
                    null,
                    null,
                    agileRoleId,
                    executionQueueItemId,
                    "El Rol Agile fue retirado.",
                    ct);
                var configurations = await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
                    .Where(x => x.AgileRoleId == agileRoleId && !x.IsDeleted)
                    .ToListAsync(ct);
                var configurationIds = configurations.Select(x => x.Id).ToArray();
                if (configurationIds.Length > 0)
                {
                    var technicalRoles = await _db.AgileStructureRoleTechnicalRoles
                        .Where(x => configurationIds.Contains(x.AgileStructureRoleConfigurationId))
                        .ToListAsync(ct);
                    var technicalPermissions = await _db.AgileStructureRoleTechnicalPermissions
                        .Where(x => configurationIds.Contains(x.AgileStructureRoleConfigurationId))
                        .ToListAsync(ct);
                    _db.AgileStructureRoleTechnicalRoles.RemoveRange(technicalRoles);
                    _db.AgileStructureRoleTechnicalPermissions.RemoveRange(technicalPermissions);
                }
                var deletionActor = await ResolveDeletionActorAsync(executionQueueItemId, ct);
                foreach (var configuration in configurations)
                {
                    configuration.Status = "Retirado";
                    configuration.IsDeleted = true;
                    configuration.DeletedAt ??= now;
                    configuration.DeletedBySysUserId ??= deletionActor;
                    configuration.ExecutionQueueItemId = executionQueueItemId;
                    configuration.UpdatedAt = now;
                }
                entity.Status = "Retirado";
                entity.IsDeleted = true;
                entity.DeletedAt ??= now;
                entity.DeletedBySysUserId ??= deletionActor;
            }
            else
            {
                entity.Code = ReadSnapshotString(proposed, "Code", entity.Code);
                entity.Name = ReadSnapshotString(proposed, "Name", entity.Name);
                entity.Description = ReadSnapshotString(proposed, "Description", string.Empty);
                entity.Status = ReadSnapshotString(proposed, "Status", "Activo");
                entity.ValidFrom = ReadSnapshotDate(proposed, "ValidFrom");
                entity.ValidTo = ReadSnapshotDate(proposed, "ValidTo");
            }
            entity.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, _audit, afterJson, ct);
            await new AgileExpirationService(_db).RefreshSourceScheduleAsync(nameof(AgileRole), agileRoleId, ct, executionQueueItemId);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    public async Task ApplyAgileStructureChangeByInternalIdAsync(
        string structureType,
        long structureId,
        string afterJson,
        long? executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = AgileStructureKinds.Normalize(structureType);
        if (structureId <= 0)
        {
            throw new InvalidOperationException("La tarea no identifica la estructura Agile que debe aplicar.");
        }

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(afterJson) ? "{}" : afterJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("La propuesta de la estructura Agile no es válida.");
        }
        var proposed = document.RootElement;
        var removed = !proposed.EnumerateObject().Any()
            || ReadSnapshotBoolean(proposed, "IsDeleted", false);
        if (!removed)
        {
            var proposedType = ReadSnapshotString(proposed, "Kind", normalized);
            var proposedId = ReadSnapshotLong(proposed, "InternalId", structureId);
            if (!proposedType.Equals(normalized, StringComparison.OrdinalIgnoreCase) || proposedId != structureId)
            {
                throw new InvalidOperationException("La propuesta no corresponde con la estructura Agile de la tarea.");
            }
        }

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var checkpoint = await AgileModelUpdateCheckpoint.ReadAsync(_db, "Agile" + normalized, structureId, afterJson, executionQueueItemId, ct);
            if (checkpoint?.Applied == true) return;
            if (executionQueueItemId.HasValue && _applicationConnectorAccountRecipientAccess is not null)
                await new AgileReconciliationCheckpointService(_db)
                    .CaptureAsync(executionQueueItemId.Value, "Agile" + normalized, structureId, afterJson, ct);
            switch (normalized)
            {
                case AgileStructureKinds.Tribe:
                {
                    var entity = await _db.AgileTribes.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == structureId, ct)
                        ?? throw new InvalidOperationException("No se encontró la Tribe que debe aplicar el Worker.");
                    if (!removed && entity.IsDeleted)
                    {
                        throw new InvalidOperationException("La estructura Agile fue eliminada y no puede restaurarse.");
                    }
                    if (removed)
                    {
                        var hasSquads = await _db.AgileSquads.IgnoreQueryFilters()
                            .AnyAsync(x => x.TribeId == structureId && !x.IsDeleted, ct);
                        if (hasSquads)
                        {
                            throw new InvalidOperationException("No se puede eliminar la Tribe mientras tenga Squads no eliminados.");
                        }
                        var businessProcessLinks = await _db.AgileTribeBusinessProcesses.IgnoreQueryFilters()
                            .Where(x => x.AgileTribeId == structureId && !x.IsDeleted)
                            .ToListAsync(ct);
                        _db.AgileTribeBusinessProcesses.RemoveRange(businessProcessLinks);
                        entity.Status = "Eliminado";
                        MarkAgileStructureDeleted(entity, now);
                    }
                    else
                    {
                        entity.Code = ReadSnapshotString(proposed, "Code", entity.Code);
                        entity.Name = ReadSnapshotString(proposed, "Name", entity.Name);
                        entity.Description = ReadSnapshotString(proposed, "Description", string.Empty);
                        entity.Status = ReadSnapshotString(proposed, "Status", "Activo");
                        entity.StartDate = ReadSnapshotDate(proposed, "ValidFrom");
                        entity.EndDate = ReadSnapshotDate(proposed, "ValidTo");
                        entity.TribeOwnerPersonId = ReadSnapshotNullableLong(proposed, "OwnerPersonId");
                        entity.TribeOwnerDisplayName = await ResolvePersonNameAsync(entity.TribeOwnerPersonId, ct);
                        entity.SponsorOrganizationUnitId = ReadSnapshotNullableLong(proposed, "SponsorOrganizationUnitId");
                        entity.SponsorOrganizationUnitName = entity.SponsorOrganizationUnitId.HasValue
                            ? await _db.OrganizationUnits.IgnoreQueryFilters()
                                .Where(x => x.Id == entity.SponsorOrganizationUnitId.Value && !x.IsDeleted)
                                .Select(x => x.Name).FirstOrDefaultAsync(ct)
                            : null;
                        var requestedBusinessProcessIds = ReadSnapshotLongArray(proposed, "BusinessProcessIds");
                        var currentBusinessProcessLinks = await _db.AgileTribeBusinessProcesses.IgnoreQueryFilters()
                            .Where(x => x.AgileTribeId == structureId && !x.IsDeleted)
                            .ToListAsync(ct);
                        if (requestedBusinessProcessIds.Length > 0)
                        {
                            var processes = await _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                                .Where(x => requestedBusinessProcessIds.Contains(x.Id) && !x.IsDeleted)
                                .Select(x => new { x.Id, x.Status })
                                .ToArrayAsync(ct);
                            if (processes.Length != requestedBusinessProcessIds.Length)
                            {
                                throw new InvalidOperationException("Uno o más Procesos de Negocio de la propuesta no existen o fueron eliminados.");
                            }
                            var currentIds = currentBusinessProcessLinks.Select(x => x.BusinessProcessId).ToArray();
                            if (processes.Any(x => !IsActiveAgileStatus(x.Status) && !currentIds.Contains(x.Id)))
                            {
                                throw new InvalidOperationException("No se puede agregar un Proceso de Negocio inactivo a la Tribe.");
                            }
                        }
                        AgileEnterpriseService.ReplaceTribeBusinessProcesses(_db, structureId, currentBusinessProcessLinks, requestedBusinessProcessIds);
                        entity.UpdatedAt = now;
                    }
                    break;
                }
                case AgileStructureKinds.Squad:
                {
                    var entity = await _db.AgileSquads.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == structureId, ct)
                        ?? throw new InvalidOperationException("No se encontró el Squad que debe aplicar el Worker.");
                    if (!removed && entity.IsDeleted)
                    {
                        throw new InvalidOperationException("La estructura Agile fue eliminada y no puede restaurarse.");
                    }
                    if (removed) { entity.Status = "Eliminado"; MarkAgileStructureDeleted(entity, now); }
                    else
                    {
                        entity.Code = ReadSnapshotString(proposed, "Code", entity.Code);
                        entity.Name = ReadSnapshotString(proposed, "Name", entity.Name);
                        entity.Objective = ReadSnapshotString(proposed, "Objective", string.Empty);
                        entity.Status = ReadSnapshotString(proposed, "Status", "Activo");
                        entity.StartDate = ReadSnapshotDate(proposed, "ValidFrom");
                        entity.EndDate = ReadSnapshotDate(proposed, "ValidTo");
                        entity.TribeId = ReadSnapshotLong(proposed, "TribeId", entity.TribeId);
                        var tribe = await _db.AgileTribes.IgnoreQueryFilters()
                            .Where(x => x.Id == entity.TribeId && !x.IsDeleted)
                            .Select(x => new { x.Code, x.Name, x.Status }).FirstOrDefaultAsync(ct);
                        if (tribe is null)
                        {
                            throw new InvalidOperationException("La Tribe seleccionada no existe o fue eliminada.");
                        }
                        if (IsActiveAgileStatus(entity.Status) && !IsActiveAgileStatus(tribe.Status))
                        {
                            throw new InvalidOperationException("No se puede activar el Squad mientras su Tribe esté inactiva.");
                        }
                        entity.TribeCode = tribe.Code;
                        entity.TribeName = tribe.Name;
                        entity.ProductOwnerPersonId = ReadSnapshotNullableLong(proposed, "ProductOwnerPersonId");
                        entity.ProductOwnerDisplayName = await ResolvePersonNameAsync(entity.ProductOwnerPersonId, ct);
                        entity.TechnicalLeadPersonId = ReadSnapshotNullableLong(proposed, "TechnicalLeadPersonId");
                        entity.TechnicalLeadDisplayName = await ResolvePersonNameAsync(entity.TechnicalLeadPersonId, ct);
                        entity.FunctionalOwnerPersonId = ReadSnapshotNullableLong(proposed, "FunctionalOwnerPersonId");
                        entity.FunctionalOwnerDisplayName = await ResolvePersonNameAsync(entity.FunctionalOwnerPersonId, ct);
                        entity.UpdatedAt = now;
                    }
                    break;
                }
                case AgileStructureKinds.Chapter:
                {
                    var entity = await _db.AgileChapters.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == structureId, ct)
                        ?? throw new InvalidOperationException("No se encontró el Chapter que debe aplicar el Worker.");
                    if (!removed && entity.IsDeleted)
                    {
                        throw new InvalidOperationException("La estructura Agile fue eliminada y no puede restaurarse.");
                    }
                    if (removed) { entity.Status = "Eliminado"; MarkAgileStructureDeleted(entity, now); }
                    else
                    {
                        entity.Code = ReadSnapshotString(proposed, "Code", entity.Code);
                        entity.Name = ReadSnapshotString(proposed, "Name", entity.Name);
                        entity.Description = ReadSnapshotString(proposed, "Description", string.Empty);
                        entity.Status = ReadSnapshotString(proposed, "Status", "Activo");
                        entity.ChapterLeadPersonId = ReadSnapshotNullableLong(proposed, "OwnerPersonId");
                        entity.ChapterLeadDisplayName = await ResolvePersonNameAsync(entity.ChapterLeadPersonId, ct);
                        entity.UpdatedAt = now;
                    }
                    break;
                }
                default:
                {
                    var entity = await _db.AgileGuilds.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == structureId, ct)
                        ?? throw new InvalidOperationException("No se encontró la Guild que debe aplicar el Worker.");
                    if (!removed && entity.IsDeleted)
                    {
                        throw new InvalidOperationException("La estructura Agile fue eliminada y no puede restaurarse.");
                    }
                    if (removed) { entity.Status = "Eliminado"; MarkAgileStructureDeleted(entity, now); }
                    else
                    {
                        entity.Code = ReadSnapshotString(proposed, "Code", entity.Code);
                        entity.Name = ReadSnapshotString(proposed, "Name", entity.Name);
                        entity.Description = ReadSnapshotString(proposed, "Description", string.Empty);
                        entity.Status = ReadSnapshotString(proposed, "Status", "Activo");
                        entity.CommunityLeadPersonId = ReadSnapshotNullableLong(proposed, "OwnerPersonId");
                        entity.CommunityLeadDisplayName = await ResolvePersonNameAsync(entity.CommunityLeadPersonId, ct);
                        entity.UpdatedAt = now;
                    }
                    break;
                }
            }

            var structureRoleConfigurationQuery = _db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
                .Where(x => x.StructureType == normalized && !x.IsDeleted);
            structureRoleConfigurationQuery = normalized switch
            {
                AgileStructureKinds.Tribe => structureRoleConfigurationQuery.Where(x => x.TribeId == structureId),
                AgileStructureKinds.Squad => structureRoleConfigurationQuery.Where(x => x.SquadId == structureId),
                AgileStructureKinds.Chapter => structureRoleConfigurationQuery.Where(x => x.ChapterId == structureId),
                _ => structureRoleConfigurationQuery.Where(x => x.GuildId == structureId)
            };
            var structureRoleConfigurations = await structureRoleConfigurationQuery.ToListAsync(ct);
            if (removed && structureRoleConfigurations.Count > 0)
            {
                var structureRoleConfigurationIds = structureRoleConfigurations.Select(x => x.Id).ToArray();
                var technicalRolesToDelete = await _db.AgileStructureRoleTechnicalRoles
                    .Where(x => structureRoleConfigurationIds.Contains(x.AgileStructureRoleConfigurationId))
                    .ToListAsync(ct);
                var technicalPermissionsToDelete = await _db.AgileStructureRoleTechnicalPermissions
                    .Where(x => structureRoleConfigurationIds.Contains(x.AgileStructureRoleConfigurationId))
                    .ToListAsync(ct);
                _db.AgileStructureRoleTechnicalRoles.RemoveRange(technicalRolesToDelete);
                _db.AgileStructureRoleTechnicalPermissions.RemoveRange(technicalPermissionsToDelete);
            }
            foreach (var structureRoleConfiguration in structureRoleConfigurations)
            {
                if (removed)
                {
                    structureRoleConfiguration.Status = "Retirado";
                    structureRoleConfiguration.IsDeleted = true;
                    structureRoleConfiguration.DeletedAt = now;
                    structureRoleConfiguration.UpdatedAt = now;
                }
            }
            if (removed)
            {
                await ClosePersonAgileRoleAssignmentsAsync(
                    normalized,
                    structureId,
                    null,
                    executionQueueItemId,
                    "La estructura Agile fue eliminada.",
                    ct);
            }
            await _db.SaveChangesAsync(ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, _audit, afterJson, ct);
            if (normalized is AgileStructureKinds.Tribe or AgileStructureKinds.Squad)
                await new AgileExpirationService(_db).RefreshSourceScheduleAsync("Agile" + normalized, structureId, ct, executionQueueItemId);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    private async Task<string?> ResolvePersonNameAsync(
        long? personId,
        CancellationToken cancellationToken
    )
    {
        return personId.HasValue
            ? await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
                .Where(x => x.Id == personId.Value && !x.IsDeleted)
                .Select(x => x.FirstName + " " + x.LastName)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
    }

    private async Task ClosePersonAgileRoleAssignmentsAsync(
        string? structureType,
        long? structureId,
        long? agileRoleId,
        long? executionQueueItemId,
        string reason,
        CancellationToken cancellationToken
    )
    {
        if (!agileRoleId.HasValue && (string.IsNullOrWhiteSpace(structureType) || !structureId.HasValue))
        {
            throw new InvalidOperationException("La baja Agile no identifica el rol ni la estructura de las asignaciones alcanzadas.");
        }
        var query = _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status != "Removido" && x.Status != "Removed");
        if (agileRoleId.HasValue)
        {
            query = query.Where(x => x.AgileRoleId == agileRoleId.Value);
        }
        if (!string.IsNullOrWhiteSpace(structureType) && structureId.HasValue)
        {
            var normalizedStructureType = AgileStructureKinds.Normalize(structureType);
            query = normalizedStructureType switch
            {
                AgileStructureKinds.Tribe => query.Where(x => x.TribeId == structureId.Value && x.StructureType == AgileStructureKinds.Tribe),
                AgileStructureKinds.Squad => query.Where(x => x.SquadId == structureId.Value && x.StructureType == AgileStructureKinds.Squad),
                AgileStructureKinds.Chapter => query.Where(x => x.ChapterId == structureId.Value && x.StructureType == AgileStructureKinds.Chapter),
                _ => query.Where(x => x.GuildId == structureId.Value && x.StructureType == AgileStructureKinds.Guild)
            };
        }

        var now = DateTimeOffset.UtcNow;
        long? deletionActor = null;
        var removalReason = reason;
        if (executionQueueItemId.HasValue)
        {
            var origin = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .Where(task => task.Id == executionQueueItemId.Value)
                .Select(task => new { task.PublicId, task.PayloadJson, task.RequestedBySysUserId })
                .SingleAsync(cancellationToken);
            deletionActor = origin.RequestedBySysUserId;
            removalReason = OperationReasonContinuation.FromPayload(origin.PayloadJson, origin.PublicId)?.Reason
                ?? throw new InvalidOperationException("La baja Agile no conserva la procedencia de Motivo.");
        }
        foreach (var assignment in await query.ToListAsync(cancellationToken))
        {
            assignment.Status = "Removido";
            assignment.RemovalRequestedAt ??= now;
            assignment.RemovalCompletedAt = now;
            assignment.RemovalFailedAt = null;
            assignment.RemovalReason = removalReason;
            assignment.RemovalFailure = null;
            assignment.DerivedTechnicalPermissionCount = 0;
            assignment.UnexpectedTechnicalPermissionCount = 0;
            assignment.SoDConflictCount = 0;
            assignment.ExecutionQueueItemId = executionQueueItemId;
            assignment.UpdatedAt = now;
            MarkPersonAgileRoleAssignmentDeleted(assignment, now, deletionActor);
        }
    }

    private async Task<long?> ResolveDeletionActorAsync(
        long? executionQueueItemId,
        CancellationToken cancellationToken
    )
    {
        if (!executionQueueItemId.HasValue)
        {
            return null;
        }

        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == executionQueueItemId.Value)
            .Select(x => x.RequestedBySysUserId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static void MarkPersonAgileRoleAssignmentDeleted(
        PersonAgileRoleAssignment assignment,
        DateTimeOffset now,
        long? deletionActorId
    )
    {
        assignment.IsDeleted = true;
        assignment.DeletedAt ??= now;
        assignment.DeletedBySysUserId ??= deletionActorId;
    }

    private static void MarkAgileStructureDeleted(
        BaseEntity entity,
        DateTimeOffset now
    )
    {
        entity.IsDeleted = true;
        entity.DeletedAt ??= now;
        entity.UpdatedAt = now;
    }

    private static bool IsActiveAgileStatus(
        string? status
    )
    {
        return string.Equals(status, "Activo", StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase);
    }

    private static long[] ReadSnapshotLongArray(
        JsonElement snapshot,
        string propertyName
    )
    {
        if (!snapshot.TryGetProperty(propertyName, out var values))
        {
            return [];
        }
        if (values.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"La colección '{propertyName}' de la propuesta no es válida.");
        }
        var result = new List<long>();
        foreach (var value in values.EnumerateArray())
        {
            if (!value.TryGetInt64(out var id) || id <= 0)
            {
                throw new InvalidOperationException($"La colección '{propertyName}' contiene un identificador inválido.");
            }
            result.Add(id);
        }
        return result.Distinct().ToArray();
    }

    private async Task<AccessImpactResultDto?> ApplyPersonAgileRoleAssignmentCoreAsync(
        long assignmentId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    )
    {
        request = Normalize(request);
        if (_applicationConnectorAccountRecipientAccess is null)
            throw new InvalidOperationException("El servicio de Cuentas receptoras es obligatorio para reconciliar asignaciones y conservar su autoridad de acceso.");
        var assignment = await LoadPersonAgileRoleAssignmentAsync(assignmentId, cancellationToken);
        if (assignment is null)
        {
            return null;
        }
        var person = await ResolveAgilePersonAsync(assignment, cancellationToken);
        if (person is null)
        {
            return BuildResult(false, "La asignación Agile no tiene una identidad real asociada para impactar plataforma.", Array.Empty<AccessImpactOperationDto>(), new Dictionary<string, object?> { ["assignmentId"] = assignmentId, ["employeeNumber"] = assignment.EmployeeNumber });
        }

        if (!request.Execute || request.DryRun)
            return BuildResult(true, "Se simuló el alta Agile sin activar la asignación ni modificar sus accesos.",
                Array.Empty<AccessImpactOperationDto>(),
                new Dictionary<string, object?> { ["assignmentId"] = assignmentId, ["personId"] = person.Id, ["generatedTasks"] = 0 });

        async Task<PolicyAccessReconciliationResult> ActivateAndReconcileAsync(CancellationToken ct)
        {
            await PersonFunctionPolicyPersistence.ValidatePersonAsync(_db, person.Id, ct);
            var row = await _db.PersonAgileRoleAssignments.AsNoTracking().SingleAsync(x => x.Id == assignmentId, ct);
            var (canApply, validity) = await AgileEnterpriseService.ReadAssignmentValidityAsync(_db, row, ct);
            if (!canApply && request.InternalOriginExecutionQueueItemId.HasValue)
                throw new InvalidOperationException("El contexto Agile de la asignación dejó de estar habilitado. Revise la estructura, el Rol y su configuración.");
            // El cálculo sólo reconoce fuentes vigentes. Activación, fuentes y tareas
            // se confirman juntas; una falla conserva la asignación pendiente.
            await UpdateAgileDerivedCountersAsync(assignmentId, status: request.InternalOriginExecutionQueueItemId.HasValue ? "Activo" : null, derived: 0, ct);
            if (validity?.Contains(DateTimeOffset.UtcNow) != true)
            {
                await _db.SaveChangesAsync(ct);
                return new PolicyAccessReconciliationProgress().Build(person, 0, emptyScope: true);
            }
            var reconciliationScope = request.ReconciliationScope ?? await new PolicyAccessReconciliationScopeService(_db)
                .ForAgileAssignmentsAsync(person.Id, [assignmentId], ct);
            var generated = await _applicationConnectorAccountRecipientAccess.ReconcilePolicyAccountsByInternalIdAsync(
                person.Id,
                request.Reason ?? "Cambio de asignación Agile",
                ct,
                internalOriginExecutionQueueItemId: request.InternalOriginExecutionQueueItemId,
                reconciliationScope: reconciliationScope);
            var derived = await AgileDerivedPermissionCounter.CountAsync(_db, person.Id, assignmentId, ct);
            await UpdateAgileDerivedCountersAsync(assignmentId, status: request.InternalOriginExecutionQueueItemId.HasValue ? "Activo" : null, derived: derived, ct);
            await _db.SaveChangesAsync(ct);
            return generated;
        }
        var reconciliation = _db.Database.IsRelational()
            ? await SataxisEfTransaction.ExecuteAsync(_db, ActivateAndReconcileAsync, cancellationToken, IsolationLevel.Serializable)
            : await ActivateAndReconcileAsync(cancellationToken);
        await _audit.WriteAsync("AgileRoleAppliedWithGovernedImpact", "PersonAgileRoleAssignments", assignment.PublicId,
            newValues: new { person = person.EmployeeNumber, agileRole = assignment.AgileRoleCode, reconciliation },
            cancellationToken: cancellationToken, module: "IAM", category: "Tribus",
            message: "Agile role aplicado y tareas técnicas gobernadas generadas");
        return BuildResult(true,
            $"Agile role aplicado. {reconciliation.Message}",
            Array.Empty<AccessImpactOperationDto>(),
            new Dictionary<string, object?> { ["assignmentId"] = assignmentId, ["personId"] = person.Id, ["generatedTasks"] = reconciliation.GeneratedTasks }) with { Reconciliation = reconciliation };
    }

    private async Task<AccessImpactResultDto?> RemovePersonAgileRoleAssignmentCoreAsync(
        long assignmentId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    )
    {
        request = Normalize(request);
        if (_applicationConnectorAccountRecipientAccess is null)
            throw new InvalidOperationException("El servicio de Cuentas receptoras es obligatorio para reconciliar asignaciones y conservar su autoridad de acceso.");
        var assignment = await LoadPersonAgileRoleAssignmentAsync(assignmentId, cancellationToken);
        if (assignment is null)
        {
            return null;
        }
        var person = await ResolveAgilePersonAsync(assignment, cancellationToken);
        if (person is null)
        {
            const string missingPersonFailure = "La asignación Agile no tiene una identidad real asociada para revocar plataforma.";
            if (request.Execute && !request.DryRun)
            {
                await MarkPersonAgileRoleAssignmentRemovalStateAsync(assignmentId, request.Reason, false, missingPersonFailure, cancellationToken);
                await _db.SaveChangesAsync(cancellationToken);
            }
            return BuildResult(false, missingPersonFailure, Array.Empty<AccessImpactOperationDto>(), new Dictionary<string, object?> { ["assignmentId"] = assignmentId, ["employeeNumber"] = assignment.EmployeeNumber });
        }

        if (!request.Execute || request.DryRun)
        {
            await _audit.WriteAsync(
                "AgileRoleRemovalSimulatedWithGovernedImpact",
                "PersonAgileRoleAssignments",
                assignment.PublicId,
                newValues: new { person = person.EmployeeNumber, agileRole = assignment.AgileRoleCode, deleted = false },
                cancellationToken: cancellationToken,
                module: "IAM",
                category: "Tribus",
                message: "Se simuló la baja de la asignación Agile sin modificar el acceso gobernado");
            return BuildResult(true,
                "Se calculó la baja de la asignación Agile; la asignación se conservó porque no se solicitó ejecución.",
                Array.Empty<AccessImpactOperationDto>(),
                new Dictionary<string, object?> { ["assignmentId"] = assignmentId, ["personId"] = person.Id, ["deleted"] = false, ["generatedTasks"] = 0 });
        }

        await MarkPersonAgileRoleAssignmentRemovalInProgressAsync(assignmentId, request.Reason, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        PolicyAccessReconciliationResult reconciliation;
        try
        {
            reconciliation = await _applicationConnectorAccountRecipientAccess.ReconcilePolicyAccountsByInternalIdAsync(
                person.Id,
                request.Reason ?? "Baja de asignación Agile",
                cancellationToken,
                internalOriginExecutionQueueItemId: request.InternalOriginExecutionQueueItemId,
                reconciliationScope: (request.ReconciliationScope ?? await new PolicyAccessReconciliationScopeService(_db)
                    .ForAgileAssignmentsAsync(person.Id, [assignmentId], cancellationToken))
                    with { ReconcileRemovedTargets = true, GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = [] });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var technicalDetail = ex.GetBaseException().Message.Trim();
            var synchronizationFailure = string.IsNullOrWhiteSpace(technicalDetail)
                ? "Falló la sincronización de los accesos gobernados de la asignación Agile."
                : $"Falló la sincronización de los accesos gobernados de la asignación Agile. Detalle técnico: {technicalDetail}";
            await MarkPersonAgileRoleAssignmentRemovalStateAsync(assignmentId, request.Reason, false, synchronizationFailure, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
            var failedOperation = new AccessImpactOperationDto(
                "SynchronizePolicyAccounts",
                null,
                assignment.AgileRoleCode,
                assignment.AgileRoleName,
                null,
                person.EmployeeNumber,
                null,
                string.Empty,
                string.Empty,
                true,
                true,
                false,
                false,
                "Failed",
                synchronizationFailure,
                string.Empty,
                null,
                string.Empty);
            await _audit.WriteAsync(
                "AgileRoleRemovalGovernedImpactFailed",
                "PersonAgileRoleAssignments",
                assignment.PublicId,
                newValues: new { person = person.EmployeeNumber, agileRole = assignment.AgileRoleCode, deleted = false, failure = synchronizationFailure },
                result: "Failure",
                cancellationToken: cancellationToken,
                module: "IAM",
                category: "Tribus",
                message: "Falló la sincronización de accesos gobernados durante la baja de la asignación Agile",
                errorCode: "AGILE_ASSIGNMENT_REMOVAL_SYNC_FAILED");
            return BuildResult(
                false,
                "No se pudo completar la baja de la asignación Agile. La fila se conservó y el Worker podrá reintentar la operación.",
                [failedOperation],
                new Dictionary<string, object?>
                {
                    ["assignmentId"] = assignmentId,
                    ["personId"] = person.Id,
                    ["deleted"] = false,
                    ["generatedTasks"] = 0
                });
        }

        await MarkPersonAgileRoleAssignmentRemovalStateAsync(assignmentId, request.Reason, true, null, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("AgileRoleRemovedWithGovernedImpact", "PersonAgileRoleAssignments", assignment.PublicId,
            newValues: new { person = person.EmployeeNumber, agileRole = assignment.AgileRoleCode, reconciliation },
            cancellationToken: cancellationToken, module: "IAM", category: "Tribus",
            message: "Agile role removido y tareas técnicas gobernadas generadas");
        return BuildResult(true,
            $"Agile role removido. {reconciliation.Message}",
            Array.Empty<AccessImpactOperationDto>(),
            new Dictionary<string, object?> { ["assignmentId"] = assignmentId, ["personId"] = person.Id, ["generatedTasks"] = reconciliation.GeneratedTasks }) with { Reconciliation = reconciliation };
    }

    public async Task<ExternalAccountResolutionTestResultDto?> TestByInternalIdAsync(
        long internalBusinessApplicationConnectorId,
        ExternalAccountResolutionTestRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var link = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == internalBusinessApplicationConnectorId, cancellationToken);
        if (link is null)
        {
            return null;
        }
        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalConnection)
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == link.ConnectorId, cancellationToken);
        if (connector is null)
        {
            return null;
        }
        var definition = ConnectorAccountIdentification.From(connector, link.BusinessApplicationId);
        if (string.IsNullOrWhiteSpace(request.AccountName))
        {
            return new ExternalAccountResolutionTestResultDto(
                false, 0, AccountTechnicalConnectionResolutionStatuses.TechnicalError,
                string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
                "Ingresá el nombre de Cuenta que se utilizará en la prueba.");
        }

        var account = new Account
        {
            Username = request.AccountName.Trim(),
            Domain = EmptyToNull(request.Domain),
            Status = "Active"
        };
        var relation = new AccountTechnicalConnection
        {
            TechnicalConnectionId = connector.TechnicalConnectionId,
            ConnectorId = connector.Id,
            ExternalAccountId = EmptyToNull(request.ExternalAccountId),
            ExternalAccountIdType = EmptyToNull(definition.ExternalAccountIdType),
            ExternalScope = EmptyToNull(definition.ExternalAccountScope),
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution
        };
        var payload = await BuildPayloadAsync(null, account, null, null, connector, null, "TestResolution", cancellationToken);
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == definition.BusinessApplicationId, cancellationToken);
        payload["applicationCode"] = application?.Code ?? string.Empty;
        payload["applicationName"] = application?.Name ?? string.Empty;

        ExternalAccountObservation observation;
        try
        {
            var config = await LoadTechnicalConnectionParameterAsync(connector, cancellationToken);
            var executor = AccessImpactExecutorSelector.ResolveExternalAccount(
                definition.AccountResolutionExecutorType,
                connector.TechnicalConnection.Type);
            observation = await ResolveExternalAccountObservationAsync(
                executor,
                account,
                relation,
                definition,
                connector,
                config,
                payload,
                cancellationToken);
        }
        catch (Exception ex)
        {
            observation = ExternalAccountObservation.TechnicalError($"Falló la prueba de resolución: {ex.Message}");
        }

        var status = observation.ResolutionStatus;
        if (observation.MatchCount == 1)
        {
            status = observation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                ? AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                : !string.IsNullOrWhiteSpace(observation.ExternalAccountId)
                ? AccountTechnicalConnectionResolutionStatuses.Verified
                : AccountTechnicalConnectionResolutionStatuses.NameMatched;
        }
        var success = status != AccountTechnicalConnectionResolutionStatuses.TechnicalError
                      && status != AccountTechnicalConnectionResolutionStatuses.Conflict;
        return new ExternalAccountResolutionTestResultDto(
            success,
            Math.Max(0, observation.MatchCount),
            status,
            observation.ExternalAccountId,
            EmptyToNull(observation.ExternalAccountIdType) ?? definition.ExternalAccountIdType,
            EmptyToNull(observation.ExternalAccountScope) ?? definition.ExternalAccountScope,
            observation.ResolvedAccountName,
            observation.ExternalAccountStatus,
            observation.Message);
    }

    public async Task<AccessRemediationObservationResult> ObserveAsync(long executionId, string workerName, CancellationToken cancellationToken = default)
    {
        var item = await RequireObservationOwnershipAsync(executionId, workerName, cancellationToken);
        var task = await _db.AccessRemediationTasks.AsNoTracking().SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == item.EntityId, cancellationToken)
            ?? throw new InvalidOperationException("La operación fallida ya no está disponible para consultar.");
        var fingerprint = await AccessRemediationObservationTarget.FingerprintAsync(_db, task, cancellationToken);
        using var payload = JsonDocument.Parse(item.PayloadJson);
        if (!payload.RootElement.TryGetProperty("targetFingerprint", out var expected) || expected.GetString() != fingerprint)
            throw new InvalidOperationException("El objetivo o la identidad externa cambiaron desde que se solicitó la consulta. Solicite una consulta nueva.");
        if (item.RequestSource == "SapRoleRecovery")
        {
            var approval = payload.RootElement.TryGetProperty("sapRecovery", out var recovery)
                ? recovery.Deserialize<SapRoleRecoveryApproval>() : null;
            if (approval is null) throw new InvalidOperationException("La recuperación SAP no conserva la confirmación del operador.");
            return await RecoverSapOutcomeAsync(item, task, fingerprint, approval, cancellationToken);
        }
        var account = await _db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == task.AccountId, cancellationToken)
            ?? throw new InvalidOperationException("La Cuenta de la operación fallida ya no está disponible.");
        var person = await _db.Persons.AsNoTracking().SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == account.PersonId, cancellationToken);
        if (person is null || task.PersonId != person.Id)
            throw new InvalidOperationException("La Identidad actual de la Cuenta no coincide con la operación fallida.");
        var evidenceContext = new ExecutionQueueEvidenceContext(item.Id, item.PublicId, item.Attempts, item.CorrelationId);
        var configurationVersion = await ReadObservationConfigurationVersionAsync(task.ConnectorId!.Value, cancellationToken);
        var operations = await ExecuteGovernedApplicationConnectorAccountRecipientSynchronizationAsync(
            person, account, task, false, cancellationToken, evidenceContext, observationOnly: true);
        await RequireObservationConfigurationAsync(task.ConnectorId.Value, configurationVersion, cancellationToken);
        await RequireObservationOwnershipAsync(executionId, workerName, cancellationToken);
        var verified = operations.Count == 1 && operations.All(x => x.Verified);
        if (item.RequestSource == "ManualFailureRecovery")
        {
            var approval = payload.RootElement.TryGetProperty("manualRecovery", out var manualRecovery)
                ? manualRecovery.Deserialize<ManualFailureRecoveryApproval>() : null;
            if (approval is null)
                throw new InvalidOperationException("La resolución del fallo manual no conserva la confirmación del operador.");
            if (!verified || operations[0].ObservedAccessPresent is null)
                throw RecoveryObservationFailure(task.PublicId, "ManualFailureRecovery", operations,
                    "La consulta no confirmó el destino del fallo manual. Se conserva la tarea fallida.");
            return await ResolveManualFailureAsync(item, task, fingerprint, configurationVersion, approval, operations, cancellationToken);
        }
        if (item.RequestSource == "ExternalOutcomeRecovery")
        {
            var approval = payload.RootElement.TryGetProperty("externalRecovery", out var recovery)
                ? recovery.Deserialize<ExternalOutcomeRecoveryApproval>() : null;
            if (approval is null)
                throw new InvalidOperationException("La recuperación de la reserva externa no conserva la confirmación del operador.");
            if (!verified || operations[0].ObservedAccessPresent is not { } present)
                throw RecoveryObservationFailure(task.PublicId, "ExternalOutcomeRecovery", operations,
                    "No se pudo confirmar un destino físico único. Se conserva la reserva y el fallo original.");
            return await ResolveExternalOutcomeAsync(item, task, fingerprint, configurationVersion, approval, present, cancellationToken);
        }
        return new(task.PublicId, DateTimeOffset.UtcNow, verified ? "Verified" : "Failed",
            verified ? operations[0].Message + " Consulta sin modificaciones; el fallo histórico se conserva."
                : "La consulta no confirmó presencia ni ausencia. " + string.Join(" ", operations.Select(x => x.Message)), operations);
    }

    private async Task<ExecutionQueueItem> RequireObservationOwnershipAsync(long executionId, string workerName, CancellationToken cancellationToken)
    {
        var item = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == executionId, cancellationToken);
        if (item is null || item.JobType != ExecutionQueueTypes.AccessRemediationObservation
            || item.EntityType != nameof(AccessRemediationTask) || !item.EntityId.HasValue
            || item.Status != ExecutionQueueStatuses.Running || string.IsNullOrWhiteSpace(workerName)
            || !string.Equals(item.LockedByWorkerName, workerName, StringComparison.OrdinalIgnoreCase))
            throw new ExecutionQueueLeaseLostException(executionId, workerName, item?.LockedByWorkerName);
        return item;
    }

    public async Task<AutomatedRemediationResultDto?> ExecuteAccessRemediationTaskByInternalIdAsync(
        long accessRemediationTaskId,
        AutomatedRemediationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var task = await _db.AccessRemediationTasks.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == accessRemediationTaskId && !x.IsDeleted, cancellationToken);
        if (task is null)
        {
            return null;
        }
        ExecutionQueueEvidenceContext? queueEvidenceContext;
        try
        {
            queueEvidenceContext = await EnsureAccessRemediationQueueOwnershipAsync(task.Id, request, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ExecutionQueueLeaseLostException)
        {
            throw PreservePreviousFailure(CreateAccessRemediationExecutionException(ex, platformEffectPossible: false),
                PreviousExecutionEvidence(task.ResultSummary), currentMutation: false);
        }
        if (task.Status == AccessRemediationStatuses.Verified)
        {
            if (!request.IsDryRun && !request.InternalExecutionQueueItemId.HasValue && _applicationConnectorAccountRecipientAccess is not null)
                await _applicationConnectorAccountRecipientAccess.CompleteRetirementByInternalIdAsync(task.Id, cancellationToken);
            var verifiedRun = await _db.AutomatedRemediationRuns.AsNoTracking()
                .Where(x => x.AccessRemediationTaskId == task.Id && x.Status == AccessRemediationStatuses.Verified)
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (verifiedRun is null)
            {
                throw new InvalidOperationException("La tarea verificada no tiene una ejecución automatizada persistida para reutilizar.");
            }

            return new AutomatedRemediationResultDto(
                verifiedRun.Id,
                verifiedRun.IsDryRun,
                verifiedRun.Status,
                verifiedRun.ResultJson,
                verifiedRun.ErrorMessage);
        }
        if (task.Status == AccessRemediationStatuses.Running)
        {
            throw await BuildAccessRemediationAlreadyRunningExceptionAsync(task, request, cancellationToken);
        }
        var retryBlockReason = AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(task.Status, task.ResultSummary, request.IsDryRun, task.RemediationType);
        if (retryBlockReason is not null)
        {
            throw new SataxisExecutionException(
                "ACCESS_REMEDIATION_REQUIRES_VERIFICATION",
                retryBlockReason,
                retryable: false,
                userAction: "Consulte y resuelva el acceso observado mediante el flujo gobernado antes de reenviar la tarea.");
        }
        if (task.Status is not (AccessRemediationStatuses.PendingExecution or AccessRemediationStatuses.Failed))
        {
            throw new InvalidOperationException($"La tarea de remediación no puede ejecutarse en estado '{task.Status}'.");
        }
        if (task.RequiredApprovalCount > task.ApprovalCount)
        {
            throw new InvalidOperationException($"La tarea requiere {task.RequiredApprovalCount} aprobación(es) antes de ejecutarse.");
        }
        if (task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification))
        {
            throw new InvalidOperationException("La política efectiva requiere una justificación antes de ejecutar la tarea.");
        }
        var runningTransitionCompleted = false;
        var previousExecutionEvidence = PreviousExecutionEvidence(task.ResultSummary);

        async Task<AutomatedRemediationResultDto?> FailTaskAsync(
            string message,
            string status = AccessRemediationStatuses.Failed
        )
        {
            var persisted = await PersistAccessRemediationPrePlatformOutcomeAsync(
                task,
                request,
                message,
                status,
                runningTransitionCompleted,
                cancellationToken, previousExecutionEvidence);
            task = persisted.Task;
            return persisted.Result;
        }

        Account? account;
        Person? person;
        string operation;
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> assignmentSources;
        try
        {
            if (!task.AccountId.HasValue)
            {
                return await FailTaskAsync("La tarea no identifica la Cuenta sobre la que debe operar.");
            }
            account = await _db.Accounts.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == task.AccountId.Value && !x.IsDeleted, cancellationToken);
            if (account is null)
            {
                return await FailTaskAsync("La Cuenta asociada a la tarea ya no está disponible.");
            }
            person = account.PersonId.HasValue
                ? await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending).FirstOrDefaultAsync(x => x.Id == account.PersonId.Value && !x.IsDeleted, cancellationToken)
                : null;
            if (person is null)
            {
                return await FailTaskAsync("La Cuenta no tiene una Identidad activa asociada.");
            }
            operation = InferOperation(task.RemediationType, task.RecommendedAction, request.Operation);
            if (task.RemediationType == AccessRemediationTypes.RecipientClosureVerification
                && !string.IsNullOrWhiteSpace(request.Operation)
                && request.Operation != TechnicalPermissionOperationTypes.Query)
                return await FailTaskAsync("La verificación para retirar un vínculo sólo permite consultas físicas.");
            if ((task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue)
                && !operation.Equals(InferOperation(task.RemediationType, task.RecommendedAction, string.Empty), StringComparison.OrdinalIgnoreCase))
                return await FailTaskAsync("La operación solicitada no coincide con la acción aprobada de la tarea.");
            try
            {
                var scopeError = await new PolicyAccessReconciliationExecutionScopeService(_db)
                    .ValidateAsync(task, person.Id, operation, cancellationToken);
                if (scopeError is not null) return await FailTaskAsync(scopeError);
            }
            catch (InvalidOperationException ex)
            {
                return await FailTaskAsync(ex.Message);
            }
            if (operation.Equals(TechnicalPermissionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase)
                && !ActiveStatuses.Contains(account.Status))
            {
                return await FailTaskAsync(
                    "El otorgamiento fue cancelado porque la Cuenta ya no está activa.",
                    AccessRemediationStatuses.Cancelled);
            }
            try
            {
                assignmentSources = DeserializeAssignmentSources(task.AssignmentSourcesSnapshotJson);
            }
            catch (InvalidOperationException ex)
            {
                return await FailTaskAsync(ex.Message);
            }
            var originValidationError = await ValidateRemediationOriginAsync(
                task,
                operation,
                assignmentSources,
                cancellationToken);
            if (originValidationError is not null)
            {
                return await FailTaskAsync(originValidationError, AccessRemediationStatuses.Cancelled);
            }
            task = await TransitionAccessRemediationTaskToRunningAsync(task, request, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ExecutionQueueLeaseLostException)
        {
            throw PreservePreviousFailure(CreateAccessRemediationExecutionException(ex, platformEffectPossible: false),
                previousExecutionEvidence, currentMutation: false);
        }
        runningTransitionCompleted = true;
        long platformEvidenceFloorId = 0;
        IReadOnlyList<AccessImpactOperationDto> operations;
        var platformEffectPossible = false;
        // Las consultas también pueden perder su instancia seguida cuando una
        // transacción interna reconstruye el contexto. Cerrar tarea y ejecución
        // con la misma autoridad capturada antes de consultar la plataforma.
        AccessRemediationCompletion? completion = task.RemediationType is
            "GovernedAccountResolveOrLink" or "GovernedApplicationConnectorAccountRecipientSynchronization"
                or AccessRemediationTypes.RecipientClosureVerification
            ? new(CompletionAuthority(task), account.Id, (_, _) => Task.CompletedTask)
                { ExternalMutationPossible = false }
            : null;
        try
        {
            platformEvidenceFloorId = await _db.Set<PlatformAccessChangeEvidence>().AsNoTracking()
                .Where(x => x.AccessRemediationTaskId == task.Id).MaxAsync(x => (long?)x.Id, cancellationToken) ?? 0;
            queueEvidenceContext = await EnsureAccessRemediationQueueOwnershipAsync(task.Id, request, cancellationToken);
            var impactRequest = new AccessImpactRequest(Execute: !request.IsDryRun, DryRun: request.IsDryRun,
                Reason: task.Justification, Force: true, ExecutionQueueContext: queueEvidenceContext,
                InternalOperationReasonContext: OperationReasonContextStorage.Read(task.OperationReasonContextJson));
            if (task.RemediationType.Equals("GovernedAccountResolveOrLink", StringComparison.OrdinalIgnoreCase))
            {
                operations = await ExecuteGovernedAccountResolutionAsync(person, account, task, request.IsDryRun, cancellationToken);
            }
            else if (task.RemediationType.Equals("GovernedApplicationConnectorAccountRecipientSynchronization", StringComparison.OrdinalIgnoreCase))
            {
                operations = await ExecuteGovernedApplicationConnectorAccountRecipientSynchronizationAsync(
                    person, account, task, request.IsDryRun, cancellationToken, queueEvidenceContext);
            }
            else if (task.RemediationType == AccessRemediationTypes.RecipientClosureVerification)
            {
                operations = await ExecuteGovernedApplicationConnectorAccountRecipientSynchronizationAsync(
                    person, account, task, request.IsDryRun, cancellationToken, queueEvidenceContext, closureVerification: true);
            }
            else if (task.TechnicalPermissionId.HasValue)
            {
                var permission = await _db.TechnicalPermissions.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == task.TechnicalPermissionId.Value && !x.IsDeleted, cancellationToken);
                if (permission is null)
                {
                    return await FailTaskAsync("El Permiso Técnico asociado a la tarea ya no está disponible.");
                }
                var validationError = await ValidateGovernedPermissionTaskAsync(
                    account, permission, task, operation, cancellationToken);
                var permissionExpected = await IsPermissionExpectedForAccountAsync(
                    person.Id, account.Id, permission.Id, cancellationToken,
                    ignoreRecipient: !task.ApplicationConnectorAccountRecipientId.HasValue);
                var resolutionCancelled = task.Status == AccessRemediationStatuses.Cancelled;
                var operationObsolete = resolutionCancelled || (operation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase)
                    ? permissionExpected
                    : !permissionExpected && assignmentSources.Count == 0);
                operations = operationObsolete
                    ? [new AccessImpactOperationDto(
                            operation + "TechnicalPermission", null, permission.Code, permission.Name,
                            account.Id, account.Username, task.ConnectorId, string.Empty, string.Empty,
                            Planned: false, Executed: false, Verified: false, DryRun: request.IsDryRun,
                            Status: AccessRemediationStatuses.Cancelled,
                            Message: resolutionCancelled
                                ? validationError ?? "La tarea fue cancelada porque cambió la resolución física del Rol Técnico que la originó."
                                : operation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase)
                                ? "La revocación fue cancelada porque el Permiso Técnico todavía tiene una fuente vigente para esta Cuenta."
                                : "El otorgamiento fue cancelado porque el Permiso Técnico ya no forma parte del acceso esperado para esta Cuenta.",
                            RenderedCommand: string.Empty,
                            InternalAccessRemediationTaskId: task.Id, EvidenceReference: string.Empty)]
                    : validationError is null
                        ? await ApplyDirectPermissionAsync(
                            person, permission, impactRequest, "Remediación gobernada", operation, cancellationToken, task, account,
                            task.ConnectorId, task.AccountTechnicalConnectionId, shouldRecordRemediationRun: false,
                            assignmentSources: assignmentSources, onExternalMutation: () => platformEffectPossible = true,
                            onCompletion: outcome => completion = outcome)
                        : [new AccessImpactOperationDto(
                            operation + "TechnicalPermission", null, permission.Code, permission.Name,
                            account.Id, account.Username, task.ConnectorId, string.Empty, string.Empty,
                            Planned: false, Executed: false, Verified: false, DryRun: request.IsDryRun,
                            Status: task.Status is AccessRemediationStatuses.PendingApproval or AccessRemediationStatuses.Cancelled
                                ? task.Status
                                : "Failed",
                            Message: validationError, RenderedCommand: string.Empty,
                            InternalAccessRemediationTaskId: task.Id, EvidenceReference: string.Empty)];
            }
            else if (task.TechnicalRoleId.HasValue)
            {
                var role = await _db.TechnicalRoles.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == task.TechnicalRoleId.Value && !x.IsDeleted, cancellationToken);
                if (role is null)
                {
                    return await FailTaskAsync("El Rol Técnico asociado a la tarea ya no está disponible.");
                }
                var validation = await ValidateGovernedRoleTaskAsync(account, role, task, operation, cancellationToken);
                var roleExpected = await IsRoleExpectedForAccountAsync(person.Id, account.Id, role.Id, cancellationToken,
                    ignoreRecipient: !task.ApplicationConnectorAccountRecipientId.HasValue);
                var operationObsolete = operation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase)
                    ? roleExpected
                    : !roleExpected && assignmentSources.Count == 0;
                if (validation.Obsolete || operationObsolete)
                {
                    operations = [new AccessImpactOperationDto(
                        operation + "TechnicalRole", role.Id, role.Code, role.Name,
                        account.Id, account.Username, task.ConnectorId, string.Empty, string.Empty,
                        Planned: false, Executed: false, Verified: false, DryRun: request.IsDryRun,
                        Status: AccessRemediationStatuses.Cancelled,
                        Message: validation.Error ?? (operation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase)
                            ? "La revocación fue cancelada porque el Rol Técnico todavía tiene una fuente vigente para esta Cuenta."
                            : "El otorgamiento fue cancelado porque el Rol Técnico ya no forma parte del acceso esperado para esta Cuenta."),
                        RenderedCommand: string.Empty,
                        InternalAccessRemediationTaskId: task.Id,
                        EvidenceReference: string.Empty)];
                }
                else if (validation.Error is not null || validation.Plan is null || validation.Target is null)
                {
                    operations = [new AccessImpactOperationDto(
                        operation + "TechnicalRole", role.Id, role.Code, role.Name,
                        account.Id, account.Username, task.ConnectorId, string.Empty, string.Empty,
                        Planned: false, Executed: false, Verified: false, DryRun: request.IsDryRun,
                        Status: task.Status == AccessRemediationStatuses.PendingApproval ? AccessRemediationStatuses.PendingApproval : "Failed",
                        Message: validation.Error ?? "No pudo validarse la resolución vigente del Rol Técnico.",
                        RenderedCommand: string.Empty,
                        InternalAccessRemediationTaskId: task.Id,
                        EvidenceReference: string.Empty)];
                }
                else
                {
                    operations = await ApplyDirectRoleAsync(
                        person,
                        role,
                        impactRequest,
                        "Remediación gobernada",
                        operation,
                        validation.Plan.Resolution,
                        validation.Target,
                        cancellationToken,
                        task,
                        assignmentSources,
                        onExternalMutation: () => platformEffectPossible = true,
                        onCompletion: outcome => completion = outcome);
                }
            }
            else
            {
                return await FailTaskAsync("La tarea no identifica un Permiso Técnico, Rol Técnico o resolución de identidad soportada.");
            }
        }
        catch (ObsoleteAccessBeforeWriteException error) when (!platformEffectPossible)
        {
            return await FailTaskAsync(error.Message, AccessRemediationStatuses.Cancelled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ExecutionQueueLeaseLostException)
        {
            var concurrency = FindDbUpdateConcurrencyException(ex);
            if (concurrency is not null)
            {
                var resolution = await ResolveConcurrencyFailureMessageAsync(task, platformEffectPossible, cancellationToken);
                var classified = PreservePreviousFailure(
                    await CreateAccessRemediationConcurrencyExceptionAsync(task, resolution, ex, cancellationToken), previousExecutionEvidence, platformEffectPossible);
                await PersistAccessRemediationFailureAsync(task.Id, classified.Message, cancellationToken, classified.ResultJson, request, queueEvidenceContext);
                throw classified;
            }
            if (_externalErrors is not null
                && ex is not SataxisExecutionException { ErrorCode: AccessRemediationFailureCodes.AccountRecipientRequired })
                await _externalErrors.CaptureAsync(ex,
                    new("Conector", task.RemediationType, task.TaskNumber, TaskId: task.PublicId,
                        Phase: platformEffectPossible ? "Efecto externo posible" : "Antes de plataforma"));
            var executionFailure = PreservePreviousFailure(CreateAccessRemediationExecutionException(ex, platformEffectPossible), previousExecutionEvidence, platformEffectPossible);
            await PersistAccessRemediationFailureAsync(task.Id, executionFailure.Message, cancellationToken, executionFailure.ResultJson, request, queueEvidenceContext);
            throw executionFailure;
        }
        if (previousExecutionEvidence is not null && operations.All(x => !x.Executed && !x.Verified && x.RetryEvidence is null))
            operations = operations.Select(x => x with
            {
                Status = !previousExecutionEvidence.CanRepeatWithoutExternalResolution && x.Status == AccessRemediationStatuses.Cancelled
                    ? AccessRemediationStatuses.Failed : x.Status,
                Message = !previousExecutionEvidence.CanRepeatWithoutExternalResolution && x.Status == AccessRemediationStatuses.Cancelled
                    ? x.Message + " El intento anterior conserva un resultado externo sin resolver." : x.Message,
                RetryEvidence = previousExecutionEvidence with { TransientFailure = false }
            }).ToArray();
        var governanceBlocked = operations.Any(x => x.Status is AccessRemediationStatuses.PendingApproval or "MissingJustification");
        var cancelled = operations.Count > 0
                        && (operations.All(x => x.Status.Equals(AccessRemediationStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                            // Una consulta de cierre puede detenerse por Keep después
                            // de verificar otros destinos. Sus pruebas siguen válidas;
                            // no queda una tarea pendiente de ejecutar más consultas.
                            || task.RemediationType == AccessRemediationTypes.RecipientClosureVerification
                            && operations.Any(x => x.Status == AccessRemediationStatuses.Cancelled)
                            && operations.All(x => x.Verified || x.Status == AccessRemediationStatuses.Cancelled));
        var verified = operations.Count > 0 && operations.All(x => x.Verified || request.IsDryRun && x.DryRun);
        var failed = operations.Any(x => x.Status.Equals("Failed", StringComparison.OrdinalIgnoreCase));
        var firstConnectorId = operations.Select(x => x.InternalConnectorId).FirstOrDefault(x => x.HasValue);
        var connectorId = firstConnectorId.HasValue
            ? await ResolveConnectorInternalIdAsync(firstConnectorId.Value, cancellationToken)
            : await PublicEntityIdResolver.ResolveIdAsync<Connector>(_db, request.ConnectorId, cancellationToken);
        AutomatedRemediationRun CreateRun(AccessRemediationTask currentTask)
        {
            currentTask.Status = governanceBlocked
                ? currentTask.Status
                : cancelled ? AccessRemediationStatuses.Cancelled
                : failed ? AccessRemediationStatuses.Failed : request.IsDryRun ? AccessRemediationStatuses.PendingExecution : verified ? AccessRemediationStatuses.Verified : AccessRemediationStatuses.PendingExecution;
            if (!governanceBlocked || previousExecutionEvidence is not null)
            {
                currentTask.ResultSummary = JsonSerializer.Serialize(new { operation, externalMutationStarted = platformEffectPossible || previousExecutionEvidence is not null,
                    retryEvidence = AccessRetryEvidence.Combine(operations),
                    operations = operations.Select(x => new { x.ConnectorCode, x.Status, x.Message, x.Executed, x.Verified, x.FailureCode, x.RetryEvidence }) });
            }
            currentTask.ErrorMessage = string.Join(" | ", operations
                .Where(x => x.Status.Equals("Failed", StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Message.Trim())
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.Ordinal));
            if (!request.IsDryRun && verified && !failed)
            {
                currentTask.ExecutedAt ??= DateTimeOffset.UtcNow;
                currentTask.VerifiedAt ??= DateTimeOffset.UtcNow;
                currentTask.EvidenceReference = string.IsNullOrWhiteSpace(currentTask.EvidenceReference) ? $"AUTO-{currentTask.TaskNumber}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}" : currentTask.EvidenceReference;
            }

            return new AutomatedRemediationRun
            {
                AccessRemediationTaskId = currentTask.Id,
                ConnectorId = connectorId,
                IsDryRun = request.IsDryRun,
                Operation = string.IsNullOrWhiteSpace(request.Operation) ? currentTask.RecommendedAction : request.Operation,
                RequestPayloadJson = request.RequestPayloadJson,
                Status = currentTask.Status,
                ExecutedAt = DateTimeOffset.UtcNow,
                ResultJson = JsonSerializer.Serialize(new { operation, externalMutationStarted = platformEffectPossible || previousExecutionEvidence is not null,
                    retryEvidence = AccessRetryEvidence.Combine(operations), operations }),
                ErrorMessage = currentTask.ErrorMessage
            };
        }
        AutomatedRemediationRun execution;
        try
        {
            if (completion is not null)
                (task, execution) = await PersistAccessRemediationCompletionAsync(
                    task.Id, completion, request, queueEvidenceContext, CreateRun, cancellationToken);
            else
            {
                execution = CreateRun(task);
                _db.AutomatedRemediationRuns.Add(execution);
                await SaveAccessExecutionResultAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ExecutionQueueLeaseLostException)
        {
            var classified = FindDbUpdateConcurrencyException(ex) is not null
                ? await CreateAccessRemediationConcurrencyExceptionAsync(task,
                    await ResolveConcurrencyFailureMessageAsync(task, platformEffectPossible, cancellationToken), ex, cancellationToken)
                : CreateAccessRemediationExecutionException(ex, platformEffectPossible);
            await PersistAccessRemediationFailureAsync(task.Id, classified.Message, cancellationToken, classified.ResultJson, request, queueEvidenceContext);
            throw classified;
        }

        // El Worker cierra la cola y reevalúa receptores juntos. No convertir una
        // reserva de esa continuación en un fallo de la operación física ya verificada.
        if (!request.IsDryRun && !request.InternalExecutionQueueItemId.HasValue && task.Status == AccessRemediationStatuses.Verified
            && _applicationConnectorAccountRecipientAccess is not null)
            await _applicationConnectorAccountRecipientAccess.CompleteRetirementByInternalIdAsync(task.Id, cancellationToken);

        var platformEvidence = await _db.Set<PlatformAccessChangeEvidence>()
            .AsNoTracking()
            .Where(x => x.AccessRemediationTaskId == task.Id && x.Id > platformEvidenceFloorId)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        long? technicalAccessResourceId = null;
        var evidenceCorrelationId = string.Empty;
        var resourceExternalReference = string.Empty;
        var resolvedResourceExternalReference = string.Empty;
        if (platformEvidence is not null && !string.IsNullOrWhiteSpace(platformEvidence.RequestJson))
        {
            try
            {
                using var evidenceDocument = JsonDocument.Parse(platformEvidence.RequestJson);
                var evidenceRoot = evidenceDocument.RootElement;
                if (evidenceRoot.TryGetProperty("correlationId", out var correlationProperty)
                    && correlationProperty.ValueKind == JsonValueKind.String)
                {
                    evidenceCorrelationId = correlationProperty.GetString() ?? string.Empty;
                }
                if (evidenceRoot.TryGetProperty("technicalAccessResource", out var resourceProperty)
                    && resourceProperty.ValueKind == JsonValueKind.Object)
                {
                    if (resourceProperty.TryGetProperty("id", out var resourceIdProperty)
                        && resourceIdProperty.TryGetInt64(out var resourceId))
                    {
                        technicalAccessResourceId = resourceId;
                    }
                    if (resourceProperty.TryGetProperty("externalReference", out var externalReferenceProperty)
                        && externalReferenceProperty.ValueKind == JsonValueKind.String)
                    {
                        resourceExternalReference = externalReferenceProperty.GetString() ?? string.Empty;
                    }
                    if (resourceProperty.TryGetProperty("resolvedExternalReference", out var resolvedReferenceProperty)
                        && resolvedReferenceProperty.ValueKind == JsonValueKind.String)
                    {
                        resolvedResourceExternalReference = resolvedReferenceProperty.GetString() ?? string.Empty;
                    }
                }
            }
            catch (JsonException)
            {
                // La evidencia conserva el JSON original; el log operativo omite sólo el contexto no interpretable.
            }
        }

        await _audit.WriteAsync(
            "AutomatedRemediationExecuted",
            nameof(AccessRemediationTask),
            task.PublicId,
            newValues: new
            {
                operation,
                status = task.Status,
                correlationId = evidenceCorrelationId,
                task = new { id = task.PublicId, task.TaskNumber },
                account = new { id = account.PublicId, account.Username },
                connectorId = platformEvidence?.ConnectorId ?? task.ConnectorId,
                technicalRoleId = platformEvidence?.TechnicalRoleId ?? task.TechnicalRoleId,
                technicalPermissionId = platformEvidence?.TechnicalPermissionId ?? task.TechnicalPermissionId,
                technicalAccessResource = new
                {
                    id = technicalAccessResourceId,
                    externalReference = resourceExternalReference,
                    resolvedExternalReference = resolvedResourceExternalReference
                },
                platformEvidence = platformEvidence is null
                    ? null
                    : new
                    {
                        id = (long?)platformEvidence.Id,
                        platformEvidence.PlatformType,
                        platformEvidence.Target,
                        operationFingerprint = platformEvidence.CommandHash,
                        platformEvidence.Status
                    },
                operations = operations.Select(x => new
                {
                    x.ConnectorCode,
                    x.Status,
                    x.Message,
                    x.Executed,
                    x.Verified,
                    x.EvidenceReference
                })
            },
            cancellationToken: cancellationToken,
            module: "IAM",
            category: "Remediación",
            severity: failed ? "Error" : governanceBlocked ? "Warning" : "Information",
            message: "Se registró la ejecución gobernada del acceso técnico con evidencia de plataforma.");
        return new AutomatedRemediationResultDto(execution.Id, execution.IsDryRun, execution.Status, execution.ResultJson, execution.ErrorMessage);
    }

    private async Task SaveAccessExecutionResultAsync(CancellationToken ct)
    {
        if (!_db.Database.IsSqlServer() || _db.Database.CurrentTransaction is not null)
        {
            await _db.SaveChangesAsync(ct);
            return;
        }
        // El resultado ya existe en memoria. Reservar antes de preparar los avisos y
        // conservar al llamador como dueño de la revalidación ante un conflicto.
        await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await RegistrationSqlLock.EnterAccessResultAsync(_db, token);
            await _db.SaveChangesAsync(token);
        }, ct, retryOperation: false, preserveTrackingOnConcurrencyFailure: true);
    }

    internal async Task<AccessRemediationTask> TransitionAccessRemediationTaskToRunningAsync(
        AccessRemediationTask task,
        AutomatedRemediationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var identity = CreateAccessRemediationExecutionIdentity(task, request);
        for (var attempt = 0; ; attempt++)
        {
            await ValidateReloadedAccessRemediationBeforePlatformAsync(
                task,
                identity,
                request,
                allowCurrentRunning: false,
                cancellationToken);
            var reopeningFailure = task.Status == AccessRemediationStatuses.Failed;
            task.Status = AccessRemediationStatuses.Running;
            try
            {
                if (reopeningFailure) await SaveAccessExecutionResultAsync(cancellationToken);
                else await _db.SaveChangesAsync(cancellationToken);
                return task;
            }
            catch (Exception ex) when (FindDbUpdateConcurrencyException(ex) is not null)
            {
                var concurrency = FindDbUpdateConcurrencyException(ex)!;
                _db.ChangeTracker.Clear();
                var reloaded = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == task.Id && !x.IsDeleted, cancellationToken);
                if (reloaded is null)
                {
                    throw CreateAccessRemediationStateConflictException(
                        task.Id,
                        task.PublicId,
                        "NoDisponible",
                        "ACCESS_REMEDIATION_CONCURRENTLY_REMOVED",
                        "La tarea dejó de estar disponible durante la transición inicial.",
                        "No ejecutar la plataforma ni reintentar automáticamente.",
                        concurrency);
                }

                await ValidateReloadedAccessRemediationBeforePlatformAsync(
                    reloaded,
                    identity,
                    request,
                    allowCurrentRunning: false,
                    cancellationToken);
                if (attempt > 0)
                {
                    throw CreateAccessRemediationConcurrencyException(
                        reloaded.PublicId,
                        reloaded.Status,
                        platformEffectPossible: false,
                        concurrency);
                }
                task = reloaded;
            }
        }
    }

    internal async Task<(AccessRemediationTask Task, AutomatedRemediationResultDto Result)> PersistAccessRemediationPrePlatformOutcomeAsync(
        AccessRemediationTask task,
        AutomatedRemediationRequest request,
        string message,
        string status,
        bool allowCurrentRunning,
        CancellationToken cancellationToken,
        AccessRetryEvidence? previousExecutionEvidence = null
    )
    {
        var identity = CreateAccessRemediationExecutionIdentity(task, request);
        previousExecutionEvidence ??= PreviousExecutionEvidence(task.ResultSummary);
        if (previousExecutionEvidence is { CanRepeatWithoutExternalResolution: false } && status == AccessRemediationStatuses.Cancelled)
            status = AccessRemediationStatuses.Failed;
        var resultJson = PrePlatformFailureResult(message, previousExecutionEvidence);
        for (var attempt = 0; ; attempt++)
        {
            await ValidateReloadedAccessRemediationBeforePlatformAsync(
                task,
                identity,
                request,
                allowCurrentRunning,
                cancellationToken);
            task.Status = status;
            task.ErrorMessage = message;
            task.ResultSummary = resultJson;
            var execution = new AutomatedRemediationRun
            {
                AccessRemediationTaskId = task.Id,
                ConnectorId = task.ConnectorId,
                IsDryRun = request.IsDryRun,
                Operation = string.IsNullOrWhiteSpace(request.Operation) ? task.RecommendedAction : request.Operation,
                RequestPayloadJson = request.RequestPayloadJson,
                Status = status,
                ExecutedAt = DateTimeOffset.UtcNow,
                ResultJson = resultJson,
                ErrorMessage = message
            };
            _db.AutomatedRemediationRuns.Add(execution);
            try
            {
                await SaveAccessExecutionResultAsync(cancellationToken);
                return (
                    task,
                    new AutomatedRemediationResultDto(
                        execution.Id,
                        execution.IsDryRun,
                        execution.Status,
                        execution.ResultJson,
                        execution.ErrorMessage));
            }
            catch (Exception ex) when (FindDbUpdateConcurrencyException(ex) is not null)
            {
                var concurrency = FindDbUpdateConcurrencyException(ex)!;
                _db.ChangeTracker.Clear();
                var reloaded = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == task.Id && !x.IsDeleted, cancellationToken);
                if (reloaded is null)
                {
                    throw CreateAccessRemediationStateConflictException(
                        task.Id,
                        task.PublicId,
                        "NoDisponible",
                        "ACCESS_REMEDIATION_CONCURRENTLY_REMOVED",
                        "La tarea dejó de estar disponible al persistir el resultado previo a la plataforma.",
                        "No ejecutar la plataforma ni reintentar automáticamente.",
                        concurrency);
                }

                await ValidateReloadedAccessRemediationBeforePlatformAsync(
                    reloaded,
                    identity,
                    request,
                    allowCurrentRunning,
                    cancellationToken);
                if (attempt > 0)
                {
                    throw CreateAccessRemediationConcurrencyException(
                        reloaded.PublicId,
                        reloaded.Status,
                        platformEffectPossible: false,
                        concurrency);
                }
                task = reloaded;
            }
        }
    }

    private async Task ValidateReloadedAccessRemediationBeforePlatformAsync(
        AccessRemediationTask task,
        AccessRemediationExecutionIdentity expectedIdentity,
        AutomatedRemediationRequest request,
        bool allowCurrentRunning,
        CancellationToken cancellationToken
    )
    {
        await EnsureAccessRemediationQueueOwnershipAsync(task.Id, request, cancellationToken);
        if (task.Status is AccessRemediationStatuses.Verified
            or AccessRemediationStatuses.Cancelled
            or AccessRemediationStatuses.Closed
            or AccessRemediationStatuses.Rejected)
        {
            throw CreateAccessRemediationStateConflictException(
                task.Id,
                task.PublicId,
                task.Status,
                "ACCESS_REMEDIATION_CONCURRENT_TERMINAL_STATE",
                $"La tarea cambió concurrentemente al estado terminal '{task.Status}'.",
                "Conservar el estado terminal y no ejecutar la plataforma.");
        }
        if (task.Status == AccessRemediationStatuses.Running)
        {
            var hasDifferentOwner = request.InternalExecutionQueueItemId.HasValue
                                    && await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                                        .AnyAsync(x => !x.IsDeleted
                                                       && x.Id != request.InternalExecutionQueueItemId.Value
                                                       && x.EntityId == task.Id
                                                       && x.Status == ExecutionQueueStatuses.Running
                                                       && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                                                           || x.JobType == ExecutionQueueTypes.GrantPermission
                                                           || x.JobType == ExecutionQueueTypes.RevokePermission), cancellationToken);
            if (!allowCurrentRunning || hasDifferentOwner)
            {
                throw await BuildAccessRemediationAlreadyRunningExceptionAsync(task, request, cancellationToken);
            }
        }
        if (task.Status is not (AccessRemediationStatuses.PendingExecution or AccessRemediationStatuses.Failed or AccessRemediationStatuses.Running))
        {
            throw CreateAccessRemediationStateConflictException(
                task.Id,
                task.PublicId,
                task.Status,
                "ACCESS_REMEDIATION_CONCURRENT_STATE_CHANGED",
                $"La tarea cambió concurrentemente a un estado no ejecutable: '{task.Status}'.",
                "No ejecutar la plataforma; revisar el estado vigente antes de reenviar.");
        }
        if (CreateAccessRemediationExecutionIdentity(task, request) != expectedIdentity)
        {
            throw CreateAccessRemediationStateConflictException(
                task.Id,
                task.PublicId,
                task.Status,
                "ACCESS_REMEDIATION_CONCURRENT_OPERATION_CHANGED",
                "La operación aprobada de la tarea cambió durante la preparación.",
                "No ejecutar la plataforma; revisar y aprobar nuevamente la operación vigente.");
        }
        if (task.RequiredApprovalCount > task.ApprovalCount)
        {
            throw CreateAccessRemediationStateConflictException(
                task.Id,
                task.PublicId,
                task.Status,
                "ACCESS_REMEDIATION_CONCURRENT_APPROVAL_CHANGED",
                "La tarea dejó de reunir las aprobaciones requeridas durante la preparación.",
                "No ejecutar la plataforma; completar las aprobaciones requeridas.");
        }
        if (task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification))
        {
            throw CreateAccessRemediationStateConflictException(
                task.Id,
                task.PublicId,
                task.Status,
                "ACCESS_REMEDIATION_CONCURRENT_JUSTIFICATION_CHANGED",
                "La tarea dejó de tener la justificación requerida durante la preparación.",
                "No ejecutar la plataforma; registrar una justificación válida.");
        }
        if (!request.IsDryRun && task.IsDryRunOnly)
        {
            throw CreateAccessRemediationStateConflictException(
                task.Id,
                task.PublicId,
                task.Status,
                "ACCESS_REMEDIATION_CONCURRENT_DRY_RUN_REQUIRED",
                "La tarea pasó a permitir únicamente simulación durante la preparación.",
                "No ejecutar cambios externos; genere una nueva ejecución con el modo vigente.");
        }
        if (!request.IsDryRun)
        {
            var issues = await new TechnicalRolePackagePreflightService(_db).ValidateTaskAsync(task, true, cancellationToken);
            if (issues.Count > 0)
                throw CreateAccessRemediationStateConflictException(task.Id, task.PublicId, task.Status,
                    "ACCESS_REMEDIATION_PACKAGE_NOT_READY", "El contenedor está bloqueado: " + string.Join(" ", issues),
                    "Resolver todos los destinos del contenedor antes de ejecutar sus accesos.");
        }
    }

    private async Task<ExecutionQueueEvidenceContext?> EnsureAccessRemediationQueueOwnershipAsync(
        long accessRemediationTaskId,
        AutomatedRemediationRequest request,
        CancellationToken cancellationToken
    )
    {
        if (!request.InternalExecutionQueueItemId.HasValue)
        {
            return null;
        }

        var item = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == request.InternalExecutionQueueItemId.Value && !x.IsDeleted, cancellationToken);
        var supportedJob = item?.JobType is ExecutionQueueTypes.AccessRemediationExecution
            or ExecutionQueueTypes.GrantPermission
            or ExecutionQueueTypes.RevokePermission;
        if (item is null
            || !supportedJob
            || item.EntityId != accessRemediationTaskId
            || item.Status != ExecutionQueueStatuses.Running
            || string.IsNullOrWhiteSpace(request.ExecutionQueueWorkerName)
            || !string.Equals(item.LockedByWorkerName, request.ExecutionQueueWorkerName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ExecutionQueueLeaseLostException(
                request.InternalExecutionQueueItemId.Value,
                request.ExecutionQueueWorkerName,
                item?.LockedByWorkerName);
        }
        return new(item.Id, item.PublicId, item.Attempts, item.CorrelationId);
    }

    private async Task<SataxisExecutionException> BuildAccessRemediationAlreadyRunningExceptionAsync(
        AccessRemediationTask task,
        AutomatedRemediationRequest request,
        CancellationToken cancellationToken
    )
    {
        var owners = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityId == task.Id
                        && x.Status == ExecutionQueueStatuses.Running
                        && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                            || x.JobType == ExecutionQueueTypes.GrantPermission
                            || x.JobType == ExecutionQueueTypes.RevokePermission))
            .OrderByDescending(x => x.LastHeartbeatAt)
            .ThenByDescending(x => x.Id)
            .Select(x => new AccessRemediationQueueOwner(x.Id, x.PublicId, x.LockedByWorkerName))
            .ToListAsync(cancellationToken);
        var owner = owners.FirstOrDefault(x => x.Id != request.InternalExecutionQueueItemId)
                    ?? owners.FirstOrDefault();
        var ownerText = owner is null
            ? "sin trabajo de cola en estado Running identificable"
            : $"el trabajo de cola {owner.PublicId:D} del Worker '{owner.WorkerName}'";
        var decision = $"No ejecutar nuevamente la plataforma; la autoridad vigente es {ownerText}.";
        return CreateAccessRemediationStateConflictException(
            task.Id,
            task.PublicId,
            task.Status,
            "ACCESS_REMEDIATION_ALREADY_RUNNING",
            $"La tarea ya estaba en ejecución bajo {ownerText}.",
            decision,
            currentQueueItemId: owners.FirstOrDefault(x => x.Id == request.InternalExecutionQueueItemId)?.PublicId,
            ownerQueueItemId: owner?.PublicId,
            ownerWorkerName: owner?.WorkerName);
    }

    private static AccessRemediationExecutionIdentity CreateAccessRemediationExecutionIdentity(
        AccessRemediationTask task,
        AutomatedRemediationRequest request
    )
    {
        return new(
            task.RemediationType,
            task.RecommendedAction,
            task.EffectiveOperationHash,
            task.AssignmentSourcesSnapshotJson,
            task.AccountId,
            task.BusinessApplicationId,
            task.ApplicationConnectorAccountRecipientId,
            task.ConnectorId,
            task.AccountTechnicalConnectionId,
            task.TechnicalRoleId,
            task.TechnicalPermissionId,
            task.IsAutomatic,
            task.IsDryRunOnly,
            InferOperation(task.RemediationType, task.RecommendedAction, request.Operation));
    }

    private static SataxisExecutionException CreateAccessRemediationStateConflictException(
        long internalTaskId,
        Guid taskPublicId,
        string reloadedStatus,
        string errorCode,
        string message,
        string decision,
        Exception? innerException = null,
        Guid? currentQueueItemId = null,
        Guid? ownerQueueItemId = null,
        string? ownerWorkerName = null
    )
    {
        var safeTaskId = taskPublicId == Guid.Empty ? $"interno:{internalTaskId}" : taskPublicId.ToString("D");
        var diagnostic = JsonSerializer.Serialize(new
        {
            phase = "AntesDePlataforma",
            entityType = nameof(AccessRemediationTask),
            entityId = safeTaskId,
            reloadedStatus,
            currentQueueItemId,
            ownerQueueItemId,
            ownerWorkerName = ownerWorkerName ?? string.Empty,
            decision
        });
        return new SataxisExecutionException(
            errorCode,
            $"{message} Entidad: {nameof(AccessRemediationTask)}; Id: {safeTaskId}; estado recargado: {reloadedStatus}; decisión: {decision}",
            retryable: false,
            userAction: decision,
            innerException: innerException,
            resultJson: diagnostic);
    }

    internal static SataxisExecutionException CreateAccessRemediationConcurrencyException(
        Guid taskPublicId,
        string reloadedStatus,
        bool platformEffectPossible,
        Exception innerException
    )
    {
        var resolution = CreateGenericAccessRemediationConcurrencyResolution(platformEffectPossible);
        return CreateAccessRemediationConcurrencyException(taskPublicId, reloadedStatus, resolution, innerException);
    }

    internal Task<SataxisExecutionException> CreateAccessRemediationConcurrencyExceptionAsync(
        AccessRemediationTask task, bool platformEffectPossible, Exception innerException,
        CancellationToken cancellationToken = default) => CreateAccessRemediationConcurrencyExceptionAsync(
            task, CreateGenericAccessRemediationConcurrencyResolution(platformEffectPossible), innerException, cancellationToken);

    private async Task<SataxisExecutionException> CreateAccessRemediationConcurrencyExceptionAsync(
        AccessRemediationTask task,
        AccessRemediationConcurrencyResolution resolution,
        Exception innerException,
        CancellationToken cancellationToken
    )
    {
        var reloadedStatus = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == task.Id && !x.IsDeleted)
            .Select(x => x.Status).SingleOrDefaultAsync(cancellationToken) ?? "NoDisponible";
        var attemptedTask = FindDbUpdateConcurrencyException(innerException)?.Entries
            .Select(x => x.Entity).OfType<AccessRemediationTask>().FirstOrDefault(x => x.Id == task.Id);
        return CreateAccessRemediationConcurrencyException(task.PublicId, reloadedStatus, resolution, innerException, attemptedTask?.Status ?? task.Status);
    }

    private static SataxisExecutionException CreateAccessRemediationConcurrencyException(
        Guid taskPublicId,
        string reloadedStatus,
        AccessRemediationConcurrencyResolution resolution,
        Exception innerException,
        string? attemptedStatus = null
    )
    {
        var safeTaskId = taskPublicId == Guid.Empty ? "sin-identificador-publico" : taskPublicId.ToString("D");
        var conflictingEntities = FindDbUpdateConcurrencyException(innerException)?.Entries
            .Select(entry => new
            {
                entityType = entry.Metadata.ClrType.Name,
                entityId = entry.Entity is PublicEntity entity ? entity.PublicId.ToString("D") : null
            })
            .Distinct()
            .ToArray();
        var diagnostic = JsonSerializer.Serialize(new
        {
            phase = resolution.Phase,
            entityType = nameof(AccessRemediationTask),
            entityId = safeTaskId,
            conflictingEntities,
            reloadedStatus,
            attemptedStatus,
            decision = resolution.Decision
        });
        return new SataxisExecutionException(
            resolution.ErrorCode,
            $"{resolution.Message} Tarea: {safeTaskId}; entidades en conflicto: {string.Join(", ", conflictingEntities?.Select(x => x.entityType) ?? ["sin detalle"])}; estado recargado: {reloadedStatus}; decisión: {resolution.Decision}",
            resolution.Retryable,
            resolution.Decision,
            innerException,
            diagnostic);
    }

    internal static SataxisExecutionException CreateAccessRemediationExecutionException(Exception exception, bool platformEffectPossible)
    {
        var failure = new ExecutionFailureClassifier().Classify(exception);
        var code = platformEffectPossible ? "ACCESS_REMEDIATION_FAILED_AFTER_PLATFORM" : failure.ErrorCode;
        var retryable = !platformEffectPossible && failure.Retryable;
        var action = platformEffectPossible
            ? "Verifique el estado externo antes de repetir la modificación."
            : failure.UserAction;
        return new SataxisExecutionException(
            code,
            failure.Summary,
            retryable: retryable,
            userAction: action,
            innerException: exception,
            resultJson: JsonSerializer.Serialize(new
            {
                status = AccessRemediationStatuses.Failed, failureCode = code,
                message = failure.Summary, userAction = action, retryable,
                phase = platformEffectPossible ? "DespuesDeIniciarPlataforma" : "AntesDePlataforma",
                externalMutationStarted = platformEffectPossible, resultJson = failure.ResultJson
            }),
            technicalDetails: failure.TechnicalDetails);
    }

    private static AccessRemediationConcurrencyResolution CreateGenericAccessRemediationConcurrencyResolution(
        bool platformEffectPossible
    )
    {
        return platformEffectPossible
            ? new AccessRemediationConcurrencyResolution(
                "ACCESS_REMEDIATION_CONCURRENCY_AFTER_PLATFORM",
                "La persistencia interna cambió después de iniciar una operación externa.",
                Retryable: false,
                Phase: "DespuesDeIniciarPlataforma",
                Decision: "No reintentar automáticamente; verificar primero el estado externo y la evidencia persistida.")
            : new AccessRemediationConcurrencyResolution(
                "ACCESS_REMEDIATION_CONCURRENCY_BEFORE_PLATFORM",
                "La persistencia interna cambió antes de ejecutar la plataforma. El Worker puede reintentarla de forma segura.",
                Retryable: true,
                Phase: "AntesDePlataforma",
                Decision: "Reintentar desde la cola conservando la reserva y las validaciones vigentes.");
    }

    private static DbUpdateConcurrencyException? FindDbUpdateConcurrencyException(
        Exception exception
    )
    {
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        for (var current = exception; current is not null && visited.Add(current); current = current.InnerException)
        {
            if (current is DbUpdateConcurrencyException concurrency)
            {
                return concurrency;
            }
        }
        return null;
    }

    internal async Task PersistAccessRemediationFailureAsync(
        long accessRemediationTaskId,
        string errorMessage,
        CancellationToken cancellationToken,
        string? resultJson = null,
        AutomatedRemediationRequest? request = null,
        ExecutionQueueEvidenceContext? expectedOwner = null
    )
    {
        var ownsTransaction = _db.Database.CurrentTransaction is null;
        for (var attempt = 0; ; attempt++)
        {
            _db.ChangeTracker.Clear();
            try
            {
                if (_db.Database.IsRelational())
                    await SataxisEfTransaction.ExecuteAsync(_db, PersistAsync, cancellationToken);
                else
                    await PersistAsync(cancellationToken);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt == 0)
            {
                // Se vuelve a cargar la tarea en un ChangeTracker limpio para no conservar la entidad que originó el conflicto.
            }
        }

        async Task PersistAsync(CancellationToken ct)
        {
            if (ownsTransaction) await RegistrationSqlLock.EnterAccessResultAsync(_db, ct);
            if (expectedOwner is not null)
            {
                var query = _db.Database.IsSqlServer()
                    ? _db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM sataxis.ExecutionQueueItem WITH (UPDLOCK, HOLDLOCK) WHERE Id = {expectedOwner.InternalQueueItemId}")
                    : _db.ExecutionQueueItems.Where(x => x.Id == expectedOwner.InternalQueueItemId);
                var owner = await query.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(ct);
                if (owner is null || owner.IsDeleted || owner.PublicId != expectedOwner.QueueItemId
                    || owner.EntityId != accessRemediationTaskId || owner.Attempts != expectedOwner.Attempt
                    || owner.Status != ExecutionQueueStatuses.Running || owner.LockedUntil <= DateTimeOffset.UtcNow || owner.LockedUntil is null
                    || string.IsNullOrWhiteSpace(request?.ExecutionQueueWorkerName)
                    || !string.Equals(owner.LockedByWorkerName, request.ExecutionQueueWorkerName, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            else
            {
                // Una llamada sin identidad de intento no puede fallar la tarea de un Worker.
                var jobs = await AccessRemediationTaskDefinitionWriter.LockExecutionsAsync(_db, accessRemediationTaskId, ct);
                if (jobs.Any(x => !x.IsDeleted && x.Status == ExecutionQueueStatuses.Running)) return;
            }

            var failedTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == accessRemediationTaskId && !x.IsDeleted, ct);
            if (failedTask is null
                || failedTask.Status is not (AccessRemediationStatuses.Running or AccessRemediationStatuses.PendingExecution))
                return;
            failedTask.Status = AccessRemediationStatuses.Failed;
            failedTask.ErrorMessage = errorMessage;
            failedTask.ResultSummary = resultJson ?? "{}";
            await _db.SaveChangesAsync(ct);
        }
    }

    private async Task<string?> ValidateRemediationOriginAsync(
        AccessRemediationTask task,
        string operation,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> assignmentSources,
        CancellationToken cancellationToken
    )
    {
        if (task.AccessDeviationId.HasValue)
        {
            var deviation = await _db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == task.AccessDeviationId.Value && !x.IsDeleted, cancellationToken);
            if (deviation is null)
            {
                return "La tarea fue cancelada porque el Desvío que la originó ya no está disponible.";
            }
            if (deviation.Status is AccessDeviationStatuses.Closed
                or AccessDeviationStatuses.FalsePositive
                or AccessDeviationStatuses.AcceptedRisk
                or AccessDeviationStatuses.Remediated)
            {
                return $"La tarea fue cancelada porque el Desvío de origen está en estado {deviation.Status}.";
            }
        }
        if (task.CertificationItemId.HasValue)
        {
            var item = await _db.CertificationItems.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == task.CertificationItemId.Value && !x.IsDeleted, cancellationToken);
            if (item is null)
            {
                return "La tarea fue cancelada porque el Ítem de Certificación que la originó ya no está disponible.";
            }
        }
        if (!operation.Equals(TechnicalPermissionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase)
            || assignmentSources.Count == 0)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var source in assignmentSources.Where(x =>
                     x.SourceType == TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow))
        {
            if (!long.TryParse(source.SourceReference, out var rowId))
            {
                continue;
            }
            var validMatrixSource = await (
                    from row in _db.SecurityMatrixRows.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(now)
                    join version in _db.SecurityMatrixVersions.AsNoTracking().IgnoreQueryFilters()
                        on row.SecurityMatrixVersionId equals version.Id
                    join matrix in _db.SecurityMatrices.AsNoTracking().IgnoreQueryFilters()
                        on version.SecurityMatrixId equals matrix.Id
                    where !version.IsDeleted && !matrix.IsDeleted
                          && row.Id == rowId
                          && version.Status == SecurityMatrixVersionStatuses.Published
                          && (!matrix.PublishedVersionId.HasValue || matrix.PublishedVersionId == version.Id)
                          && (row.ExpectedAccessType == "Allowed" || row.ExpectedAccessType == "Required")
                    select row.Id).AnyAsync(cancellationToken);
            if (validMatrixSource)
            {
                return null;
            }
        }

        if (assignmentSources.Any(x => TechnicalAccessAssignmentStateService.IsModelManagedSourceType(x.SourceType)))
        {
            var currentSources = await new ApplicationConnectorAccountRecipientAccessService(
                _db, _effectiveAccess, _governancePolicies ?? new AccessGovernancePolicyService(_db), _audit)
                .LoadCurrentModelGrantSourcesAsync(task, cancellationToken);
            if (currentSources.Any(current => assignmentSources.Any(approved =>
                    current.SourceType == approved.SourceType
                    && current.SourceReference == approved.SourceReference
                    && current.SourceRouteKey == approved.SourceRouteKey)))
                return null;
        }

        if (task.AccountId.HasValue && task.TechnicalRoleId.HasValue)
        {
            var active = await (
                from source in _db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters()
                join assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                    on source.AccountTechnicalRoleAssignmentId equals assignment.Id
                where !source.IsDeleted && !assignment.IsDeleted
                      && assignment.AccountId == task.AccountId.Value
                      && assignment.TechnicalRoleId == task.TechnicalRoleId.Value
                      && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                      && source.SourceType != TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow
                      && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
                      && source.ClosedAt == null
                      && source.ValidFrom <= now
                      && (!source.ValidUntil.HasValue || source.ValidUntil > now)
                select source).ToListAsync(cancellationToken);
            if (active.Any(source => !TechnicalAccessAssignmentStateService.IsModelManagedSourceType(source.SourceType)
                && assignmentSources.Any(context => SameAssignmentSource(source, context))))
            {
                return null;
            }
        }
        if (task.AccountId.HasValue && task.TechnicalPermissionId.HasValue)
        {
            var active = await (
                from source in _db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
                join assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                    on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
                where !source.IsDeleted && !assignment.IsDeleted
                      && assignment.AccountId == task.AccountId.Value
                      && assignment.TechnicalPermissionId == task.TechnicalPermissionId.Value
                      && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                      && source.SourceType != TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow
                      && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
                      && source.ClosedAt == null
                      && source.ValidFrom <= now
                      && (!source.ValidUntil.HasValue || source.ValidUntil > now)
                select source).ToListAsync(cancellationToken);
            if (active.Any(source => !TechnicalAccessAssignmentStateService.IsModelManagedSourceType(source.SourceType)
                && assignmentSources.Any(context => SameAssignmentSource(source, context))))
            {
                return null;
            }
        }
        return "La tarea fue cancelada porque ninguna de las fuentes justificantes aprobadas continúa vigente.";
    }

    private static bool SameAssignmentSource(
        AccountTechnicalRoleAssignmentSource source,
        TechnicalAccessAssignmentSourceContext context
    )
    {
        return source.SourceType == context.SourceType
           && source.SourceReference == context.SourceReference
           && source.SourceRouteKey == context.SourceRouteKey;
    }

    private static bool SameAssignmentSource(
        AccountTechnicalPermissionAssignmentSource source,
        TechnicalAccessAssignmentSourceContext context
    )
    {
        return source.SourceType == context.SourceType
           && source.SourceReference == context.SourceReference
           && source.SourceRouteKey == context.SourceRouteKey;
    }

    private async Task<string?> ValidateGovernedPermissionTaskAsync(
        Account account,
        TechnicalPermission permission,
        AccessRemediationTask task,
        string operation,
        CancellationToken cancellationToken
    )
    {
        if (!ActiveStatuses.Contains(account.Status)
            && !operation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase))
        {
            return "La Cuenta indicada por la tarea ya no está activa.";
        }
        if (!task.ConnectorId.HasValue || !task.AccountTechnicalConnectionId.HasValue
            || (!task.ApplicationConnectorAccountRecipientId.HasValue
                && (operation != TechnicalPermissionOperationTypes.Revoke
                    || !await ObservedAccessRevocationAuthority.IsValidAsync(_db, task, cancellationToken))))
        {
            return "La tarea no identifica de forma completa la relación Cuenta-Aplicación, el Conector y la relación Cuenta-Conector.";
        }
        if (task.ConnectorId.Value != permission.ConnectorId)
        {
            return "El Conector de la tarea ya no coincide con el Permiso Técnico.";
        }
        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == permission.ConnectorId, cancellationToken);
        if (connector is null)
        {
            return "El Conector del Permiso Técnico ya no existe o fue eliminado.";
        }
        var technicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId;
        if (technicalPlatformId <= 0
            || account.TechnicalPlatformId != technicalPlatformId
            || (task.TechnicalPlatformId.HasValue && task.TechnicalPlatformId.Value != account.TechnicalPlatformId)
            || (task.BusinessApplicationId.HasValue && task.BusinessApplicationId.Value != permission.BusinessApplicationId))
        {
            return "La Plataforma o Aplicación de la tarea ya no coincide con el Permiso Técnico.";
        }

        var linkIsValid = await HasTaskRecipientAuthorityAsync(account, task, operation,
            permission.BusinessApplicationId, permission.ConnectorId, cancellationToken);
        if (!linkIsValid)
        {
            return "La relación Cuenta-Aplicación indicada por la tarea ya no es válida o sus destinos físicos están compartidos o sin resolver.";
        }

        var connectorIsValid = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.BusinessApplicationId == permission.BusinessApplicationId
                           && x.ConnectorId == task.ConnectorId.Value, cancellationToken);
        if (!connectorIsValid)
        {
            return "El Conector de la tarea ya no está habilitado para la Aplicación.";
        }

        var accountTechnicalConnectionIsValid = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.Id == task.AccountTechnicalConnectionId.Value
                           && x.AccountId == account.Id
                           && x.ConnectorId == connector.Id, cancellationToken);
        if (!accountTechnicalConnectionIsValid)
        {
            return "La relación Cuenta-Conector indicada por la tarea ya no está activa o no coincide.";
        }

        var permissionOperations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalPermissionId == permission.Id)
            .ToListAsync(cancellationToken);
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                && x.ConnectorId == connector.Id)
            .ToListAsync(cancellationToken);
        var currentCommand = BuildRuntimeCommand(permission, permissionOperations, operation, connector, connectorOperations);
        var requiresIndependentVerification = RequiresIndependentPermissionVerification(connector);
        var queryCommand = requiresIndependentVerification
            ? BuildRuntimeCommand(permission, permissionOperations, TechnicalPermissionOperationTypes.Query, connector, connectorOperations)
            : null;
        var hasProductiveQuery = queryCommand is not null
                                 && queryCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                 && HasProductivePermissionImplementation(
                                     connector,
                                     queryCommand,
                                     TechnicalPermissionOperationTypes.Query);
        var verificationCommand = requiresIndependentVerification
            ? BuildRuntimeCommand(permission, permissionOperations, TechnicalPermissionOperationTypes.Verify, connector, connectorOperations)
            : null;
        var rollbackCommand = requiresIndependentVerification
            ? BuildRuntimeCommand(permission, permissionOperations, TechnicalPermissionOperationTypes.Rollback, connector, connectorOperations)
            : null;
        var requestedRoleIds = ReadRequestedTechnicalRoleIds(task.EffectiveOperationSnapshotJson);
        TechnicalRoleExecutionPlan? rolePlan = null;
        TechnicalRoleResolvedTarget? resolvedTarget = null;
        if (requestedRoleIds.Count > 0)
        {
            var requestedRoles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && requestedRoleIds.Contains(x.Id))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);
            if (requestedRoles.Count != requestedRoleIds.Count)
            {
                task.Status = AccessRemediationStatuses.Cancelled;
                return "La tarea fue cancelada porque uno de los Roles Técnicos que originó la resolución ya no está disponible.";
            }
            rolePlan = await LoadTechnicalRoleExecutionPlanAsync(requestedRoles, operation, cancellationToken);
            if (requestedRoles.Any(role => role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer))
            {
                if (account.PersonId is not long packagePersonId)
                    return "La Cuenta no conserva la Persona necesaria para validar el contenedor.";
                var packageIssues = await new TechnicalRolePackagePreflightService(_db).ValidateAsync(
                    packagePersonId, rolePlan.Resolution, requireVerifiedIdentity: true, cancellationToken);
                if (packageIssues.Count > 0) return "El contenedor está bloqueado: " + string.Join(" ", packageIssues.Select(issue => issue.Message));
            }
            resolvedTarget = rolePlan.Resolution.Targets.FirstOrDefault(x =>
                x.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission && x.TargetId == permission.Id);
            if (resolvedTarget is null)
            {
                task.Status = AccessRemediationStatuses.Cancelled;
                return "La tarea fue cancelada porque el Permiso Técnico ya no forma parte de los objetivos físicos resueltos por el Rol solicitado.";
            }
        }
        var currentSnapshot = rolePlan is not null && resolvedTarget is not null && currentCommand is not null
            ? BuildResolvedRoleEffectiveOperationSnapshot(
                currentCommand,
                operation,
                hasProductiveQuery ? queryCommand : null,
                verificationCommand,
                rollbackCommand,
                requiresIndependentVerification,
                rolePlan.Resolution,
                resolvedTarget)
            : BuildEffectiveOperationSnapshot(
                currentCommand,
                operation,
                hasProductiveQuery ? queryCommand : null,
                verificationCommand,
                rollbackCommand,
                requiresIndependentVerification);
        return await RefreshEffectiveOperationAsync(task, currentSnapshot, cancellationToken);
    }

    private async Task<GovernedRoleTaskValidation> ValidateGovernedRoleTaskAsync(
        Account account,
        TechnicalRole targetRole,
        AccessRemediationTask task,
        string operation,
        CancellationToken cancellationToken
    )
    {
        if (!ActiveStatuses.Contains(account.Status)
            && !operation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase))
        {
            return new GovernedRoleTaskValidation("La Cuenta indicada por la tarea ya no está activa.", false, null, null);
        }
        if (!task.ConnectorId.HasValue || !task.AccountTechnicalConnectionId.HasValue
            || (!task.ApplicationConnectorAccountRecipientId.HasValue
                && (operation != TechnicalPermissionOperationTypes.Revoke
                    || !await ObservedAccessRevocationAuthority.IsValidAsync(_db, task, cancellationToken))))
        {
            return new GovernedRoleTaskValidation("La tarea no identifica de forma completa la relación Cuenta-Aplicación, el Conector y la relación Cuenta-Conector.", false, null, null);
        }
        if (TechnicalRoleMaterializationModes.Normalize(targetRole.MaterializationMode)
            != TechnicalRoleMaterializationModes.PlatformEntitlement
            || !targetRole.TechnicalAccessResourceId.HasValue)
        {
            return new GovernedRoleTaskValidation("El Rol Técnico ya no representa un acceso físico ejecutable.", true, null, null);
        }
        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == targetRole.ConnectorId, cancellationToken);
        if (connector is null || connector.TechnicalConnectionId <= 0)
        {
            return new GovernedRoleTaskValidation("El Conector del Rol Técnico ya no existe, fue eliminado o no tiene Plataforma Técnica.", false, null, null);
        }
        if (task.ConnectorId.Value != connector.Id)
        {
            return new GovernedRoleTaskValidation("El Conector de la tarea ya no coincide con el Rol Técnico.", false, null, null);
        }
        if (account.TechnicalPlatformId != connector.TechnicalConnection.TechnicalPlatformId
            || (task.TechnicalPlatformId.HasValue && task.TechnicalPlatformId.Value != account.TechnicalPlatformId)
            || (task.BusinessApplicationId.HasValue && task.BusinessApplicationId.Value != targetRole.BusinessApplicationId))
        {
            return new GovernedRoleTaskValidation("La Plataforma o Aplicación de la tarea ya no coincide con el Rol Técnico.", false, null, null);
        }

        var linkIsValid = await HasTaskRecipientAuthorityAsync(account, task, operation,
            targetRole.BusinessApplicationId ?? throw new InvalidOperationException("La tarea requiere la Aplicación del destino físico."),
            targetRole.ConnectorId ?? throw new InvalidOperationException("La tarea requiere el Conector del destino físico."), cancellationToken);
        if (!linkIsValid)
        {
            return new GovernedRoleTaskValidation("La relación Cuenta-Aplicación indicada por la tarea ya no es válida o sus destinos físicos están compartidos o sin resolver.", false, null, null);
        }
        var connectorIsValid = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.BusinessApplicationId == targetRole.BusinessApplicationId
                           && x.ConnectorId == task.ConnectorId.Value, cancellationToken);
        if (!connectorIsValid)
        {
            return new GovernedRoleTaskValidation("El Conector de la tarea ya no está habilitado para la Aplicación.", false, null, null);
        }
        var accountTechnicalConnectionIsValid = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.Id == task.AccountTechnicalConnectionId.Value
                           && x.AccountId == account.Id
                           && x.ConnectorId == connector.Id, cancellationToken);
        if (!accountTechnicalConnectionIsValid)
        {
            return new GovernedRoleTaskValidation("La relación Cuenta-Conector indicada por la tarea ya no está activa o no coincide.", false, null, null);
        }

        var requestedRoleIds = ReadRequestedTechnicalRoleIds(task.EffectiveOperationSnapshotJson);
        if (requestedRoleIds.Count == 0)
        {
            requestedRoleIds = [targetRole.Id];
        }
        var requestedRoles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && requestedRoleIds.Contains(x.Id))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        if (requestedRoles.Count != requestedRoleIds.Count)
        {
            return new GovernedRoleTaskValidation("Uno de los Roles Técnicos que originó la resolución ya no está disponible.", true, null, null);
        }
        var plan = await LoadTechnicalRoleExecutionPlanAsync(requestedRoles, operation, cancellationToken);
        if (requestedRoles.Any(role => role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer))
        {
            if (account.PersonId is not long packagePersonId)
                return new GovernedRoleTaskValidation("La Cuenta no conserva la Persona necesaria para validar el contenedor.", false, plan, null);
            var packageIssues = await new TechnicalRolePackagePreflightService(_db).ValidateAsync(
                packagePersonId, plan.Resolution, requireVerifiedIdentity: true, cancellationToken);
            if (packageIssues.Count > 0)
                return new GovernedRoleTaskValidation("El contenedor está bloqueado: " + string.Join(" ", packageIssues.Select(issue => issue.Message)), false, plan, null);
        }
        var resolvedTarget = plan.Resolution.Targets.FirstOrDefault(x =>
            x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole && x.TargetId == targetRole.Id);
        if (resolvedTarget is null)
        {
            return new GovernedRoleTaskValidation("El Rol Técnico ya no forma parte de los objetivos físicos resueltos por el acceso solicitado.", true, plan, null);
        }

        var roleOperations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalRoleId == targetRole.Id)
            .ToListAsync(cancellationToken);
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.ConnectorId == connector.Id)
            .ToListAsync(cancellationToken);
        var currentCommand = BuildRuntimeCommand(targetRole, roleOperations, operation, connector, connectorOperations);
        var requiresIndependentVerification = RequiresIndependentPermissionVerification(connector);
        var queryCommand = BuildRuntimeCommand(
            targetRole, roleOperations, TechnicalPermissionOperationTypes.Query, connector, connectorOperations);
        var hasProductiveQuery = requiresIndependentVerification
                                 && queryCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                 && HasProductivePermissionImplementation(connector, queryCommand, TechnicalPermissionOperationTypes.Query);
        var verificationCommand = BuildRuntimeCommand(
            targetRole, roleOperations, TechnicalPermissionOperationTypes.Verify, connector, connectorOperations);
        var rollbackCommand = BuildRuntimeCommand(
            targetRole, roleOperations, TechnicalPermissionOperationTypes.Rollback, connector, connectorOperations);
        var currentSnapshot = BuildResolvedRoleEffectiveOperationSnapshot(
            currentCommand,
            operation,
            hasProductiveQuery ? queryCommand : null,
            verificationCommand,
            rollbackCommand,
            requiresIndependentVerification,
            plan.Resolution,
            resolvedTarget);
        var configurationError = await RefreshEffectiveOperationAsync(task, currentSnapshot, cancellationToken);
        return new GovernedRoleTaskValidation(configurationError, false, plan, resolvedTarget);
    }

    internal static IReadOnlyList<long> ReadRequestedTechnicalRoleIds(
        string? snapshotJson
    )
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return [];
        }
        try
        {
            using var document = JsonDocument.Parse(snapshotJson);
            if (!document.RootElement.TryGetProperty("RoleResolution", out var resolution)
                || !resolution.TryGetProperty("RequestedRoleIds", out var roleIds)
                || roleIds.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            return roleIds.EnumerateArray()
                .Where(value => value.TryGetInt64(out var roleId) && roleId > 0)
                .Select(value => value.GetInt64())
                .Distinct()
                .OrderBy(x => x)
                .ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<AccessImpactOperationDto>> ExecuteGovernedAccountResolutionAsync(
        Person person,
        Account account,
        AccessRemediationTask task,
        bool dryRun,
        CancellationToken cancellationToken
    )
    {
        AccessImpactOperationDto Failed(
            string message,
            Connector? currentConnector = null
        )
        {
            return new(
            "ResolveOrLinkExternalAccount",
            null,
            string.Empty,
            "Identidad externa",
            account.Id,
            account.Username,
            currentConnector?.Id ?? task.ConnectorId,
            currentConnector?.Code ?? string.Empty,
            currentConnector?.TechnicalConnection.Type ?? string.Empty,
            Planned: false,
            Executed: false,
            Verified: false,
            DryRun: dryRun,
            Status: "Failed",
            Message: message,
            RenderedCommand: string.Empty,
            InternalAccessRemediationTaskId: task.Id,
            EvidenceReference: string.Empty,
            FailureCode: AccessRemediationFailureCodes.IdentityConfigurationMissing)
            { RetryEvidence = (PreviousExecutionEvidence(task.ResultSummary)
                ?? new AccessRetryEvidence(1, false, false, false, null)) with { TransientFailure = false } };
        }

        var explicitSynchronization = await ExplicitAccessSynchronizationAuthority.FindAsync(_db, task, cancellationToken);
        if (explicitSynchronization is null
            && await ExplicitAccessSynchronizationAuthority.HasOriginAsync(_db, task, cancellationToken))
            return [Failed("El destino de identidad dejó de coincidir con el alcance autorizado de la sincronización.")];
        if (!task.ConnectorId.HasValue || !task.AccountTechnicalConnectionId.HasValue
            || !task.ApplicationConnectorAccountRecipientId.HasValue && explicitSynchronization is null)
        {
            return [Failed("La tarea no identifica de forma completa la Aplicación, el Conector y la relación Cuenta-Conector.")];
        }

        var connector = await _db.Connectors.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == task.ConnectorId.Value, cancellationToken);
        if (connector is null)
        {
            return [Failed("El Conector indicado por la tarea no existe o fue eliminado.")];
        }

        var relation = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.Id == task.AccountTechnicalConnectionId.Value
                                      && x.AccountId == account.Id
                                      && x.ConnectorId == connector.Id, cancellationToken);
        if (relation is null)
        {
            return [Failed("La relación Cuenta-Conector indicada por la tarea no coincide con la Cuenta y el Conector.", connector)];
        }

        var applicationConnectorAccountRecipient = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.AccountTechnicalConnection)
            .Include(x => x.BusinessApplicationConnector)
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.Id == task.ApplicationConnectorAccountRecipientId
                                      && x.AccountTechnicalConnectionId == relation.Id
                                      && x.AccountTechnicalConnection.AccountId == account.Id
                                      && x.BusinessApplicationConnector.ConnectorId == connector.Id, cancellationToken);
        if (applicationConnectorAccountRecipient is null && (task.ApplicationConnectorAccountRecipientId.HasValue || explicitSynchronization is null)
            || applicationConnectorAccountRecipient is not null && task.BusinessApplicationId.HasValue
                && applicationConnectorAccountRecipient.BusinessApplicationConnector.BusinessApplicationId != task.BusinessApplicationId.Value)
        {
            return [Failed("El receptor Aplicación-Conector indicado por la tarea no coincide con la Cuenta.", connector)];
        }

        var applicationId = applicationConnectorAccountRecipient?.BusinessApplicationConnector.BusinessApplicationId
            ?? explicitSynchronization!.Value.Target.BusinessApplicationId;
        var payload = await BuildPayloadAsync(person, account, null, null, connector, null, "ResolveOrLink", cancellationToken);
        RestoreRetryHistory(payload, task.ResultSummary);
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == applicationId, cancellationToken);
        payload["applicationCode"] = application?.Code ?? string.Empty;
        payload["applicationName"] = application?.Name ?? string.Empty;
        payload["correlationId"] = task.PublicId.ToString("D");

        if (dryRun)
        {
            var current = await LoadExternalAccountContextAsync(account, connector, cancellationToken);
            ApplyExternalAccountContext(payload, current);
            return [new AccessImpactOperationDto(
                "ResolveOrLinkExternalAccount", null, string.Empty, "Identidad externa", account.Id, account.Username,
                connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: true, Executed: false, Verified: current.CanOperate, DryRun: true,
                Status: current.CanOperate ? "Verified" : "PendingExecution",
                Message: current.CanOperate
                    ? "La Cuenta ya tiene una identidad externa verificada."
                    : "Se planificó resolver y vincular una Cuenta externa existente. SATAxis no creará la Cuenta física.",
                RenderedCommand: string.Empty, InternalAccessRemediationTaskId: task.Id, EvidenceReference: string.Empty)];
        }

        var identity = await ResolveExternalAccountAsync(
            account, connector, applicationId,
            payload, cancellationToken, relation.Id, forceFreshObservation: true,
            preserveIdentityOnObservationFailure: false);
        ApplyExternalAccountContext(payload, identity);
        var verified = identity.CanOperate;
        var message = identity.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NotFound
            ? $"{identity.Message} SATAxis no creó la Cuenta física. Corrija la identidad o su vinculación y reintente manualmente."
            : identity.Message;
        return [new AccessImpactOperationDto(
            "ResolveOrLinkExternalAccount", null, string.Empty, "Identidad externa", account.Id, account.Username,
            connector.Id, connector.Code, connector.TechnicalConnection.Type,
            Planned: false, Executed: true, Verified: verified, DryRun: false,
            Status: verified ? "Verified" : "Failed",
            Message: message,
            RenderedCommand: string.Empty, InternalAccessRemediationTaskId: task.Id,
            EvidenceReference: verified ? $"IDENTITY-{account.PublicId:D}-{connector.PublicId:D}" : string.Empty,
            FailureCode: verified ? null : AccessRemediationFailureCodes.ForIdentity(identity.ResolutionStatus))
            // Resolver y vincular sólo consulta la identidad externa. No provisiona
            // Cuentas ni escribe accesos, incluso cuando falla la consulta.
            { RetryEvidence = BuildRetryEvidence(PlatformExecutionResult.Failed(message)
                with { Retryable = identity.TransientFailure }, payload) }];
    }

    private async Task<IReadOnlyList<AccessImpactOperationDto>> ExecuteGovernedApplicationConnectorAccountRecipientSynchronizationAsync(
        Person person,
        Account account,
        AccessRemediationTask task,
        bool dryRun,
        CancellationToken cancellationToken,
        ExecutionQueueEvidenceContext? queueEvidenceContext = null,
        bool observationOnly = false,
        bool closureVerification = false
    )
    {
        var singleTarget = observationOnly || closureVerification;
        var closureBatch = closureVerification && !task.TechnicalRoleId.HasValue && !task.TechnicalPermissionId.HasValue;
        AccessImpactOperationDto Result(
            TechnicalPermission? permission,
            Connector? connector,
            bool isVerified,
            string status,
            string message,
            string renderedCommand = "",
            bool? executed = null,
            string? failureCode = null
        )
        {
            return new(
                "QueryTechnicalPermission",
                null,
                permission?.Code ?? string.Empty,
                permission?.Name ?? "Sincronización de Aplicación",
                account.Id,
                account.Username,
                connector?.Id,
                connector?.Code ?? string.Empty,
                connector?.TechnicalConnection.Type ?? string.Empty,
                Planned: dryRun,
                Executed: executed ?? false,
                Verified: isVerified,
                DryRun: dryRun,
                Status: status,
                Message: message,
                RenderedCommand: renderedCommand,
                InternalAccessRemediationTaskId: task.Id,
                EvidenceReference: string.Empty,
                FailureCode: status == "Failed" ? failureCode ?? AccessRemediationFailureCodes.ObservationFailed : null);
        }

        AccessImpactOperationDto RoleResult(
            TechnicalRole? role,
            Connector? connector,
            bool isVerified,
            string status,
            string message,
            string renderedCommand = "",
            bool? executed = null,
            string? failureCode = null
        )
        {
            return new(
                "QueryTechnicalRole",
                role?.Id,
                role?.Code ?? string.Empty,
                role?.Name ?? "Sincronización de Aplicación",
                account.Id,
                account.Username,
                connector?.Id,
                connector?.Code ?? string.Empty,
                connector?.TechnicalConnection.Type ?? string.Empty,
                Planned: dryRun,
                Executed: executed ?? false,
                Verified: isVerified,
                DryRun: dryRun,
                Status: status,
                Message: message,
                RenderedCommand: renderedCommand,
                InternalAccessRemediationTaskId: task.Id,
                EvidenceReference: string.Empty,
                FailureCode: status == "Failed" ? failureCode ?? AccessRemediationFailureCodes.ObservationFailed : null);
        }

        if (!task.BusinessApplicationId.HasValue)
        {
            return [Result(null, null, false, "Failed", "La tarea no identifica la Aplicación que debe consultarse.")];
        }
        if (!observationOnly && _applicationConnectorAccountRecipientAccess is null)
        {
            return [Result(null, null, false, "Failed", "El servicio de acceso Cuenta-Aplicación no está disponible en el Worker.")];
        }

        var applicationConnectorAccountRecipient = task.ApplicationConnectorAccountRecipientId.HasValue
            ? await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .Include(x => x.AccountTechnicalConnection)
                .Include(x => x.BusinessApplicationConnector)
                .FirstOrDefaultAsync(x => !x.IsDeleted
                    && x.Id == task.ApplicationConnectorAccountRecipientId.Value
                    && x.AccountTechnicalConnection.AccountId == account.Id
                    && x.BusinessApplicationConnector.BusinessApplicationId == task.BusinessApplicationId.Value
                    && (!task.ConnectorId.HasValue || x.BusinessApplicationConnector.ConnectorId == task.ConnectorId.Value),
                    cancellationToken)
            : null;
        var explicitSynchronization = singleTarget ? null
            : await ExplicitAccessSynchronizationAuthority.FindAsync(_db, task, cancellationToken);
        if (applicationConnectorAccountRecipient is null && (task.ApplicationConnectorAccountRecipientId.HasValue
            || (observationOnly
                ? !await ObservedAccessRevocationAuthority.IsValidAsync(_db, task, cancellationToken)
                : explicitSynchronization is null)))
        {
            return [Result(null, null, false, "Failed", "La relación Cuenta-Aplicación indicada por la tarea ya no está activa.")];
        }
        var targetApplicationId = applicationConnectorAccountRecipient?.BusinessApplicationConnector.BusinessApplicationId
            ?? task.BusinessApplicationId.Value;
        var targetConnectorId = applicationConnectorAccountRecipient?.BusinessApplicationConnector.ConnectorId
            ?? task.ConnectorId!.Value;
        var targetAccountTechnicalConnectionId = applicationConnectorAccountRecipient?.AccountTechnicalConnectionId
            ?? task.AccountTechnicalConnectionId!.Value;

        async Task<bool> ClosureStillRequiredAsync() => !closureVerification
            || (await RecipientRetentionPolicyResolver.ReadAsync(_db, targetConnectorId, cancellationToken)).CanRetire;
        AccessImpactOperationDto ClosureCancelled() => Result(null, null, false, AccessRemediationStatuses.Cancelled,
            "La consulta de cierre fue cancelada porque la regla vigente conserva el vínculo o no puede validarse.");
        if (!await ClosureStillRequiredAsync()) return [ClosureCancelled()];

        PolicyAccessReconciliationScope? causalScope = null;
        long? synchronizationOriginId = null;
        ExecutionQueueItem? synchronizationOrigin = null;
        if (!singleTarget || closureBatch)
        {
            try
            {
                var scopeReader = new PolicyAccessReconciliationExecutionScopeService(_db);
                causalScope = closureBatch
                    ? await scopeReader.ReadRecipientClosureScopeAsync(task, person.Id, cancellationToken)
                    : await scopeReader.ReadTaskScopeAsync(task, person.Id, cancellationToken);
                if (explicitSynchronization is null
                    && await ExplicitAccessSynchronizationAuthority.HasOriginAsync(_db, task, cancellationToken))
                    return [Result(null, null, false, "Failed",
                        "El destino dejó de coincidir con el alcance autorizado de la sincronización.")];
                var synchronizationQueue = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id
                        && x.JobType == ExecutionQueueTypes.AccessRemediationExecution && x.Status == ExecutionQueueStatuses.Running)
                    .OrderByDescending(x => x.Id).FirstOrDefaultAsync(cancellationToken);
                if (synchronizationQueue is not null)
                {
                    synchronizationOrigin = synchronizationQueue;
                    synchronizationOriginId = synchronizationQueue.Id;
                    var savedScope = PolicyAccessReconciliationCheckpoint.Read(synchronizationQueue.ResultJson);
                    if (savedScope is not null)
                    {
                        if (savedScope.EntityType != synchronizationQueue.EntityType || savedScope.EntityId != synchronizationQueue.EntityId
                            || !savedScope.PersonScopes.TryGetValue(person.Id, out causalScope))
                            throw new InvalidOperationException("La sincronización no coincide con su alcance persistido.");
                    }
                    else if (causalScope is not null)
                    {
                        causalScope = await ExecutionQueueReconciliationCheckpoint.CaptureAsync(_db,
                            synchronizationQueue, person.Id, causalScope, cancellationToken);
                    }
                }
            }
            catch (InvalidOperationException ex)
            {
                return [Result(null, null, false, "Failed", ex.Message)];
            }
        }

        var roles = await (
            from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                on role.ConnectorId equals connector.Id
            where (!role.IsDeleted || closureVerification) && !connector.IsDeleted
                  && (!singleTarget || closureBatch || role.Id == task.TechnicalRoleId)
                  && (causalScope == null || causalScope.TechnicalRoleIds.Contains(role.Id))
                  && role.BusinessApplicationId == targetApplicationId
                  && role.ConnectorId == targetConnectorId
                  && connector.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId
                  && role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                  && role.TechnicalAccessResourceId.HasValue
                  && (ActiveStatuses.Contains(role.Status) || closureVerification
                      || observationOnly && task.RemediationType.EndsWith("Revoke")
                      || causalScope != null && (causalScope.RemovedTechnicalRoleIds ?? Array.Empty<long>()).Contains(role.Id))
                  && ActiveStatuses.Contains(connector.Status)
            orderby role.Id
            select role).ToListAsync(cancellationToken);
        var permissions = await (
            from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                on permission.ConnectorId equals connector.Id
            where (!permission.IsDeleted || closureVerification) && !connector.IsDeleted
                  && (!singleTarget || closureBatch || permission.Id == task.TechnicalPermissionId)
                  && (causalScope == null || causalScope.TechnicalPermissionIds.Contains(permission.Id))
                  && permission.BusinessApplicationId == targetApplicationId
                  && permission.ConnectorId == targetConnectorId
                  && connector.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId
                  && (ActiveStatuses.Contains(permission.Status) || closureVerification
                      || observationOnly && task.RemediationType.EndsWith("Revoke")
                      || causalScope != null && (causalScope.RemovedTechnicalPermissionIds ?? Array.Empty<long>()).Contains(permission.Id))
                  && ActiveStatuses.Contains(connector.Status)
            orderby permission.Id
            select permission).ToListAsync(cancellationToken);
        if (!singleTarget && causalScope is null && synchronizationOriginId.HasValue)
        {
            causalScope = new([], roles.Select(x => x.Id).ToArray(), permissions.Select(x => x.Id).ToArray(),
                ReconcileRemovedTargets: true, AccountIds: [account.Id],
                GrantTechnicalRoleIds: roles.Select(x => x.Id).ToArray(),
                GrantTechnicalPermissionIds: permissions.Select(x => x.Id).ToArray());
            causalScope = await ExecutionQueueReconciliationCheckpoint.CaptureAsync(_db,
                synchronizationOrigin!, person.Id, causalScope, cancellationToken);
        }
        if (closureBatch && (causalScope is null
            || roles.Count != causalScope.TechnicalRoleIds.Distinct().Count()
            || permissions.Count != causalScope.TechnicalPermissionIds.Distinct().Count()))
            return [Result(null, null, false, "Failed", "Los destinos de la consulta de cierre ya no coinciden con su alcance autorizado.")];
        if (singleTarget && !closureBatch && roles.Count + permissions.Count != 1)
            return [Result(null, null, false, "Failed", "El acceso técnico original no tiene un objetivo físico activo y único en el Conector actual.")];
        var operations = new List<AccessImpactOperationDto>();
        var presentRoleCount = 0;
        var absentRoleCount = 0;
        var presentPermissionCount = 0;
        var absentPermissionCount = 0;

        // La identidad pertenece a la Cuenta y al Conector, no a cada permiso.
        // El alcance es esta invocación: un reintento manual vuelve a consultar.
        var identities = new Dictionary<long, ExternalAccountContext>();
        var hasOriginIdentityResolution = await (from origin in _db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            join queue in _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters() on origin.ExecutionQueueItemId equals queue.Id
            join dependency in _db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters() on queue.Id equals dependency.ExecutionQueueItemId
            join identityTask in _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters() on dependency.AccessRemediationTaskId equals identityTask.Id
            where !origin.IsDeleted && !queue.IsDeleted && !dependency.IsDeleted && !identityTask.IsDeleted
                && origin.AccessRemediationTaskId == task.Id
                && queue.RequestSource == ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource
                && identityTask.RemediationType == "GovernedAccountResolveOrLink"
                && identityTask.AccountTechnicalConnectionId == targetAccountTechnicalConnectionId
            select identityTask.Id).AnyAsync(cancellationToken);
        async Task<ExternalAccountContext> ResolveSynchronizationIdentityAsync(
            Connector connector, Dictionary<string, string> payload)
        {
            if (identities.TryGetValue(connector.Id, out var identity)) return identity;
            identity = singleTarget || hasOriginIdentityResolution
                ? await LoadExternalAccountContextAsync(account, connector, cancellationToken,
                    targetAccountTechnicalConnectionId)
                : await ResolveExternalAccountAsync(account, connector,
                    targetApplicationId,
                    payload, cancellationToken, targetAccountTechnicalConnectionId, forceFreshObservation: true,
                    preserveIdentityOnObservationFailure: false);
            identities.Add(connector.Id, identity);
            return identity;
        }

        foreach (var role in roles)
        {
            if (!await ClosureStillRequiredAsync()) return operations.Append(ClosureCancelled()).ToArray();
            var connector = await _db.Connectors.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => !x.IsDeleted
                                          && x.Id == role.ConnectorId
                                          && x.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId,
                    cancellationToken);
            if (connector is null)
            {
                operations.Add(RoleResult(role, null, false, "Failed",
                    "El Rol Técnico no tiene un Conector activo de la misma Plataforma que la Cuenta."));
                continue;
            }

            var applicationConnectorEnabled = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted
                               && x.BusinessApplicationId == targetApplicationId
                               && x.ConnectorId == targetConnectorId
                               && x.ConnectorId == connector.Id, cancellationToken);
            if (!applicationConnectorEnabled)
            {
                operations.Add(RoleResult(role, connector, false, "Failed",
                    "El Conector del Rol Técnico no está habilitado para la Aplicación."));
                continue;
            }

            var configuredOperations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Status == "Active" && x.TechnicalRoleId == role.Id)
                .ToListAsync(cancellationToken);
            var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.ConnectorId == connector.Id)
                .ToListAsync(cancellationToken);
            var queryCommand = BuildRuntimeCommand(
                role,
                configuredOperations,
                TechnicalPermissionOperationTypes.Query,
                connector,
                connectorOperations);
            var automaticQuery = queryCommand.ExecutionMode.Equals(
                                     TechnicalPermissionExecutionModes.Automatic,
                                     StringComparison.OrdinalIgnoreCase)
                                 && HasProductivePermissionImplementation(
                                     connector,
                                     queryCommand,
                                     TechnicalPermissionOperationTypes.Query);
            if (!automaticQuery)
            {
                operations.Add(RoleResult(role, connector, false, "Failed",
                    "El Rol Técnico no tiene una operación Query automática y productiva para consultar su estado físico."));
                continue;
            }

            var payload = await BuildPayloadAsync(
                person,
                account,
                role,
                null,
                connector,
                queryCommand,
                TechnicalPermissionOperationTypes.Query,
                cancellationToken);
            payload["correlationId"] = task.PublicId.ToString("D");
            var identity = await ResolveSynchronizationIdentityAsync(connector, payload);
            ApplyExternalAccountContext(payload, identity);
            if (!identity.CanOperate)
            {
                operations.Add(RoleResult(role, connector, false, "Failed", identity.Message,
                    failureCode: AccessRemediationFailureCodes.ForIdentity(identity.ResolutionStatus)));
                continue;
            }

            var rendered = RenderTemplate(
                SelectTemplate(queryCommand, TechnicalPermissionOperationTypes.Query, connector),
                payload);
            var safeRendered = RedactSensitivePayloadValues(rendered, payload);
            if (dryRun)
            {
                operations.Add(RoleResult(role, connector, true, AccessRemediationStatuses.Verified,
                    "Se validó que el Rol Técnico puede consultarse mediante el Worker.", safeRendered));
                continue;
            }

            if (!await ClosureStillRequiredAsync()) return operations.Append(ClosureCancelled()).ToArray();
            var observationStartedAt = DateTimeOffset.UtcNow;
            var queryResult = await ExecutePlatformWithRetryAsync(
                connector,
                role,
                null,
                account,
                queryCommand,
                TechnicalPermissionOperationTypes.Query,
                payload,
                rendered,
                shouldExecute: true,
                dryRun: false,
                cancellationToken, evidenceTarget: new(person, task.Id, queueEvidenceContext));
            queryResult = RedactSensitiveExecutionResult(queryResult, payload);
            await WritePlatformEvidenceAsync(
                person,
                account,
                role,
                null,
                connector,
                queryCommand,
                TechnicalPermissionOperationTypes.Query,
                payload,
                rendered,
                queryResult,
                task.Id,
                cancellationToken, queueContext: queueEvidenceContext);
            if (!queryResult.Verified || closureVerification && !queryResult.Executed && !queryResult.ObservationPerformed)
            {
                operations.Add(RoleResult(role, connector, false, "Failed",
                    "No se pudo consultar el estado físico del Rol Técnico. " + queryResult.Message,
                    safeRendered, executed: queryResult.Executed));
                continue;
            }
            if (!TryReadObservedPermissionState(queryResult.StructuredOutputJson, out var rolePresent, out var stateError))
            {
                operations.Add(RoleResult(role, connector, false, "Failed", stateError, safeRendered, executed: queryResult.Executed));
                continue;
            }

            if (!observationOnly)
            {
                await using var accountProjectionLock = await AccountAccessProjectionLock.AcquireAsync(
                    _db, account.Id, cancellationToken);
                await _assignmentState.RecordObservedRoleStateAsync(
                    account.Id,
                    role.Id,
                    rolePresent,
                    TechnicalAccessAssignmentSourceContext.Observation(
                        TechnicalAccessAssignmentSourceTypes.Connector,
                        connector.PublicId.ToString("D"),
                        $"Conector: {connector.Name}",
                        "Consulta física de la Aplicación.",
                        task.PublicId,
                        task.EvidenceReference),
                    cancellationToken,
                    observationStartedAt);
                await _db.SaveChangesAsync(cancellationToken);
            }
            if (rolePresent)
            {
                presentRoleCount++;
            }
            else absentRoleCount++;
            operations.Add(RoleResult(
                role,
                connector,
                true,
                AccessRemediationStatuses.Verified,
                rolePresent
                    ? "La plataforma confirmó que el Rol Técnico está presente."
                    : "La plataforma confirmó que el Rol Técnico está ausente.",
                safeRendered, executed: queryResult.Executed) with { ObservedAccessPresent = rolePresent });
        }

        foreach (var permission in permissions)
        {
            if (!await ClosureStillRequiredAsync()) return operations.Append(ClosureCancelled()).ToArray();
            var connector = await _db.Connectors.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => !x.IsDeleted
                                          && x.Id == permission.ConnectorId
                                          && x.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId,
                    cancellationToken);
            if (connector is null)
            {
                operations.Add(Result(permission, null, false, "Failed",
                    "El Permiso Técnico no tiene un Conector activo de la misma Plataforma que la Cuenta."));
                continue;
            }

            var applicationConnectorEnabled = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted
                               && x.BusinessApplicationId == targetApplicationId
                               && x.ConnectorId == targetConnectorId
                               && x.ConnectorId == connector.Id, cancellationToken);
            if (!applicationConnectorEnabled)
            {
                operations.Add(Result(permission, connector, false, "Failed",
                    "El Conector del Permiso Técnico no está habilitado para la Aplicación."));
                continue;
            }

            var configuredOperations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Status == "Active" && x.TechnicalPermissionId == permission.Id)
                .ToListAsync(cancellationToken);
            var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                    && x.ConnectorId == connector.Id)
                .ToListAsync(cancellationToken);
            var queryCommand = BuildRuntimeCommand(
                permission,
                configuredOperations,
                TechnicalPermissionOperationTypes.Query,
                connector,
                connectorOperations);
            var automaticQuery = queryCommand is not null
                                 && (queryCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                     || queryCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.InheritConnector, StringComparison.OrdinalIgnoreCase))
                                 && HasProductivePermissionImplementation(
                                     connector,
                                     queryCommand,
                                     TechnicalPermissionOperationTypes.Query);
            if (!automaticQuery || queryCommand is null)
            {
                operations.Add(Result(permission, connector, false, "Failed",
                    "El Permiso Técnico no tiene una operación Query automática y productiva para consultar su estado físico."));
                continue;
            }

            var payload = await BuildPayloadAsync(
                person,
                account,
                null,
                permission,
                connector,
                queryCommand,
                TechnicalPermissionOperationTypes.Query,
                cancellationToken);
            payload["correlationId"] = task.PublicId.ToString("D");
            var identity = await ResolveSynchronizationIdentityAsync(connector, payload);
            ApplyExternalAccountContext(payload, identity);
            if (!identity.CanOperate)
            {
                operations.Add(Result(permission, connector, false, "Failed", identity.Message,
                    failureCode: AccessRemediationFailureCodes.ForIdentity(identity.ResolutionStatus)));
                continue;
            }

            var rendered = RenderTemplate(
                SelectTemplate(queryCommand, TechnicalPermissionOperationTypes.Query, connector),
                payload);
            var safeRendered = RedactSensitivePayloadValues(rendered, payload);
            if (dryRun)
            {
                operations.Add(Result(permission, connector, true, AccessRemediationStatuses.Verified,
                    "Se validó que el Permiso Técnico puede consultarse mediante el Worker.", safeRendered));
                continue;
            }

            if (!await ClosureStillRequiredAsync()) return operations.Append(ClosureCancelled()).ToArray();
            var observationStartedAt = DateTimeOffset.UtcNow;
            var queryResult = await ExecutePlatformWithRetryAsync(
                connector,
                null,
                permission,
                account,
                queryCommand,
                TechnicalPermissionOperationTypes.Query,
                payload,
                rendered,
                shouldExecute: true,
                dryRun: false,
                cancellationToken, evidenceTarget: new(person, task.Id, queueEvidenceContext));
            queryResult = RedactSensitiveExecutionResult(queryResult, payload);
            await WritePlatformEvidenceAsync(
                person,
                account,
                null,
                permission,
                connector,
                queryCommand,
                TechnicalPermissionOperationTypes.Query,
                payload,
                rendered,
                queryResult,
                task.Id,
                cancellationToken, queueContext: queueEvidenceContext);
            if (!queryResult.Verified || closureVerification && !queryResult.Executed && !queryResult.ObservationPerformed)
            {
                operations.Add(Result(permission, connector, false, "Failed",
                    "No se pudo consultar el estado físico del Permiso Técnico. " + queryResult.Message,
                    safeRendered, executed: queryResult.Executed));
                continue;
            }
            if (!TryReadObservedPermissionState(queryResult.StructuredOutputJson, out var permissionPresent, out var stateError))
            {
                operations.Add(Result(permission, connector, false, "Failed", stateError, safeRendered, executed: queryResult.Executed));
                continue;
            }

            if (!observationOnly)
            {
                await using var accountProjectionLock = await AccountAccessProjectionLock.AcquireAsync(
                    _db, account.Id, cancellationToken);
                await _assignmentState.RecordObservedPermissionStateAsync(
                    account.Id,
                    permission.Id,
                    permissionPresent,
                    TechnicalAccessAssignmentSourceContext.Observation(
                        TechnicalAccessAssignmentSourceTypes.Connector,
                        connector.PublicId.ToString("D"),
                        $"Conector: {connector.Name}",
                        "Consulta física de la Aplicación.",
                        task.PublicId,
                        task.EvidenceReference),
                    cancellationToken,
                    observationStartedAt);
                await _db.SaveChangesAsync(cancellationToken);
            }
            if (permissionPresent)
            {
                presentPermissionCount++;
            }
            else absentPermissionCount++;
            operations.Add(Result(
                permission,
                connector,
                true,
                AccessRemediationStatuses.Verified,
                permissionPresent
                    ? "La plataforma confirmó que el Permiso Técnico está presente."
                    : "La plataforma confirmó que el Permiso Técnico está ausente.",
                safeRendered, executed: queryResult.Executed) with { ObservedAccessPresent = permissionPresent });
        }

        if (operations.Any(x => x.Status.Equals("Failed", StringComparison.OrdinalIgnoreCase)))
        {
            return operations;
        }

        if (singleTarget) return operations;

        if (dryRun)
        {
            return operations.Count > 0
                ? operations
                : [Result(null, null, true, AccessRemediationStatuses.Verified,
                    "La Aplicación no tiene Roles ni Permisos Técnicos físicos activos para consultar.")];
        }

        var synchronizationReason = task.Justification ?? task.Comment ?? "Sincronización física de la Aplicación";
        var synchronizationReasonContext = string.Equals(task.Justification?.Trim(),
            synchronizationReason.Trim(), StringComparison.Ordinal)
            ? OperationReasonContextStorage.Read(task.OperationReasonContextJson) : null;
        var completed = applicationConnectorAccountRecipient is null
            ? new ApplicationConnectorAccountRecipientPlatformSynchronizationResult(
                roles.Count, presentRoleCount, absentRoleCount, permissions.Count, presentPermissionCount, absentPermissionCount,
                await _applicationConnectorAccountRecipientAccess!.CompleteUnlinkedPlatformSynchronizationByInternalIdAsync(task.Id, cancellationToken))
            : await _applicationConnectorAccountRecipientAccess!.CompletePlatformSynchronizationByInternalIdsAsync(
            person.Id,
            applicationConnectorAccountRecipient.Id,
            synchronizationReason,
            roles.Count,
            presentRoleCount,
            absentRoleCount,
            permissions.Count,
            presentPermissionCount,
            absentPermissionCount,
            cancellationToken,
            causalScope,
            synchronizationOriginId,
            synchronizationReasonContext);
        if (completed is null)
        {
            return [.. operations, Result(null, null, false, "Failed",
                "La relación Cuenta-Aplicación dejó de estar disponible antes de calcular las diferencias.")];
        }

        operations.Add(Result(
            null,
            null,
            true,
            AccessRemediationStatuses.Verified,
            $"Sincronización física completada. Roles consultados: {completed.QueriedRoleCount}; presentes: {completed.PresentRoleCount}; ausentes: {completed.AbsentRoleCount}. Permisos consultados: {completed.QueriedPermissionCount}; presentes: {completed.PresentPermissionCount}; ausentes: {completed.AbsentPermissionCount}. Tareas Grant/Revoke generadas: {completed.GeneratedTaskCount}."));
        return operations;
    }

    private async Task<IReadOnlyList<AccessImpactOperationDto>> ApplyRoleAsync(
        Person? person,
        TechnicalRole role,
        string operation,
        AccessImpactRequest request,
        string source,
        string? reason,
        AccessRemediationTask? existingTask,
        CancellationToken cancellationToken,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>? assignmentSources = null
    )
    {
        if (person is null)
        {
            return [Skipped(operation, role, null, null, "El Rol Técnico no tiene una Identidad sobre la cual resolver sus Permisos Técnicos.")];
        }

        var plan = await LoadTechnicalRoleExecutionPlanAsync(role, operation, cancellationToken);
        var rootTarget = plan.Resolution.Targets.FirstOrDefault(x =>
            x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole && x.TargetId == role.Id);
        if (existingTask is not null)
        {
            if (rootTarget is null)
            {
                return [new AccessImpactOperationDto(
                    operation + "TechnicalRole", role.Id, role.Code, role.Name,
                    existingTask.AccountId, string.Empty, existingTask.ConnectorId, string.Empty, string.Empty,
                    Planned: false, Executed: false, Verified: false, DryRun: request.DryRun,
                    Status: AccessRemediationStatuses.Cancelled,
                    Message: "La tarea fue cancelada porque el Rol Técnico ya no es un objetivo físico de esta operación.",
                    RenderedCommand: string.Empty, InternalAccessRemediationTaskId: existingTask.Id, EvidenceReference: string.Empty)];
            }

            return await ApplyDirectRoleAsync(
                person,
                role,
                request,
                source,
                operation,
                plan.Resolution,
                rootTarget,
                cancellationToken,
                existingTask,
                assignmentSources);
        }

        var results = new List<AccessImpactOperationDto>();
        foreach (var target in plan.Resolution.Targets)
        {
            var targetSource = $"{source} · Rol solicitado {role.Code} · Resolución {plan.Resolution.ResolutionFingerprint}";
            if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                && plan.Roles.TryGetValue(target.TargetId, out var targetRole))
            {
                results.AddRange(await ApplyDirectRoleAsync(
                    person,
                    targetRole,
                    request,
                    targetSource,
                    operation,
                    plan.Resolution,
                    target,
                    cancellationToken,
                    assignmentSources: assignmentSources));
                continue;
            }

            if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                && plan.Permissions.TryGetValue(target.TargetId, out var permission))
            {
                var permissionResults = await ApplyDirectPermissionAsync(
                    person,
                    permission,
                    request,
                    targetSource,
                    operation,
                    cancellationToken,
                    roleResolution: plan.Resolution,
                    resolvedTarget: target,
                    assignmentSources: assignmentSources);
                results.AddRange(permissionResults.Select(item => item with
                {
                    InternalTechnicalRoleId = role.Id,
                    RoleCode = role.Code,
                    RoleName = role.Name
                }));
            }
        }

        if (results.Count == 0)
        {
            results.Add(Skipped(
                operation,
                role,
                null,
                null,
                plan.Resolution.Warnings.FirstOrDefault()
                ?? "El Rol Técnico no contiene objetivos ejecutables para la operación solicitada."));
        }
        return results;
    }

    private async Task<IReadOnlyList<AccessImpactOperationDto>> ApplyDirectRoleAsync(
        Person person,
        TechnicalRole role,
        AccessImpactRequest request,
        string source,
        string operation,
        TechnicalRoleResolution resolution,
        TechnicalRoleResolvedTarget resolvedTarget,
        CancellationToken cancellationToken,
        AccessRemediationTask? existingTask = null,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>? assignmentSources = null,
        Action? onExternalMutation = null,
        Action<AccessRemediationCompletion>? onCompletion = null
    )
    {
        var normalizedOperation = NormalizeOperation(operation);
        if (TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
            != TechnicalRoleMaterializationModes.PlatformEntitlement
            || !role.TechnicalAccessResourceId.HasValue)
        {
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                existingTask?.AccountId, string.Empty, existingTask?.ConnectorId, string.Empty, string.Empty,
                Planned: false, Executed: false, Verified: false, DryRun: request.DryRun,
                Status: "Failed",
                Message: "El Rol Técnico no representa un acceso físico con Recurso Técnico propio.",
                RenderedCommand: string.Empty, InternalAccessRemediationTaskId: existingTask?.Id, EvidenceReference: string.Empty)];
        }

        var connector = await _db.Connectors.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == role.ConnectorId, cancellationToken);
        if (connector is null)
        {
            return [Skipped(operation, role, null, null, "El Rol Técnico no tiene un Conector operativo.")];
        }
        if (existingTask?.ConnectorId is long taskConnectorId && taskConnectorId != connector.Id)
        {
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                existingTask.AccountId, string.Empty, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: false, Executed: false, Verified: false, DryRun: request.DryRun,
                Status: "Failed", Message: "La tarea gobernada no coincide con el Conector actual del Rol Técnico.",
                RenderedCommand: string.Empty, InternalAccessRemediationTaskId: existingTask.Id, EvidenceReference: string.Empty)];
        }

        var configuredOperations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active" && x.TechnicalRoleId == role.Id)
            .OrderBy(x => x.OperationType)
            .ToListAsync(cancellationToken);
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.ConnectorId == connector.Id)
            .ToListAsync(cancellationToken);
        var command = BuildRuntimeCommand(role, configuredOperations, normalizedOperation, connector, connectorOperations);
        var queryCommand = BuildRuntimeCommand(role, configuredOperations, TechnicalPermissionOperationTypes.Query, connector, connectorOperations);
        var verificationCommand = BuildRuntimeCommand(role, configuredOperations, TechnicalPermissionOperationTypes.Verify, connector, connectorOperations);
        var rollbackCommand = BuildRuntimeCommand(role, configuredOperations, TechnicalPermissionOperationTypes.Rollback, connector, connectorOperations);

        var account = existingTask?.AccountId is long existingAccountId
            ? await _db.Accounts.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == existingAccountId && !x.IsDeleted, cancellationToken)
            : await AccessImpactAccountResolver.ResolveForRoleAsync(
                _db,
                person,
                role,
                connector,
                cancellationToken
            );
        if (account is null)
        {
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                null, string.Empty, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: true, Executed: false, Verified: false, DryRun: true, Status: "Skipped",
                Message: "La Identidad no tiene una Cuenta vinculada a la Plataforma Técnica y Aplicación del Rol; no se utilizó una Cuenta de otra plataforma.",
                RenderedCommand: string.Empty, InternalAccessRemediationTaskId: existingTask?.Id, EvidenceReference: string.Empty)];
        }
        if (normalizedOperation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase)
            && assignmentSources is { Count: > 0 })
        {
            var decision = await _assignmentState.EvaluateRoleRevocationAsync(
                account.Id,
                role.Id,
                assignmentSources,
                cancellationToken);
            if (!decision.PhysicalRevokeRequired)
            {
                if (request.Execute && !request.DryRun)
                {
                    await _assignmentState.CloseRoleJustificationAsync(
                        account.Id,
                        role.Id,
                        assignmentSources,
                        request.Reason,
                        cancellationToken);
                }
                var remainingSources = string.Join(", ", decision.OtherActiveSourceNames);
                return [new AccessImpactOperationDto(
                    operation + "TechnicalRole", role.Id, role.Code, role.Name,
                    account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                    Planned: false, Executed: false, Verified: false, DryRun: request.DryRun,
                    Status: "Skipped",
                    Message: $"No se revocó físicamente el Rol Técnico porque conserva {decision.OtherActiveJustificationCount} fuente(s) justificante(s) vigente(s): {remainingSources}.",
                    RenderedCommand: string.Empty, InternalAccessRemediationTaskId: existingTask?.Id, EvidenceReference: string.Empty)];
            }
        }
        if (!command.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase))
        {
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: false, Executed: false, Verified: false, DryRun: false, Status: "Skipped",
                Message: $"La operación {normalizedOperation} no está disponible para este Rol Técnico.",
                RenderedCommand: string.Empty, InternalAccessRemediationTaskId: existingTask?.Id, EvidenceReference: string.Empty)];
        }

        var automaticMode = command.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase);
        var hasProductiveImplementation = HasProductivePermissionImplementation(connector, command, normalizedOperation);
        var requiresIndependentVerification = RequiresIndependentPermissionVerification(connector);
        var hasProductiveQuery = requiresIndependentVerification
                                 && queryCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                 && HasProductivePermissionImplementation(connector, queryCommand, TechnicalPermissionOperationTypes.Query);
        var hasProductiveVerification = !requiresIndependentVerification
                                        || verificationCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                        && HasProductivePermissionImplementation(connector, verificationCommand, TechnicalPermissionOperationTypes.Verify);
        var hasProductiveRollback = requiresIndependentVerification
                                    && rollbackCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                    && HasProductivePermissionImplementation(connector, rollbackCommand, TechnicalPermissionOperationTypes.Rollback);
        var effectivePolicy = await ResolveRoleGovernancePolicyAsync(role.Id, resolution, normalizedOperation, cancellationToken);
        var currentJustification = existingTask?.Justification ?? request.Reason ?? string.Empty;
        var missingJustification = (existingTask?.RequiresJustification ?? effectivePolicy.RequiresJustification)
                                   && string.IsNullOrWhiteSpace(currentJustification);
        var missingApprovals = (existingTask?.RequiredApprovalCount ?? effectivePolicy.RequiredApprovalCount)
                               > (existingTask?.ApprovalCount ?? 0);
        var canExecute = request.Execute && !request.DryRun && automaticMode && hasProductiveImplementation
                         && (!requiresIndependentVerification || hasProductiveQuery)
                         && hasProductiveVerification && connector.SupportsRemediation && !connector.ReadOnlyMode
                         && !missingJustification && !missingApprovals;
        var task = existingTask ?? await CreateRoleTaskAsync(
            person,
            account,
            role,
            connector,
            command,
            hasProductiveQuery ? queryCommand : null,
            verificationCommand,
            rollbackCommand,
            requiresIndependentVerification,
            normalizedOperation,
            source,
            request.Reason,
            canExecute,
            effectivePolicy,
            request.IdempotencyKey,
            resolution,
            resolvedTarget,
            assignmentSources,
            request,
            cancellationToken);
        if (existingTask is null && await AccessRemediationTaskDefinitionWriter.IsReservedAsync(_db, task, cancellationToken))
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: true, Executed: false, Verified: false, DryRun: false, Status: task.Status,
                Message: "La tarea existente tiene una ejecución reservada o está en verificación; se conserva su definición y no se repite la operación.",
                RenderedCommand: string.Empty, InternalAccessRemediationTaskId: task.Id, EvidenceReference: task.EvidenceReference)];
        SupplyTaskJustification(task, request.Reason);
        missingJustification = task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification);
        missingApprovals = task.RequiredApprovalCount > task.ApprovalCount;
        var approvalIssue = await ReadContextualAccessBlockAsync(task, cancellationToken);
        if (missingJustification || missingApprovals || approvalIssue is not null)
        {
            task.Status = missingJustification || approvalIssue is not null ? AccessRemediationStatuses.Created : AccessRemediationStatuses.PendingApproval;
            task.ResultSummary = approvalIssue ?? (missingJustification
                ? $"La política {task.EffectiveGovernancePolicyName} requiere una justificación antes de ejecutar."
                : $"La política {task.EffectiveGovernancePolicyName} requiere {task.RequiredApprovalCount} aprobación(es); se registraron {task.ApprovalCount}.");
            task.IsDryRunOnly = false;
            await _db.SaveChangesAsync(cancellationToken);
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: true, Executed: false, Verified: false, DryRun: false,
                Status: missingJustification ? "MissingJustification" : task.Status,
                Message: task.ResultSummary, RenderedCommand: string.Empty,
                InternalAccessRemediationTaskId: task.Id, EvidenceReference: task.EvidenceReference)];
        }
        if (request.Execute && !request.DryRun && automaticMode && hasProductiveImplementation
            && connector.SupportsRemediation && !connector.ReadOnlyMode && requiresIndependentVerification
            && (!hasProductiveQuery || !hasProductiveVerification))
        {
            task.Status = AccessRemediationStatuses.Failed;
            task.ResultSummary = !hasProductiveQuery
                ? "La ejecución automática de PowerShell o CommandLine requiere una operación Query automática y productiva que devuelva el estado del Rol Técnico."
                : "La ejecución automática de PowerShell o CommandLine requiere una operación Verify automática y productiva.";
            task.ErrorMessage = task.ResultSummary;
            task.IsDryRunOnly = false;
            await _db.SaveChangesAsync(cancellationToken);
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: false, Executed: false, Verified: false, DryRun: false, Status: "Failed",
                Message: task.ResultSummary, RenderedCommand: string.Empty,
                InternalAccessRemediationTaskId: task.Id, EvidenceReference: string.Empty)];
        }

        var payload = await BuildPayloadAsync(person, account, role, null, connector, command, normalizedOperation, cancellationToken);
        OdbcOperationDestination.ApplyToPayload(connector, task, payload);
        RestoreRetryHistory(payload, existingTask?.ResultSummary ?? string.Empty);
        payload["correlationId"] = task.PublicId.ToString("D");
        payload["resolutionFingerprint"] = resolution.ResolutionFingerprint;
        payload["requestedTechnicalRoleIds"] = string.Join(",", resolution.RequestedRoleIds);
        var identity = canExecute
            ? await ResolveExternalAccountAsync(account, connector, role.BusinessApplicationId
                ?? throw new InvalidOperationException("El Rol Técnico físico requiere Aplicación."), payload, cancellationToken,
                task.AccountTechnicalConnectionId, forceFreshObservation: !task.ApplicationConnectorAccountRecipientId.HasValue)
            : await LoadExternalAccountContextAsync(account, connector, cancellationToken);
        ApplyExternalAccountContext(payload, identity);
        CaptureExternalAccountSnapshot(payload, "preOperation", identity);
        if (canExecute && !identity.CanOperate)
        {
            task.Status = AccessRemediationStatuses.Failed;
            task.ErrorMessage = identity.Message;
            task.ResultSummary = identity.Message;
            task.IsDryRunOnly = false;
            await _db.SaveChangesAsync(cancellationToken);
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: false, Executed: false, Verified: false, DryRun: false,
                Status: "Failed", Message: identity.Message,
                RenderedCommand: string.Empty, InternalAccessRemediationTaskId: task.Id, EvidenceReference: string.Empty,
                FailureCode: identity.TransientFailure ? AccessRemediationFailureCodes.TransientIdentityQueryFailed
                    : AccessRemediationFailureCodes.ForIdentity(identity.ResolutionStatus))
                { RetryEvidence = BuildRetryEvidence(PlatformExecutionResult.Failed(identity.Message) with { Retryable = identity.TransientFailure }, payload) }];
        }

        var rendered = RenderTemplate(SelectTemplate(command, normalizedOperation, connector), payload);
        var safeRendered = RedactSensitivePayloadValues(rendered, payload);
        if (task.Status.Equals(AccessRemediationStatuses.Verified, StringComparison.OrdinalIgnoreCase))
        {
            return [new AccessImpactOperationDto(
                operation + "TechnicalRole", role.Id, role.Code, role.Name,
                account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                Planned: false, Executed: false, Verified: true, DryRun: false,
                Status: AccessRemediationStatuses.Verified,
                Message: "La operación ya había sido verificada en un intento anterior del mismo trabajo.",
                RenderedCommand: safeRendered, InternalAccessRemediationTaskId: task.Id, EvidenceReference: task.EvidenceReference)];
        }

        var completionAuthority = CompletionAuthority(task);
        if (onCompletion is not null && canExecute && !request.DryRun)
            await _db.SaveChangesAsync(cancellationToken);
        var executionResult = await ExecuteRolePlatformOperationAsync(
                person,
                account,
                role,
                connector,
                command,
                queryCommand,
                verificationCommand,
                rollbackCommand,
                hasProductiveQuery,
                hasProductiveRollback,
                requiresIndependentVerification,
                normalizedOperation,
                payload,
                rendered,
                task.Id,
                onCompletion is null ? null : completionAuthority,
                canExecute,
                request.DryRun,
                cancellationToken,
                onExternalMutation, queueEvidenceContext: request.ExecutionQueueContext);
        var outcomeAt = executionResult.FinishedAt ?? DateTimeOffset.UtcNow;
        if (canExecute && executionResult.Verified && RequiresPostOperationIdentityVerification(connector, command))
        {
            var postOperationIdentity = await ResolveExternalAccountAsync(
                account, connector, role.BusinessApplicationId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Aplicación."), payload, cancellationToken, task.AccountTechnicalConnectionId,
                forceFreshObservation: !task.ApplicationConnectorAccountRecipientId.HasValue);
            CaptureExternalAccountSnapshot(payload, "postOperation", postOperationIdentity);
            if (!RepresentsSameExternalAccount(identity, postOperationIdentity))
            {
                executionResult = PlatformExecutionResult.Failed(
                    $"La operación fue ejecutada, pero no pudo verificarse sobre la misma Cuenta externa. " +
                    $"Identidad anterior: {DescribeExternalAccount(identity)}. Identidad posterior: {DescribeExternalAccount(postOperationIdentity)}.");
            }
            else
            {
                ApplyExternalAccountContext(payload, postOperationIdentity);
                executionResult = executionResult with
                {
                    Message = executionResult.Message + " La identidad externa fue revalidada después de la operación."
                };
            }
        }
        executionResult = RedactSensitiveExecutionResult(executionResult, payload);
        var evidenceReference = task.EvidenceReference;
        if (executionResult.Verified && canExecute && !request.DryRun && string.IsNullOrWhiteSpace(evidenceReference))
            evidenceReference = $"AUTO-{task.TaskNumber}-{outcomeAt:yyyyMMddHHmmss}";
        await WritePlatformEvidenceAsync(
            person, account, role, null, connector, command, normalizedOperation, payload, rendered,
            executionResult, task.Id, cancellationToken, queueContext: request.ExecutionQueueContext);
        async Task PersistOutcomeAsync(AccessRemediationTask currentTask, CancellationToken ct)
        {
            if (onCompletion is not null && canExecute && !request.DryRun)
                await RequireCompletionIdentityAsync(currentTask, identity, ct);
            currentTask.ResultSummary = executionResult.Message;
            currentTask.ErrorMessage = executionResult.Error;
            if (request.DryRun || !canExecute)
            {
                currentTask.Status = AccessRemediationStatuses.PendingExecution;
                currentTask.IsDryRunOnly = true;
            }
            else if (executionResult.Verified)
            {
                currentTask.Status = AccessRemediationStatuses.Verified;
                currentTask.IsDryRunOnly = false;
                currentTask.ExecutedAt = outcomeAt;
                currentTask.VerifiedAt = outcomeAt;
                evidenceReference = string.IsNullOrWhiteSpace(currentTask.EvidenceReference)
                    ? $"AUTO-{currentTask.TaskNumber}-{outcomeAt:yyyyMMddHHmmss}"
                    : currentTask.EvidenceReference;
                currentTask.EvidenceReference = evidenceReference;
                await _assignmentState.RecordVerifiedRoleStateAsync(
                    account.Id,
                    currentTask.ApplicationConnectorAccountRecipientId,
                    role.Id,
                    executionResult.RequestedAccessRetained || !normalizedOperation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase),
                    assignmentSources,
                    evidenceReference,
                    ct, verifiedAt: outcomeAt);
            }
            else
            {
                currentTask.Status = AccessRemediationStatuses.Failed;
                currentTask.IsDryRunOnly = false;
                if (executionResult.Status == "VerificationFailed")
                {
                    currentTask.ExecutedAt = outcomeAt;
                }
            }

            if (existingTask is null)
            {
                _db.AutomatedRemediationRuns.Add(new AutomatedRemediationRun
                {
                    AccessRemediationTaskId = currentTask.Id,
                    ConnectorId = connector.Id,
                    IsDryRun = request.DryRun || !canExecute,
                    Operation = normalizedOperation,
                    RequestPayloadJson = AuditValueSanitizer.Serialize(payload),
                    Status = executionResult.Status,
                    ExecutedAt = outcomeAt,
                    ResultJson = JsonSerializer.Serialize(new
                    {
                        accion = TranslateOperation(normalizedOperation),
                        persona = DisplayPerson(person),
                        cuenta = account.Username,
                        rol = role.Name,
                        codigoRol = role.Code,
                        plataforma = connector.TechnicalConnection.Type,
                        conector = connector.Name,
                        command = safeRendered,
                        executionResult.Message,
                        executionResult.Verified,
                        resolution.ResolutionFingerprint
                    }),
                    ErrorMessage = executionResult.Error
                });
            }

            await WriteAccessOperationAuditAsync(
                person, account, role, connector, normalizedOperation, request, executionResult, currentTask.PublicId, ct);

        }
        if (onCompletion is not null && canExecute && !request.DryRun)
            onCompletion(new(completionAuthority, account.Id, PersistOutcomeAsync)
                { RequestedAccessRetained = executionResult.RequestedAccessRetained, ExternalMutationPossible = executionResult.ExternalMutationPossible });
        else
        {
            await using var projectionLock = executionResult.Verified && canExecute && !request.DryRun
                ? await AccountAccessProjectionLock.AcquireAsync(_db, account.Id, cancellationToken) : null;
            await PersistOutcomeAsync(task, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
        }
        return [new AccessImpactOperationDto(
            operation + "TechnicalRole", role.Id, role.Code, role.Name,
            account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
            Planned: !canExecute || request.DryRun,
            Executed: executionResult.Executed,
            Verified: executionResult.Verified,
            DryRun: request.DryRun || !canExecute,
            Status: executionResult.Status,
            Message: executionResult.Message,
            RenderedCommand: safeRendered,
            InternalAccessRemediationTaskId: task.Id,
            EvidenceReference: evidenceReference,
            FailureCode: payload.GetValueOrDefault("failureCode"))
        { RetryEvidence = BuildRetryEvidence(executionResult, payload) }];
    }

    private async Task<PlatformExecutionResult> ExecuteRolePlatformOperationAsync(
        Person person,
        Account account,
        TechnicalRole role,
        Connector connector,
        TechnicalAccessRuntimeCommand command,
        TechnicalAccessRuntimeCommand queryCommand,
        TechnicalAccessRuntimeCommand verificationCommand,
        TechnicalAccessRuntimeCommand rollbackCommand,
        bool hasProductiveQuery,
        bool hasProductiveRollback,
        bool requiresIndependentVerification,
        string operation,
        Dictionary<string, string> payload,
        string renderedCommand,
        long accessRemediationTaskId,
        string? approvedAuthority,
        bool shouldExecute,
        bool dryRun,
        CancellationToken cancellationToken,
        Action? onExternalMutation = null,
        ExecutionQueueEvidenceContext? queueEvidenceContext = null
    )
    {
        if (shouldExecute && hasProductiveQuery)
        {
            var queryRendered = RenderTemplate(
                SelectTemplate(queryCommand, TechnicalPermissionOperationTypes.Query, connector), payload);
            var queryResult = await ExecutePlatformWithRetryAsync(
                connector, role, null, account, queryCommand, TechnicalPermissionOperationTypes.Query,
                payload, queryRendered, shouldExecute: true, dryRun: false, cancellationToken, evidenceTarget: new(person, accessRemediationTaskId, queueEvidenceContext));
            queryResult = RedactSensitiveExecutionResult(queryResult, payload);
            await WritePlatformEvidenceAsync(
                person, account, role, null, connector, queryCommand, TechnicalPermissionOperationTypes.Query,
                payload, queryRendered, queryResult, accessRemediationTaskId, cancellationToken, queueContext: queueEvidenceContext);
            if (!queryResult.Verified)
            {
                payload["failureCode"] = queryResult.Retryable ? AccessRemediationFailureCodes.TransientObservationFailed
                    : AccessRemediationFailureCodes.ObservationFailed;
                var message = "La consulta previa del estado falló; no se ejecutó la modificación. " + queryResult.Message;
                return queryResult with { Executed = false, Status = "Failed", Message = message, Error = message };
            }
            if (!TryApplyPreviousPermissionState(payload, queryResult.StructuredOutputJson, out var previousStateError))
            {
                payload["failureCode"] = AccessRemediationFailureCodes.ObservationFailed;
                return PlatformExecutionResult.Failed("La consulta previa no devolvió un estado anterior interpretable; no se ejecutó la modificación. " + previousStateError);
            }
            payload["preOperationQueryStatus"] = queryResult.Status;
            payload["preOperationQueryMessage"] = queryResult.Message;
            payload["preOperationQueryResultJson"] = queryResult.StructuredOutputJson;
        }

        var stateAlreadySatisfied = shouldExecute && !dryRun && hasProductiveQuery
            && (operation == TechnicalPermissionOperationTypes.Revoke && payload.GetValueOrDefault("previousStatus") == "Absent"
                || operation == TechnicalPermissionOperationTypes.Grant && payload.GetValueOrDefault("previousStatus") == "Present");
        var result = stateAlreadySatisfied
            ? PlatformExecutionResult.Success("La consulta previa confirmó el estado solicitado; no se repitió la modificación.",
                payload.GetValueOrDefault("preOperationQueryResultJson") ?? "{}") with { Executed = false }
            : await ExecutePlatformWithRetryAsync(
                connector, role, null, account, command, operation, payload, renderedCommand,
                shouldExecute, dryRun, cancellationToken, onExternalMutation, evidenceTarget: new(person, accessRemediationTaskId, queueEvidenceContext,
                    ApprovedAuthority: approvedAuthority));
        if (!shouldExecute || !result.Verified || !requiresIndependentVerification)
        {
            return result;
        }

        payload["requestedOperation"] = operation;
        payload["expectedPermissionState"] = operation == TechnicalPermissionOperationTypes.Revoke && !result.RequestedAccessRetained ? "Absent" : "Present";
        var verificationRendered = RenderTemplate(
            SelectTemplate(verificationCommand, TechnicalPermissionOperationTypes.Verify, connector), payload);
        var verificationResult = await ExecutePlatformWithRetryAsync(
            connector, role, null, account, verificationCommand, TechnicalPermissionOperationTypes.Verify,
            payload, verificationRendered, shouldExecute: true, dryRun: false, cancellationToken, evidenceTarget: new(person, accessRemediationTaskId, queueEvidenceContext));
        verificationResult = RedactSensitiveExecutionResult(verificationResult, payload);
        await WritePlatformEvidenceAsync(
            person, account, role, null, connector, verificationCommand, TechnicalPermissionOperationTypes.Verify,
            payload, verificationRendered, verificationResult, accessRemediationTaskId, cancellationToken, queueContext: queueEvidenceContext);
        if (verificationResult.Verified)
        {
            return result with { Message = result.Message + " Verificación independiente: " + verificationResult.Message };
        }

        var rollbackSummary = "No había una operación Rollback automática y productiva; se requiere intervención gobernada.";
        PlatformExecutionResult? rollbackResult = null;
        PlatformExecutionResult? rollbackVerification = null;
        if (hasProductiveRollback)
        {
            payload["failedOperation"] = operation;
            payload["requestedOperation"] = TechnicalPermissionOperationTypes.Rollback;
            payload["expectedPermissionState"] = payload.GetValueOrDefault("previousPermissionState") ?? "Unknown";
            var rollbackRendered = RenderTemplate(
                SelectTemplate(rollbackCommand, TechnicalPermissionOperationTypes.Rollback, connector), payload);
            rollbackResult = await ExecutePlatformWithRetryAsync(
                connector, role, null, account, rollbackCommand, TechnicalPermissionOperationTypes.Rollback,
                payload, rollbackRendered, shouldExecute: true, dryRun: false, cancellationToken, onExternalMutation, evidenceTarget: new(person, accessRemediationTaskId, queueEvidenceContext,
                    ApprovedAuthority: approvedAuthority));
            rollbackResult = RedactSensitiveExecutionResult(rollbackResult, payload);
            await WritePlatformEvidenceAsync(
                person, account, role, null, connector, rollbackCommand, TechnicalPermissionOperationTypes.Rollback,
                payload, rollbackRendered, rollbackResult, accessRemediationTaskId, cancellationToken, queueContext: queueEvidenceContext);
            rollbackSummary = rollbackResult.Verified
                ? "Rollback ejecutado; la verificación final debe confirmar el estado anterior."
                : "Rollback falló: " + rollbackResult.Message;
            if (rollbackResult.Verified && hasProductiveQuery)
            {
                payload["requestedOperation"] = TechnicalPermissionOperationTypes.Query;
                var rollbackVerificationRendered = RenderTemplate(
                    SelectTemplate(queryCommand, TechnicalPermissionOperationTypes.Query, connector), payload);
                rollbackVerification = await ExecutePlatformWithRetryAsync(
                    connector, role, null, account, queryCommand, TechnicalPermissionOperationTypes.Query,
                    payload, rollbackVerificationRendered, shouldExecute: true, dryRun: false, cancellationToken,
                    evidenceTarget: new(person, accessRemediationTaskId, queueEvidenceContext, "RollbackVerification"));
                rollbackVerification = RedactSensitiveExecutionResult(rollbackVerification, payload);
                if (rollbackVerification.Verified
                    && !TryConfirmExpectedPermissionState(
                        payload.GetValueOrDefault("previousPermissionState") ?? "Unknown",
                        rollbackVerification.StructuredOutputJson,
                        out var rollbackVerificationError))
                {
                    rollbackVerification = PlatformExecutionResult.VerificationFailed(
                        rollbackVerificationError,
                        rollbackVerification.StructuredOutputJson);
                }
                await WritePlatformEvidenceAsync(
                    person, account, role, null, connector, queryCommand, "RollbackVerification",
                    payload, rollbackVerificationRendered, rollbackVerification, accessRemediationTaskId, cancellationToken, queueContext: queueEvidenceContext);
                rollbackSummary = rollbackVerification.Verified
                    ? "Rollback ejecutado y verificado mediante una nueva consulta del estado anterior."
                    : "Rollback ejecutado, pero su consulta posterior no confirmó el estado anterior: "
                      + rollbackVerification.Message;
            }
            else if (rollbackResult.Verified)
            {
                rollbackSummary = "Rollback ejecutado, pero no había una operación Query productiva para confirmar el estado anterior.";
            }
        }

        return PlatformExecutionResult.VerificationFailed(
            "La operación fue ejecutada, pero la verificación independiente no confirmó el estado esperado. "
            + verificationResult.Message + " " + rollbackSummary,
            JsonSerializer.Serialize(new
            {
                operation = result.StructuredOutputJson,
                verification = verificationResult.StructuredOutputJson,
                rollback = rollbackResult?.StructuredOutputJson,
                rollbackVerification = rollbackVerification?.StructuredOutputJson
            })) with { Retryable = verificationResult.Retryable, DeferRetryToWorker = verificationResult.DeferRetryToWorker };
    }



    private async Task WriteAccessOperationAuditAsync(
        Person? person,
        Account account,
        TechnicalRole role,
        Connector connector,
        string operation,
        AccessImpactRequest request,
        PlatformExecutionResult executionResult,
        Guid taskPublicId,
        CancellationToken cancellationToken
    )
    {
        var summary = BuildFunctionalOperationSummary(person, account, role, connector, operation, executionResult);
        var values = new
        {
            Accion = TranslateOperation(operation),
            Persona = DisplayPerson(person),
            Cuenta = account.Username,
            Rol = role.Name,
            CodigoRol = role.Code,
            Plataforma = connector.TechnicalConnection.Type,
            Conector = connector.Name,
            Modo = request.Execute && !request.DryRun ? "Ejecucion inmediata" : request.DryRun ? "Validación / simulación" : "Modelo SATAxis",
            Motivo = request.Reason ?? string.Empty,
            Resultado = executionResult.Status,
            RespuestaPlataforma = executionResult.Message,
            Error = executionResult.Error
        };
        var action = executionResult.RequestedAccessRetained ? "TechnicalRoleMinimumRetained"
            : NormalizeOperation(operation).Equals("Revoke", StringComparison.OrdinalIgnoreCase)
                ? "TechnicalRoleRevoked" : "TechnicalRoleAssigned";
        var result = executionResult.Verified ? "Success" : "Warning";
        if (request.InternalOperationReasonContext is { } reasonContext)
            await _audit.WriteOperationReasonAsync(action, "Acceso de identidad", taskPublicId,
                null, values, request.Reason ?? string.Empty, reasonContext, cancellationToken,
                module: "IAM", category: "Accesos", message: summary, result: result,
                source: "Identidades / Identidades");
        else
            await _audit.WriteAsync(action, "Acceso de identidad", taskPublicId,
                newValues: values, result: result, justification: request.Reason ?? string.Empty,
                cancellationToken: cancellationToken, module: "IAM", category: "Accesos",
                message: summary, source: "Identidades / Identidades");
    }

    private static string BuildFunctionalOperationSummary(
        Person? person,
        Account account,
        TechnicalRole role,
        Connector connector,
        string operation,
        PlatformExecutionResult executionResult
    )
    {
        var action = executionResult.RequestedAccessRetained ? "Se conservó el perfil mínimo de" : TranslateOperation(operation);
        var personName = DisplayPerson(person);
        var expiration = account.ExpiresAt.HasValue ? $" Vencimiento de cuenta: {account.ExpiresAt:dd/MM/yyyy}." : string.Empty;
        return $"{action} el rol/perfil '{role.Name}' ({role.Code}) sobre la cuenta '{account.Username}' de {personName} usando el conector '{connector.Name}' ({connector.TechnicalConnection.Type}). Resultado: {executionResult.Message}.{expiration}";
    }

    private static string DisplayPerson(
        Person? person
    )
    {
        if (person is null)
        {
            return "identidad no asociada";
        }
        var name = string.Join(" ", new[] { person.FirstName, person.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            name = person.FullName;
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            name = person.EmployeeNumber;
        }
        return string.IsNullOrWhiteSpace(name)
            ? $"Identidad sin nombre · ID público {person.PublicId:D}"
            : name;
    }

    private static string TranslateOperation(
        string operation
    )
    {
        return NormalizeOperation(operation).Equals("Revoke", StringComparison.OrdinalIgnoreCase) ? "Revocar" : "Asignar";
    }

    private async Task<List<long>> LoadActiveFormalLaborRoleIdsAsync(
        long personId,
        long? organizationalAssignmentId,
        long? excludedPersonAdditionalLaborRoleAssignmentId,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var assignments = await (
                from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, now)
                join unitPosition in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals unitPosition.Id
                where !unitPosition.IsDeleted
                      && assignment.PersonId == personId
                      && (!organizationalAssignmentId.HasValue || assignment.Id == organizationalAssignmentId.Value)
                select new { AssignmentId = assignment.Id, assignment.OrganizationUnitPositionId, unitPosition.PositionId })
            .ToListAsync(cancellationToken);
        var assignmentIds = (await OrganizationalAssignmentContinuations.ResolveAsync(_db, personId,
            assignments.Select(x => x.AssignmentId).ToArray(), cancellationToken)).Keys.ToArray();
        var unitPositionIds = assignments.Select(x => x.OrganizationUnitPositionId).Distinct().ToArray();
        var positionIds = assignments.Select(x => x.PositionId).Distinct().ToArray();

        var result = new HashSet<long>();
        if (positionIds.Length > 0)
        {
            var general = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && positionIds.Contains(x.PositionId)
                            && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
                .Select(x => x.LaborRoleId)
                .Distinct()
                .ToListAsync(cancellationToken);
            result.UnionWith(general);
        }
        if (unitPositionIds.Length > 0)
        {
            var contextual = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && unitPositionIds.Contains(x.OrganizationUnitPositionId)
                            && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                            && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                            && (!x.ValidTo.HasValue || x.ValidTo > now))
                .Select(x => x.LaborRoleId)
                .Distinct()
                .ToListAsync(cancellationToken);
            result.UnionWith(contextual);
        }

        var direct = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId
                        && (!excludedPersonAdditionalLaborRoleAssignmentId.HasValue || x.Id != excludedPersonAdditionalLaborRoleAssignmentId.Value)
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                        && (!x.ValidTo.HasValue || x.ValidTo > now)
                        && (!x.PersonOrganizationalAssignmentId.HasValue || assignmentIds.Contains(x.PersonOrganizationalAssignmentId.Value)))
            .Select(x => x.LaborRoleId)
            .Distinct()
            .ToListAsync(cancellationToken);
        result.UnionWith(direct);
        return result.OrderBy(x => x).ToList();
    }

    private async Task<List<long>> ExpandRoleIdsAsync(
        IEnumerable<long> seedRoleIds,
        CancellationToken cancellationToken
    )
    {
        var resolved = seedRoleIds.Where(x => x > 0).Distinct().ToHashSet();
        var frontier = resolved.ToList();
        var guard = 0;
        while (frontier.Count > 0 && guard++ < 20)
        {
            var children = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => frontier.Contains(x.ReceivingTechnicalRoleId))
                .Select(x => x.ContributingTechnicalRoleId)
                .Distinct()
                .ToListAsync(cancellationToken);
            frontier = children.Where(id => id > 0 && resolved.Add(id)).ToList();
        }
        return resolved.ToList();
    }

    private async Task<IReadOnlyList<AccessImpactOperationDto>> ApplyDirectPermissionAsync(
        Person person,
        TechnicalPermission permission,
        AccessImpactRequest request,
        string source,
        string operation,
        CancellationToken cancellationToken,
        AccessRemediationTask? existingTask = null,
        Account? requestedAccount = null,
        long? requestedConnectorId = null,
        long? requestedAccountTechnicalConnectionId = null,
        bool shouldRecordRemediationRun = true,
        TechnicalRoleResolution? roleResolution = null,
        TechnicalRoleResolvedTarget? resolvedTarget = null,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>? assignmentSources = null,
        Action? onExternalMutation = null,
        Action<AccessRemediationCompletion>? onCompletion = null
    )
    {
        var normalizedOperation = NormalizeOperation(operation);
        var configuredOperations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active" && x.TechnicalPermissionId == permission.Id)
            .OrderBy(x => x.OperationType)
            .ToListAsync(cancellationToken);
        var runtimeCommand = BuildRuntimeCommand(permission, configuredOperations, normalizedOperation);
        var candidates = runtimeCommand is null
            ? new List<TechnicalAccessRuntimeCommand>()
            : new List<TechnicalAccessRuntimeCommand> { runtimeCommand };
        if (requestedConnectorId.HasValue)
        {
            candidates = candidates.Where(x => x.ConnectorId == requestedConnectorId.Value).ToList();
        }
        var operations = new List<AccessImpactOperationDto>();

        if (candidates.Count == 0)
        {
            operations.Add(new AccessImpactOperationDto(
                operation + "TechnicalPermission",
                null,
                permission.Code,
                permission.Name,
                requestedAccount?.Id,
                requestedAccount?.Username ?? string.Empty,
                requestedConnectorId,
                string.Empty,
                string.Empty,
                Planned: false,
                Executed: false,
                Verified: false,
                DryRun: false,
                Status: "Failed",
                Message: requestedConnectorId.HasValue && permission.ConnectorId != requestedConnectorId.Value
                    ? "La tarea gobernada no coincide con el Conector del Permiso Técnico."
                    : $"El Permiso Técnico no tiene una operación {normalizedOperation} activa.",
                RenderedCommand: string.Empty,
                InternalAccessRemediationTaskId: existingTask?.Id,
                EvidenceReference: string.Empty));
            return operations;
        }

        foreach (var candidateCommand in candidates)
        {
            var command = candidateCommand;
            TechnicalAccessRuntimeCommand? queryCommand = null;
            TechnicalAccessRuntimeCommand? verificationCommand = null;
            TechnicalAccessRuntimeCommand? rollbackCommand = null;
            var connectorId = command.ConnectorId;
            var connector = await _db.Connectors.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == connectorId, cancellationToken);

            if (connector is not null)
            {
                var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                        && x.ConnectorId == connector.Id)
                    .ToListAsync(cancellationToken);
                command = BuildRuntimeCommand(permission, configuredOperations, normalizedOperation, connector, connectorOperations)
                          ?? command;
                if (RequiresIndependentPermissionVerification(connector))
                {
                    queryCommand = BuildRuntimeCommand(
                        permission,
                        configuredOperations,
                        TechnicalPermissionOperationTypes.Query,
                        connector,
                        connectorOperations);
                    verificationCommand = BuildRuntimeCommand(
                        permission,
                        configuredOperations,
                        TechnicalPermissionOperationTypes.Verify,
                        connector,
                        connectorOperations);
                    rollbackCommand = BuildRuntimeCommand(
                        permission,
                        configuredOperations,
                        TechnicalPermissionOperationTypes.Rollback,
                        connector,
                        connectorOperations);
                }
            }

            var account = requestedAccount ?? await AccessImpactAccountResolver.ResolveForPermissionAsync(
                _db,
                person,
                permission,
                connector,
                ActiveStatuses,
                cancellationToken
            );
            if (connector is null || account is null)
            {
                operations.Add(new AccessImpactOperationDto(
                    operation + "TechnicalPermission",
                    null,
                    permission.Code,
                    permission.Name,
                    account?.Id,
                    account?.Username ?? string.Empty,
                    connector?.Id,
                    connector?.Code ?? string.Empty,
                    connector?.TechnicalConnection.Type ?? string.Empty,
                    Planned: true,
                    Executed: false,
                    Verified: false,
                    DryRun: true,
                    Status: "Skipped",
                    Message: connector is null
                        ? "El permiso técnico no tiene conector operativo configurado."
                        : "La identidad no tiene una cuenta vinculada a la Plataforma Técnica y aplicación del permiso; no se utilizó una cuenta de otra plataforma.",
                    RenderedCommand: string.Empty,
                    InternalAccessRemediationTaskId: null,
                    EvidenceReference: string.Empty));
                continue;
            }

            if (normalizedOperation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase)
                && assignmentSources is { Count: > 0 })
            {
                var decision = await _assignmentState.EvaluatePermissionRevocationAsync(
                    account.Id,
                    permission.Id,
                    assignmentSources,
                    cancellationToken);
                if (!decision.PhysicalRevokeRequired)
                {
                    if (request.Execute && !request.DryRun)
                    {
                        await _assignmentState.ClosePermissionJustificationAsync(
                            account.Id,
                            permission.Id,
                            assignmentSources,
                            request.Reason ?? string.Empty,
                            cancellationToken);
                    }
                    var remainingSources = string.Join(", ", decision.OtherActiveSourceNames);
                    operations.Add(new AccessImpactOperationDto(
                        operation + "TechnicalPermission",
                        null,
                        permission.Code,
                        permission.Name,
                        account.Id,
                        account.Username,
                        connector.Id,
                        connector.Code,
                        connector.TechnicalConnection.Type,
                        Planned: false,
                        Executed: false,
                        Verified: false,
                        DryRun: request.DryRun,
                        Status: "Skipped",
                        Message: $"No se revocó físicamente el Permiso Técnico porque conserva {decision.OtherActiveJustificationCount} fuente(s) justificante(s) vigente(s): {remainingSources}.",
                        RenderedCommand: string.Empty,
                        InternalAccessRemediationTaskId: existingTask?.Id,
                        EvidenceReference: string.Empty));
                    continue;
                }
            }

            if (!command.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase))
            {
                operations.Add(new AccessImpactOperationDto(
                    operation + "TechnicalPermission",
                    null,
                    permission.Code,
                    permission.Name,
                    account.Id,
                    account.Username,
                    connector.Id,
                    connector.Code,
                    connector.TechnicalConnection.Type,
                    Planned: false,
                    Executed: false,
                    Verified: false,
                    DryRun: false,
                    Status: "Skipped",
                    Message: $"La operación {normalizedOperation} no está disponible para este Permiso Técnico.",
                    RenderedCommand: string.Empty,
                    InternalAccessRemediationTaskId: existingTask?.Id,
                    EvidenceReference: string.Empty));
                continue;
            }

            var payload = await BuildPayloadAsync(person, account, null, permission, connector, command, operation, cancellationToken);
            RestoreRetryHistory(payload, existingTask?.ResultSummary ?? string.Empty);

            var automaticMode = command.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase);
            var hasProductiveImplementation = HasProductivePermissionImplementation(connector, command, operation);
            var requiresIndependentVerification = RequiresIndependentPermissionVerification(connector);
            var hasProductiveVerification = !requiresIndependentVerification
                                            || verificationCommand is not null
                                            && verificationCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                            && HasProductivePermissionImplementation(
                                                connector,
                                                verificationCommand,
                                                TechnicalPermissionOperationTypes.Verify);
            var hasProductiveQuery = requiresIndependentVerification
                                     && queryCommand is not null
                                     && queryCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                     && HasProductivePermissionImplementation(
                                         connector,
                                         queryCommand,
                                         TechnicalPermissionOperationTypes.Query);
            var hasProductiveRollback = requiresIndependentVerification
                                        && rollbackCommand is not null
                                        && rollbackCommand.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
                                        && HasProductivePermissionImplementation(
                                            connector,
                                            rollbackCommand,
                                            TechnicalPermissionOperationTypes.Rollback);
            var effectivePolicy = _governancePolicies is null
                ? new EffectiveAccessGovernancePolicyDto([], [], "Sin política aplicable", 0, false)
                : await _governancePolicies.ResolveForTechnicalPermissionAsync(permission.Id, normalizedOperation, cancellationToken);
            var currentJustification = existingTask?.Justification ?? request.Reason ?? string.Empty;
            var missingJustification = (existingTask?.RequiresJustification ?? effectivePolicy.RequiresJustification)
                                       && string.IsNullOrWhiteSpace(currentJustification);
            var missingApprovals = (existingTask?.RequiredApprovalCount ?? effectivePolicy.RequiredApprovalCount)
                                   > (existingTask?.ApprovalCount ?? 0);
            var canExecute = request.Execute && !request.DryRun && automaticMode && hasProductiveImplementation
                             && (!requiresIndependentVerification || hasProductiveQuery)
                             && hasProductiveVerification && connector.SupportsRemediation && !connector.ReadOnlyMode
                             && !missingJustification && !missingApprovals;
            var task = existingTask ?? await CreatePermissionTaskAsync(
                person,
                account,
                permission,
                connector,
                command,
                hasProductiveQuery ? queryCommand : null,
                verificationCommand,
                rollbackCommand,
                requiresIndependentVerification,
                operation,
                source,
                request.Reason,
                canExecute,
                effectivePolicy,
                request.IdempotencyKey,
                roleResolution,
                resolvedTarget,
                assignmentSources,
                request,
                cancellationToken);
            if (existingTask is null && await AccessRemediationTaskDefinitionWriter.IsReservedAsync(_db, task, cancellationToken))
            {
                operations.Add(new AccessImpactOperationDto(
                    operation + "TechnicalPermission", null, permission.Code, permission.Name,
                    account.Id, account.Username, connector.Id, connector.Code, connector.TechnicalConnection.Type,
                    Planned: true, Executed: false, Verified: false, DryRun: false, Status: task.Status,
                    Message: "La tarea existente tiene una ejecución reservada o está en verificación; se conserva su definición y no se repite la operación.",
                    RenderedCommand: string.Empty, InternalAccessRemediationTaskId: task.Id, EvidenceReference: task.EvidenceReference));
                continue;
            }
            SupplyTaskJustification(task, request.Reason);
            missingJustification = task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification);
            missingApprovals = task.RequiredApprovalCount > task.ApprovalCount;
            var approvalIssue = await ReadContextualAccessBlockAsync(task, cancellationToken);
            if (missingJustification || missingApprovals || approvalIssue is not null)
            {
                task.Status = missingJustification || approvalIssue is not null ? AccessRemediationStatuses.Created : AccessRemediationStatuses.PendingApproval;
                task.ResultSummary = approvalIssue ?? (missingJustification
                    ? $"La política {task.EffectiveGovernancePolicyName} requiere una justificación antes de ejecutar."
                    : $"La política {task.EffectiveGovernancePolicyName} requiere {task.RequiredApprovalCount} aprobación(es); se registraron {task.ApprovalCount}.");
                task.IsDryRunOnly = false;
                await _db.SaveChangesAsync(cancellationToken);
                operations.Add(new AccessImpactOperationDto(
                    operation + "TechnicalPermission",
                    null,
                    permission.Code,
                    permission.Name,
                    account.Id,
                    account.Username,
                    connector.Id,
                    connector.Code,
                    connector.TechnicalConnection.Type,
                    Planned: true,
                    Executed: false,
                    Verified: false,
                    DryRun: false,
                    Status: missingJustification ? "MissingJustification" : task.Status,
                    Message: task.ResultSummary,
                    RenderedCommand: string.Empty,
                    InternalAccessRemediationTaskId: task.Id,
                    EvidenceReference: task.EvidenceReference));
                continue;
            }
            if (request.Execute
                && !request.DryRun
                && automaticMode
                && hasProductiveImplementation
                && connector.SupportsRemediation
                && !connector.ReadOnlyMode
                && requiresIndependentVerification
                && (!hasProductiveQuery || !hasProductiveVerification))
            {
                task.Status = AccessRemediationStatuses.Failed;
                task.ResultSummary = !hasProductiveQuery
                    ? "La ejecución automática de PowerShell o CommandLine requiere una operación Query automática y productiva que devuelva permissionPresent."
                    : "La ejecución automática de PowerShell o CommandLine requiere una operación Verify automática y productiva.";
                task.ErrorMessage = task.ResultSummary;
                task.IsDryRunOnly = false;
                await _db.SaveChangesAsync(cancellationToken);
                operations.Add(new AccessImpactOperationDto(
                    operation + "TechnicalPermission",
                    null,
                    permission.Code,
                    permission.Name,
                    account.Id,
                    account.Username,
                    connector.Id,
                    connector.Code,
                    connector.TechnicalConnection.Type,
                    Planned: false,
                    Executed: false,
                    Verified: false,
                    DryRun: false,
                    Status: "Failed",
                    Message: task.ResultSummary,
                    RenderedCommand: string.Empty,
                    InternalAccessRemediationTaskId: task.Id,
                    EvidenceReference: string.Empty));
                continue;
            }
            payload["correlationId"] = task.PublicId.ToString("D");
            OdbcOperationDestination.ApplyToPayload(connector, task, payload);
            var identity = canExecute
                ? await ResolveExternalAccountAsync(account, connector, permission.BusinessApplicationId, payload, cancellationToken,
                    requestedAccountTechnicalConnectionId,
                    forceFreshObservation: existingTask is not null && !existingTask.ApplicationConnectorAccountRecipientId.HasValue)
                : await LoadExternalAccountContextAsync(account, connector, cancellationToken);
            ApplyExternalAccountContext(payload, identity);
            CaptureExternalAccountSnapshot(payload, "preOperation", identity);

            if (canExecute && !identity.CanOperate)
            {
                task.Status = AccessRemediationStatuses.Failed;
                task.ErrorMessage = identity.Message;
                task.ResultSummary = identity.Message;
                task.IsDryRunOnly = false;
                await _db.SaveChangesAsync(cancellationToken);
                operations.Add(new AccessImpactOperationDto(
                    operation + "TechnicalPermission",
                    null,
                    permission.Code,
                    permission.Name,
                    account.Id,
                    account.Username,
                    connector.Id,
                    connector.Code,
                    connector.TechnicalConnection.Type,
                    Planned: false,
                    Executed: false,
                    Verified: false,
                    DryRun: false,
                    Status: "Failed",
                    Message: identity.Message,
                    RenderedCommand: string.Empty,
                    InternalAccessRemediationTaskId: task.Id,
                    EvidenceReference: string.Empty,
                    FailureCode: identity.TransientFailure ? AccessRemediationFailureCodes.TransientIdentityQueryFailed
                        : AccessRemediationFailureCodes.ForIdentity(identity.ResolutionStatus))
                    { RetryEvidence = BuildRetryEvidence(PlatformExecutionResult.Failed(identity.Message) with { Retryable = identity.TransientFailure }, payload) });
                continue;
            }
            var rendered = RenderTemplate(SelectTemplate(command, operation, connector), payload);
            var safeRendered = RedactSensitivePayloadValues(rendered, payload);
            if (task.Status.Equals(AccessRemediationStatuses.Verified, StringComparison.OrdinalIgnoreCase))
            {
                operations.Add(new AccessImpactOperationDto(
                    operation + "TechnicalPermission",
                    null,
                    permission.Code,
                    permission.Name,
                    account.Id,
                    account.Username,
                    connector.Id,
                    connector.Code,
                    connector.TechnicalConnection.Type,
                    Planned: false,
                    Executed: false,
                    Verified: true,
                    DryRun: false,
                    Status: AccessRemediationStatuses.Verified,
                    Message: "La operación ya había sido verificada en un intento anterior del mismo trabajo.",
                    RenderedCommand: safeRendered,
                    InternalAccessRemediationTaskId: task.Id,
                    EvidenceReference: task.EvidenceReference));
                continue;
            }
            if (canExecute && hasProductiveQuery && queryCommand is not null)
            {
                var queryRendered = RenderTemplate(
                    SelectTemplate(queryCommand, TechnicalPermissionOperationTypes.Query, connector),
                    payload);
                var queryResult = await ExecutePlatformWithRetryAsync(
                    connector,
                    null,
                    permission,
                    account,
                    queryCommand,
                    TechnicalPermissionOperationTypes.Query,
                    payload,
                    queryRendered,
                    shouldExecute: true,
                    dryRun: false,
                    cancellationToken, evidenceTarget: new(person, task.Id, request.ExecutionQueueContext));
                queryResult = RedactSensitiveExecutionResult(queryResult, payload);
                await WritePlatformEvidenceAsync(
                    person,
                    account,
                    null,
                    permission,
                    connector,
                    queryCommand,
                    TechnicalPermissionOperationTypes.Query,
                    payload,
                    queryRendered,
                    queryResult,
                    task.Id,
                    cancellationToken, queueContext: request.ExecutionQueueContext);
                if (!queryResult.Verified)
                {
                    task.Status = AccessRemediationStatuses.Failed;
                    task.ResultSummary = "La consulta previa del estado falló; no se ejecutó la modificación. " + queryResult.Message;
                    task.ErrorMessage = task.ResultSummary;
                    task.IsDryRunOnly = false;
                    await _db.SaveChangesAsync(cancellationToken);
                    operations.Add(new AccessImpactOperationDto(
                        operation + "TechnicalPermission",
                        null,
                        permission.Code,
                        permission.Name,
                        account.Id,
                        account.Username,
                        connector.Id,
                        connector.Code,
                        connector.TechnicalConnection.Type,
                        Planned: false,
                        Executed: false,
                        Verified: false,
                        DryRun: false,
                        Status: "Failed",
                        Message: task.ResultSummary,
                        RenderedCommand: RedactSensitivePayloadValues(queryRendered, payload),
                        InternalAccessRemediationTaskId: task.Id,
                        EvidenceReference: string.Empty,
                        FailureCode: queryResult.Retryable ? AccessRemediationFailureCodes.TransientObservationFailed
                            : AccessRemediationFailureCodes.ObservationFailed)
                    { RetryEvidence = BuildRetryEvidence(queryResult, payload) });
                    continue;
                }
                if (!TryApplyPreviousPermissionState(payload, queryResult.StructuredOutputJson, out var previousStateError))
                {
                    task.Status = AccessRemediationStatuses.Failed;
                    task.ResultSummary = "La consulta previa no devolvió un estado anterior interpretable; no se ejecutó la modificación. " + previousStateError;
                    task.ErrorMessage = task.ResultSummary;
                    task.IsDryRunOnly = false;
                    await _db.SaveChangesAsync(cancellationToken);
                    operations.Add(new AccessImpactOperationDto(
                        operation + "TechnicalPermission",
                        null,
                        permission.Code,
                        permission.Name,
                        account.Id,
                        account.Username,
                        connector.Id,
                        connector.Code,
                        connector.TechnicalConnection.Type,
                        Planned: false,
                        Executed: false,
                        Verified: false,
                        DryRun: false,
                        Status: "Failed",
                        Message: task.ResultSummary,
                        RenderedCommand: RedactSensitivePayloadValues(queryRendered, payload),
                        InternalAccessRemediationTaskId: task.Id,
                        EvidenceReference: string.Empty,
                        FailureCode: AccessRemediationFailureCodes.ObservationFailed));
                    continue;
                }
                payload["preOperationQueryStatus"] = queryResult.Status;
                payload["preOperationQueryMessage"] = queryResult.Message;
                payload["preOperationQueryResultJson"] = queryResult.StructuredOutputJson;
            }
            var completionAuthority = CompletionAuthority(task);
            if (onCompletion is not null && canExecute && !request.DryRun)
                await _db.SaveChangesAsync(cancellationToken);
            var stateAlreadySatisfied = canExecute && hasProductiveQuery && queryCommand is not null
                && (normalizedOperation == TechnicalPermissionOperationTypes.Revoke && payload.GetValueOrDefault("previousStatus") == "Absent"
                    || normalizedOperation == TechnicalPermissionOperationTypes.Grant && payload.GetValueOrDefault("previousStatus") == "Present");
            var executionResult = stateAlreadySatisfied
                ? PlatformExecutionResult.Success("La consulta previa confirmó el estado solicitado; no se repitió la modificación.",
                    payload.GetValueOrDefault("preOperationQueryResultJson") ?? "{}") with { Executed = false }
                : await ExecutePlatformWithRetryAsync(connector, null, permission, account, command, operation, payload, rendered, canExecute, request.DryRun, cancellationToken, onExternalMutation, evidenceTarget: new(person, task.Id, request.ExecutionQueueContext,
                    ApprovedAuthority: onCompletion is null ? null : completionAuthority));
            if (canExecute
                && executionResult.Verified
                && requiresIndependentVerification
                && verificationCommand is not null)
            {
                payload["requestedOperation"] = normalizedOperation;
                payload["expectedPermissionState"] = normalizedOperation == TechnicalPermissionOperationTypes.Revoke && !executionResult.RequestedAccessRetained
                    ? "Absent"
                    : "Present";
                var verificationRendered = RenderTemplate(
                    SelectTemplate(verificationCommand, TechnicalPermissionOperationTypes.Verify, connector),
                    payload);
                var verificationResult = await ExecutePlatformWithRetryAsync(
                    connector,
                    null,
                    permission,
                    account,
                    verificationCommand,
                    TechnicalPermissionOperationTypes.Verify,
                    payload,
                    verificationRendered,
                    shouldExecute: true,
                    dryRun: false,
                    cancellationToken, evidenceTarget: new(person, task.Id, request.ExecutionQueueContext));
                verificationResult = RedactSensitiveExecutionResult(verificationResult, payload);
                await WritePlatformEvidenceAsync(
                    person,
                    account,
                    null,
                    permission,
                    connector,
                    verificationCommand,
                    TechnicalPermissionOperationTypes.Verify,
                    payload,
                    verificationRendered,
                    verificationResult,
                    task.Id,
                    cancellationToken, queueContext: request.ExecutionQueueContext);
                if (verificationResult.Verified)
                {
                    executionResult = executionResult with
                    {
                        Message = executionResult.Message + " Verificación independiente: " + verificationResult.Message
                    };
                }
                else
                {
                    PlatformExecutionResult? rollbackResult = null;
                    PlatformExecutionResult? rollbackVerificationResult = null;
                    var rollbackSummary = "No había una operación Rollback automática y productiva; se requiere intervención gobernada.";
                    if (hasProductiveRollback && rollbackCommand is not null)
                    {
                        payload["failedOperation"] = normalizedOperation;
                        payload["requestedOperation"] = TechnicalPermissionOperationTypes.Rollback;
                        payload["expectedPermissionState"] = payload.GetValueOrDefault("previousPermissionState") ?? "Unknown";
                        var rollbackRendered = RenderTemplate(
                            SelectTemplate(rollbackCommand, TechnicalPermissionOperationTypes.Rollback, connector),
                            payload);
                        rollbackResult = await ExecutePlatformWithRetryAsync(
                            connector,
                            null,
                            permission,
                            account,
                            rollbackCommand,
                            TechnicalPermissionOperationTypes.Rollback,
                            payload,
                            rollbackRendered,
                            shouldExecute: true,
                            dryRun: false,
                            cancellationToken,
                            onExternalMutation, evidenceTarget: new(person, task.Id, request.ExecutionQueueContext,
                                ApprovedAuthority: onCompletion is null ? null : completionAuthority));
                        rollbackResult = RedactSensitiveExecutionResult(rollbackResult, payload);
                        await WritePlatformEvidenceAsync(
                            person,
                            account,
                            null,
                            permission,
                            connector,
                            rollbackCommand,
                            TechnicalPermissionOperationTypes.Rollback,
                            payload,
                            rollbackRendered,
                            rollbackResult,
                            task.Id,
                            cancellationToken, queueContext: request.ExecutionQueueContext);

                        if (rollbackResult.Verified && hasProductiveQuery && queryCommand is not null)
                        {
                            payload["requestedOperation"] = TechnicalPermissionOperationTypes.Query;
                            var rollbackVerificationRendered = RenderTemplate(
                                SelectTemplate(queryCommand, TechnicalPermissionOperationTypes.Query, connector),
                                payload);
                            rollbackVerificationResult = await ExecutePlatformWithRetryAsync(
                                connector,
                                null,
                                permission,
                                account,
                                queryCommand,
                                TechnicalPermissionOperationTypes.Query,
                                payload,
                                rollbackVerificationRendered,
                                shouldExecute: true,
                                dryRun: false,
                                cancellationToken, evidenceTarget: new(person, task.Id, request.ExecutionQueueContext, "RollbackVerification"));
                            rollbackVerificationResult = RedactSensitiveExecutionResult(rollbackVerificationResult, payload);
                            if (rollbackVerificationResult.Verified
                                && !TryConfirmExpectedPermissionState(
                                    payload.GetValueOrDefault("previousPermissionState") ?? "Unknown",
                                    rollbackVerificationResult.StructuredOutputJson,
                                    out var rollbackVerificationError))
                            {
                                rollbackVerificationResult = PlatformExecutionResult.VerificationFailed(
                                    rollbackVerificationError,
                                    rollbackVerificationResult.StructuredOutputJson);
                            }
                            await WritePlatformEvidenceAsync(
                                person,
                                account,
                                null,
                                permission,
                                connector,
                                queryCommand,
                                "RollbackVerification",
                                payload,
                                rollbackVerificationRendered,
                                rollbackVerificationResult,
                                task.Id,
                                cancellationToken, queueContext: request.ExecutionQueueContext);
                            rollbackSummary = rollbackVerificationResult.Verified
                                ? "Rollback ejecutado y verificado mediante una nueva consulta del estado anterior."
                                : "Rollback ejecutado, pero su consulta posterior no confirmó el estado anterior: "
                                  + rollbackVerificationResult.Message;
                        }
                        else if (rollbackResult.Verified)
                        {
                            rollbackSummary = "Rollback ejecutado, pero no había una operación Query productiva para confirmar el estado anterior.";
                        }
                        else
                        {
                            rollbackSummary = "Rollback falló: " + rollbackResult.Message;
                        }
                    }

                    executionResult = PlatformExecutionResult.VerificationFailed(
                        "La operación fue ejecutada, pero la verificación independiente no confirmó el estado esperado. "
                        + verificationResult.Message + " " + rollbackSummary,
                        JsonSerializer.Serialize(new
                        {
                            operation = executionResult.StructuredOutputJson,
                            verification = verificationResult.StructuredOutputJson,
                            rollback = rollbackResult?.StructuredOutputJson,
                            rollbackVerification = rollbackVerificationResult?.StructuredOutputJson
                        })) with { Retryable = verificationResult.Retryable, DeferRetryToWorker = verificationResult.DeferRetryToWorker };
                }
            }
            var outcomeAt = executionResult.FinishedAt ?? DateTimeOffset.UtcNow;
            if (canExecute && executionResult.Verified && RequiresPostOperationIdentityVerification(connector, command))
            {
                var postOperationIdentity = await ResolveExternalAccountAsync(
                    account,
                    connector,
                    permission.BusinessApplicationId,
                    payload,
                    cancellationToken,
                    requestedAccountTechnicalConnectionId,
                    forceFreshObservation: existingTask is not null && !existingTask.ApplicationConnectorAccountRecipientId.HasValue);
                CaptureExternalAccountSnapshot(payload, "postOperation", postOperationIdentity);
                if (!RepresentsSameExternalAccount(identity, postOperationIdentity))
                {
                    executionResult = PlatformExecutionResult.Failed(
                        $"La operación fue ejecutada, pero no pudo verificarse sobre la misma Cuenta externa. " +
                        $"Identidad anterior: {DescribeExternalAccount(identity)}. Identidad posterior: {DescribeExternalAccount(postOperationIdentity)}.");
                }
                else
                {
                    ApplyExternalAccountContext(payload, postOperationIdentity);
                    executionResult = executionResult with
                    {
                        Message = executionResult.Message + " La identidad externa fue revalidada después de la operación."
                    };
                }
            }
            var observationFailedBeforeMutation = canExecute && !executionResult.Verified
                && normalizedOperation == TechnicalPermissionOperationTypes.Revoke
                && string.IsNullOrWhiteSpace(payload.GetValueOrDefault("failureCode"))
                && payload.GetValueOrDefault("externalMutationStarted") != "true";
            if (observationFailedBeforeMutation)
            {
                executionResult = executionResult with
                {
                    Status = "Failed",
                    Executed = false,
                    Message = "No se confirmó el estado externo; no se envió la revocación. " + executionResult.Message,
                    Error = "No se confirmó el estado externo; no se envió la revocación. " + executionResult.Message
                };
            }
            executionResult = RedactSensitiveExecutionResult(executionResult, payload);
            var evidenceReference = task.EvidenceReference;
            if (executionResult.Verified && canExecute && !request.DryRun && string.IsNullOrWhiteSpace(evidenceReference))
                evidenceReference = $"AUTO-{task.TaskNumber}-{outcomeAt:yyyyMMddHHmmss}";
            await WritePlatformEvidenceAsync(person, account, null, permission, connector, command, operation, payload, rendered, executionResult, task.Id, cancellationToken, queueContext: request.ExecutionQueueContext);
            async Task PersistOutcomeAsync(AccessRemediationTask currentTask, CancellationToken ct)
            {
                if (onCompletion is not null && canExecute && !request.DryRun)
                    await RequireCompletionIdentityAsync(currentTask, identity, ct);
                currentTask.ResultSummary = executionResult.Message;
                currentTask.ErrorMessage = executionResult.Error;
                if (request.DryRun || !canExecute)
                {
                    currentTask.Status = AccessRemediationStatuses.PendingExecution;
                    currentTask.IsDryRunOnly = true;
                }
                else if (executionResult.Verified)
                {
                    currentTask.Status = AccessRemediationStatuses.Verified;
                    currentTask.IsDryRunOnly = false;
                    currentTask.ExecutedAt = outcomeAt;
                    currentTask.VerifiedAt = outcomeAt;
                    evidenceReference = string.IsNullOrWhiteSpace(currentTask.EvidenceReference)
                        ? $"AUTO-{currentTask.TaskNumber}-{outcomeAt:yyyyMMddHHmmss}"
                        : currentTask.EvidenceReference;
                    currentTask.EvidenceReference = evidenceReference;
                    await _assignmentState.RecordVerifiedPermissionStateAsync(
                        account.Id,
                        currentTask.ApplicationConnectorAccountRecipientId,
                        permission.Id,
                        executionResult.RequestedAccessRetained || !normalizedOperation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase),
                        assignmentSources,
                        evidenceReference,
                        ct, verifiedAt: outcomeAt);
                }
                else
                {
                    currentTask.Status = AccessRemediationStatuses.Failed;
                    currentTask.IsDryRunOnly = false;
                    if (executionResult.Status == "VerificationFailed")
                    {
                        currentTask.ExecutedAt = outcomeAt;
                    }
                }

                if (shouldRecordRemediationRun)
                {
                    _db.AutomatedRemediationRuns.Add(new AutomatedRemediationRun
                    {
                        AccessRemediationTaskId = currentTask.Id,
                        ConnectorId = connector.Id,
                        IsDryRun = request.DryRun || !canExecute,
                        Operation = operation,
                        RequestPayloadJson = AuditValueSanitizer.Serialize(payload),
                        Status = executionResult.Status,
                        ExecutedAt = outcomeAt,
                        ResultJson = JsonSerializer.Serialize(new
                        {
                            accion = TranslateOperation(operation),
                            persona = DisplayPerson(person),
                            cuenta = account.Username,
                            permiso = permission.Name,
                            codigoPermiso = permission.Code,
                            plataforma = connector.TechnicalConnection.Type,
                            conector = connector.Name,
                            command = safeRendered,
                            executionResult.Message,
                            executionResult.Verified
                        }),
                        ErrorMessage = executionResult.Error
                    });
                }

                var auditAction = executionResult.RequestedAccessRetained ? "TechnicalPermissionMinimumRetained"
                    : normalizedOperation == "Revoke" ? "TechnicalPermissionRevoked" : "TechnicalPermissionGranted";
                var auditValues = new
                {
                    Persona = DisplayPerson(person),
                    Cuenta = account.Username,
                    Permiso = permission.Name,
                    Codigo = permission.Code,
                    Conector = connector.Name,
                    Plataforma = connector.TechnicalConnection.Type,
                    Resultado = executionResult.Status,
                    Verificado = executionResult.Verified
                };
                var auditResult = executionResult.Verified ? "Success" : "Warning";
                var auditMessage = executionResult.RequestedAccessRetained
                    ? $"Se conservó el perfil mínimo {permission.Name} para {DisplayPerson(person)}: {executionResult.Message}"
                    : $"{TranslateOperation(operation)} del permiso técnico {permission.Name} para {DisplayPerson(person)}";
                if (request.InternalOperationReasonContext is { } reasonContext)
                    await _audit.WriteOperationReasonAsync(auditAction, nameof(TechnicalPermission), permission.PublicId,
                        null, auditValues, request.Reason ?? string.Empty, reasonContext, ct,
                        module: "IAM", category: "Accesos", message: auditMessage, result: auditResult);
                else
                    await _audit.WriteAsync(auditAction, nameof(TechnicalPermission), permission.PublicId,
                        newValues: auditValues, result: auditResult, justification: request.Reason ?? string.Empty,
                        cancellationToken: ct, module: "IAM", category: "Accesos", message: auditMessage);
            }
            if (onCompletion is not null && canExecute && !request.DryRun)
                onCompletion(new(completionAuthority, account.Id, PersistOutcomeAsync)
                { RequestedAccessRetained = executionResult.RequestedAccessRetained, ExternalMutationPossible = executionResult.ExternalMutationPossible });
            else
            {
                await using var projectionLock = executionResult.Verified && canExecute && !request.DryRun
                    ? await AccountAccessProjectionLock.AcquireAsync(_db, account.Id, cancellationToken) : null;
                await PersistOutcomeAsync(task, cancellationToken);
                await _db.SaveChangesAsync(cancellationToken);
            }
            operations.Add(new AccessImpactOperationDto(
                operation + "TechnicalPermission",
                null,
                permission.Code,
                permission.Name,
                account.Id,
                account.Username,
                connector.Id,
                connector.Code,
                connector.TechnicalConnection.Type,
                Planned: !canExecute || request.DryRun,
                Executed: executionResult.Executed,
                Verified: executionResult.Verified,
                DryRun: request.DryRun || !canExecute,
                Status: executionResult.Status,
                Message: executionResult.Message,
                RenderedCommand: safeRendered,
                InternalAccessRemediationTaskId: task.Id,
                EvidenceReference: evidenceReference,
                FailureCode: payload.GetValueOrDefault("failureCode")
                    ?? (observationFailedBeforeMutation ? executionResult.Retryable
                        ? AccessRemediationFailureCodes.TransientObservationFailed : AccessRemediationFailureCodes.ObservationFailed : null))
            { RetryEvidence = BuildRetryEvidence(executionResult, payload) });
        }

        return operations;
    }

    private async Task<AccessRemediationTask> CreatePermissionTaskAsync(
        Person person,
        Account account,
        TechnicalPermission permission,
        Connector connector,
        TechnicalAccessRuntimeCommand? command,
        TechnicalAccessRuntimeCommand? queryCommand,
        TechnicalAccessRuntimeCommand? verificationCommand,
        TechnicalAccessRuntimeCommand? rollbackCommand,
        bool requiresIndependentVerification,
        string operation,
        string source,
        string? reason,
        bool canExecute,
        EffectiveAccessGovernancePolicyDto effectivePolicy,
        string idempotencyKey,
        TechnicalRoleResolution? roleResolution,
        TechnicalRoleResolvedTarget? resolvedTarget,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>? assignmentSources,
        AccessImpactRequest request,
        CancellationToken cancellationToken
    )
    {
        var taskNumber = BuildAccessRemediationTaskNumber(
            idempotencyKey,
            "TechnicalPermission",
            account.Id,
            permission.Id,
            command?.Id,
            operation);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.TaskNumber == taskNumber, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }
        }

        var remediationType = NormalizeOperation(operation) == "Revoke"
            ? "AutomaticPermissionRevoke"
            : "AutomaticPermissionGrant";
        var connectorId = command?.ConnectorId ?? permission.ConnectorId;
        var applicationConnectorAccountRecipientId = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountTechnicalConnection.AccountId == account.Id
                        && x.BusinessApplicationConnector.BusinessApplicationId == permission.BusinessApplicationId
                        && x.BusinessApplicationConnector.ConnectorId == connectorId
                        && ActiveStatuses.Contains(x.Status))
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        await SupersedeOppositePermissionTasksAsync(
            account.Id,
            applicationConnectorAccountRecipientId,
            connectorId,
            permission.Id,
            remediationType,
            cancellationToken);
        AccessRemediationTask? activeTask;
        while ((activeTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountId == account.Id
                                      && x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId
                                      && x.ConnectorId == connectorId
                                      && x.TechnicalPermissionId == permission.Id
                                      && x.RemediationType == remediationType
                                      && ActiveRemediationTaskStatuses.Contains(x.Status), cancellationToken)) is not null)
        {
            var refreshed = await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(_db, activeTask, ct =>
            {
                activeTask.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(assignmentSources ?? []);
                return Task.CompletedTask;
            }, cancellationToken);
            if (refreshed is null) continue;
            return activeTask;
        }

        var technicalPlatformId = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id == connectorId)
            .Select(x => x.TechnicalConnection.TechnicalPlatformId)
            .FirstOrDefaultAsync(cancellationToken);
        if (technicalPlatformId <= 0)
        {
            throw new InvalidOperationException("El Conector del Permiso Técnico no tiene una Plataforma Técnica activa.");
        }

        var operationSnapshot = roleResolution is not null && resolvedTarget is not null && command is not null
            ? BuildResolvedRoleEffectiveOperationSnapshot(
                command,
                operation,
                queryCommand,
                verificationCommand,
                rollbackCommand,
                requiresIndependentVerification,
                roleResolution,
                resolvedTarget)
            : BuildEffectiveOperationSnapshot(
                command,
                operation,
                queryCommand,
                verificationCommand,
                rollbackCommand,
                requiresIndependentVerification);
        if (connector.SupportsRemediation && !connector.ReadOnlyMode)
            operationSnapshot = await OdbcOperationDestination.FreezeAsync(_db, _secrets, connector, operationSnapshot, cancellationToken);
        var task = new AccessRemediationTask
        {
            ApprovalOriginExecutionQueueItemId = request.InternalOriginExecutionQueueItemId,
            OperationReasonContextJson = request.InternalOperationReasonContext is { } context
                ? OperationReasonContextStorage.Write(context) : string.Empty,
            TaskNumber = taskNumber,
            RemediationType = remediationType,
            RecommendedAction = NormalizeOperation(operation) == "Revoke" ? "Revocar permiso técnico en plataforma" : "Asignar permiso técnico en plataforma",
            TechnicalPlatformId = technicalPlatformId,
            BusinessApplicationId = permission.BusinessApplicationId,
            PersonId = person.Id,
            AccountId = account.Id,
            ApplicationConnectorAccountRecipientId = applicationConnectorAccountRecipientId,
            ConnectorId = connectorId,
            TechnicalPermissionId = permission.Id,
            EffectiveOperationHash = operationSnapshot.Hash,
            EffectiveOperationSnapshotJson = operationSnapshot.Json,
            AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(assignmentSources ?? []),
            Status = effectivePolicy.RequiredApprovalCount > 0
                ? AccessRemediationStatuses.PendingApproval
                : canExecute ? AccessRemediationStatuses.PendingExecution : AccessRemediationStatuses.Created,
            Comment = AppendNote(source, reason),
            EffectiveGovernancePolicyName = effectivePolicy.EffectivePolicyName,
            GovernancePolicyIds = string.Join(",", effectivePolicy.PolicyIds),
            RequiresJustification = effectivePolicy.RequiresJustification,
            Justification = reason?.Trim() ?? string.Empty,
            RequiredApprovalCount = effectivePolicy.RequiredApprovalCount,
            ApprovalLevelsForNewWorkflow = effectivePolicy.ApprovalLevels?.ToList(),
            AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken),
            RequiresEvidence = effectivePolicy.RequiresEvidence,
            IsAutomatic = true,
            IsDryRunOnly = !canExecute
        };
        var technicalConnectionId = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id == connectorId)
            .Select(x => x.TechnicalConnectionId)
            .SingleAsync(cancellationToken);
        var accountTechnicalConnection = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountId == account.Id
                                      && x.ConnectorId == connectorId, cancellationToken);
        if (accountTechnicalConnection is null)
        {
            accountTechnicalConnection = new AccountTechnicalConnection
            {
                AccountId = account.Id,
                TechnicalConnectionId = technicalConnectionId,
                ConnectorId = connectorId,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = "PermissionTask"
            };
            _db.AccountTechnicalConnections.Add(accountTechnicalConnection);
            await _db.SaveChangesAsync(cancellationToken);
        }
        task.AccountTechnicalConnectionId = accountTechnicalConnection.Id;
        return await PersistAccessRemediationTaskAsync(task, idempotencyKey, cancellationToken);
    }

    private async Task<AccessRemediationTask> CreateRoleTaskAsync(
        Person person,
        Account account,
        TechnicalRole role,
        Connector connector,
        TechnicalAccessRuntimeCommand command,
        TechnicalAccessRuntimeCommand? queryCommand,
        TechnicalAccessRuntimeCommand verificationCommand,
        TechnicalAccessRuntimeCommand rollbackCommand,
        bool requiresIndependentVerification,
        string operation,
        string source,
        string? reason,
        bool canExecute,
        EffectiveRoleGovernancePolicy effectivePolicy,
        string idempotencyKey,
        TechnicalRoleResolution resolution,
        TechnicalRoleResolvedTarget resolvedTarget,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>? assignmentSources,
        AccessImpactRequest request,
        CancellationToken cancellationToken
    )
    {
        var taskNumber = BuildAccessRemediationTaskNumber(
            idempotencyKey,
            TechnicalRoleResolvedKinds.TechnicalRole,
            account.Id,
            role.Id,
            command.Id,
            operation);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.TaskNumber == taskNumber, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }
        }

        var remediationType = NormalizeOperation(operation) == TechnicalPermissionOperationTypes.Revoke
            ? "AutomaticRoleRevoke"
            : "AutomaticRoleGrant";
        var applicationConnectorAccountRecipientId = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountTechnicalConnection.AccountId == account.Id
                        && x.BusinessApplicationConnector.BusinessApplicationId == role.BusinessApplicationId
                        && x.BusinessApplicationConnector.ConnectorId == role.ConnectorId
                        && ActiveStatuses.Contains(x.Status))
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        await SupersedeOppositeRoleTasksAsync(
            account.Id,
            applicationConnectorAccountRecipientId,
            role.ConnectorId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Conector."),
            role.Id,
            remediationType,
            cancellationToken);
        AccessRemediationTask? activeTask;
        while ((activeTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountId == account.Id
                                      && x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId
                                      && x.ConnectorId == role.ConnectorId
                                      && x.TechnicalRoleId == role.Id
                                      && x.RemediationType == remediationType
                                      && ActiveRemediationTaskStatuses.Contains(x.Status), cancellationToken)) is not null)
        {
            var refreshed = await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(_db, activeTask, ct =>
            {
                activeTask.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(assignmentSources ?? []);
                return Task.CompletedTask;
            }, cancellationToken);
            if (refreshed is null) continue;
            return activeTask;
        }

        var connectorContext = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id == role.ConnectorId)
            .Select(x => new { x.TechnicalConnectionId, x.TechnicalConnection.TechnicalPlatformId })
            .SingleOrDefaultAsync(cancellationToken);
        if (connectorContext is null || connectorContext.TechnicalPlatformId <= 0)
        {
            throw new InvalidOperationException("El Conector del Rol Técnico no tiene una Plataforma Técnica asociada.");
        }
        var technicalPlatformId = connectorContext.TechnicalPlatformId;

        var operationSnapshot = BuildResolvedRoleEffectiveOperationSnapshot(
            command,
            operation,
            queryCommand,
            verificationCommand,
            rollbackCommand,
            requiresIndependentVerification,
            resolution,
            resolvedTarget);
        if (connector.SupportsRemediation && !connector.ReadOnlyMode)
            operationSnapshot = await OdbcOperationDestination.FreezeAsync(_db, _secrets, connector, operationSnapshot, cancellationToken);
        var task = new AccessRemediationTask
        {
            ApprovalOriginExecutionQueueItemId = request.InternalOriginExecutionQueueItemId,
            OperationReasonContextJson = request.InternalOperationReasonContext is { } context
                ? OperationReasonContextStorage.Write(context) : string.Empty,
            TaskNumber = taskNumber,
            RemediationType = remediationType,
            RecommendedAction = NormalizeOperation(operation) == TechnicalPermissionOperationTypes.Revoke
                ? "Revocar Rol Técnico en plataforma"
                : "Asignar Rol Técnico en plataforma",
            TechnicalPlatformId = technicalPlatformId,
            BusinessApplicationId = role.BusinessApplicationId,
            PersonId = person.Id,
            AccountId = account.Id,
            ApplicationConnectorAccountRecipientId = applicationConnectorAccountRecipientId,
            ConnectorId = role.ConnectorId,
            TechnicalRoleId = role.Id,
            EffectiveOperationHash = operationSnapshot.Hash,
            EffectiveOperationSnapshotJson = operationSnapshot.Json,
            AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(assignmentSources ?? []),
            Status = effectivePolicy.RequiredApprovalCount > 0
                ? AccessRemediationStatuses.PendingApproval
                : canExecute ? AccessRemediationStatuses.PendingExecution : AccessRemediationStatuses.Created,
            Comment = AppendNote(source, reason),
            EffectiveGovernancePolicyName = effectivePolicy.Name,
            GovernancePolicyIds = string.Join(",", effectivePolicy.PolicyIds),
            RequiresJustification = effectivePolicy.RequiresJustification,
            Justification = reason?.Trim() ?? string.Empty,
            RequiredApprovalCount = effectivePolicy.RequiredApprovalCount,
            ApprovalLevelsForNewWorkflow = effectivePolicy.ApprovalLevels?.ToList(),
            AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken),
            RequiresEvidence = effectivePolicy.RequiresEvidence,
            IsAutomatic = true,
            IsDryRunOnly = !canExecute
        };
        var accountTechnicalConnection = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountId == account.Id
                                      && x.ConnectorId == role.ConnectorId, cancellationToken);
        if (accountTechnicalConnection is null)
        {
            accountTechnicalConnection = new AccountTechnicalConnection
            {
                AccountId = account.Id,
                TechnicalConnectionId = connectorContext.TechnicalConnectionId,
                ConnectorId = role.ConnectorId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Conector."),
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = "RoleTask"
            };
            _db.AccountTechnicalConnections.Add(accountTechnicalConnection);
            await _db.SaveChangesAsync(cancellationToken);
        }
        task.AccountTechnicalConnectionId = accountTechnicalConnection.Id;
        return await PersistAccessRemediationTaskAsync(task, idempotencyKey, cancellationToken);
    }

    private async Task SupersedeOppositeRoleTasksAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        long connectorId,
        long technicalRoleId,
        string remediationType,
        CancellationToken cancellationToken
    )
    {
        var oppositeRemediationType = remediationType.Equals("AutomaticRoleRevoke", StringComparison.OrdinalIgnoreCase)
            ? "AutomaticRoleGrant"
            : "AutomaticRoleRevoke";
        var oppositeTasks = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountId == accountId
                        && x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId
                        && x.ConnectorId == connectorId
                        && x.TechnicalRoleId == technicalRoleId
                        && x.RemediationType == oppositeRemediationType
                        && ActiveRemediationTaskStatuses.Contains(x.Status))
            .ToListAsync(cancellationToken);
        if (oppositeTasks.Count == 0)
        {
            return;
        }

        var oppositeTaskIds = oppositeTasks.Select(x => x.Id).ToArray();
        var activeQueueStatuses = new[]
        {
            ExecutionQueueStatuses.Queued,
            ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Running,
            ExecutionQueueStatuses.Retry,
            ExecutionQueueStatuses.Paused
        };
        var queueItems = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == nameof(AccessRemediationTask)
                        && x.EntityId.HasValue
                        && oppositeTaskIds.Contains(x.EntityId.Value)
                        && activeQueueStatuses.Contains(x.Status))
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        const string cancellationReason = "La tarea fue sustituida por el estado esperado más reciente antes de iniciar la operación externa.";
        foreach (var oppositeTask in oppositeTasks)
        {
            var relatedQueueItems = queueItems.Where(x => x.EntityId == oppositeTask.Id).ToArray();
            if (oppositeTask.Status == AccessRemediationStatuses.Running
                || relatedQueueItems.Any(x => x.Status == ExecutionQueueStatuses.Running))
            {
                continue;
            }
            oppositeTask.Status = AccessRemediationStatuses.Cancelled;
            oppositeTask.Comment = AppendNote(oppositeTask.Comment, cancellationReason);
            oppositeTask.ErrorMessage = string.Empty;
            oppositeTask.UpdatedAt = now;
            foreach (var queueItem in relatedQueueItems)
            {
                queueItem.Status = ExecutionQueueStatuses.Cancelled;
                queueItem.CancelRequested = true;
                queueItem.CancelRequestedAt = now;
                queueItem.CancelReason = cancellationReason;
                queueItem.FinishedAt = now;
                queueItem.LockedUntil = null;
                queueItem.LockedByWorkerName = string.Empty;
                queueItem.ProgressMessage = "Cancelado porque cambió el acceso esperado";
                queueItem.LastProgressAt = now;
            }
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task SupersedeOppositePermissionTasksAsync(
        long accountId,
        long? applicationConnectorAccountRecipientId,
        long connectorId,
        long technicalPermissionId,
        string remediationType,
        CancellationToken cancellationToken
    )
    {
        var oppositeRemediationType = remediationType.Equals("AutomaticPermissionRevoke", StringComparison.OrdinalIgnoreCase)
            ? "AutomaticPermissionGrant"
            : "AutomaticPermissionRevoke";
        var oppositeTasks = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountId == accountId
                        && x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId
                        && x.ConnectorId == connectorId
                        && x.TechnicalPermissionId == technicalPermissionId
                        && x.RemediationType == oppositeRemediationType
                        && ActiveRemediationTaskStatuses.Contains(x.Status))
            .ToListAsync(cancellationToken);
        if (oppositeTasks.Count == 0)
        {
            return;
        }

        var oppositeTaskIds = oppositeTasks.Select(x => x.Id).ToArray();
        var activeQueueStatuses = new[]
        {
            ExecutionQueueStatuses.Queued,
            ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Running,
            ExecutionQueueStatuses.Retry,
            ExecutionQueueStatuses.Paused
        };
        var queueItems = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == nameof(AccessRemediationTask)
                        && x.EntityId.HasValue
                        && oppositeTaskIds.Contains(x.EntityId.Value)
                        && activeQueueStatuses.Contains(x.Status))
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        const string reason = "La tarea fue sustituida por el estado esperado más reciente antes de iniciar la operación externa.";

        foreach (var oppositeTask in oppositeTasks)
        {
            var relatedQueueItems = queueItems.Where(x => x.EntityId == oppositeTask.Id).ToArray();
            if (oppositeTask.Status == AccessRemediationStatuses.Running
                || relatedQueueItems.Any(x => x.Status == ExecutionQueueStatuses.Running))
            {
                continue;
            }

            oppositeTask.Status = AccessRemediationStatuses.Cancelled;
            oppositeTask.Comment = AppendNote(oppositeTask.Comment, reason);
            oppositeTask.ErrorMessage = string.Empty;
            oppositeTask.UpdatedAt = now;
            foreach (var queueItem in relatedQueueItems)
            {
                queueItem.Status = ExecutionQueueStatuses.Cancelled;
                queueItem.CancelRequested = true;
                queueItem.CancelRequestedAt = now;
                queueItem.CancelReason = reason;
                queueItem.FinishedAt = now;
                queueItem.LockedUntil = null;
                queueItem.LockedByWorkerName = string.Empty;
                queueItem.ProgressMessage = "Cancelado porque cambió el acceso esperado";
                queueItem.LastProgressAt = now;
            }
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<EffectiveRoleGovernancePolicy> ResolveRoleGovernancePolicyAsync(
        long technicalRoleId,
        TechnicalRoleResolution resolution,
        string operation,
        CancellationToken cancellationToken
    )
    {
        if (_governancePolicies is null)
        {
            return new EffectiveRoleGovernancePolicy([], "Sin política aplicable", false, 0, false);
        }

        var policy = await _governancePolicies.ResolveForTechnicalRoleAsync(technicalRoleId, operation, cancellationToken);
        return new EffectiveRoleGovernancePolicy(policy.PolicyIds, policy.EffectivePolicyName, policy.RequiresJustification,
            policy.RequiredApprovalCount, policy.RequiresEvidence, policy.ApprovalLevels);
    }

    private static void SupplyTaskJustification(
        AccessRemediationTask task,
        string? justification
    )
    {
        if (string.IsNullOrWhiteSpace(task.Justification) && !string.IsNullOrWhiteSpace(justification))
        {
            task.Justification = justification.Trim();
        }
    }

    private async Task<string?> ReadContextualAccessBlockAsync(AccessRemediationTask task, CancellationToken ct)
    {
        var workflow = await ApprovalWorkflowPersistence.ReadCurrentAccessAsync(_db, task, ct);
        if (workflow?.Resolution is not { } resolution) return null;
        return resolution.BlockReason ?? await AccessApprovalPolicyValidity.CheckAsync(_db, AccessApprovalPolicyState.From(task), workflow, ct)
            ?? (task.ApprovalCount >= task.RequiredApprovalCount
                && !await AccessApprovalPolicyValidity.HasContextualAuthorizationAsync(_db, task, workflow, ct)
                ? "La solicitud todavía tiene decisiones de aprobación pendientes." : null);
    }

    private async Task<AccessRemediationTask> PersistAccessRemediationTaskAsync(
        AccessRemediationTask task,
        string idempotencyKey,
        CancellationToken cancellationToken
    )
    {
        _db.AccessRemediationTasks.Add(task);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return task;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            _db.Entry(task).State = EntityState.Detached;
            await _db.SaveChangesAsync(cancellationToken);
            var existingByNumber = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.TaskNumber == task.TaskNumber, cancellationToken);
            if (existingByNumber is not null)
            {
                return existingByNumber;
            }

            if (task.AccountId.HasValue && task.ConnectorId.HasValue && task.TechnicalPermissionId.HasValue)
            {
                var existingActiveOperation = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => !x.IsDeleted
                                              && x.AccountId == task.AccountId
                                              && x.ApplicationConnectorAccountRecipientId == task.ApplicationConnectorAccountRecipientId
                                              && x.ConnectorId == task.ConnectorId
                                              && x.TechnicalPermissionId == task.TechnicalPermissionId
                                              && x.RemediationType == task.RemediationType
                                              && ActiveRemediationTaskStatuses.Contains(x.Status), cancellationToken);
                if (existingActiveOperation is not null)
                {
                    return existingActiveOperation;
                }
            }
            throw;
        }
    }

    private async Task<AccessRemediationConcurrencyResolution> ResolveConcurrencyFailureMessageAsync(
        AccessRemediationTask task,
        bool platformEffectPossible,
        CancellationToken cancellationToken
    )
    {
        if (task.AccountTechnicalConnectionId.HasValue)
        {
            var resolutionStatus = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == task.AccountTechnicalConnectionId.Value)
                .Select(x => x.ResolutionStatus)
                .FirstOrDefaultAsync(cancellationToken);
            if (resolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict)
            {
                return new AccessRemediationConcurrencyResolution(
                    "ACCESS_REMEDIATION_EXTERNAL_IDENTITY_CONFLICT",
                    "La identidad externa está vinculada a otra Cuenta interna. La operación quedó bloqueada para investigación gobernada.",
                    Retryable: false,
                    Phase: "ResolucionIdentidad",
                    Decision: "No reintentar automáticamente; resolver el conflicto de identidad antes de reenviar la tarea.");
            }
            if (resolutionStatus == AccountTechnicalConnectionResolutionStatuses.Recreated)
            {
                return new AccessRemediationConcurrencyResolution(
                    "ACCESS_REMEDIATION_EXTERNAL_IDENTITY_RECREATED",
                    "La plataforma externa informó un objeto distinto del vinculado previamente. La operación quedó bloqueada y requiere investigación.",
                    Retryable: false,
                    Phase: "ResolucionIdentidad",
                    Decision: "No reintentar automáticamente; verificar la identidad recreada y su evidencia antes de reenviar la tarea.");
            }
        }

        return CreateGenericAccessRemediationConcurrencyResolution(platformEffectPossible);
    }

    private static string BuildDirectPermissionCommand(
        TechnicalPermission permission,
        Account account,
        Connector? connector,
        string operation
    )
    {
        var platform = connector?.TechnicalConnection.Type ?? "Plataforma";
        return $"{operation}TechnicalPermission {permission.Code} -> {account.Username} [{platform}]";
    }

    internal static TechnicalAccessRuntimeCommand? BuildRuntimeCommand(
        TechnicalPermission permission,
        IReadOnlyList<TechnicalPermissionOperation> operations,
        string operation
    )
    {
        var operationType = NormalizeOperation(operation);
        var current = operations.FirstOrDefault(x => x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase));
        if (current is null)
        {
            return null;
        }

        string Template(
            string type
        )
        {
            return operations.FirstOrDefault(x => x.OperationType.Equals(type, StringComparison.OrdinalIgnoreCase)
                && x.ExecutionMode != TechnicalPermissionExecutionModes.Unavailable)?.CommandTemplate ?? string.Empty;
        }

        return new TechnicalAccessRuntimeCommand(
            current.Id,
            $"SATAXIS-PERM-{permission.Code}-{operationType}",
            TechnicalRoleResolvedKinds.TechnicalPermission,
            permission.Id,
            permission.ConnectorId,
            Template(TechnicalPermissionOperationTypes.Query),
            Template(TechnicalPermissionOperationTypes.Grant),
            Template(TechnicalPermissionOperationTypes.Revoke),
            Template(TechnicalPermissionOperationTypes.Verify),
            Template(TechnicalPermissionOperationTypes.Rollback),
            current.ExecutionMode,
            current.TimeoutSeconds,
            current.MaxRetries,
            current.IdempotencyMode ?? TechnicalPermissionIdempotencyModes.None)
        { AccessDefinitionFingerprint = AccessDefinitionFingerprint(null, permission, null),
          AuthorizationFingerprint = AccessOperationAuthorization.DefinitionFingerprint(null, permission, null) };
    }

    internal static TechnicalAccessRuntimeCommand? BuildRuntimeCommand(
        TechnicalPermission permission,
        IReadOnlyList<TechnicalPermissionOperation> operations,
        string operation,
        Connector connector,
        IReadOnlyList<ConnectorOperationConfiguration> connectorOperations
    )
    {
        var operationType = NormalizeOperation(operation);
        var current = operations.FirstOrDefault(x => x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase));
        if (current is null)
        {
            return null;
        }

        ConnectorOperationConfigurationModel Effective(
            string type
        )
        {
            var permissionOperation = operations.FirstOrDefault(x =>
                x.OperationType.Equals(type, StringComparison.OrdinalIgnoreCase)) ?? new TechnicalPermissionOperation
            {
                TechnicalPermissionId = permission.Id,
                OperationType = type,
                ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector,
                Status = "Active"
            };
            var connectorOperation = connectorOperations.FirstOrDefault(x => x.OperationType.Equals(type, StringComparison.OrdinalIgnoreCase));
            return ConnectorOperationConfigurationService.Resolve(connector, connectorOperation, permissionOperation, permission.AccessMechanismId);
        }

        var query = Effective(TechnicalPermissionOperationTypes.Query);
        var grant = Effective(TechnicalPermissionOperationTypes.Grant);
        var revoke = Effective(TechnicalPermissionOperationTypes.Revoke);
        var verify = Effective(TechnicalPermissionOperationTypes.Verify);
        var rollback = Effective(TechnicalPermissionOperationTypes.Rollback);
        var selected = operationType switch
        {
            TechnicalPermissionOperationTypes.Query => query,
            TechnicalPermissionOperationTypes.Revoke => revoke,
            TechnicalPermissionOperationTypes.Verify => verify,
            TechnicalPermissionOperationTypes.Rollback => rollback,
            _ => grant
        };
        return new TechnicalAccessRuntimeCommand(
            current.Id,
            $"SATAXIS-PERM-{permission.Code}-{operationType}",
            TechnicalRoleResolvedKinds.TechnicalPermission,
            permission.Id,
            permission.ConnectorId,
            query.ExecutionMode == TechnicalPermissionExecutionModes.Automatic ? query.CommandTemplate ?? string.Empty : string.Empty,
            grant.CommandTemplate ?? string.Empty,
            revoke.CommandTemplate ?? string.Empty,
            verify.CommandTemplate ?? string.Empty,
            rollback.CommandTemplate ?? string.Empty,
            selected.ExecutionMode,
            selected.TimeoutSeconds,
            selected.MaxRetries,
            selected.IdempotencyMode)
        { AccessDefinitionFingerprint = AccessDefinitionFingerprint(connector, permission, null),
          AuthorizationFingerprint = AccessOperationAuthorization.DefinitionFingerprint(connector, permission, null) };
    }

    internal static TechnicalAccessRuntimeCommand BuildRuntimeCommand(
        TechnicalRole role,
        IReadOnlyList<TechnicalRoleOperation> operations,
        string operation,
        Connector connector,
        IReadOnlyList<ConnectorOperationConfiguration> connectorOperations
    )
    {
        var operationType = NormalizeOperation(operation);

        ConnectorOperationConfigurationModel Effective(
            string type
        )
        {
            var roleOperation = operations.FirstOrDefault(x =>
                x.OperationType.Equals(type, StringComparison.OrdinalIgnoreCase)) ?? new TechnicalRoleOperation
            {
                TechnicalRoleId = role.Id,
                OperationType = type,
                ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited,
                Status = "Active"
            };
            var connectorOperation = connectorOperations.FirstOrDefault(x =>
                x.OperationType.Equals(type, StringComparison.OrdinalIgnoreCase));
            return ConnectorOperationConfigurationService.Resolve(connector, connectorOperation, roleOperation, role.AccessMechanismId);
        }

        var query = Effective(TechnicalPermissionOperationTypes.Query);
        var grant = Effective(TechnicalPermissionOperationTypes.Grant);
        var revoke = Effective(TechnicalPermissionOperationTypes.Revoke);
        var verify = Effective(TechnicalPermissionOperationTypes.Verify);
        var rollback = Effective(TechnicalPermissionOperationTypes.Rollback);
        var selected = operationType switch
        {
            TechnicalPermissionOperationTypes.Query => query,
            TechnicalPermissionOperationTypes.Revoke => revoke,
            TechnicalPermissionOperationTypes.Verify => verify,
            TechnicalPermissionOperationTypes.Rollback => rollback,
            _ => grant
        };
        var selectedOperation = operations.FirstOrDefault(x =>
            x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase));
        return new TechnicalAccessRuntimeCommand(
            selectedOperation?.Id ?? 0,
            $"SATAXIS-ROLE-{role.Code}-{operationType}",
            TechnicalRoleResolvedKinds.TechnicalRole,
            role.Id,
            role.ConnectorId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Conector."),
            query.ExecutionMode == TechnicalPermissionExecutionModes.Automatic ? query.CommandTemplate ?? string.Empty : string.Empty,
            grant.CommandTemplate ?? string.Empty,
            revoke.CommandTemplate ?? string.Empty,
            verify.CommandTemplate ?? string.Empty,
            rollback.CommandTemplate ?? string.Empty,
            selected.ExecutionMode,
            selected.TimeoutSeconds,
            selected.MaxRetries,
            selected.IdempotencyMode)
        { AccessDefinitionFingerprint = AccessDefinitionFingerprint(connector, null, role),
          AuthorizationFingerprint = AccessOperationAuthorization.DefinitionFingerprint(connector, null, role) };
    }

    internal static string AccessDefinitionFingerprint(Connector? connector, TechnicalPermission? permission, TechnicalRole? role)
    {
        var mechanismId = permission?.AccessMechanismId ?? role?.AccessMechanismId;
        var mechanism = connector is null ? null : ConnectorAccessMechanisms.Read(connector).SingleOrDefault(x => x.Id == mechanismId);
        var canonical = JsonSerializer.Serialize(new
        {
            ResourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId,
            Action = permission?.Action ?? role?.Action, AccessRight = permission?.AccessRight ?? role?.AccessRight, AccessMechanismId = mechanismId,
            Mechanism = mechanism is null ? null : mechanism with { Name = "", Operations = [] },
            connector?.TechnicalConnectionId,
            AccountSource = connector is null ? null : ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope
        });
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    internal static (string Json, string Hash) BuildEffectiveOperationSnapshot(
        TechnicalAccessRuntimeCommand? command,
        string operation,
        TechnicalAccessRuntimeCommand? queryCommand = null,
        TechnicalAccessRuntimeCommand? verificationCommand = null,
        TechnicalAccessRuntimeCommand? rollbackCommand = null,
        bool requiresIndependentVerification = false
    )
    {
        var normalizedOperation = NormalizeOperation(operation);
        var template = command is null ? string.Empty : normalizedOperation switch
        {
            "Grant" => command.GrantCommandTemplate,
            "Revoke" => command.RevokeCommandTemplate,
            "Verify" => command.VerificationCommandTemplate,
            "Rollback" => command.RollbackCommandTemplate,
            _ => command.QueryCommandTemplate
        };
        var templateHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(template ?? string.Empty)));
        var queryTemplateHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(queryCommand?.QueryCommandTemplate ?? string.Empty)));
        var verificationTemplateHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(verificationCommand?.VerificationCommandTemplate ?? string.Empty)));
        var rollbackTemplateHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(rollbackCommand?.RollbackCommandTemplate ?? string.Empty)));
        var json = JsonSerializer.Serialize(new
        {
            Operation = normalizedOperation,
            TechnicalPermissionOperationId = command?.Id,
            command?.TargetKind,
            command?.TargetId,
            command?.ConnectorId,
            command?.ExecutionMode,
            command?.TimeoutSeconds,
            command?.MaxRetries,
            command?.IdempotencyMode,
            command?.AccessDefinitionFingerprint,
            command?.AuthorizationFingerprint,
            TemplateHash = templateHash,
            PreOperationQuery = queryCommand is null ? null : new
            {
                TechnicalPermissionOperationId = queryCommand.Id,
                queryCommand.ExecutionMode,
                queryCommand.TimeoutSeconds,
                queryCommand.MaxRetries,
                queryCommand.IdempotencyMode,
                TemplateHash = queryTemplateHash
            },
            RequiresIndependentVerification = requiresIndependentVerification,
            Verification = requiresIndependentVerification ? new
            {
                TechnicalPermissionOperationId = verificationCommand?.Id,
                verificationCommand?.ExecutionMode,
                verificationCommand?.TimeoutSeconds,
                verificationCommand?.MaxRetries,
                verificationCommand?.IdempotencyMode,
                TemplateHash = verificationTemplateHash
            } : null,
            Rollback = requiresIndependentVerification ? new
            {
                TechnicalPermissionOperationId = rollbackCommand?.Id,
                rollbackCommand?.ExecutionMode,
                rollbackCommand?.TimeoutSeconds,
                rollbackCommand?.MaxRetries,
                rollbackCommand?.IdempotencyMode,
                TemplateHash = rollbackTemplateHash
            } : null
        });
        return (json, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(json))));
    }

    internal static (string Json, string Hash) BuildResolvedRoleEffectiveOperationSnapshot(
        TechnicalAccessRuntimeCommand command,
        string operation,
        TechnicalAccessRuntimeCommand? queryCommand,
        TechnicalAccessRuntimeCommand? verificationCommand,
        TechnicalAccessRuntimeCommand? rollbackCommand,
        bool requiresIndependentVerification,
        TechnicalRoleResolution resolution,
        TechnicalRoleResolvedTarget resolvedTarget
    )
    {
        var effectiveOperation = BuildEffectiveOperationSnapshot(
            command,
            operation,
            queryCommand,
            verificationCommand,
            rollbackCommand,
            requiresIndependentVerification);
        using var effectiveDocument = JsonDocument.Parse(effectiveOperation.Json);
        var json = JsonSerializer.Serialize(new
        {
            EffectiveOperation = effectiveDocument.RootElement.Clone(),
            RoleResolution = new
            {
                resolution.ResolutionFingerprint,
                AuthorizationFingerprint = AccessOperationAuthorization.RoleScopeFingerprint(resolution),
                resolution.RequestedRoleIds,
                resolvedTarget.TargetKind,
                resolvedTarget.TargetId,
                resolvedTarget.Paths
            }
        });
        return (json, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(json))));
    }

    private async Task<TechnicalRoleExecutionPlan> LoadTechnicalRoleExecutionPlanAsync(
        TechnicalRole role,
        string operation,
        CancellationToken cancellationToken
    )
    {
        return await LoadTechnicalRoleExecutionPlanAsync([role], operation, cancellationToken);
    }

    private async Task<TechnicalRoleExecutionPlan> LoadTechnicalRoleExecutionPlanAsync(
        IReadOnlyCollection<TechnicalRole> requestedRoles,
        string operation,
        CancellationToken cancellationToken
    )
    {
        if (requestedRoles.Count == 0)
        {
            throw new InvalidOperationException("Debe indicar al menos un Rol Técnico para resolver la operación.");
        }
        var resolution = await new TechnicalRoleGraphResolutionService(_db)
            .ResolveAsync(requestedRoles.Select(role => role.Id), NormalizeOperation(operation), cancellationToken);
        var roleIds = resolution.RequestedRoleIds
            .Concat(resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole).Select(target => target.TargetId))
            .Concat(resolution.Targets.SelectMany(target => target.Paths).SelectMany(path => path).Select(step => step.TechnicalRoleId))
            .Concat(resolution.EffectiveCapabilities.SelectMany(capability => capability.Paths).SelectMany(path => path).Select(step => step.TechnicalRoleId))
            .Distinct().ToArray();
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleIds.Contains(x.Id))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var permissionIds = resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission)
            .Select(target => target.TargetId).Concat(resolution.EffectiveCapabilities.Select(capability => capability.TechnicalPermissionId))
            .Distinct().ToArray();
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && permissionIds.Contains(x.Id))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        return new TechnicalRoleExecutionPlan(
            resolution,
            roles.ToDictionary(x => x.Id),
            permissions.ToDictionary(x => x.Id));
    }

    private async Task<List<TechnicalRole>> LoadRolesExpectedByLaborRoleAsync(
        long laborRoleId,
        CancellationToken cancellationToken
    )
    {
        var roleIds = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.LaborRoleId == laborRoleId)
            .Select(x => x.TechnicalRoleId)
            .ToListAsync(cancellationToken);
        roleIds = await ExpandRoleIdsAsync(roleIds, cancellationToken);
        if (roleIds.Count == 0)
        {
            return new List<TechnicalRole>();
        }
        return await _db.TechnicalRoles.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleIds.Contains(x.Id))
            .OrderBy(x => x.BusinessApplicationId).ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<TechnicalPermission>> LoadDirectPermissionsExpectedByLaborRolesAsync(
        IEnumerable<long> laborRoleIds,
        CancellationToken cancellationToken
    )
    {
        var ids = laborRoleIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new List<TechnicalPermission>();
        }
        var permissionIds = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ids.Contains(x.LaborRoleId))
            .Select(x => x.TechnicalPermissionId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (permissionIds.Count == 0)
        {
            return new List<TechnicalPermission>();
        }

        var technicalRoleIds = new HashSet<long>();
        foreach (var laborRoleId in ids)
        {
            technicalRoleIds.UnionWith((await LoadRolesExpectedByLaborRoleAsync(laborRoleId, cancellationToken)).Select(x => x.Id));
        }
        if (technicalRoleIds.Count > 0)
        {
            var covered = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => technicalRoleIds.Contains(x.TechnicalRoleId))
                .Select(x => x.TechnicalPermissionId)
                .Distinct()
                .ToListAsync(cancellationToken);
            permissionIds.RemoveAll(covered.Contains);
        }

        return await _db.TechnicalPermissions.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && permissionIds.Contains(x.Id))
            .OrderBy(x => x.BusinessApplicationId).ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    private async Task<bool> IsPermissionExpectedByActiveLaborAsync(
        long personId,
        long technicalPermissionId,
        long? excludedAssignmentId,
        CancellationToken cancellationToken
    )
    {
        var laborRoleIds = await LoadActiveFormalLaborRoleIdsAsync(
            personId,
            organizationalAssignmentId: null,
            excludedPersonAdditionalLaborRoleAssignmentId: excludedAssignmentId,
                    cancellationToken: cancellationToken);
        if (laborRoleIds.Count == 0)
        {
            return false;
        }

        var explicitPermission = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && laborRoleIds.Contains(x.LaborRoleId)
                           && x.TechnicalPermissionId == technicalPermissionId,
                cancellationToken);
        if (explicitPermission)
        {
            return true;
        }

        var roleIds = new HashSet<long>();
        foreach (var laborRoleId in laborRoleIds)
        {
            roleIds.UnionWith((await LoadRolesExpectedByLaborRoleAsync(laborRoleId, cancellationToken)).Select(x => x.Id));
        }
        return roleIds.Count > 0 && await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => roleIds.Contains(x.TechnicalRoleId) && x.TechnicalPermissionId == technicalPermissionId, cancellationToken);
    }

    private async Task<Dictionary<string, string>> BuildPayloadAsync(
        Person? person,
        Account account,
        TechnicalRole? role,
        TechnicalPermission? directPermission,
        Connector connector,
        TechnicalAccessRuntimeCommand? command,
        string operation,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? preparedConfiguration = null
    )
    {
        using var preparation = CertificationPerformanceSession.Measure("identidad.payload", connector.PublicId);
        var config = preparedConfiguration ?? await LoadTechnicalConnectionParameterAsync(connector, cancellationToken);
        var businessApplicationId = role?.BusinessApplicationId ?? directPermission?.BusinessApplicationId;
        var application = businessApplicationId.HasValue
            ? await _db.BusinessApplications
                .AsNoTracking()
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    item => item.Id == businessApplicationId.Value,
                    cancellationToken
                )
            : null;
        var permission = directPermission ?? (command is { TargetKind: TechnicalRoleResolvedKinds.TechnicalPermission }
            ? await _db.TechnicalPermissions
                .AsNoTracking()
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    item => item.Id == command.TargetId && !item.IsDeleted,
                    cancellationToken
                )
            : null);
        var technicalAccessResourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId;
        var resource = technicalAccessResourceId.HasValue
            ? await _db.TechnicalAccessResources
                .AsNoTracking()
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    item => item.Id == technicalAccessResourceId.Value && !item.IsDeleted,
                    cancellationToken
                )
            : null;

        var payload = AccessImpactPayloadBuilder.Build(
            person,
            account,
            role,
            permission,
            connector,
            application,
            resource,
            config,
            operation,
            command?.Code ?? string.Empty,
            Guid.NewGuid().ToString("D")
        );
        // Estos hechos pertenecen al ejecutor, nunca a los parámetros del Conector.
        payload["externalMutationStarted"] = "false";
        payload["externalMutationSequence"] = "0";
        payload[OutstandingExternalEffectsKey] = "false";
        payload[IdempotentReplaySafeKey] = "true";
        payload[OriginalMutationOperationKey] = NormalizeOperation(operation);
        preparation?.Complete();
        return payload;
    }

    private async Task<ExternalAccountContext> LoadExternalAccountContextAsync(
        Account account,
        Connector connector,
        CancellationToken cancellationToken,
        long? requestedAccountTechnicalConnectionId = null
    )
    {
        var relation = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.AccountId == account.Id && x.ConnectorId == connector.Id
                && (!requestedAccountTechnicalConnectionId.HasValue || x.Id == requestedAccountTechnicalConnectionId), cancellationToken);
        if (relation is null)
        {
            return ExternalAccountContext.Pending("La identidad externa todavía no fue resuelta para este Conector.");
        }

        var canOperate = relation.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Verified
            or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified;
        canOperate &= !AccountIdentityContinuity.RequiresRevalidation(relation,
            ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope);
        return new ExternalAccountContext(
            canOperate,
            relation.ExternalAccountId ?? string.Empty,
            relation.ExternalAccountIdType ?? string.Empty,
            relation.ExternalScope ?? string.Empty,
            relation.ObservedAccountName ?? account.Username,
            relation.ObservedStatus ?? string.Empty,
            relation.ResolutionStatus,
            ReadResolutionEvidenceValue(relation.ResolutionEvidenceJson, "distinguishedName"),
            canOperate ? "Identidad externa resuelta." : "La identidad externa no está verificada para operar.");
    }

    internal async Task<bool> VerifyCapturedActiveDirectoryAccountAsync(
        Account account,
        Connector connector,
        long connectorRunId,
        string securityIdentifier,
        string objectGuid,
        string observedName,
        string observedStatus,
        string distinguishedName,
        bool allowNewRelation,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(securityIdentifier)
            || connector.TechnicalConnectionId <= 0
            || account.TechnicalPlatformId != connector.TechnicalConnection.TechnicalPlatformId)
        {
            return false;
        }

        var definitions = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorId == connector.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        if (definitions.Count == 0)
        {
            return false;
        }
        var definition = ConnectorAccountIdentification.From(connector, definitions[0].BusinessApplicationId);

        var relation = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.AccountId == account.Id
                                       && x.ConnectorId == connector.Id,
                cancellationToken);
        if (relation is null)
        {
            if (!allowNewRelation)
            {
                return false;
            }
            relation = new AccountTechnicalConnection
            {
                AccountId = account.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ConnectorId = connector.Id,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = $"Connector:{connector.Code}"
            };
            _db.AccountTechnicalConnections.Add(relation);
            await _db.SaveChangesAsync(cancellationToken);
        }
        if (relation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict)
        {
            return false;
        }

        var previousIdType = relation.ExternalAccountIdType ?? string.Empty;
        var previousIdWasStable = previousIdType.Contains("sid", StringComparison.OrdinalIgnoreCase)
                                  || previousIdType.Contains("guid", StringComparison.OrdinalIgnoreCase);
        var canReplaceExistingExternalIdentifier = string.IsNullOrWhiteSpace(relation.ExternalAccountId)
                                                   || !previousIdWasStable
                                                   || string.Equals(relation.ExternalAccountId, securityIdentifier, StringComparison.OrdinalIgnoreCase)
                                                   || string.Equals(relation.ExternalAccountId, objectGuid, StringComparison.OrdinalIgnoreCase);
        var evidence = JsonSerializer.Serialize(new
        {
            executor = "ActiveDirectoryCapture",
            connectorRunId,
            matchCount = 1,
            distinguishedName,
            samAccountName = observedName,
            objectGuid,
            securityIdentifier
        });
        var observation = new ExternalAccountObservation(
            1, securityIdentifier, "SID", definition.ExternalAccountScope, observedName,
            observedStatus, AccountTechnicalConnectionResolutionStatuses.Verified,
            distinguishedName, evidence, "Identidad AD verificada mediante la captura del Conector.",
            AlternativeExternalAccountId: objectGuid,
            CanReplaceExistingExternalIdentifier: canReplaceExistingExternalIdentifier);
        var result = await PersistExternalAccountResolutionAsync(
            relation, observation, definition, account, connector, cancellationToken);
        return result.CanOperate;
    }

    internal async Task<string?> ResolveSqlAccountIdForCaptureAsync(Account account, Connector connector,
        long applicationId, CancellationToken cancellationToken)
    {
        return (await ResolveSqlAccountForCaptureAsync(account, connector, applicationId,
            cancellationToken)).ExternalAccountId;
    }

    internal async Task<SqlCaptureAccountResolution> ResolveSqlAccountForCaptureAsync(Account account, Connector connector,
        long applicationId, CancellationToken cancellationToken,
        ICollection<CertificationExternalAccountAbsence>? confirmedAbsentAccounts = null)
    {
        // Una preparación por llamada; nunca se comparte configuración entre Cuentas, rutas o corridas.
        var config = await LoadTechnicalConnectionParameterAsync(connector, cancellationToken);
        var payload = await BuildPayloadAsync(null, account, null, null, connector, null, "CaptureResolution", cancellationToken, config);
        payload["applicationCode"] = await _db.BusinessApplications.Where(app => app.Id == applicationId)
            .Select(app => app.Code).SingleAsync(cancellationToken);
        var result = await ResolveExternalAccountAsync(account, connector, applicationId, payload,
            cancellationToken, forceFreshObservation: true, preparedConfiguration: config);
        if (!result.CanOperate && result.ConfirmedAbsenceEvidence is { } absenceEvidence)
            confirmedAbsentAccounts?.Add(new CertificationExternalAccountAbsence(account.Id, account.PersonId,
                account.Username, result.ExternalAccountId, result.ExternalAccountIdType,
                result.ExternalAccountScope, DateTimeOffset.UtcNow, absenceEvidence));
        return new SqlCaptureAccountResolution(
            result.CanOperate ? result.ExternalAccountId : null,
            result.FreshObservationStatus ?? result.ResolutionStatus,
            result.Message);
    }

    internal async Task<bool> VerifyCapturedSqlAccountAsync(
        Account account,
        Connector connector,
        long businessApplicationId,
        long connectorRunId,
        string observedName,
        CancellationToken cancellationToken,
        string? observedExternalAccountId = null)
    {
        if (connector.TechnicalConnectionId <= 0
            || account.TechnicalPlatformId != connector.TechnicalConnection.TechnicalPlatformId
            || string.IsNullOrWhiteSpace(observedName)) return false;

        var config = await LoadTechnicalConnectionParameterAsync(connector, cancellationToken);
        var payload = await BuildPayloadAsync(null, account, null, null, connector, null, "CaptureResolution", cancellationToken, config);
        payload["connectorRunId"] = connectorRunId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var application = await CertificationPerformanceSession.MeasureAsync("identidad.aplicacion", connector.PublicId,
            () => _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == businessApplicationId, cancellationToken));
        payload["applicationCode"] = application?.Code ?? string.Empty;
        var result = await ResolveExternalAccountAsync(account, connector, businessApplicationId, payload,
            cancellationToken, forceFreshObservation: true, preparedConfiguration: config);
        return result.CanOperate && string.Equals(result.ResolvedAccountName, observedName, StringComparison.Ordinal)
            && (string.IsNullOrEmpty(observedExternalAccountId)
                || string.Equals(result.ExternalAccountId, observedExternalAccountId, StringComparison.Ordinal));
    }
    private async Task<ExternalAccountContext> ResolveExternalAccountAsync(
        Account account,
        Connector connector,
        long businessApplicationId,
        IReadOnlyDictionary<string, string> payload,
        CancellationToken cancellationToken,
        long? requestedAccountTechnicalConnectionId = null,
        bool forceFreshObservation = false,
        bool preserveIdentityOnObservationFailure = true,
        IReadOnlyDictionary<string, string>? preparedConfiguration = null
    )
    {
        var link = await CertificationPerformanceSession.MeasureAsync("identidad.enlace", connector.PublicId,
            () => _db.BusinessApplicationConnectors.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.BusinessApplicationId == businessApplicationId
                                      && x.ConnectorId == connector.Id, cancellationToken));
        if (link is null)
        {
            return ExternalAccountContext.Pending("El Conector no tiene una definición de resolución habilitada para esta Aplicación.");
        }
        var definition = ConnectorAccountIdentification.From(connector, businessApplicationId);

        var relation = await CertificationPerformanceSession.MeasureAsync("identidad.relacion", connector.PublicId,
            () => _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountId == account.Id
                                      && x.ConnectorId == connector.Id
                                      && (!requestedAccountTechnicalConnectionId.HasValue || x.Id == requestedAccountTechnicalConnectionId.Value), cancellationToken));
        if (relation is null && requestedAccountTechnicalConnectionId.HasValue)
        {
            return ExternalAccountContext.Pending("La tarea no coincide con la relación Cuenta-Conector indicada. No se ejecutó ninguna operación.");
        }
        if (relation is null)
        {
            relation = new AccountTechnicalConnection
            {
                AccountId = account.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ConnectorId = connector.Id,
                ExternalAccountIdType = EmptyToNull(definition.ExternalAccountIdType),
                ExternalScope = EmptyToNull(definition.ExternalAccountScope),
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = "PermissionExecution"
            };
            _db.AccountTechnicalConnections.Add(relation);
            await _db.SaveChangesAsync(cancellationToken);
        }
        forceFreshObservation |= connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc
            || AccountIdentityContinuity.RequiresRevalidation(relation, definition.ExternalAccountScope);
        if (!forceFreshObservation && relation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Verified)
        {
            return new ExternalAccountContext(
                true,
                relation.ExternalAccountId ?? string.Empty,
                relation.ExternalAccountIdType ?? string.Empty,
                relation.ExternalScope ?? string.Empty,
                relation.ObservedAccountName ?? account.Username,
                relation.ObservedStatus ?? string.Empty,
                relation.ResolutionStatus,
                ReadResolutionEvidenceValue(relation.ResolutionEvidenceJson, "distinguishedName"),
                "La identidad externa ya estaba verificada para este Conector.");
        }
        if (relation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict)
        {
            return await PersistExternalAccountResolutionAsync(
                relation,
                ExternalAccountObservation.Conflict("La relación Cuenta-Conector está en conflicto y requiere resolución gobernada."),
                definition,
                account,
                connector,
                cancellationToken);
        }

        ExternalAccountObservation observation;
        try
        {
            var config = preparedConfiguration ?? await LoadTechnicalConnectionParameterAsync(connector, cancellationToken);
            var executor = AccessImpactExecutorSelector.ResolveExternalAccount(
                definition.AccountResolutionExecutorType,
                connector.TechnicalConnection.Type);
            observation = await CertificationPerformanceSession.MeasureAsync("identidad.consultaexterna", connector.PublicId,
                () => ResolveExternalAccountObservationAsync(
                executor,
                account,
                relation,
                definition,
                connector,
                config,
                payload,
                cancellationToken));

            if (observation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NotFound
                && !string.IsNullOrWhiteSpace(relation.ExternalAccountId))
            {
                var nameProbe = new AccountTechnicalConnection
                {
                    AccountId = relation.AccountId,
                    TechnicalConnectionId = relation.TechnicalConnectionId,
                    ConnectorId = relation.ConnectorId,
                    ExternalAccountIdType = relation.ExternalAccountIdType,
                    ExternalScope = relation.ExternalScope
                };
                var nameObservation = await CertificationPerformanceSession.MeasureAsync("identidad.consultaexternapornombre", connector.PublicId,
                    () => ResolveExternalAccountObservationAsync(
                    executor,
                    account,
                    nameProbe,
                    definition,
                    connector,
                    config,
                    payload,
                    cancellationToken));

                if (nameObservation.MatchCount > 0)
                {
                    observation = nameObservation with
                    {
                        Message = "El identificador externo previo no fue encontrado y el mismo nombre devolvió otro objeto. La vinculación no se reemplazará automáticamente."
                    };
                }
                else if (nameObservation.MatchCount != 0)
                {
                    observation = observation with { ConfirmedAbsenceEvidence = null };
                }
            }
        }
        catch (Exception error) when (error is OperationCanceledException
            || error is (SqlException or System.Data.Odbc.OdbcException) && cancellationToken.IsCancellationRequested)
        {
            if (_externalErrors is not null)
                await _externalErrors.CaptureAsync(error,
                    new(connector.TechnicalConnection.Type, "Consultar identidad externa", account.Username, connector.PublicId,
                        TaskId: Guid.TryParse(payload.GetValueOrDefault("correlationId"), out var cancelledTaskId) ? cancelledTaskId : null),
                    ExternalOperationErrorRedactor.Secrets(payload));
            if (error is OperationCanceledException) throw;
            // SqlClient también puede completar una lectura cancelada con SqlException.
            // No convertir la cancelación solicitada en evidencia de fallo de identidad.
            throw new OperationCanceledException("Se canceló la consulta de identidad externa.", error, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var capturedError = _externalErrors is null ? null : await _externalErrors.CaptureAsync(ex,
                    new(connector.TechnicalConnection.Type, "Resolver identidad externa", account.Username, connector.PublicId,
                        TaskId: Guid.TryParse(payload.GetValueOrDefault("correlationId"), out var resolutionTaskId) ? resolutionTaskId : null),
                    ExternalOperationErrorRedactor.Secrets(payload));
            var diagnostic = ex switch
            {
                SqlException { Number: 18456 or 18452 } sql =>
                    $" La autenticación SQL fue rechazada (código {sql.Number}).",
                SqlException { Number: -2 } sql =>
                    $" La consulta SQL agotó el tiempo de espera (código {sql.Number}).",
                SqlException { Number: 26 or 53 or 10060 or 10061 or 11001 } sql =>
                    $" No se pudo establecer la conexión SQL (código {sql.Number}).",
                SqlException { Number: 4060 } sql =>
                    $" No se pudo abrir la base SQL configurada (código {sql.Number}).",
                SqlException sql => $" La consulta SQL falló (código {sql.Number}).",
                TimeoutException => " La consulta agotó el tiempo de espera.",
                _ => string.Empty
            };
            observation = ExternalAccountObservation.TechnicalError(
                $"No se pudo consultar la identidad externa.{diagnostic} Revise la conexión, las credenciales y la disponibilidad del Conector; luego reintente manualmente.",
                RedactSensitivePayloadValues(ex.ToString(), payload)) with
                { ExternalError = capturedError, TransientFailure = AccessOperationExecutionPolicy.IsTransient(ex) };
        }

        if (observation.OdbcDestinationMismatch)
            return ExternalAccountContext.Pending(OdbcOperationDestination.MismatchMessage);

        if (_externalErrors is not null && observation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.TechnicalError
            && observation.ExternalError is null)
            observation = observation with { ExternalError = await _externalErrors.CaptureResultAsync(
                new(connector.TechnicalConnection.Type, "Consultar identidad externa", account.Username, connector.PublicId,
                    TaskId: Guid.TryParse(payload.GetValueOrDefault("correlationId"), out var resolutionResultTaskId) ? resolutionResultTaskId : null),
                observation.Message, observation.StandardError, observation.StandardOutput.Length > 0 ? observation.StandardOutput : observation.EvidenceJson,
                observation.ExitCode, observation.TimedOut, ExternalOperationErrorRedactor.Secrets(payload)) };
        if (forceFreshObservation && preserveIdentityOnObservationFailure
            && observation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.TechnicalError)
        {
            // Una falla técnica debe llegar a la captura aunque la identidad
            // también requiera revalidación. La relación previa no se modifica.
            return new ExternalAccountContext(false, relation.ExternalAccountId ?? string.Empty,
                relation.ExternalAccountIdType ?? string.Empty, relation.ExternalScope ?? string.Empty,
                relation.ObservedAccountName ?? account.Username, relation.ObservedStatus ?? string.Empty,
                relation.ResolutionStatus, ReadResolutionEvidenceValue(relation.ResolutionEvidenceJson, "distinguishedName"),
                observation.Message, null, observation.ResolutionStatus) with { TransientFailure = observation.TransientFailure };
        }

        if (AccountIdentityContinuity.RequiresRevalidation(relation, definition.ExternalAccountScope)
            && (observation.MatchCount != 1 || !AccountIdentityContinuity.CanRevalidate(relation,
                observation.ExternalAccountId, observation.ExternalAccountIdType, observation.EvidenceJson)))
        {
            if (forceFreshObservation && AccountTableAbsenceEvidence.Read(observation.ConfirmedAbsenceEvidence) is not null)
                return new ExternalAccountContext(false, relation.ExternalAccountId ?? string.Empty,
                    definition.ExternalAccountIdType, definition.ExternalAccountScope, account.Username, string.Empty,
                    relation.ResolutionStatus, string.Empty, observation.Message, observation.ConfirmedAbsenceEvidence,
                    observation.ResolutionStatus);
            return ExternalAccountContext.Pending(AccountIdentityContinuity.UnverifiedMessage);
        }

        if (forceFreshObservation && preserveIdentityOnObservationFailure && observation.ResolutionStatus is
            (AccountTechnicalConnectionResolutionStatuses.NotFound or AccountTechnicalConnectionResolutionStatuses.TechnicalError))
        {
            // Una consulta fallida bloquea esta operación, pero no borra la identidad
            // estable ni la evidencia de una verificación anterior.
            relation.LastOperationStatus = "FreshIdentityCheckFailed";
            relation.LastReconciledAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            return new ExternalAccountContext(false, relation.ExternalAccountId ?? string.Empty,
                relation.ExternalAccountIdType ?? string.Empty, relation.ExternalScope ?? string.Empty,
                relation.ObservedAccountName ?? account.Username, relation.ObservedStatus ?? string.Empty,
                relation.ResolutionStatus, ReadResolutionEvidenceValue(relation.ResolutionEvidenceJson, "distinguishedName"),
                observation.Message, observation.ConfirmedAbsenceEvidence,
                observation.ResolutionStatus) with { TransientFailure = observation.TransientFailure };
        }

        var resolved = await CertificationPerformanceSession.MeasureAsync("identidad.persistencia", connector.PublicId,
            () => PersistExternalAccountResolutionAsync(
            relation,
            observation,
            definition,
            account,
            connector,
            cancellationToken));
        return resolved with { TransientFailure = observation.TransientFailure };
    }

    private async Task<ExternalAccountContext> PersistExternalAccountResolutionCoreAsync(
        AccountTechnicalConnection relation,
        ExternalAccountObservation observation,
        ConnectorAccountIdentification definition,
        Account account,
        Connector connector,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var previousExternalId = relation.ExternalAccountId;
        if (observation.ExternalAccountId.Length > 256 || observation.ExternalAccountIdType.Length > 128
            || observation.ResolvedAccountName.Length > 450 || observation.ExternalAccountStatus.Length > 128)
            observation = ExternalAccountObservation.TechnicalError(
                "La identificación devolvió valores que superan los límites admitidos. No se truncó ni vinculó la identidad.");
        var status = observation.ResolutionStatus;
        var message = observation.Message;
        var canOperate = false;

        if (observation.MatchCount == 1)
        {
            if (!string.IsNullOrWhiteSpace(previousExternalId)
                && !string.IsNullOrWhiteSpace(observation.ExternalAccountId)
                && !string.Equals(previousExternalId, observation.ExternalAccountId, StringComparison.OrdinalIgnoreCase)
                && !observation.CanReplaceExistingExternalIdentifier)
            {
                status = AccountTechnicalConnectionResolutionStatuses.Recreated;
                message = "El nombre de la Cuenta ahora identifica otro objeto externo. No se reemplazó el identificador anterior.";
            }
            else if (!string.IsNullOrWhiteSpace(observation.ExternalAccountId))
            {
                status = observation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                    ? AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                    : AccountTechnicalConnectionResolutionStatuses.Verified;
                canOperate = true;
            }
            else
            {
                status = AccountTechnicalConnectionResolutionStatuses.NameMatched;
                message = "La Cuenta fue encontrada por nombre, pero la consulta no devolvió un identificador externo.";
            }
        }

        if (canOperate && !string.IsNullOrWhiteSpace(observation.ExternalAccountId))
        {
            var externalScope = definition.ExternalAccountScope;
            var alternativeExternalAccountId = observation.AlternativeExternalAccountId;
            using var collisionMeasurement = IdentityPersistencePerformanceScope.Measure(_db, "colisiones");
            var collisions = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.AccountId != account.Id
                            && x.TechnicalConnectionId == connector.TechnicalConnectionId
                            && (x.ExternalAccountId == observation.ExternalAccountId
                                || (!string.IsNullOrWhiteSpace(alternativeExternalAccountId)
                                    && x.ExternalAccountId == alternativeExternalAccountId))
                            && (x.ExternalAccountIdType == observation.ExternalAccountIdType
                                || (!string.IsNullOrWhiteSpace(alternativeExternalAccountId)
                                    && x.ExternalAccountId == alternativeExternalAccountId))
                            && x.ExternalScope == externalScope)
                .ToListAsync(cancellationToken);
            collisionMeasurement?.Complete(collisions.Count);
            collisionMeasurement?.Dispose();
            if (collisions.Count > 0)
            {
                using var conflictMeasurement = IdentityPersistencePerformanceScope.Measure(_db, "conflictos");
                status = AccountTechnicalConnectionResolutionStatuses.Conflict;
                canOperate = false;
                message = "La operación fue detenida porque otra Cuenta interna identifica el mismo objeto externo. Se requiere investigación gobernada.";
                foreach (var collision in collisions)
                {
                    collision.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Conflict;
                    collision.LastOperationStatus = "BlockedByExternalIdentityConflict";
                    collision.LastReconciledAt = now;
                }
                var conflictTaskExists = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                    .AnyAsync(x => !x.IsDeleted
                                   && x.AccountId == account.Id
                                   && x.BusinessApplicationId == definition.BusinessApplicationId
                                   && x.RemediationType == "ExternalIdentityConflict"
                                   && ActiveRemediationTaskStatuses.Contains(x.Status), cancellationToken);
                if (!conflictTaskExists)
                {
                    var applicationConnectorAccountRecipientId = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                        .Where(x => !x.IsDeleted
                                    && x.AccountTechnicalConnection.AccountId == account.Id
                                    && x.BusinessApplicationConnector.BusinessApplicationId == definition.BusinessApplicationId
                                    && x.BusinessApplicationConnector.ConnectorId == connector.Id)
                        .Select(x => (long?)x.Id)
                        .FirstOrDefaultAsync(cancellationToken);
                    var conflictTask = new AccessRemediationTask
                    {
                        TaskNumber = $"IDCON-{account.Id}-{connector.Id}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                        RemediationType = "ExternalIdentityConflict",
                        RecommendedAction = "Investigar y resolver el conflicto de identidad externa",
                        TechnicalPlatformId = account.TechnicalPlatformId,
                        BusinessApplicationId = definition.BusinessApplicationId,
                        PersonId = account.PersonId,
                        AccountId = account.Id,
                        ApplicationConnectorAccountRecipientId = applicationConnectorAccountRecipientId,
                        ConnectorId = connector.Id,
                        AccountTechnicalConnectionId = relation.Id,
                        Comment = message,
                        IsAutomatic = false,
                        IsDryRunOnly = true
                    };
                    InitializeExternalIdentityConflict(conflictTask);
                    _db.AccessRemediationTasks.Add(conflictTask);
                }
                conflictMeasurement?.Complete(collisions.Count);
            }
        }

        if (AccountIdentityContinuity.RequiresRevalidation(relation, definition.ExternalAccountScope) && !canOperate)
        {
            await _db.SaveChangesAsync(cancellationToken);
            return ExternalAccountContext.Pending(message);
        }
        using var evidenceMeasurement = IdentityPersistencePerformanceScope.Measure(_db, "evidencia");
        relation.ResolutionEvidenceJson = AccountIdentityContinuity.PreserveEvidence(relation,
            observation.EvidenceJson, definition.ExternalAccountScope);
        if (status is not AccountTechnicalConnectionResolutionStatuses.Recreated
            and not AccountTechnicalConnectionResolutionStatuses.Conflict)
        {
            relation.ExternalAccountId = EmptyToNull(observation.ExternalAccountId) ?? relation.ExternalAccountId;
            relation.ExternalAccountIdType = EmptyToNull(observation.ExternalAccountIdType)
                                             ?? EmptyToNull(definition.ExternalAccountIdType)
                                             ?? relation.ExternalAccountIdType;
        }
        relation.ExternalScope = definition.ExternalAccountScope;
        relation.ObservedAccountName = EmptyToNull(observation.ResolvedAccountName) ?? relation.ObservedAccountName ?? account.Username;
        relation.ObservedStatus = EmptyToNull(observation.ExternalAccountStatus) ?? relation.ObservedStatus;
        relation.ResolutionStatus = status;
        relation.LastReconciledAt = now;
        relation.DiscoveredAt ??= observation.MatchCount == 1 ? now : null;
        relation.LastOperationStatus = canOperate ? "IdentityResolved" : "IdentityResolutionBlocked";
        relation.UpdatedAt = now;
        evidenceMeasurement?.Complete();
        evidenceMeasurement?.Dispose();
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
            when (ex.Entries.Any(entry => ReferenceEquals(entry.Entity, relation)))
        {
            using var reloadMeasurement = IdentityPersistencePerformanceScope.Measure(_db, "concurrencia.relacion");
            foreach (var entry in ex.Entries)
            {
                await entry.ReloadAsync(cancellationToken);
            }

            var concurrentResolutionCanOperate = relation.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Verified
                && relation.ConnectorId == connector.Id && relation.ExternalScope == definition.ExternalAccountScope;
            var identifiersAgree = string.IsNullOrWhiteSpace(observation.ExternalAccountId)
                || string.Equals(relation.ExternalAccountId, observation.ExternalAccountId, StringComparison.OrdinalIgnoreCase);
            if (!concurrentResolutionCanOperate || !identifiersAgree)
            {
                throw;
            }
            reloadMeasurement?.Complete();

            return new ExternalAccountContext(
                true,
                relation.ExternalAccountId ?? string.Empty,
                relation.ExternalAccountIdType ?? string.Empty,
                relation.ExternalScope ?? string.Empty,
                relation.ObservedAccountName ?? account.Username,
                relation.ObservedStatus ?? string.Empty,
                relation.ResolutionStatus,
                ReadResolutionEvidenceValue(relation.ResolutionEvidenceJson, "distinguishedName"),
                "La identidad externa fue verificada por otra operación concurrente.");
        }

        return new ExternalAccountContext(
            canOperate,
            relation.ExternalAccountId ?? string.Empty,
            relation.ExternalAccountIdType ?? string.Empty,
            relation.ExternalScope ?? string.Empty,
            relation.ObservedAccountName ?? account.Username,
            relation.ObservedStatus ?? string.Empty,
            relation.ResolutionStatus,
            observation.DistinguishedName ?? string.Empty,
            message, observation.ConfirmedAbsenceEvidence)
        {
            OdbcDestination = ReadResolutionEvidenceValue(observation.EvidenceJson, "odbcDestination")
        };
    }

    internal static void InitializeExternalIdentityConflict(AccessRemediationTask task)
    {
        task.EffectiveGovernancePolicyName = "Revisión operativa de identidad externa";
        task.GovernancePolicyIds = string.Empty;
        task.RequiredApprovalCount = 0;
        task.ApprovalLevelsForNewWorkflow = [];
        task.AllowRequesterSelfApproval = false;
        task.Status = AccessRemediationStatuses.Created;
    }

    internal static string ResolveExternalAccountResolutionExecutorName(
        string? configuredExecutorType,
        string connectorType
    )
    {
        return AccessImpactExecutorSelector.ResolveExternalAccount(
            configuredExecutorType,
            connectorType
        ).ToString();
    }

    private async Task<ExternalAccountObservation> ResolveExternalAccountObservationAsync(
        AccessImpactExecutorKind executor,
        Account account,
        AccountTechnicalConnection relation,
        ConnectorAccountIdentification definition,
        Connector connector,
        IReadOnlyDictionary<string, string> config,
        IReadOnlyDictionary<string, string> payload,
        CancellationToken cancellationToken
    )
    {
        var observation = executor switch
        {
            AccessImpactExecutorKind.ActiveDirectoryLdap =>
                await ResolveActiveDirectoryAccountAsync(account, relation, definition, config, cancellationToken),
            AccessImpactExecutorKind.SqlServer or AccessImpactExecutorKind.Odbc =>
                await ResolveSqlAccountAsync(account, relation, definition, config, payload, cancellationToken, connector),
            AccessImpactExecutorKind.SapRoles =>
                await ResolveSapAccountAsync(account, relation, definition, config, cancellationToken),
            AccessImpactExecutorKind.PowerShell =>
                await ResolvePowerShellAccountAsync(account, relation, definition, payload, cancellationToken),
            AccessImpactExecutorKind.CommandLine =>
                await ResolveCommandLineAccountAsync(account, relation, definition, payload, cancellationToken),
            _ => ExternalAccountObservation.TechnicalError(
                $"El ejecutor de resolución '{definition.AccountResolutionExecutorType}' no está habilitado para el Conector {connector.Code}.")
        };
        return observation with { ExternalAccountScope = definition.ExternalAccountScope };
    }

    private async Task<ExternalAccountObservation> ResolveActiveDirectoryAccountAsync(
        Account account,
        AccountTechnicalConnection relation,
        ConnectorAccountIdentification definition,
        IReadOnlyDictionary<string, string> config,
        CancellationToken cancellationToken
    )
    {
        return await Task.Run(() =>
        {
            var host = Get(config, "ldapServer", "host", "server", "dc");
            var baseDn = Get(config, "baseDn", "baseDN", "searchBase");
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(baseDn))
            {
                return ExternalAccountObservation.TechnicalError("La resolución AD requiere ldapServer/host y baseDn.");
            }
            var port = int.TryParse(Get(config, "port"), out var parsedPort) ? parsedPort : 389;
            var useSsl = IsTrue(Get(config, "useSsl", "ssl"));
            var bindUser = Get(config, "username", "bindUser", "user", "credentialUser");
            var bindPassword = Get(config, "password", "bindPassword", "credentialPassword");
            var authenticationType = Get(config, "ldapAuthentication", "authenticationType", "authType");
            var domain = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(
                authenticationType,
                Get(config, "domainDns"),
                Get(config, "domainNetbios", "domain") ?? account.Domain) ?? string.Empty;
            var trustAll = IsTrue(Get(config, "trustAllCertificates"));
            using var connection = ActiveDirectoryLdapConnectionFactory.Open(
                host, port, useSsl, trustAll, 30, authenticationType, bindUser, bindPassword, domain, cancellationToken);

            var filter = BuildActiveDirectoryAccountFilter(relation, account.Username);
            var request = new SearchRequest(baseDn, filter, SearchScope.Subtree,
                "objectGUID", "objectSid", "sAMAccountName", "userPrincipalName", "distinguishedName", "userAccountControl")
            {
                SizeLimit = 2
            };
            var response = (SearchResponse)connection.SendRequest(request);
            if (response.Entries.Count == 0)
            {
                return ExternalAccountObservation.NotFound(!string.IsNullOrWhiteSpace(relation.ExternalAccountId));
            }
            if (response.Entries.Count > 1)
            {
                return ExternalAccountObservation.Conflict("La búsqueda AD devolvió más de una Cuenta.");
            }

            var entry = response.Entries[0];
            var objectGuid = ReadLdapGuid(entry, "objectGUID");
            var sid = ReadLdapSid(entry, "objectSid");
            if (string.IsNullOrWhiteSpace(sid))
            {
                return ExternalAccountObservation.TechnicalError("La Cuenta AD encontrada no devolvió objectSid; no se persistió una identidad inestable.");
            }
            var previousIdType = relation.ExternalAccountIdType ?? string.Empty;
            var previousIdWasStable = previousIdType.Contains("sid", StringComparison.OrdinalIgnoreCase)
                                      || previousIdType.Contains("guid", StringComparison.OrdinalIgnoreCase);
            var canReplaceExistingExternalIdentifier = string.IsNullOrWhiteSpace(relation.ExternalAccountId)
                                                       || !previousIdWasStable
                                                       || string.Equals(relation.ExternalAccountId, sid, StringComparison.OrdinalIgnoreCase)
                                                       || string.Equals(relation.ExternalAccountId, objectGuid, StringComparison.OrdinalIgnoreCase);
            var resolvedName = ReadLdapString(entry, "sAMAccountName") ?? account.Username;
            var userAccountControl = int.TryParse(ReadLdapString(entry, "userAccountControl"), out var control) ? control : 0;
            var externalStatus = (userAccountControl & 2) == 2 ? "Disabled" : "Active";
            var evidence = JsonSerializer.Serialize(new
            {
                executor = "ActiveDirectory",
                matchCount = 1,
                distinguishedName = entry.DistinguishedName,
                samAccountName = resolvedName,
                objectGuid,
                securityIdentifier = sid
            });
            return new ExternalAccountObservation(1, sid, "SID", definition.ExternalAccountScope.Length > 0 ? definition.ExternalAccountScope : baseDn,
                resolvedName, externalStatus, AccountTechnicalConnectionResolutionStatuses.Verified, entry.DistinguishedName, evidence, "Identidad AD verificada por SID.",
                AlternativeExternalAccountId: objectGuid,
                CanReplaceExistingExternalIdentifier: canReplaceExistingExternalIdentifier);
        }, cancellationToken);
    }

    private async Task<ExternalAccountObservation> ResolveSqlAccountAsync(
        Account account,
        AccountTechnicalConnection relation,
        ConnectorAccountIdentification definition,
        IReadOnlyDictionary<string, string> config,
        IReadOnlyDictionary<string, string> payload,
        CancellationToken cancellationToken,
        Connector connector
    )
    {
        var connectorId = connector.PublicId;
        var odbc = connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc;
        var tableSource = definition.AccountSource is "Custom" or "SqlTable";
        if (odbc && definition.AccountSource != "Custom")
            return ExternalAccountObservation.TechnicalError("ODBC requiere consultas de identificación personalizadas.");
        var lookupById = !string.IsNullOrWhiteSpace(relation.ExternalAccountId);
        var sql = lookupById ? definition.LookupByExternalIdCommandTemplate : definition.LookupByNameCommandTemplate;
        if (string.IsNullOrWhiteSpace(sql))
        {
            return ExternalAccountObservation.TechnicalError(lookupById
                ? "Falta la consulta SQL de resolución por identificador externo."
                : "Falta la consulta SQL de resolución inicial por nombre.");
        }
        if (TemplateTokenRegex.IsMatch(sql))
        {
            return ExternalAccountObservation.TechnicalError(
                "La consulta SQL de resolución no admite interpolación {{...}}; debe usar parámetros SQL tipados.");
        }
        var validationError = SqlReadOnlyStatementValidator.Validate(sql);
        if (!string.IsNullOrWhiteSpace(validationError))
        {
            return ExternalAccountObservation.TechnicalError(
                $"La consulta SQL de resolución no es de sólo lectura: {validationError}");
        }

        await using DbConnection connection = odbc
            ? OdbcConnectorTransport.CreateConnection(config) : new SqlConnection(BuildSqlConnectionString(config));
        using (var opening = CertificationPerformanceSession.Measure("identidad.sql.apertura", connectorId))
        {
            await ExternalSqlCommand.OpenAsync(connection, cancellationToken);
            opening?.Complete();
        }
        var destination = connection is System.Data.Odbc.OdbcConnection external
            ? OdbcConnectorTransport.ReadDestination(external) : string.Empty;
        if (odbc && payload.TryGetValue(OdbcOperationDestination.PayloadKey, out var authorizedDestination)
            && !OdbcOperationDestination.Matches(destination, authorizedDestination))
            return ExternalAccountObservation.TechnicalError(OdbcOperationDestination.MismatchMessage) with { OdbcDestinationMismatch = true };
        if (connection is SqlConnection nativeConnection && definition.ExternalAccountIdType == "SqlDatabasePrincipal")
        {
            await using var visibility = new SqlCommand("SELECT HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION');", nativeConnection);
            var visible = await visibility.ExecuteScalarAsync(cancellationToken);
            if (visible is not int granted || granted != 1)
                return ExternalAccountObservation.TechnicalError(
                    "La identificación nativa requiere VIEW DEFINITION en la base. La visibilidad incompleta no demuestra que una Cuenta esté ausente.");
        }
        var continuity = connection is SqlConnection sqlConnection
            ? await CertificationPerformanceSession.MeasureAsync("identidad.sql.continuidad", connectorId,
                () => AccountIdentityContinuity.ReadSqlProofAsync(sqlConnection, config, cancellationToken)) : "{}";
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 60;
        ExternalSqlCommand.Bind(command, BuildResolutionSqlParameters(account, relation, payload));
        var rows = new List<ExternalAccountObservation>(2);
        using (var lookup = CertificationPerformanceSession.Measure("identidad.sql.busqueda", connectorId))
        {
            using var cancellation = ExternalSqlCommand.CancelOnRequest(command, cancellationToken);
            await using var reader = await ExternalSqlCommand.ExecuteReaderAsync(command, CommandBehavior.Default, cancellationToken);
            if (tableSource && (!HasUniqueColumn(reader, "ExternalAccountId") || !HasUniqueColumn(reader, "ResolvedAccountName")))
                return ExternalAccountObservation.TechnicalError("La búsqueda de Cuentas requiere las columnas ExternalAccountId y ResolvedAccountName.");
            while (rows.Count < 2 && await reader.ReadAsync(cancellationToken))
            {
                var externalId = ReadOptionalString(reader, "ExternalAccountId");
                var observedName = ReadOptionalString(reader, "ResolvedAccountName");
                if (odbc && (string.IsNullOrWhiteSpace(externalId) || string.IsNullOrWhiteSpace(observedName)))
                    return ExternalAccountObservation.TechnicalError("La búsqueda ODBC devolvió una identidad sin identificador o nombre válido.");
                var resolvedName = observedName ?? account.Username;
                rows.Add(new ExternalAccountObservation(1, externalId ?? string.Empty,
                    definition.ExternalAccountIdType, definition.ExternalAccountScope, resolvedName, string.Empty,
                    string.Empty, ReadOptionalString(reader, "DistinguishedName"), "{}", "Identidad SQL resuelta."));
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (tableSource && rows.Count < 2 && await reader.NextResultAsync(cancellationToken))
                return ExternalAccountObservation.TechnicalError("La búsqueda de Cuentas debe devolver un único conjunto de resultados.");
            lookup?.Complete(rows.Count);
        }
        if (rows.Count == 0)
        {
            if (tableSource)
            {
                var tableProof = AccountTableAbsenceEvidence.Create(
                    connector.PublicId, connector.TechnicalConnection.PublicId, connector.AccountSourceRevision,
                    connector.TechnicalConnection.AccountSourceRevision, definition.BusinessApplicationId,
                    sql, lookupById ? relation.ExternalAccountId! : account.Username, lookupById);
                return ExternalAccountObservation.NotFound(lookupById) with
                {
                    ConfirmedAbsenceEvidence = tableProof
                };
            }
            // La prueba del catálogo nativo exige continuidad y visibilidad de metadatos.
            var proof = JsonSerializer.Serialize(new { executor = "Sql", matchCount = 0,
                lookup = "ExternalAccountId", relation.ExternalAccountId,
                continuity = JsonSerializer.Deserialize<JsonElement>(continuity) });
            var confirmed = lookupById && definition.ExternalAccountIdType == "SqlDatabasePrincipal"
                && AccountIdentityContinuity.CanRevalidate(relation, relation.ExternalAccountId!,
                    definition.ExternalAccountIdType, proof);
            return ExternalAccountObservation.NotFound(lookupById) with
            {
                ConfirmedAbsenceEvidence = confirmed ? proof : null
            };
        }
        if (rows.Count > 1)
        {
            return ExternalAccountObservation.Conflict("La consulta SQL de resolución devolvió más de una Cuenta.");
        }
        var row = rows[0];
        return row with
        {
            EvidenceJson = JsonSerializer.Serialize(new { executor = "Sql", matchCount = 1, row.ExternalAccountId,
                row.ResolvedAccountName, row.ExternalAccountStatus, continuity = JsonSerializer.Deserialize<JsonElement>(continuity),
                odbcDestination = destination })
        };
    }

    private async Task<ExternalAccountObservation> ResolveRestAccountAsync(
        Account account,
        AccountTechnicalConnection relation,
        ConnectorAccountIdentification definition,
        IReadOnlyDictionary<string, string> config,
        IReadOnlyDictionary<string, string> payload,
        CancellationToken cancellationToken
    )
    {
        var lookupById = !string.IsNullOrWhiteSpace(relation.ExternalAccountId);
        var requestDefinition = lookupById
            ? definition.LookupByExternalIdCommandTemplate
            : definition.LookupByNameCommandTemplate;
        if (string.IsNullOrWhiteSpace(requestDefinition))
        {
            return ExternalAccountObservation.TechnicalError(lookupById
                ? "Falta la definición REST de resolución por identificador externo."
                : "Falta la definición REST de resolución inicial por nombre.");
        }

        using var definitionDocument = JsonDocument.Parse(requestDefinition);
        var requestRoot = definitionDocument.RootElement;
        if (requestRoot.ValueKind != JsonValueKind.Object)
        {
            return ExternalAccountObservation.TechnicalError("La definición REST debe ser un objeto JSON.");
        }

        var method = RestPropertyString(requestRoot, "method");
        if (!string.IsNullOrWhiteSpace(method) && !method.Equals("GET", StringComparison.OrdinalIgnoreCase))
        {
            return ExternalAccountObservation.TechnicalError("La resolución REST es de sólo lectura y admite únicamente el método GET.");
        }

        var endpoint = RestConfigurationValue(config, "endpoint", "baseUrl", "host", "connectionString");
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp)
            || !string.IsNullOrWhiteSpace(baseUri.UserInfo))
        {
            return ExternalAccountObservation.TechnicalError("El Conector REST requiere un endpoint HTTP o HTTPS absoluto.");
        }

        var input = new Dictionary<string, string>(payload, StringComparer.OrdinalIgnoreCase)
        {
            ["accountId"] = account.Id.ToString(),
            ["username"] = account.Username,
            ["externalAccountId"] = relation.ExternalAccountId ?? string.Empty,
            ["externalAccountIdType"] = relation.ExternalAccountIdType ?? definition.ExternalAccountIdType,
            ["externalAccountScope"] = relation.ExternalScope ?? definition.ExternalAccountScope
        };
        var path = RestPropertyString(requestRoot, "path");
        if (string.IsNullOrWhiteSpace(path))
        {
            path = RestPropertyString(requestRoot, "url");
        }
        if (string.IsNullOrWhiteSpace(path))
        {
            return ExternalAccountObservation.TechnicalError("La definición REST requiere la propiedad 'path'.");
        }

        var expandedPath = ExpandRestTemplate(path, input, shouldEncodeValues: true);
        var normalizedBase = new Uri(baseUri.GetLeftPart(UriPartial.Authority) + baseUri.AbsolutePath.TrimEnd('/') + "/");
        var requestUri = Uri.TryCreate(expandedPath, UriKind.Absolute, out var absoluteUri)
            ? absoluteUri
            : new Uri(normalizedBase, expandedPath.TrimStart('/'));
        if (!requestUri.Scheme.Equals(baseUri.Scheme, StringComparison.OrdinalIgnoreCase)
            || !requestUri.Host.Equals(baseUri.Host, StringComparison.OrdinalIgnoreCase)
            || requestUri.Port != baseUri.Port)
        {
            return ExternalAccountObservation.TechnicalError("La definición REST intentó salir del origen configurado para el Conector.");
        }

        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(requestUri.Query))
        {
            query.Add(requestUri.Query.TrimStart('?'));
        }
        if (TryGetRestProperty(requestRoot, "query", out var queryElement)
            && queryElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in queryElement.EnumerateObject())
            {
                var rawValue = item.Value.ValueKind == JsonValueKind.String
                    ? item.Value.GetString() ?? string.Empty
                    : item.Value.ToString();
                var value = ExpandRestTemplate(rawValue, input, shouldEncodeValues: false);
                query.Add($"{Uri.EscapeDataString(item.Name)}={Uri.EscapeDataString(value)}");
            }
        }
        var uriBuilder = new UriBuilder(requestUri) { Query = string.Join("&", query.Where(x => !string.IsNullOrWhiteSpace(x))) };

        using var request = new HttpRequestMessage(HttpMethod.Get, uriBuilder.Uri);
        request.Headers.Accept.ParseAdd("application/json");
        var authorization = RestConfigurationValue(config, "authorization");
        var token = RestConfigurationValue(config, "accessToken", "token");
        var apiKey = RestConfigurationValue(config, "apiKey");
        var username = RestConfigurationValue(config, "username", "user");
        var password = RestConfigurationValue(config, "password");
        var authentication = RestConfigurationValue(config, "restAuthentication");
        if (!string.IsNullOrWhiteSpace(authentication)
            && !new[] { "None", "Basic", "Bearer", "ApiKey" }.Contains(authentication, StringComparer.OrdinalIgnoreCase))
        {
            return ExternalAccountObservation.TechnicalError($"El tipo de autenticación REST '{authentication}' no está soportado.");
        }
        if (authentication.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
        }
        else if (authentication.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return ExternalAccountObservation.TechnicalError("El Conector REST requiere un Bearer token configurado.");
            }
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }
        else if (authentication.Equals("Basic", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                return ExternalAccountObservation.TechnicalError("El Conector REST requiere usuario y contraseña para autenticación Basic.");
            }
            var credentials = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{username}:{password}"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials);
        }
        else if (!authentication.Equals("ApiKey", StringComparison.OrdinalIgnoreCase)
                 && !string.IsNullOrWhiteSpace(authorization))
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }
        else if (string.IsNullOrWhiteSpace(authentication) && !string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }
        else if (string.IsNullOrWhiteSpace(authentication)
                 && (!string.IsNullOrWhiteSpace(username) || !string.IsNullOrWhiteSpace(password)))
        {
            var credentials = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{username}:{password}"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials);
        }
        if (authentication.Equals("ApiKey", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(apiKey))
        {
            return ExternalAccountObservation.TechnicalError("El Conector REST requiere una API key configurada.");
        }
        if ((!string.IsNullOrWhiteSpace(apiKey) && string.IsNullOrWhiteSpace(authentication))
            || authentication.Equals("ApiKey", StringComparison.OrdinalIgnoreCase))
        {
            var apiKeyHeader = RestConfigurationValue(config, "apiKeyHeader");
            apiKeyHeader = string.IsNullOrWhiteSpace(apiKeyHeader) ? "X-API-Key" : apiKeyHeader;
            if (!Regex.IsMatch(apiKeyHeader, "^[A-Za-z0-9-]{1,64}$", RegexOptions.CultureInvariant)
                || apiKeyHeader.Equals("Host", StringComparison.OrdinalIgnoreCase)
                || apiKeyHeader.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            {
                return ExternalAccountObservation.TechnicalError("El nombre configurado para la cabecera de API key no está permitido.");
            }
            request.Headers.TryAddWithoutValidation(apiKeyHeader, apiKey);
        }

        var timeoutSeconds = 30;
        if (int.TryParse(RestConfigurationValue(config, "requestTimeoutSeconds", "timeoutSeconds"), out var configuredTimeout))
        {
            timeoutSeconds = Math.Clamp(configuredTimeout, 1, 120);
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var response = await _restClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            ExternalOperationErrorDiagnostic? responseError = null;
            if (_externalErrors is not null)
            {
                var body = await ReadExternalErrorBodyAsync(response.Content, timeout.Token);
                responseError = await _externalErrors.CaptureAsync(new HttpRequestException(
                    $"HTTP {(int)response.StatusCode} ({response.ReasonPhrase}). Respuesta externa: {body}", null, response.StatusCode),
                    new("HTTP", "Consultar identidad externa", baseUri.Host,
                        TaskId: Guid.TryParse(payload.GetValueOrDefault("correlationId"), out var httpTaskId) ? httpTaskId : null, Phase: "Consulta de identidad; sin escritura"),
                    ExternalOperationErrorRedactor.Secrets(config).Concat([request.Headers.Authorization?.ToString() ?? "", request.Headers.Authorization?.Parameter ?? ""]));
            }
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return ExternalAccountObservation.NotFound(lookupById) with { ExternalError = responseError };
            return ExternalAccountObservation.TechnicalError(
                $"La resolución REST respondió HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).") with { ExternalError = responseError };
        }
        if (response.Content.Headers.ContentLength > 2 * 1024 * 1024)
        {
            return ExternalAccountObservation.TechnicalError("La respuesta REST superó el límite permitido de 2 MB.");
        }

        var responseJson = await response.Content.ReadAsStringAsync(timeout.Token);
        if (System.Text.Encoding.UTF8.GetByteCount(responseJson) > 2 * 1024 * 1024)
        {
            return ExternalAccountObservation.TechnicalError("La respuesta REST superó el límite permitido de 2 MB.") with { StandardOutput = responseJson };
        }
        JsonDocument parsedResponse;
        try { parsedResponse = JsonDocument.Parse(responseJson); }
        catch (JsonException error)
        {
            error.Data["SATAxis.ExternalResponseBody"] = responseJson;
            throw;
        }
        using var responseDocument = parsedResponse;
        var result = responseDocument.RootElement;
        var resultPath = RestPropertyString(requestRoot, "resultPath");
        if (!string.IsNullOrWhiteSpace(resultPath)
            && !TryResolveRestPath(result, resultPath, out result))
        {
            return ExternalAccountObservation.TechnicalError($"La respuesta REST no contiene resultPath '{resultPath}'.") with { StandardOutput = responseJson };
        }
        if (string.IsNullOrWhiteSpace(resultPath) && result.ValueKind == JsonValueKind.Object)
        {
            foreach (var candidate in new[] { "value", "items", "data" })
            {
                if (!TryGetRestProperty(result, candidate, out var candidateResult))
                {
                    continue;
                }
                result = candidateResult;
                break;
            }
        }

        var matches = result.ValueKind switch
        {
            JsonValueKind.Array => result.EnumerateArray().Take(2).ToArray(),
            JsonValueKind.Object => [result],
            JsonValueKind.Null => [],
            _ => []
        };
        if (matches.Length == 0)
        {
            return ExternalAccountObservation.NotFound(lookupById);
        }
        if (matches.Length > 1)
        {
            return ExternalAccountObservation.Conflict("La resolución REST devolvió más de una Cuenta.");
        }

        var match = matches[0];
        if (RestMappedString(match, requestRoot, "resolutionStatus")
            .Equals(AccountTechnicalConnectionResolutionStatuses.NotFound, StringComparison.OrdinalIgnoreCase))
        {
            return ExternalAccountObservation.NotFound(lookupById);
        }
        var externalId = RestMappedString(match, requestRoot, "externalAccountId");
        var resolvedName = RestMappedString(match, requestRoot, "resolvedAccountName");
        var externalStatus = RestMappedString(match, requestRoot, "externalAccountStatus");
        var idType = RestMappedString(match, requestRoot, "externalAccountIdType");
        var scope = RestMappedString(match, requestRoot, "externalAccountScope");
        var distinguishedName = RestMappedString(match, requestRoot, "distinguishedName");
        return new ExternalAccountObservation(
            1,
            externalId,
            string.IsNullOrWhiteSpace(idType) ? definition.ExternalAccountIdType : idType,
            string.IsNullOrWhiteSpace(scope) ? definition.ExternalAccountScope : scope,
            string.IsNullOrWhiteSpace(resolvedName) ? account.Username : resolvedName,
            externalStatus,
            string.Empty,
            string.IsNullOrWhiteSpace(distinguishedName) ? null : distinguishedName,
            JsonSerializer.Serialize(new
            {
                executor = "Rest",
                endpoint = uriBuilder.Uri.GetLeftPart(UriPartial.Path),
                statusCode = (int)response.StatusCode,
                matchCount = 1,
                externalAccountId = externalId,
                resolvedAccountName = resolvedName,
                externalAccountStatus = externalStatus
            }),
            "Identidad REST resuelta.");
    }

    private static string RestConfigurationValue(
        IReadOnlyDictionary<string, string> config,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (config.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }
        return string.Empty;
    }

    private static string ExpandRestTemplate(
        string template,
        IReadOnlyDictionary<string, string> payload,
        bool shouldEncodeValues
    )
    {
        return TemplateTokenRegex.Replace(template, match =>
        {
            var key = match.Groups["name"].Value;
            if (!payload.TryGetValue(key, out var value))
            {
                throw new InvalidOperationException($"La variable REST '{{{{{key}}}}}' no está disponible.");
            }
            return shouldEncodeValues ? Uri.EscapeDataString(value ?? string.Empty) : value ?? string.Empty;
        });
    }

    private static bool TryGetRestProperty(
        JsonElement element,
        string name,
        out JsonElement value
    )
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static string RestPropertyString(
        JsonElement element,
        string name
    )
    {
        return TryGetRestProperty(element, name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString()
            : string.Empty;
    }

    private static bool TryResolveRestPath(
        JsonElement element,
        string path,
        out JsonElement value
    )
    {
        value = element;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!TryGetRestProperty(value, segment, out value))
            {
                return false;
            }
        }
        return true;
    }

    private static string RestMappedString(
        JsonElement match,
        JsonElement requestDefinition,
        string field
    )
    {
        var path = field;
        if (TryGetRestProperty(requestDefinition, "mapping", out var mapping)
            && mapping.ValueKind == JsonValueKind.Object)
        {
            var configuredPath = RestPropertyString(mapping, field);
            if (!string.IsNullOrWhiteSpace(configuredPath))
            {
                path = configuredPath;
            }
        }
        if (path.StartsWith("$literal:", StringComparison.OrdinalIgnoreCase))
        {
            return path[9..];
        }
        if (!TryResolveRestPath(match, path, out var value))
        {
            return string.Empty;
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.ToString(),
            _ => string.Empty
        };
    }

    private async Task<ExternalAccountObservation> ResolvePowerShellAccountAsync(
        Account account,
        AccountTechnicalConnection relation,
        ConnectorAccountIdentification definition,
        IReadOnlyDictionary<string, string> payload,
        CancellationToken cancellationToken
    )
    {
        var lookupById = !string.IsNullOrWhiteSpace(relation.ExternalAccountId);
        var script = lookupById ? definition.LookupByExternalIdCommandTemplate : definition.LookupByNameCommandTemplate;
        if (string.IsNullOrWhiteSpace(script))
        {
            return ExternalAccountObservation.TechnicalError(lookupById
                ? "Falta el script de resolución por identificador externo."
                : "Falta el script de resolución inicial por nombre.");
        }

        var input = new Dictionary<string, string>(payload, StringComparer.OrdinalIgnoreCase)
        {
            ["accountId"] = account.Id.ToString(),
            ["username"] = account.Username,
            ["externalAccountId"] = relation.ExternalAccountId ?? string.Empty,
            ["externalAccountIdType"] = relation.ExternalAccountIdType ?? definition.ExternalAccountIdType,
            ["externalAccountScope"] = relation.ExternalScope ?? definition.ExternalAccountScope
        };
        return await ExecutePowerShellIdentityScriptAsync(
            script,
            input,
            lookupById,
            "resolución",
            cancellationToken);
    }

    private async Task<ExternalAccountObservation> ResolveCommandLineAccountAsync(
        Account account,
        AccountTechnicalConnection relation,
        ConnectorAccountIdentification definition,
        IReadOnlyDictionary<string, string> payload,
        CancellationToken cancellationToken
    )
    {
        var lookupById = !string.IsNullOrWhiteSpace(relation.ExternalAccountId);
        var commandDefinition = lookupById
            ? definition.LookupByExternalIdCommandTemplate
            : definition.LookupByNameCommandTemplate;
        if (string.IsNullOrWhiteSpace(commandDefinition))
        {
            return ExternalAccountObservation.TechnicalError(lookupById
                ? "Falta la definición CommandLine de resolución por identificador externo."
                : "Falta la definición CommandLine de resolución inicial por nombre.");
        }

        var input = new Dictionary<string, string>(payload, StringComparer.OrdinalIgnoreCase)
        {
            ["accountId"] = account.Id.ToString(),
            ["username"] = account.Username,
            ["externalAccountId"] = relation.ExternalAccountId ?? string.Empty,
            ["externalAccountIdType"] = relation.ExternalAccountIdType ?? definition.ExternalAccountIdType,
            ["externalAccountScope"] = relation.ExternalScope ?? definition.ExternalAccountScope
        };
        return await ExecuteCommandLineIdentityScriptAsync(
            commandDefinition,
            input,
            lookupById,
            "resolución",
            cancellationToken);
    }

    private static async Task<ExternalAccountObservation> ExecutePowerShellIdentityScriptAsync(
        string script,
        IReadOnlyDictionary<string, string> input,
        bool shouldLookupByExternalId,
        string action,
        CancellationToken cancellationToken
    )
    {
        if (script.Length > 131072)
        {
            return ExternalAccountObservation.TechnicalError(
                $"El script PowerShell de {action} supera el máximo permitido de 131072 caracteres.");
        }
        if (TemplateTokenRegex.IsMatch(script))
        {
            return ExternalAccountObservation.TechnicalError(
                $"PowerShell no admite interpolación {{...}} en la {action}; debe leer la entrada JSON estructurada.");
        }
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("AllSigned");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add("-");
        ConfigureExternalProcessEnvironment(psi, input);
        psi.Environment["SATAXIS_RESOLUTION_INPUT"] = psi.Environment["SATAXIS_OPERATION_INPUT"];
        var result = await RunExternalProcessAsync(psi, script, 60, cancellationToken);
        if (result.TimedOut)
        {
            return WithProcessOutput(ExternalAccountObservation.TechnicalError(
                $"El script PowerShell de {action} superó el timeout y fue cancelado."), result, input);
        }
        var stdout = RedactSensitivePayloadValues(result.StandardOutput, input).Trim();
        var stderr = RedactSensitivePayloadValues(result.StandardError, input).Trim();
        if (result.ExitCode != 0)
        {
            return WithProcessOutput(ExternalAccountObservation.TechnicalError(
                $"El script de {action} finalizó con código {result.ExitCode}. {stderr}".Trim()), result, input);
        }
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return WithProcessOutput(ExternalAccountObservation.TechnicalError(
                $"El script PowerShell de {action} no devolvió JSON. {stderr}".Trim()), result, input);
        }
        return ParseExternalAccountResolutionJson(stdout, shouldLookupByExternalId) with
        { StandardError = stderr, StandardOutput = stdout, ExitCode = result.ExitCode, TimedOut = result.TimedOut };
    }

    private static async Task<ExternalAccountObservation> ExecuteCommandLineIdentityScriptAsync(
        string definitionJson,
        IReadOnlyDictionary<string, string> input,
        bool shouldLookupByExternalId,
        string action,
        CancellationToken cancellationToken
    )
    {
        var (result, successExitCodes, error) = await RunCommandLineDefinitionAsync(
            definitionJson,
            input,
            60,
            cancellationToken);
        if (result is null)
        {
            return ExternalAccountObservation.TechnicalError(error ?? $"No se pudo ejecutar CommandLine para la {action}.");
        }
        if (result.TimedOut)
        {
            return WithProcessOutput(ExternalAccountObservation.TechnicalError(
                $"El comando de {action} superó el timeout y fue cancelado."), result, input);
        }
        var stdout = RedactSensitivePayloadValues(result.StandardOutput, input).Trim();
        var stderr = RedactSensitivePayloadValues(result.StandardError, input).Trim();
        if (!successExitCodes.Contains(result.ExitCode))
        {
            return WithProcessOutput(ExternalAccountObservation.TechnicalError(
                $"El comando de {action} finalizó con código {result.ExitCode}. {stderr}".Trim()), result, input);
        }
        return ParseExternalAccountResolutionJson(stdout, shouldLookupByExternalId) with
        { StandardError = stderr, StandardOutput = stdout, ExitCode = result.ExitCode, TimedOut = result.TimedOut };
    }

    private static ExternalAccountObservation WithProcessOutput(ExternalAccountObservation observation,
        ExternalProcessResult result, IReadOnlyDictionary<string, string> input)
        => observation with { StandardError = RedactSensitivePayloadValues(result.StandardError, input),
            StandardOutput = RedactSensitivePayloadValues(result.StandardOutput, input), ExitCode = result.ExitCode, TimedOut = result.TimedOut };

    private static void ApplyExternalAccountContext(
        IDictionary<string, string> payload,
        ExternalAccountContext context
    )
    {
        payload["externalAccountId"] = context.ExternalAccountId;
        payload["externalAccountIdType"] = context.ExternalAccountIdType;
        payload["externalAccountScope"] = context.ExternalAccountScope;
        payload["resolvedAccountName"] = context.ResolvedAccountName;
        payload["externalAccountStatus"] = context.ExternalAccountStatus;
        payload["resolutionStatus"] = context.ResolutionStatus;
        payload["distinguishedName"] = context.DistinguishedName;
        payload["odbcResolvedDestination"] = context.OdbcDestination;
    }

    internal static bool TryApplyPreviousPermissionState(
        IDictionary<string, string> payload,
        string structuredOutputJson,
        out string error
    )
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(structuredOutputJson))
        {
            error = "Query debe devolver un objeto JSON con accessPresent, rolePresent o permissionPresent en true o false.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(structuredOutputJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "Query debe devolver un objeto JSON con el estado físico del acceso.";
                return false;
            }
            var hasState = document.RootElement.TryGetProperty("accessPresent", out var present)
                           || document.RootElement.TryGetProperty("rolePresent", out present)
                           || document.RootElement.TryGetProperty("permissionPresent", out present)
                           || document.RootElement.TryGetProperty("isDirectMember", out present);
            if (!hasState || present.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                error = "Query debe devolver accessPresent, rolePresent, permissionPresent o isDirectMember como valor booleano.";
                return false;
            }

            var previousState = present.GetBoolean() ? "Present" : "Absent";
            payload["previousAccessState"] = previousState;
            payload["previousPermissionState"] = previousState;
            payload["previousStatus"] = previousState;
            return true;
        }
        catch (JsonException ex)
        {
            error = "Query devolvió JSON inválido: " + ex.Message;
            return false;
        }
    }

    internal static bool TryReadObservedPermissionState(
        string structuredOutputJson,
        out bool permissionPresent,
        out string error
    )
    {
        permissionPresent = false;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(structuredOutputJson))
        {
            error = "Query no devolvió el estado físico del acceso técnico.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(structuredOutputJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "Query debe devolver un objeto JSON con el estado físico del acceso técnico.";
                return false;
            }

            if (document.RootElement.TryGetProperty("permissionPresent", out var permissionPresentElement)
                && permissionPresentElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                permissionPresent = permissionPresentElement.GetBoolean();
                return true;
            }
            if (document.RootElement.TryGetProperty("rolePresent", out var rolePresentElement)
                && rolePresentElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                permissionPresent = rolePresentElement.GetBoolean();
                return true;
            }
            if (document.RootElement.TryGetProperty("accessPresent", out var accessPresentElement)
                && accessPresentElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                permissionPresent = accessPresentElement.GetBoolean();
                return true;
            }
            if (document.RootElement.TryGetProperty("isDirectMember", out var directMemberElement)
                && directMemberElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                permissionPresent = directMemberElement.GetBoolean();
                return true;
            }

            error = "Query debe devolver accessPresent, rolePresent, permissionPresent o isDirectMember como valor booleano.";
            return false;
        }
        catch (JsonException ex)
        {
            error = "Query devolvió JSON inválido: " + ex.Message;
            return false;
        }
    }

    private static void CaptureExternalAccountSnapshot(
        IDictionary<string, string> payload,
        string prefix,
        ExternalAccountContext context
    )
    {
        payload[$"{prefix}ExternalAccountId"] = context.ExternalAccountId;
        payload[$"{prefix}ExternalAccountIdType"] = context.ExternalAccountIdType;
        payload[$"{prefix}ExternalAccountScope"] = context.ExternalAccountScope;
        payload[$"{prefix}ResolvedAccountName"] = context.ResolvedAccountName;
        payload[$"{prefix}ResolutionStatus"] = context.ResolutionStatus;
    }

    private static bool RequiresPostOperationIdentityVerification(
        Connector connector,
        TechnicalAccessRuntimeCommand? command
    )
    {
        var executor = AccessImpactExecutorSelector.ResolveTechnicalPermission(connector.TechnicalConnection.Type);
        return executor is AccessImpactExecutorKind.ActiveDirectoryLdap or AccessImpactExecutorKind.SqlServer or AccessImpactExecutorKind.Odbc;
    }

    private static bool RepresentsSameExternalAccount(
        ExternalAccountContext before,
        ExternalAccountContext after
    )
    {
        if (!before.CanOperate || !after.CanOperate || before.OdbcDestination != after.OdbcDestination)
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(before.ExternalAccountId) || !string.IsNullOrWhiteSpace(after.ExternalAccountId))
        {
            return !string.IsNullOrWhiteSpace(before.ExternalAccountId)
                   && !string.IsNullOrWhiteSpace(after.ExternalAccountId)
                   && before.ExternalAccountId.Equals(after.ExternalAccountId, StringComparison.OrdinalIgnoreCase)
                   && SameOptionalIdentityPart(before.ExternalAccountIdType, after.ExternalAccountIdType)
                   && SameOptionalIdentityPart(before.ExternalAccountScope, after.ExternalAccountScope);
        }

        return before.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
               && after.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
               && !string.IsNullOrWhiteSpace(before.ResolvedAccountName)
               && before.ResolvedAccountName.Equals(after.ResolvedAccountName, StringComparison.OrdinalIgnoreCase)
               && SameOptionalIdentityPart(before.ExternalAccountScope, after.ExternalAccountScope);
    }

    private static bool SameOptionalIdentityPart(
        string left,
        string right
    )
    {
        return (left ?? string.Empty).Trim().Equals((right ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string DescribeExternalAccount(
        ExternalAccountContext context
    )
    {
        return string.IsNullOrWhiteSpace(context.ExternalAccountId)
            ? $"{context.ResolutionStatus}/{context.ResolvedAccountName}"
            : $"{context.ResolutionStatus}/{context.ExternalAccountIdType}:{context.ExternalAccountId}@{context.ExternalAccountScope}";
    }

    private static bool IsSqlExecutor(
        string executor
    )
    {
        return executor.Contains("Sql", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsActiveDirectoryExecutor(
        string executor
    )
    {
        return executor.Contains("ActiveDirectory", StringComparison.OrdinalIgnoreCase)
           || executor.Contains("LDAP", StringComparison.OrdinalIgnoreCase)
           || Regex.IsMatch(executor, @"(?:^|[\s/_-])AD(?:$|[\s/_-])", RegexOptions.IgnoreCase);
    }

    internal static bool HasProductivePermissionImplementation(
        Connector connector,
        TechnicalAccessRuntimeCommand command,
        string operation
    )
    {
        var executor = AccessImpactExecutorSelector.ResolveTechnicalPermission(connector.TechnicalConnection.Type);
        if (executor is AccessImpactExecutorKind.ActiveDirectoryLdap or AccessImpactExecutorKind.SqlServer or AccessImpactExecutorKind.Odbc)
        {
            return true;
        }
        if (executor == AccessImpactExecutorKind.SapRoles)
            return NormalizeOperation(operation) is "Query" or "Grant" or "Revoke" or "Verify";
        if (executor is not (AccessImpactExecutorKind.PowerShell or AccessImpactExecutorKind.CommandLine))
        {
            return false;
        }
        var template = SelectOperationTemplate(command, operation);
        return !string.IsNullOrWhiteSpace(template);
    }

    internal static bool RequiresIndependentPermissionVerification(
        Connector connector
    )
    {
        return AccessImpactExecutorSelector.ResolveTechnicalPermission(connector.TechnicalConnection.Type)
            is AccessImpactExecutorKind.PowerShell or AccessImpactExecutorKind.CommandLine;
    }

    private async Task<PlatformExecutionResult> ExecutePlatformWithRetryAsync(
        Connector connector,
        TechnicalRole? role,
        TechnicalPermission? permission,
        Account account,
        TechnicalAccessRuntimeCommand? command,
        string operation,
        Dictionary<string, string> payload,
        string renderedCommand,
        bool shouldExecute,
        bool dryRun,
        CancellationToken cancellationToken,
        Action? onExternalMutation = null,
        PlatformEvidenceTarget? evidenceTarget = null
    )
    {
        var mutationSequenceBeforeAttempt = 0;
        var mutationSequenceBeforeOperation = GetExternalMutationSequence(payload);
        var outstandingBeforeAttempt = HasOutstandingExternalEffects(payload);
        var uncertainPreviousAttempt = false;
        var evidenceOperation = evidenceTarget?.EvidenceOperation ?? operation;
        async Task BeforeMutationAsync(CancellationToken ct)
        {
            if (evidenceTarget is null) return;
            if (evidenceTarget.ApprovedAuthority is not null)
                await RevalidateAccessBeforeWriteAsync(evidenceTarget, account, role, permission,
                    NormalizeOperation(operation), payload.GetValueOrDefault("previousStatus"), ct);
            await EnsureExternalMutationAllowedAsync(evidenceTarget.QueueContext, evidenceTarget.AccessRemediationTaskId, ct);
            if (AccessImpactExecutorSelector.ResolveTechnicalPermission(connector.TechnicalConnection.Type) == AccessImpactExecutorKind.SapRoles)
                await RecordSapSubmissionAsync(evidenceTarget, connector, account, payload, ct);
        }
        async Task RecordAttemptAsync(PlatformExecutionResult result, CancellationToken ct)
        {
            result = TrackAttemptEffects(payload, mutationSequenceBeforeAttempt, outstandingBeforeAttempt, result);
            var mutationPossible = GetExternalMutationSequence(payload) > mutationSequenceBeforeAttempt;
            result = RedactSensitiveExecutionResult(result with
            {
                ExternalMutationPossible = mutationPossible,
                Activity = DescribePlatformActivity(evidenceOperation, shouldExecute, dryRun, mutationPossible, result.Verified)
            }, payload);
            await WritePlatformEvidenceAsync(
                evidenceTarget!.Person, account, role, permission, connector, command, evidenceOperation,
                payload, renderedCommand, result, evidenceTarget.AccessRemediationTaskId, ct,
                evidenceTarget.QueueContext);
        }

        try
        {
            return await ExecuteWithRetryAsync(
                async ct =>
                {
                    mutationSequenceBeforeAttempt = GetExternalMutationSequence(payload);
                    outstandingBeforeAttempt = HasOutstandingExternalEffects(payload);
                    var result = await ExecuteTimedAttemptAsync(async attemptToken =>
                    {
                        // Los ejecutores SQL/AD consultan el estado antes de mutar. Los procesos necesitan
                        // una consulta explícita si el intento anterior pudo modificar el destino.
                        if (uncertainPreviousAttempt && connector.TechnicalConnection.Type is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine)
                        {
                            return await ExecuteAfterUncertainAttemptAsync(NormalizeOperation(operation), !string.IsNullOrWhiteSpace(command?.QueryCommandTemplate),
                                token => ExecutePlatformAsync(connector, role, permission, account, command, "Query", payload, command?.QueryCommandTemplate ?? "", true, false, token),
                                token => ExecutePlatformAsync(connector, role, permission, account, command, operation, payload, renderedCommand, shouldExecute, dryRun, token, BeforeMutationAsync), attemptToken,
                                idempotent: command?.IdempotencyMode == TechnicalPermissionIdempotencyModes.Executor);
                        }
                        return await ExecutePlatformAsync(connector, role, permission, account, command, operation, payload,
                            renderedCommand, shouldExecute, dryRun, attemptToken,
                            BeforeMutationAsync);
                    }, command?.TimeoutSeconds, ct);
                    result = TrackAttemptEffects(payload, mutationSequenceBeforeAttempt, outstandingBeforeAttempt,
                        result with { IdempotentReplaySafe = HasReplaySafety(connector, role, permission, command, operation, payload) });
                    var mutationPossible = result.ExternalMutationPossible;
                    uncertainPreviousAttempt = mutationPossible && !result.Verified
                        && !(result.TransactionRolledBack == true && result.RollbackCoversOperation);
                    if (uncertainPreviousAttempt && NormalizeOperation(operation) == TechnicalPermissionOperationTypes.Rollback
                        && command?.IdempotencyMode != TechnicalPermissionIdempotencyModes.Executor)
                        result = result with { Retryable = false };
                    return result with
                    {
                        ExternalMutationPossible = mutationPossible,
                        Activity = DescribePlatformActivity(evidenceOperation, shouldExecute, dryRun, mutationPossible, result.Verified)
                    };
                },
                command?.MaxRetries,
                command?.IdempotencyMode,
                shouldExecute,
                dryRun,
                cancellationToken,
                evidenceTarget is null ? null : RecordAttemptAsync);
        }
        finally
        {
            if (GetExternalMutationSequence(payload) > mutationSequenceBeforeOperation)
                onExternalMutation?.Invoke();
        }
    }

    internal static string DescribePlatformActivity(
        string operation, bool execute, bool dryRun, bool mutationPossible, bool verified)
    {
        if (dryRun || !execute) return "Simulación";
        if (operation == TechnicalPermissionOperationTypes.Query) return "Consulta";
        if (operation is TechnicalPermissionOperationTypes.Verify or "RollbackVerification") return "Verificación";
        if (mutationPossible) return "Modificación enviada; efecto sujeto a verificación";
        return verified ? "Sin cambio; estado ya satisfecho" : "Sin modificación enviada";
    }

    private static int GetExternalMutationSequence(IReadOnlyDictionary<string, string> payload)
        => int.TryParse(Get(payload, "externalMutationSequence"), out var value) ? value : 0;

    private static void MarkExternalMutationStarted(Dictionary<string, string> payload)
    {
        // La marca global no se borra al consultar o verificar después de una escritura.
        payload["externalMutationStarted"] = "true";
        payload[OutstandingExternalEffectsKey] = "true";
        payload["externalMutationSequence"] = (GetExternalMutationSequence(payload) + 1)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static async Task<PlatformExecutionResult> ExecuteAfterUncertainAttemptAsync(
        string operation, bool queryAvailable, Func<CancellationToken, Task<PlatformExecutionResult>> readState,
        Func<CancellationToken, Task<PlatformExecutionResult>> execute, CancellationToken cancellationToken, bool idempotent = false)
    {
        if (idempotent && operation == TechnicalPermissionOperationTypes.Rollback) return await execute(cancellationToken);
        if (operation is not (TechnicalPermissionOperationTypes.Grant or TechnicalPermissionOperationTypes.Revoke))
            return PlatformExecutionResult.Failed("El resultado externo quedó incierto y no hay una consulta que permita comprobarlo antes de repetir.") with { Executed = false };
        if (!queryAvailable)
            return idempotent ? await execute(cancellationToken)
                : PlatformExecutionResult.Failed("El resultado externo quedó incierto y no hay una consulta que permita comprobarlo antes de repetir.") with { Executed = false };
        var check = await readState(cancellationToken);
        if (!check.Verified || !TryReadObservedPermissionState(check.StructuredOutputJson, out var present, out _))
            return check with { Verified = false, Executed = false, Status = "Failed",
                Message = "No se pudo comprobar el estado externo; no se repitió la modificación." };
        if (present == (operation == TechnicalPermissionOperationTypes.Grant))
            return PlatformExecutionResult.Success("La consulta confirmó el estado solicitado; no se repitió la modificación.", check.StructuredOutputJson) with { Executed = false };
        return await execute(cancellationToken);
    }

    internal static async Task<PlatformExecutionResult> ExecuteTimedAttemptAsync(
        Func<CancellationToken, Task<PlatformExecutionResult>> executeAttempt, int? timeoutSeconds, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds ?? 60, 5, 3600)));
        try
        {
            var result = await executeAttempt(deadline.Token);
            // El ejecutor ya pudo confirmar un rollback al reconocer su plazo. No perder
            // esa evidencia al sustituir su resultado por un timeout genérico.
            return !result.Verified && deadline.IsCancellationRequested
                ? result with { TimedOut = true, DeferRetryToWorker = true } : result;
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            var result = error.Data["SATAxis.InterruptedPlatformResult"] as PlatformExecutionResult
                ?? PlatformExecutionResult.Failed("La operación superó el tiempo máximo del intento; el estado externo requiere comprobación.");
            return result with { Retryable = true, TimedOut = true, DeferRetryToWorker = true };
        }
    }

    internal static async Task<PlatformExecutionResult> ExecuteWithRetryAsync(
        Func<CancellationToken, Task<PlatformExecutionResult>> executeAttempt,
        int? configuredMaxRetries,
        string? idempotencyMode,
        bool execute,
        bool dryRun,
        CancellationToken cancellationToken,
        Func<PlatformExecutionResult, CancellationToken, Task>? onAttemptCompleted = null
    )
    {
        ArgumentNullException.ThrowIfNull(executeAttempt);
        var maxRetries = idempotencyMode is not null
                         && idempotencyMode.Equals(TechnicalPermissionIdempotencyModes.Executor, StringComparison.OrdinalIgnoreCase)
            ? Math.Clamp(configuredMaxRetries ?? 0, 0, 10)
            : 0;
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var startedAt = DateTimeOffset.UtcNow;
            PlatformExecutionResult result;
            try
            {
                result = await executeAttempt(cancellationToken);
            }
            catch (Exception error)
            {
                if (onAttemptCompleted is not null)
                {
                    var interrupted = PlatformExecutionResult.Failed(
                        error is OperationCanceledException
                            ? "El intento fue interrumpido; su estado externo requiere comprobación."
                            : "El intento terminó con una excepción; consulte el diagnóstico del trabajo.") with
                    {
                        StartedAt = startedAt,
                        FinishedAt = DateTimeOffset.UtcNow,
                        OperationAttempt = attempt,
                        Status = error is OperationCanceledException ? "Interrupted" : "Failed"
                    };
                    // Conservar lo ocurrido no vuelve a ejecutar la plataforma ni prolonga su cancelación.
                    using var evidenceTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    try
                    {
                        await onAttemptCompleted(interrupted, evidenceTimeout.Token);
                    }
                    catch (Exception evidenceError)
                    {
                        throw new AggregateException(
                            "El intento falló y tampoco pudo conservarse su evidencia.", error, evidenceError);
                    }
                }
                throw;
            }

            result = result with
            {
                StartedAt = startedAt,
                FinishedAt = DateTimeOffset.UtcNow,
                OperationAttempt = attempt
            };
            if (onAttemptCompleted is not null)
            {
                // Persistir antes de reintentar: una falla posterior no borra los intentos anteriores.
                using var evidenceTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await onAttemptCompleted(result, evidenceTimeout.Token);
                result = result with { EvidenceRecorded = true };
            }
            if (result.Verified || !result.Retryable || result.DeferRetryToWorker || !execute || dryRun || attempt > maxRetries)
                return result;
            await Task.Delay(OperationRetryDelay(attempt), cancellationToken);
        }
    }

    internal static TimeSpan OperationRetryDelay(int completedAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(completedAttempts);
        // Espera exponencial acotada y dispersa: los ejecutores no vuelven a competir juntos.
        var ceilingMs = completedAttempts switch { 1 => 250, 2 => 500, 3 => 1000, _ => 2000 };
        return TimeSpan.FromMilliseconds(Random.Shared.Next(ceilingMs / 2, ceilingMs + 1));
    }

    private async Task<PlatformExecutionResult> ExecutePlatformAsync(
        Connector connector,
        TechnicalRole? role,
        TechnicalPermission? permission,
        Account account,
        TechnicalAccessRuntimeCommand? command,
        string operation,
        Dictionary<string, string> payload,
        string renderedCommand,
        bool shouldExecute,
        bool dryRun,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task>? beforeMutation = null
    )
    {
        if (dryRun || !shouldExecute)
        {
            return PlatformExecutionResult.DryRun(renderedCommand, connector.ReadOnlyMode ? "Conector en modo solo lectura: se generó plan de remediación." : "Plan de remediación generado; no se ejecutó contra la plataforma.");
        }

        var executor = AccessImpactExecutorSelector.ResolveTechnicalPermission(connector.TechnicalConnection.Type);
        try
        {
            if (executor is AccessImpactExecutorKind.SqlServer or AccessImpactExecutorKind.Odbc
                && NormalizeOperation(operation) is "Grant" or "Revoke" or "Rollback"
                && await SqlAccessDefinitionConsistency.FindConflictAsync(_db, connector, role, permission, cancellationToken) is { } conflict)
                return PlatformExecutionResult.Failed(conflict) with { Executed = false };
            if ((NormalizeOperation(operation) == TechnicalPermissionOperationTypes.Revoke
                    || NormalizeOperation(operation) == TechnicalPermissionOperationTypes.Rollback
                        && payload.GetValueOrDefault("previousStatus") == "Absent")
                && (await SharedPhysicalAccessRequirement.FindAsync(_db, account.Id, role?.Id, permission?.Id, cancellationToken)).Length > 0)
                return PlatformExecutionResult.Failed("El mismo acceso físico sigue requerido por otro origen del catálogo. No se envió la revocación ni se alteró el otro Conector.") with { Executed = false };
            if (executor is AccessImpactExecutorKind.PowerShell or AccessImpactExecutorKind.CommandLine
                && NormalizeOperation(operation) is TechnicalPermissionOperationTypes.Grant
                    or TechnicalPermissionOperationTypes.Revoke or TechnicalPermissionOperationTypes.Rollback)
            {
                if (beforeMutation is not null) await beforeMutation(cancellationToken);
                MarkExternalMutationStarted(payload);
            }
            var result = executor switch
            {
                AccessImpactExecutorKind.SqlServer or AccessImpactExecutorKind.Odbc => await ExecuteSqlAsync(connector, role, permission, account, command, operation, payload, cancellationToken, beforeMutation),
                AccessImpactExecutorKind.SapRoles => await ExecuteSapAsync(connector, role, permission, account, operation, payload, beforeMutation, cancellationToken),
                AccessImpactExecutorKind.ActiveDirectoryLdap => await ExecuteActiveDirectoryAsync(connector, role, permission, account, operation, payload, command?.TimeoutSeconds, cancellationToken, beforeMutation),
                AccessImpactExecutorKind.PowerShell => await ExecutePowerShellAsync(SelectTemplate(command, operation, connector), command?.TimeoutSeconds, payload, NormalizeOperation(operation) == TechnicalPermissionOperationTypes.Verify, cancellationToken),
                AccessImpactExecutorKind.CommandLine => await ExecuteCommandLineAsync(SelectTemplate(command, operation, connector), command?.TimeoutSeconds, payload, NormalizeOperation(operation) == TechnicalPermissionOperationTypes.Verify, cancellationToken),
                _ => PlatformExecutionResult.Failed($"No hay ejecutor productivo registrado para el tipo de Conector {connector.TechnicalConnection.Type}.")
            };
            if (result.Verified && NormalizeOperation(operation) == TechnicalPermissionOperationTypes.Query)
                result = result with { ObservationPerformed = true };
            return result.Verified ? result : await CapturePlatformFailureAsync(connector, operation, payload,
                result with { RollbackCoversOperation = HasNativeTransactionalRollback(connector, role, permission, command, operation) });
        }
        catch (OperationCanceledException error)
        {
            error.Data["SATAxis.InterruptedPlatformResult"] = await CapturePlatformFailureAsync(connector, operation, payload,
                PlatformExecutionResult.Failed("La operación externa fue interrumpida.") with
                { RollbackCoversOperation = HasNativeTransactionalRollback(connector, role, permission, command, operation) }, error);
            throw;
        }
        catch (Exception ex) when (FindDbUpdateConcurrencyException(ex) is null
            && ex is not ExecutionQueueLeaseLostException and not ObsoleteAccessBeforeWriteException
            && ex is not SataxisExecutionException { ErrorCode: "EXECUTION_CONTROL_REQUESTED" })
        {
            var failure = await CapturePlatformFailureAsync(connector, operation, payload,
                PlatformExecutionResult.Failed(BuildSafePlatformExecutionFailureMessage(connector.Code, ex))
                    with { Retryable = AccessOperationExecutionPolicy.IsTransient(ex),
                        RollbackCoversOperation = HasNativeTransactionalRollback(connector, role, permission, command, operation),
                        DeferRetryToWorker = AccessOperationExecutionPolicy.DeferConnectionRetryToWorker(ex) }, ex);
            if (cancellationToken.IsCancellationRequested)
            {
                var interrupted = new OperationCanceledException("Se interrumpió la operación externa.", ex, cancellationToken);
                interrupted.Data["SATAxis.InterruptedPlatformResult"] = failure;
                throw interrupted;
            }
            return failure;
        }
    }

    internal static bool TryConfirmExpectedPermissionState(
        string expectedPermissionState,
        string structuredOutputJson,
        out string error
    )
    {
        var expectedPresent = expectedPermissionState switch
        {
            "Present" => true,
            "Absent" => false,
            _ => (bool?)null
        };
        if (expectedPresent is null)
        {
            error = "El estado esperado debe ser Present o Absent.";
            return false;
        }

        if (!TryReadObservedPermissionState(structuredOutputJson, out var observedPresent, out error))
        {
            return false;
        }
        if (observedPresent == expectedPresent.Value)
        {
            return true;
        }

        error = $"Query observó el acceso {(observedPresent ? "presente" : "ausente")}, "
                + $"pero el estado anterior esperado era {(expectedPresent.Value ? "presente" : "ausente")}.";
        return false;
    }

    internal static string BuildSafePlatformExecutionFailureMessage(
        string connectorCode,
        Exception exception
    )
    {
        return exception switch
        {
            DirectoryOperationException { Response.ResultCode: ResultCode.InsufficientAccessRights } => $"El conector AD {connectorCode} pudo contactar al servidor, pero la credencial no tiene permisos para realizar esta operación LDAP.",
            DirectoryOperationException { Response.ResultCode: ResultCode.UnwillingToPerform } => $"El servidor AD rechazó la operación del conector {connectorCode} por una restricción del directorio. Revise el tipo de grupo y los límites de la operación.",
            DirectoryOperationException => $"El conector AD {connectorCode} no pudo resolver el objeto solicitado. Verifique el Base DN y la referencia externa del Recurso Técnico.",
            LdapException ldap => $"Conector AD {connectorCode}: {ActiveDirectoryLdapConnectionFactory.DescribeConnectionFailure(ldap).Message}",
            SqlException { Number: 18456 or 18452 } sql => $"El conector SQL {connectorCode} recibió un rechazo de autenticación (código {sql.Number}). Revise las credenciales protegidas.",
            SqlException { Number: 26 or 53 or 10060 or 10061 or 11001 } sql => $"El conector SQL {connectorCode} no pudo conectarse al servidor (código {sql.Number}). Revise el destino y la red.",
            SqlException { Number: -2 } => $"La operación SQL del conector {connectorCode} superó el tiempo permitido (código -2). Consulte el estado físico antes de repetir una modificación.",
            SqlException { Number: 515 } => $"La operación SQL del conector {connectorCode} no proporcionó un valor para una columna obligatoria (código 515). Revise el comando y el esquema de la tabla.",
            SqlException { Number: 2601 or 2627 } sql => $"La operación SQL del conector {connectorCode} encontró una clave duplicada (código {sql.Number}). Consulte el estado físico y revise las claves del comando.",
            SqlException { Number: 547 } => $"La operación SQL del conector {connectorCode} incumplió una restricción de integridad (código 547). Revise los datos y las relaciones requeridas.",
            SqlException { Number: 207 or 208 } sql => $"El comando SQL del conector {connectorCode} referencia una columna o tabla inexistente (código {sql.Number}). Revise su configuración y el esquema de destino.",
            SqlException { Number: 229 } => $"La credencial SQL del conector {connectorCode} no tiene permiso para esta operación (código 229).",
            SqlException sql => $"El conector SQL {connectorCode} no pudo completar la operación (código SQL {sql.Number}). Consulte el detalle técnico del error externo.",
            _ => $"El conector {connectorCode} no pudo ejecutar la operación solicitada. Revise su configuración y la correlación de la tarea."
        };
    }

    private async Task<PlatformExecutionResult> ExecuteActiveDirectoryAsync(
        Connector connector,
        TechnicalRole? role,
        TechnicalPermission? permission,
        Account account,
        string operation,
        Dictionary<string, string> payload,
        int? timeoutSeconds,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task>? beforeMutation = null
    )
    {
        var technicalAccessResourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId;
        if (!technicalAccessResourceId.HasValue)
        {
            return PlatformExecutionResult.Failed("La operación AD requiere un Rol o Permiso Técnico con Recurso Técnico identificado.");
        }
        var resource = await _db.TechnicalAccessResources.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == technicalAccessResourceId.Value && !x.IsDeleted, cancellationToken);
        if (resource is null)
        {
            return PlatformExecutionResult.Failed("El Recurso Técnico del acceso AD no existe o fue eliminado.");
        }
        var config = await LoadTechnicalConnectionParameterAsync(connector, cancellationToken);
        var host = Get(config, "ldapServer", "host", "server", "dc");
        if (string.IsNullOrWhiteSpace(host))
        {
            return PlatformExecutionResult.Failed("Falta ldapServer/host en la configuración del conector AD.");
        }
        var baseDn = Get(config, "baseDn", "baseDN", "searchBase");
        if (string.IsNullOrWhiteSpace(baseDn))
        {
            return PlatformExecutionResult.Failed("Falta Base DN en la configuración del conector AD.");
        }
        var port = int.TryParse(Get(config, "port"), out var parsedPort) ? parsedPort : 389;
        var useSsl = IsTrue(Get(config, "useSsl", "ssl"));
        var bindUser = Get(config, "username", "bindUser", "user", "credentialUser");
        var bindPassword = Get(config, "password", "bindPassword", "credentialPassword");
        var authenticationType = Get(config, "ldapAuthentication", "authenticationType", "authType");
        var domain = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(
            authenticationType,
            Get(config, "domainDns"),
            Get(config, "domainNetbios", "domain") ?? payload.GetValueOrDefault("domain")) ?? string.Empty;
        var trustAll = IsTrue(Get(config, "trustAllCertificates"));
        if (string.IsNullOrWhiteSpace(bindUser) && IsRunningAsLocalSystem())
        {
            return PlatformExecutionResult.Failed("El Worker se ejecuta como LocalSystem y el conector AD no tiene usuario de enlace configurado. Configure bindUser/username y su contraseña protegida.");
        }
        if (!string.IsNullOrWhiteSpace(bindUser) && string.IsNullOrWhiteSpace(bindPassword))
        {
            return PlatformExecutionResult.Failed("El conector AD tiene usuario de enlace, pero no tiene contraseña configurada.");
        }
        var group = await ResolveActiveDirectoryGroupAsync(
            resource,
            permission?.Code ?? role?.Code ?? string.Empty,
            host,
            port,
            useSsl,
            domain,
            bindUser,
            bindPassword,
            authenticationType,
            trustAll,
            baseDn,
            cancellationToken, Math.Clamp(timeoutSeconds ?? 60, 5, 3600));
        if (!group.CanOperate)
        {
            return PlatformExecutionResult.Failed(group.Message);
        }
        SetActiveDirectoryGroupPayload(payload, group.SecurityIdentifier, group.ObjectGuid, group.DistinguishedName, group.Name);
        return await Task.Run(async () =>
        {
            var externalAccountId = payload.GetValueOrDefault("externalAccountId") ?? string.Empty;
            var externalAccountIdType = payload.GetValueOrDefault("externalAccountIdType") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(externalAccountId)
                || (!externalAccountIdType.Contains("guid", StringComparison.OrdinalIgnoreCase)
                    && !externalAccountIdType.Contains("sid", StringComparison.OrdinalIgnoreCase)))
            {
                return PlatformExecutionResult.Failed("La Cuenta AD no tiene un ObjectGuid o SID verificado. No se ejecutó la operación por nombre.");
            }

            using var connection = ActiveDirectoryLdapConnectionFactory.Open(
                host, port, useSsl, trustAll, Math.Clamp(timeoutSeconds ?? 60, 5, 3600), authenticationType, bindUser, bindPassword, domain, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var userDn = FindUserDnByExternalIdentity(connection, baseDn, externalAccountId, externalAccountIdType);
            if (string.IsNullOrWhiteSpace(userDn))
            {
                return PlatformExecutionResult.Failed($"No se encontró una única Cuenta AD mediante {externalAccountIdType}={externalAccountId}. No se utilizó el nombre {account.Username} como alternativa.");
            }
            var groupDn = FindGroupDnByExternalIdentity(connection, baseDn, group.SecurityIdentifier, "SID");
            if (string.IsNullOrWhiteSpace(groupDn))
            {
                return PlatformExecutionResult.Failed($"No se encontró el grupo AD previamente resuelto mediante SID={group.SecurityIdentifier}; no se utilizó el nombre como alternativa.");
            }
            var membership = ActiveDirectoryMembershipReader.Read(connection, userDn, groupDn, group.SecurityIdentifier);
            var isMember = membership.Direct;
            var normalizedOperation = NormalizeOperation(operation);
            var membershipJson = JsonSerializer.Serialize(new
            {
                accountSid = externalAccountId,
                groupSid = group.SecurityIdentifier,
                groupObjectGuid = group.ObjectGuid,
                groupDn,
                isDirectMember = isMember,
                isPrimaryGroup = membership.Primary,
                isNestedMember = membership.Nested,
                primaryGroupSid = membership.PrimarySid,
                coverage = membership.Coverage
            });
            if (normalizedOperation == TechnicalPermissionOperationTypes.Query)
            {
                return PlatformExecutionResult.Success("Se consultó el vínculo directo con el grupo AD; la evidencia distingue grupo primario y pertenencia anidada.", membershipJson);
            }
            if (normalizedOperation == TechnicalPermissionOperationTypes.Verify)
            {
                var expectedPresent = !string.Equals(
                    payload.GetValueOrDefault("expectedPermissionState"),
                    "Absent",
                    StringComparison.OrdinalIgnoreCase);
                return isMember == expectedPresent
                    ? PlatformExecutionResult.Success("La verificación AD confirmó el estado esperado.", membershipJson)
                    : PlatformExecutionResult.VerificationFailed("La verificación AD no confirmó el estado esperado para la pertenencia al grupo.", membershipJson);
            }
            if (normalizedOperation is not (TechnicalPermissionOperationTypes.Grant or TechnicalPermissionOperationTypes.Revoke))
            {
                return PlatformExecutionResult.Failed($"La operación AD {normalizedOperation} no está habilitada para ejecución automática.");
            }
            var revoke = normalizedOperation == TechnicalPermissionOperationTypes.Revoke;
            if (membership.Primary && !revoke)
            {
                return PlatformExecutionResult.Failed("El grupo seleccionado es el grupo primario de la Cuenta AD. No admite una asignación directa ordinaria; no se modificó primaryGroupID.");
            }
            if (!revoke && isMember)
            {
                return PlatformExecutionResult.Success("El usuario ya pertenece al grupo AD; no fue necesario modificar.", membershipJson) with { Executed = false };
            }
            if (revoke && !isMember)
            {
                return PlatformExecutionResult.Success("La Cuenta no tiene un vínculo directo con el grupo AD; se conservan las pertenencias primarias o anidadas que puedan existir.", membershipJson) with { Executed = false };
            }

            var modification = new DirectoryAttributeModification
            {
                Name = "member",
                Operation = revoke ? DirectoryAttributeOperation.Delete : DirectoryAttributeOperation.Add
            };
            modification.Add(userDn);
            if (beforeMutation is not null) await beforeMutation(cancellationToken);
            MarkExternalMutationStarted(payload);
            connection.SendRequest(new ModifyRequest(groupDn, modification));
            var postOperationIsMember = IsDirectMember(connection, groupDn, userDn);
            var verified = postOperationIsMember == !revoke;
            var verificationJson = JsonSerializer.Serialize(new
            {
                accountSid = externalAccountId,
                groupSid = group.SecurityIdentifier,
                groupObjectGuid = group.ObjectGuid,
                groupDn,
                isDirectMember = postOperationIsMember,
                verified,
                primaryGroupSid = membership.PrimarySid,
                verificationScope = "DirectMembership"
            });
            var resolvedAccountName = payload.GetValueOrDefault("resolvedAccountName") ?? account.Username;
            return verified
                ? PlatformExecutionResult.Success(revoke ? $"Cuenta {resolvedAccountName} removida del grupo AD {group.Name} y validada." : $"Cuenta {resolvedAccountName} agregada al grupo AD {group.Name} y validada.", verificationJson)
                : PlatformExecutionResult.VerificationFailed("La modificación AD se envió, pero la validación posterior no confirmó el estado esperado.", verificationJson);
        }, cancellationToken);
    }

    internal static void SetActiveDirectoryGroupPayload(
        Dictionary<string, string> payload, string securityIdentifier, string objectGuid, string distinguishedName, string name)
    {
        payload["groupExternalReference"] = securityIdentifier;
        payload["groupExternalReferenceType"] = "SID";
        payload["groupObjectGuid"] = objectGuid;
        payload["groupDistinguishedName"] = distinguishedName;
        payload["groupName"] = name;
        payload["adGroup"] = name;
        // La evidencia del intento debe conservar la identidad que acaba de resolver el Conector.
        // No reemplazar la referencia configurada ni leer un destino diferente después de ejecutar.
        payload["resolvedResourceExternalReference"] = securityIdentifier;
        payload["resolvedResourceExternalReferenceType"] = "SID";
        payload["resolvedResourcePath"] = distinguishedName;
    }

    internal static async Task<PlatformExecutionResult> ExecutePowerShellAsync(
        string script,
        int? timeoutSeconds,
        IReadOnlyDictionary<string, string> payload,
        bool requireVerifiedFlag,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return PlatformExecutionResult.Failed("El permiso tiene ejecutor PowerShell, pero no tiene comando renderizado.");
        }
        if (script.Length > 131072)
        {
            return PlatformExecutionResult.Failed("El script PowerShell supera el máximo permitido de 131072 caracteres.");
        }
        if (TemplateTokenRegex.IsMatch(script))
        {
            return PlatformExecutionResult.Failed("PowerShell no admite interpolación {{...}}. Lea la entrada JSON desde SATAXIS_OPERATION_INPUT.");
        }

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("AllSigned");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add("-");
        ConfigureExternalProcessEnvironment(psi, payload);

        var result = await RunExternalProcessAsync(psi, script, timeoutSeconds, cancellationToken);
        return ToPlatformExecutionResult("PowerShell", result, payload, requireVerifiedFlag);
    }

    internal static async Task<PlatformExecutionResult> ExecuteCommandLineAsync(
        string definitionJson,
        int? timeoutSeconds,
        IReadOnlyDictionary<string, string> payload,
        bool requireVerifiedFlag,
        CancellationToken cancellationToken
    )
    {
        var (result, successExitCodes, error) = await RunCommandLineDefinitionAsync(
            definitionJson,
            payload,
            timeoutSeconds,
            cancellationToken);
        if (result is null)
        {
            return PlatformExecutionResult.Failed(error ?? "No se pudo preparar la definición CommandLine.");
        }
        if (!result.TimedOut && !successExitCodes.Contains(result.ExitCode))
        {
            var detail = RedactSensitivePayloadValues($"{result.StandardError} {result.StandardOutput}".Trim(), payload);
            return PlatformExecutionResult.Failed($"CommandLine finalizó con código {result.ExitCode}. {detail}".Trim()) with
            {
                StandardError = RedactSensitivePayloadValues(result.StandardError, payload),
                StandardOutput = RedactSensitivePayloadValues(result.StandardOutput, payload), ExitCode = result.ExitCode
            };
        }
        return ToPlatformExecutionResult("CommandLine", result with { ExitCode = 0 }, payload, requireVerifiedFlag) with { ExitCode = result.ExitCode };
    }

    private static async Task<(ExternalProcessResult? Result, int[] SuccessExitCodes, string? Error)> RunCommandLineDefinitionAsync(
        string definitionJson,
        IReadOnlyDictionary<string, string> payload,
        int? timeoutSeconds,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(definitionJson))
        {
            return (null, [], "CommandLine requiere una definición JSON.");
        }
        if (TemplateTokenRegex.IsMatch(definitionJson))
        {
            return (null, [], "CommandLine no admite interpolación {{...}}. El proceso debe leer la entrada JSON estructurada.");
        }

        CommandLineExecutionDefinition? definition;
        try
        {
            definition = JsonSerializer.Deserialize<CommandLineExecutionDefinition>(definitionJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }
        catch (JsonException ex)
        {
            return (null, [], "La definición CommandLine no es JSON válido: " + ex.Message);
        }

        if (definition is null || string.IsNullOrWhiteSpace(definition.Executable))
        {
            return (null, [], "La definición CommandLine requiere Executable.");
        }
        if (!Path.IsPathFullyQualified(definition.Executable))
        {
            return (null, [], "Executable debe ser una ruta absoluta.");
        }

        var executable = Path.GetFullPath(definition.Executable);
        if (!Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return (null, [], "CommandLine sólo admite ejecutables .exe; no admite scripts ni intérpretes de comandos.");
        }
        var forbiddenExecutables = new[] { "cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "rundll32", "regsvr32" };
        if (forbiddenExecutables.Contains(Path.GetFileNameWithoutExtension(executable), StringComparer.OrdinalIgnoreCase))
        {
            return (null, [], "El ejecutable indicado es un intérprete o lanzador no permitido para CommandLine.");
        }
        if (!File.Exists(executable))
        {
            return (null, [], $"No existe el ejecutable CommandLine autorizado: {executable}.");
        }

        var arguments = definition.Arguments ?? Array.Empty<string>();
        if (arguments.Length > 64 || arguments.Any(argument => argument is null || argument.Length > 4096))
        {
            return (null, [], "CommandLine admite hasta 64 argumentos separados de 4096 caracteres cada uno.");
        }
        var workingDirectory = string.IsNullOrWhiteSpace(definition.WorkingDirectory)
            ? Path.GetDirectoryName(executable)!
            : definition.WorkingDirectory;
        if (!Path.IsPathFullyQualified(workingDirectory))
        {
            return (null, [], "WorkingDirectory debe ser una ruta absoluta.");
        }
        workingDirectory = Path.GetFullPath(workingDirectory);
        if (!Directory.Exists(workingDirectory))
        {
            return (null, [], $"No existe el directorio de trabajo CommandLine autorizado: {workingDirectory}.");
        }

        var successExitCodes = definition.SuccessExitCodes is { Length: > 0 }
            ? definition.SuccessExitCodes.Distinct().ToArray()
            : [0];
        var psi = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }
        ConfigureExternalProcessEnvironment(psi, payload);
        psi.Environment["SATAXIS_RESOLUTION_INPUT"] = psi.Environment["SATAXIS_OPERATION_INPUT"];

        var result = await RunExternalProcessAsync(psi, null, timeoutSeconds, cancellationToken);
        return (result, successExitCodes, null);
    }

    private static async Task<ExternalProcessResult> RunExternalProcessAsync(
        ProcessStartInfo startInfo,
        string? standardInput,
        int? timeoutSeconds,
        CancellationToken cancellationToken
    )
    {
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"No se pudo iniciar {startInfo.FileName}.");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds ?? 60, 5, 3600)));
        var timedOut = false;
        try
        {
            if (standardInput is not null)
            {
                await process.StandardInput.WriteAsync(standardInput.AsMemory(), timeout.Token);
                await process.StandardInput.FlushAsync(timeout.Token);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            timedOut = true;
            try { if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            } } catch { }
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            } } catch { }
            throw;
        }

        var stdout = LimitExternalProcessOutput((await stdoutTask).Trim());
        var stderr = LimitExternalProcessOutput((await stderrTask).Trim());
        return new ExternalProcessResult(process.HasExited ? process.ExitCode : -1, stdout, stderr, timedOut);
    }

    internal static PlatformExecutionResult ToPlatformExecutionResult(
        string executor,
        ExternalProcessResult result,
        IReadOnlyDictionary<string, string> payload,
        bool requireVerifiedFlag)
        => ToPlatformExecutionResultCore(executor, result, payload, requireVerifiedFlag) with
        {
            StandardError = RedactSensitivePayloadValues(result.StandardError, payload),
            StandardOutput = RedactSensitivePayloadValues(result.StandardOutput, payload),
            ExitCode = result.ExitCode,
            TimedOut = result.TimedOut
        };

    private static PlatformExecutionResult ToPlatformExecutionResultCore(
        string executor,
        ExternalProcessResult result,
        IReadOnlyDictionary<string, string> payload,
        bool requireVerifiedFlag
    )
    {
        if (result.TimedOut)
        {
            return PlatformExecutionResult.Failed($"La operación {executor} superó el tiempo máximo y el proceso fue cancelado.")
                with { Retryable = true, DeferRetryToWorker = true };
        }
        var stdout = RedactSensitivePayloadValues(result.StandardOutput, payload);
        var stderr = RedactSensitivePayloadValues(result.StandardError, payload);
        if (result.ExitCode != 0)
        {
            return PlatformExecutionResult.Failed($"{executor} finalizó con código {result.ExitCode}. {stderr} {stdout}".Trim())
                with { Retryable = ScriptAllowsRetry(stdout) };
        }
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return PlatformExecutionResult.Failed($"{executor} finalizó sin devolver el resultado JSON obligatorio.");
        }

        try
        {
            using var document = JsonDocument.Parse(stdout);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return PlatformExecutionResult.Failed($"{executor} debe devolver un objeto JSON.");
            }
            var status = document.RootElement.TryGetProperty("status", out var statusElement)
                ? statusElement.GetString() ?? string.Empty
                : string.Empty;
            var message = document.RootElement.TryGetProperty("message", out var messageElement)
                ? messageElement.GetString() ?? string.Empty
                : string.Empty;
            if (!status.Equals("Succeeded", StringComparison.OrdinalIgnoreCase)
                && !status.Equals("Success", StringComparison.OrdinalIgnoreCase))
            {
                return PlatformExecutionResult.Failed(string.IsNullOrWhiteSpace(message)
                    ? $"{executor} devolvió un estado no exitoso: {status}."
                    : message) with { Retryable = ScriptAllowsRetry(stdout) };
            }
            if (requireVerifiedFlag
                && (!document.RootElement.TryGetProperty("verified", out var verifiedElement)
                    || verifiedElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || !verifiedElement.GetBoolean()))
            {
                return PlatformExecutionResult.Failed($"{executor} ejecutó Verify, pero no devolvió verified=true.");
            }
            return PlatformExecutionResult.Success(
                string.IsNullOrWhiteSpace(message)
                    ? $"{executor} ejecutó la operación y devolvió resultado estructurado."
                    : message,
                stdout);
        }
        catch (JsonException ex)
        {
            return PlatformExecutionResult.Failed($"{executor} devolvió una salida que no es JSON válido: {ex.Message}");
        }
    }

    private static bool ScriptAllowsRetry(string output)
    {
        // Un fallo genérico del proceso conserva el presupuesto acotado. El script
        // puede declarar un fallo permanente; esto nunca le concede idempotencia.
        try
        {
            using var document = JsonDocument.Parse(output);
            return document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("retryable", out var retryable)
                || retryable.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return true; }
    }

    private static void ConfigureExternalProcessEnvironment(
        ProcessStartInfo startInfo,
        IReadOnlyDictionary<string, string> payload
    )
    {
        foreach (var key in startInfo.Environment.Keys
                     .Where(IsSensitivePayloadKey)
                     .ToArray())
        {
            startInfo.Environment.Remove(key);
        }
        var safeInput = payload
            .Where(pair => !IsSensitivePayloadKey(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        startInfo.Environment["SATAXIS_OPERATION_INPUT"] = JsonSerializer.Serialize(safeInput);
    }

    private static bool IsSensitivePayloadKey(
        string value
    )
    {
        return SensitivePayloadKeyFragments.Any(fragment => value.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    private static string LimitExternalProcessOutput(
        string value
    )
    {
        return value.Length <= 65536 ? value : value[..65536] + "\n[Salida truncada por SATAxis]";
    }

    private async Task<PlatformExecutionResult> ExecuteSqlAsync(
        Connector connector,
        TechnicalRole? role,
        TechnicalPermission? permission,
        Account account,
        TechnicalAccessRuntimeCommand? command,
        string operation,
        Dictionary<string, string> payload,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task>? beforeMutation = null
    )
    {
        var config = await LoadTechnicalConnectionParameterAsync(connector, cancellationToken);
        var odbc = connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc;
        string connectionString;
        try { connectionString = odbc ? string.Empty : BuildSqlConnectionString(config); }
        catch (Exception ex) { return PlatformExecutionResult.Failed("Configuración SQL inválida: " + ex.Message); }

        var normalizedOperation = NormalizeOperation(operation);
        if (normalizedOperation is not (
                TechnicalPermissionOperationTypes.Query
                or TechnicalPermissionOperationTypes.Grant
                or TechnicalPermissionOperationTypes.Revoke
                or TechnicalPermissionOperationTypes.Verify
                or TechnicalPermissionOperationTypes.Rollback))
        {
            return PlatformExecutionResult.Failed($"La operación SQL {normalizedOperation} no está admitida.");
        }

        var databaseName = odbc ? string.Empty : new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        var accessMechanism = ConnectorAccessMechanisms.Resolve(connector, permission?.AccessMechanismId ?? role?.AccessMechanismId, permission?.Action ?? role?.Action);
        var sqlMechanism = accessMechanism?.Kind ?? permission?.Action ?? role?.Action;
        if (sqlMechanism is not ("SqlDatabaseRole" or "SqlObjectGrant" or "SqlEntitlementTable" or "SqlCustomCommand"))
            return PlatformExecutionResult.Failed("El acceso SQL no tiene un tipo de acceso válido.");
        if (odbc && (sqlMechanism != "SqlCustomCommand" || accessMechanism is null))
            return PlatformExecutionResult.Failed("ODBC requiere un mecanismo SQL personalizado.");
        if (sqlMechanism is "SqlDatabaseRole" or "SqlObjectGrant")
            return await ExecuteNativeSqlAsync(connector, role, permission, command, connectionString,
                normalizedOperation, payload, cancellationToken, beforeMutation);
        var resourceIdentity = await ResolveSqlResourceIdentityAsync(
            connector,
            role,
            permission,
            databaseName,
            cancellationToken);
        if (!resourceIdentity.CanOperate)
        {
            return PlatformExecutionResult.Failed(resourceIdentity.Message);
        }

        var roleCode = resourceIdentity.ExternalReference;
        var applicationCode = payload.GetValueOrDefault("applicationCode") ?? Get(config, "applicationCode") ?? string.Empty;
        var executionUserName = payload.GetValueOrDefault("resolvedAccountName") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(executionUserName))
        {
            return PlatformExecutionResult.Failed("La resolución SQL no devolvió el nombre actual de la Cuenta externa.");
        }

        payload["sqlRole"] = roleCode;
        payload["technicalAccessResourceId"] = resourceIdentity.ResourceId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        payload["resourceExternalReference"] = resourceIdentity.ExternalReference;
        payload["resourceExternalReferenceType"] = resourceIdentity.ExternalReferenceType;
        payload["resourceExternalScope"] = resourceIdentity.ExternalScope;
        payload["resourcePath"] = resourceIdentity.ResourcePath;
        payload["resolvedResourceExternalReference"] = resourceIdentity.ResolvedExternalReference;
        payload["resolvedResourceExternalReferenceType"] = resourceIdentity.ExternalReferenceType;
        payload["resolvedResourcePath"] = resourceIdentity.ResourcePath;

        string? EffectiveTemplate(
            string? operationTemplate,
            params string[] configurationKeys
        )
        {
            return !string.IsNullOrWhiteSpace(operationTemplate)
                ? operationTemplate
                : accessMechanism is null ? Get(config, configurationKeys) : null;
        }

        var querySql = EffectiveTemplate(command?.QueryCommandTemplate, "queryCommandTemplate", "queryTemplate");
        string? mutationQuerySql = null;
        var grantSql = EffectiveTemplate(command?.GrantCommandTemplate, "grantCommandTemplate");
        var revokeSql = EffectiveTemplate(command?.RevokeCommandTemplate, "revokeCommandTemplate");
        var validationSql = EffectiveTemplate(command?.VerificationCommandTemplate, "verificationCommandTemplate", "validateTemplate");
        var rollbackSql = EffectiveTemplate(command?.RollbackCommandTemplate, "rollbackCommandTemplate");
        var scopeContractRequired = sqlMechanism == "SqlCustomCommand" && (resourceIdentity.ExternalScope.Length > 0
            || await _db.TechnicalAccessResources.AsNoTracking().AnyAsync(resource =>
                resource.TechnicalConnectionId == connector.TechnicalConnectionId
                && resource.ExternalReferenceType == "SqlCustomCommand" && resource.ExternalScope != null && resource.ExternalScope != "", cancellationToken));
        if (scopeContractRequired)
        {
            foreach (var template in new[] { querySql, grantSql, revokeSql, validationSql, rollbackSql }.Where(value => !string.IsNullOrWhiteSpace(value)))
                if (SqlAccessScopeCommandValidator.Validate(template) is { } scopeError)
                    return PlatformExecutionResult.Failed(scopeError);
        }
        if (sqlMechanism == "SqlCustomCommand" && string.IsNullOrWhiteSpace(querySql))
            return PlatformExecutionResult.Failed("El mecanismo SQL personalizado requiere su consulta de estado previo; no se sustituye por Verify.");
        if (sqlMechanism == "SqlEntitlementTable" && accessMechanism is not null)
        {
            SqlTableApplicationContext applicationContext;
            try
            {
                applicationContext = await SqlTableApplicationContext.ResolveAsync(_db, connector.Id,
                    permission?.BusinessApplicationId ?? role?.BusinessApplicationId
                        ?? throw new InvalidOperationException("La operación SQL requiere la Aplicación del destino físico."), accessMechanism, cancellationToken);
            }
            catch (InvalidOperationException error) { return PlatformExecutionResult.Failed(error.Message); }
            payload["externalApplicationIdentifier"] = applicationContext.Identifier;
            payload["applicationIdentifierType"] = accessMechanism.ApplicationIdentifierType;
            if (!string.IsNullOrWhiteSpace(accessMechanism.ApplicationColumn))
                foreach (var template in new[] { querySql, grantSql, revokeSql, validationSql, rollbackSql }.Where(value => !string.IsNullOrWhiteSpace(value)))
                    if (SqlAccessScopeCommandValidator.Validate(template, "@ExternalApplicationIdentifier") is { } error)
                        return PlatformExecutionResult.Failed(error);
            var generated = SqlEntitlementTableCommands.Build(accessMechanism);
            if (string.IsNullOrWhiteSpace(querySql))
            {
                querySql = generated.Query;
                mutationQuerySql = generated.MutationQuery;
            }
            validationSql = string.IsNullOrWhiteSpace(validationSql) ? generated.Query : validationSql;
            grantSql = string.IsNullOrWhiteSpace(grantSql) ? generated.Grant : grantSql;
            revokeSql = string.IsNullOrWhiteSpace(revokeSql) ? generated.Revoke : revokeSql;
            payload["mechanismActiveValue"] = accessMechanism.ActiveValue;
            payload["mechanismRevokedValue"] = accessMechanism.RevokedValue;
            payload["mechanismMinimumAccessReference"] = (accessMechanism.MinimumAccessReference ?? "").Trim();

        }
        if (string.IsNullOrWhiteSpace(querySql))
            return PlatformExecutionResult.Failed("Configure la consulta del estado previo o seleccione un mecanismo de tabla del Conector.");
        var queryValidationError = SqlReadOnlyStatementValidator.Validate(querySql);
        if (queryValidationError is not null)
            return PlatformExecutionResult.Failed("La consulta de estado previo debe ser de sólo lectura. " + queryValidationError);
        var operationSql = normalizedOperation switch
        {
            TechnicalPermissionOperationTypes.Grant => grantSql,
            TechnicalPermissionOperationTypes.Revoke => revokeSql,
            TechnicalPermissionOperationTypes.Rollback => rollbackSql,
            _ => null
        };
        var readSql = normalizedOperation == TechnicalPermissionOperationTypes.Query ? querySql : validationSql;
        if (normalizedOperation is TechnicalPermissionOperationTypes.Query or TechnicalPermissionOperationTypes.Verify)
        {
            if (string.IsNullOrWhiteSpace(readSql))
            {
                return PlatformExecutionResult.Failed($"El Permiso Técnico SQL no tiene consulta para {normalizedOperation}.");
            }
        }
        else if (string.IsNullOrWhiteSpace(operationSql) || string.IsNullOrWhiteSpace(validationSql))
        {
            return PlatformExecutionResult.Failed(
                $"El Permiso Técnico SQL no tiene sentencia de {normalizedOperation} y consulta de verificación efectivas.");
        }

        if ((!string.IsNullOrWhiteSpace(operationSql) && TemplateTokenRegex.IsMatch(operationSql))
            || (!string.IsNullOrWhiteSpace(readSql) && TemplateTokenRegex.IsMatch(readSql))
            || (!string.IsNullOrWhiteSpace(validationSql) && TemplateTokenRegex.IsMatch(validationSql)))
        {
            return PlatformExecutionResult.Failed(
                "Los comandos SQL no admiten variables {{...}} porque interpolan valores dentro de la sentencia. " +
                "Utilice parámetros tipados como @UserName, @ResolvedAccountName, @ExternalAccountId, @ApplicationCode, " +
                "@RoleCode, @PermissionCode, @ResourceExternalReference y @CorrelationId.");
        }

        var readOnlySql = normalizedOperation is TechnicalPermissionOperationTypes.Query or TechnicalPermissionOperationTypes.Verify
            ? readSql!
            : validationSql!;
        var readOnlyValidationError = SqlReadOnlyStatementValidator.Validate(readOnlySql);
        if (!string.IsNullOrWhiteSpace(readOnlyValidationError))
        {
            return PlatformExecutionResult.Failed(
                "La consulta SQL de Query/Verify debe ser una única sentencia de sólo lectura. " + readOnlyValidationError);
        }

        await using DbConnection connection = odbc
            ? OdbcConnectorTransport.CreateConnection(config) : new SqlConnection(connectionString);
        await ExternalSqlCommand.OpenAsync(connection, cancellationToken);
        string? odbcDestinationFingerprint = null;
        if (connection is System.Data.Odbc.OdbcConnection odbcConnection)
        {
            var destination = OdbcConnectorTransport.ReadDestination(odbcConnection);
            if (string.IsNullOrWhiteSpace(destination))
                return PlatformExecutionResult.Failed("El controlador ODBC no informó el destino efectivo.");
            odbcDestinationFingerprint = OdbcOperationDestination.Fingerprint(destination);
            if ((payload.TryGetValue(OdbcOperationDestination.PayloadKey, out var authorizedDestination)
                    || normalizedOperation is not (TechnicalPermissionOperationTypes.Query or TechnicalPermissionOperationTypes.Verify))
                && odbcDestinationFingerprint != authorizedDestination)
                return PlatformExecutionResult.Failed(OdbcOperationDestination.MismatchMessage);
            if (destination != payload.GetValueOrDefault("odbcResolvedDestination"))
                return PlatformExecutionResult.Failed("El destino efectivo ODBC no coincide con el destino donde se resolvió la Cuenta.");
        }
        var commandTimeout = Math.Clamp(command?.TimeoutSeconds ?? 60, 5, 3600);

        if (normalizedOperation is TechnicalPermissionOperationTypes.Query or TechnicalPermissionOperationTypes.Verify)
        {
            var observation = await ExecuteSqlPresenceQueryAsync(
                connection,
                transaction: null,
                readSql!,
                commandTimeout,
                payload,
                executionUserName,
                roleCode,
                applicationCode,
                cancellationToken);
            var expectedPresent = ResolveExpectedSqlPermissionState(payload, normalizedOperation);
            var evidenceJson = BuildSqlOperationEvidenceJson(
                normalizedOperation,
                resourceIdentity,
                executionUserName,
                applicationCode,
                observation,
                expectedPresent,
                transactionRolledBack: false, externalApplicationIdentifier: payload.GetValueOrDefault("externalApplicationIdentifier"),
                applicationIdentifierType: payload.GetValueOrDefault("applicationIdentifierType"),
                odbcDestinationFingerprint: odbcDestinationFingerprint);
            if (normalizedOperation == TechnicalPermissionOperationTypes.Query)
            {
                return PlatformExecutionResult.Success(
                    observation.PermissionPresent
                        ? "La consulta SQL confirmó que el permiso está vigente."
                        : "La consulta SQL confirmó que el permiso no está vigente.",
                    evidenceJson);
            }
            return observation.PermissionPresent == expectedPresent
                ? PlatformExecutionResult.Success("La verificación SQL confirmó el estado esperado.", evidenceJson)
                : PlatformExecutionResult.VerificationFailed("La verificación SQL no confirmó el estado esperado.", evidenceJson);
        }

        var mutationExpectedPresent = ResolveExpectedSqlPermissionState(payload, normalizedOperation);
        if (normalizedOperation == TechnicalPermissionOperationTypes.Rollback
            && (!payload.TryGetValue("expectedPermissionState", out var rollbackExpectedState)
                || (!rollbackExpectedState.Equals("Present", StringComparison.OrdinalIgnoreCase)
                    && !rollbackExpectedState.Equals("Absent", StringComparison.OrdinalIgnoreCase))))
        {
            return PlatformExecutionResult.Failed(
                "La reversión SQL requiere expectedPermissionState=Present o Absent para verificar el resultado sin adivinar el estado anterior.");
        }

        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var previous = accessMechanism is not null ? new SqlPermissionState("Unknown", string.Empty, string.Empty)
                : await ReadSqlPermissionStateAsync(
                (SqlConnection)connection,
                (SqlTransaction)transaction,
                config,
                executionUserName,
                roleCode,
                applicationCode,
                commandTimeout,
                cancellationToken);
            var actualPrevious = await ExecuteSqlPresenceQueryAsync(connection, transaction, mutationQuerySql ?? querySql!, commandTimeout,
                payload, executionUserName, roleCode, applicationCode, cancellationToken);
            payload["previousPermissionState"] = actualPrevious.PermissionPresent ? "Present" : "Absent";
            payload["previousStatus"] = previous.Status == "Unknown" ? payload["previousPermissionState"] : previous.Status;
            payload["previousValidFrom"] = previous.ValidFrom;
            payload["previousValidTo"] = previous.ValidTo;
            if (normalizedOperation == TechnicalPermissionOperationTypes.Revoke
                && actualPrevious.PermissionPresent
                && !string.IsNullOrWhiteSpace(accessMechanism?.MinimumAccessReference)
                && resourceIdentity.ExternalReference.Equals(accessMechanism.MinimumAccessReference.Trim(), StringComparison.Ordinal))
            {
                // El mínimo obligatorio sigue presente. No se envía una revocación ni se acredita ausencia.
                var verification = await ExecuteSqlPresenceQueryAsync(connection, transaction, validationSql!, commandTimeout,
                    payload, executionUserName, roleCode, applicationCode, cancellationToken);
                var minimum = await ExecuteSqlPresenceQueryAsync(connection, transaction,
                    SqlEntitlementTableCommands.Build(accessMechanism).Query.Replace("@ResourceExternalReference", "@MechanismMinimumAccessReference", StringComparison.Ordinal),
                    commandTimeout, payload, executionUserName, roleCode, applicationCode, cancellationToken);
                if (!verification.PermissionPresent || !minimum.PermissionPresent)
                    throw new InvalidOperationException("La verificación SQL no confirmó el perfil mínimo; no se modificó la Cuenta.");
                await transaction.CommitAsync(cancellationToken);
                return PlatformExecutionResult.Success(
                    $"Se conservó el perfil mínimo obligatorio {accessMechanism.MinimumAccessReference.Trim()} de la Cuenta {executionUserName}. No se revocó el acceso ni se eliminó la Cuenta.",
                    BuildSqlOperationEvidenceJson(normalizedOperation, resourceIdentity, executionUserName, applicationCode,
                        verification, expectedPresent: true, transactionRolledBack: false,
                        externalApplicationIdentifier: payload.GetValueOrDefault("externalApplicationIdentifier"),
                        applicationIdentifierType: payload.GetValueOrDefault("applicationIdentifierType"),
                        minimumAccessReference: accessMechanism.MinimumAccessReference.Trim(), minimumAccessRetained: true, minimumAccessVerified: true))
                    with { Executed = false, RequestedAccessRetained = true };
            }
            if ((normalizedOperation == TechnicalPermissionOperationTypes.Grant && actualPrevious.PermissionPresent)
                || (normalizedOperation == TechnicalPermissionOperationTypes.Revoke && !actualPrevious.PermissionPresent))
            {
                var verification = await ExecuteSqlPresenceQueryAsync(connection, transaction, validationSql!, commandTimeout,
                    payload, executionUserName, roleCode, applicationCode, cancellationToken);
                if (verification.PermissionPresent != actualPrevious.PermissionPresent)
                    throw new InvalidOperationException("Las consultas de estado previo y verificación SQL se contradicen; no se modificó el acceso.");
                await transaction.CommitAsync(cancellationToken);
                return PlatformExecutionResult.Success("SQL confirmó que el acceso ya tenía el estado solicitado; no se modificó.",
                    BuildSqlOperationEvidenceJson(normalizedOperation, resourceIdentity, executionUserName, applicationCode,
                        verification, mutationExpectedPresent, transactionRolledBack: false, externalApplicationIdentifier: payload.GetValueOrDefault("externalApplicationIdentifier"), applicationIdentifierType: payload.GetValueOrDefault("applicationIdentifierType"))) with { Executed = false };
            }

            await using (var sqlCommand = connection.CreateCommand())
            {
                sqlCommand.CommandText = operationSql!;
                sqlCommand.Transaction = transaction;
                sqlCommand.CommandTimeout = commandTimeout;
                AddSqlParameters(sqlCommand, payload, executionUserName, roleCode, applicationCode);
                if (beforeMutation is not null) await beforeMutation(cancellationToken);
                MarkExternalMutationStarted(payload);
                await ExternalSqlCommand.ExecuteNonQueryAsync(sqlCommand, cancellationToken);
            }

            var observation = await ExecuteSqlPresenceQueryAsync(
                connection,
                transaction,
                validationSql!,
                commandTimeout,
                payload,
                executionUserName,
                roleCode,
                applicationCode,
                cancellationToken);
            var verified = observation.PermissionPresent == mutationExpectedPresent;
            bool? minimumAccessVerified = null;
            if (normalizedOperation == TechnicalPermissionOperationTypes.Revoke
                && !string.IsNullOrWhiteSpace(accessMechanism?.MinimumAccessReference))
            {
                var minimum = await ExecuteSqlPresenceQueryAsync(connection, transaction,
                    SqlEntitlementTableCommands.Build(accessMechanism).Query.Replace("@ResourceExternalReference", "@MechanismMinimumAccessReference", StringComparison.Ordinal),
                    commandTimeout, payload, executionUserName, roleCode, applicationCode, cancellationToken);
                minimumAccessVerified = minimum.PermissionPresent;
                verified &= minimum.PermissionPresent;
            }
            var mechanism = sqlMechanism;
            var evidenceJson = BuildSqlOperationEvidenceJson(
                normalizedOperation,
                resourceIdentity,
                executionUserName,
                applicationCode,
                observation,
                mutationExpectedPresent,
                transactionRolledBack: !verified, externalApplicationIdentifier: payload.GetValueOrDefault("externalApplicationIdentifier"), applicationIdentifierType: payload.GetValueOrDefault("applicationIdentifierType"),
                minimumAccessReference: accessMechanism?.MinimumAccessReference, minimumAccessVerified: minimumAccessVerified);

            if (!verified)
            {
                await transaction.RollbackAsync(cancellationToken);
                return PlatformExecutionResult.VerificationFailed(
                    $"SQL ejecutó la sentencia de {normalizedOperation}, pero la consulta de control devolvió '{observation.RawValue}'. " +
                    "No se confirmó el estado solicitado o el perfil mínimo obligatorio. La transacción fue revertida y no quedó una modificación parcial en la aplicación externa.",
                    evidenceJson) with { TransactionRolledBack = true };
            }

            await transaction.CommitAsync(cancellationToken);
            return PlatformExecutionResult.Success(
                normalizedOperation == TechnicalPermissionOperationTypes.Revoke
                    ? $"Permiso SQL {roleCode} revocado para la cuenta {executionUserName} y controlado mediante {mechanism} en {applicationCode}."
                        + (string.IsNullOrWhiteSpace(accessMechanism?.MinimumAccessReference) ? "" : $" Se verificó el perfil mínimo {accessMechanism.MinimumAccessReference.Trim()}; la Cuenta se conservó.")
                    : normalizedOperation == TechnicalPermissionOperationTypes.Rollback
                        ? $"Reversión SQL de {roleCode} aplicada para la cuenta {executionUserName} y verificada en {applicationCode}."
                        : $"Permiso SQL {roleCode} asignado a la cuenta {executionUserName} y controlado mediante {mechanism} en {applicationCode}.",
                evidenceJson);
        }
        catch (Exception error)
        {
            if (error is SqlException sqlError && sqlError.Errors.Cast<SqlError>().Any(value => value.Number == 1205)
                && transaction.Connection is null)
            {
                // SQL Server ya revirtió esta transacción al elegirla como víctima.
                // Otro Rollback puede fallar porque esa transacción ya terminó.
                error.Data["SATAxis.ExternalTransactionRolledBack"] = true;
                throw;
            }
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
                error.Data["SATAxis.ExternalTransactionRolledBack"] = true;
            }
            catch (Exception rollbackError)
            {
                error.Data["SATAxis.ExternalTransactionRolledBack"] = false;
                if (_externalErrors is not null)
                    await _externalErrors.CaptureAsync(rollbackError,
                        new(connector.TechnicalConnection.Type, "Revertir transacción externa", connector.Code, connector.PublicId,
                            Phase: "Reversión fallida", TransactionRolledBack: false),
                        ExternalOperationErrorRedactor.Secrets(payload));
            }
            throw;
        }
    }

    private static async Task<SqlPermissionState> ReadSqlPermissionStateAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        IReadOnlyDictionary<string, string> config,
        string userName,
        string roleCode,
        string applicationCode,
        int commandTimeout,
        CancellationToken cancellationToken
    )
    {
        var schema = SafeIdentifier(Get(config, "sqlSchema", "schema") ?? "dbo", "dbo");
        var roleTable = SafeIdentifier(Get(config, "sqlRoleTable", "roleTableName") ?? "ApplicationUserRoles", "ApplicationUserRoles");
        var capturePreviousState = IsTrue(Get(config, "sqlCapturePreviousState", "capturePreviousState"));
        if (!capturePreviousState)
        {
            return new SqlPermissionState("Unknown", string.Empty, string.Empty);
        }

        var userColumn = SafeIdentifier(Get(config, "sqlUserColumn", "userColumn") ?? "UserName", "UserName");
        var roleColumn = SafeIdentifier(NormalizeSqlRoleColumn(Get(config, "sqlRoleColumn", "roleColumn") ?? "RoleCode"), "RoleCode");
        var appColumn = SafeIdentifier(Get(config, "sqlApplicationColumn", "applicationColumn") ?? "ApplicationCode", "ApplicationCode");
        var stateSql = $"SELECT TOP (1) Status, ValidFrom, ValidTo FROM [{schema}].[{roleTable}] WITH (UPDLOCK, HOLDLOCK) WHERE [{userColumn}]=@UserName AND [{appColumn}]=@ApplicationCode AND [{roleColumn}]=@RoleCode;";

        await using var command = new SqlCommand(stateSql, connection, transaction)
        {
            CommandTimeout = commandTimeout
        };
        var payload = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        AddSqlParameters(command, payload, userName, roleCode, applicationCode);
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return SqlPermissionState.Absent;
        }
        return new SqlPermissionState(
            reader.IsDBNull(0) ? "Absent" : Convert.ToString(reader.GetValue(0)) ?? "Absent",
            reader.IsDBNull(1) ? string.Empty : Convert.ToDateTime(reader.GetValue(1)).ToUniversalTime().ToString("O"),
            reader.IsDBNull(2) ? string.Empty : Convert.ToDateTime(reader.GetValue(2)).ToUniversalTime().ToString("O"));
    }

    private async Task<bool> HasTaskRecipientAuthorityAsync(Account account, AccessRemediationTask task,
        string operation, long applicationId, long connectorId, CancellationToken cancellationToken)
    {
        if (await ExplicitAccessSynchronizationAuthority.HasOriginAsync(_db, task, cancellationToken)
            && await ExplicitAccessSynchronizationAuthority.FindAsync(_db, task, cancellationToken) is null)
            return false;
        if (!task.ApplicationConnectorAccountRecipientId.HasValue)
        {
            return operation == TechnicalPermissionOperationTypes.Revoke
                && task.PersonId == account.PersonId && task.AccountId == account.Id
                && task.BusinessApplicationId == applicationId && task.ConnectorId == connectorId
                && await ObservedAccessRevocationAuthority.IsValidAsync(_db, task, cancellationToken);
        }
        var link = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.AccountTechnicalConnection)
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == task.ApplicationConnectorAccountRecipientId
                && x.PersonId == task.PersonId && x.PersonId == account.PersonId
                && x.AccountTechnicalConnectionId == task.AccountTechnicalConnectionId
                && x.AccountTechnicalConnection.AccountId == account.Id
                && x.AccountTechnicalConnection.ConnectorId == connectorId
                && x.BusinessApplicationConnector.BusinessApplicationId == applicationId
                && x.BusinessApplicationConnector.ConnectorId == connectorId, cancellationToken);
        if (link is null) return false;
        if (ActiveStatuses.Contains(link.Status)) return true;
        var retirement = RecipientRetirementSnapshot.Read(link.RetirementSnapshotJson);
        if (operation != TechnicalPermissionOperationTypes.Revoke || retirement?.Authorizes(link, account, task) != true)
            return false;
        try
        {
            await ApplicationConnectorAccountRecipientAccessService.EnsureRetirementResourcesAreExclusiveAsync(
                _db, link, retirement.RoleIds, retirement.PermissionIds, cancellationToken);
            return true;
        }
        catch (InvalidOperationException)
        {
            // El catálogo o los receptores pueden cambiar mientras la solicitud espera su ejecución.
            return false;
        }
    }

    private Task<bool> HasActiveRecipientForTargetAsync(long personId, long accountId,
        long applicationId, long connectorId, CancellationToken cancellationToken)
        => _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.PersonId == personId && ActiveStatuses.Contains(x.Status)
            && !x.AccountTechnicalConnection.IsDeleted && !x.AccountTechnicalConnection.Account!.IsDeleted
            && x.AccountTechnicalConnection.Account.Id == accountId
            && x.AccountTechnicalConnection.ConnectorId == connectorId
            && x.AccountTechnicalConnection.Account.PersonId == personId
            && ActiveStatuses.Contains(x.AccountTechnicalConnection.Account.Status)
            && x.BusinessApplicationConnector.BusinessApplicationId == applicationId
            && x.BusinessApplicationConnector.ConnectorId == connectorId, cancellationToken);

    private async Task<bool> IsPermissionExpectedForAccountAsync(
        long personId,
        long accountId,
        long technicalPermissionId,
        CancellationToken cancellationToken,
        bool ignoreRecipient = false
    )
    {
        var definition = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == technicalPermissionId, cancellationToken);
        if (definition is null || (!ignoreRecipient && !await HasActiveRecipientForTargetAsync(personId, accountId,
            definition.BusinessApplicationId, definition.ConnectorId, cancellationToken))) return false;
        var calculation = await _effectiveAccess.CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
        if (calculation is null)
            throw new InvalidOperationException("No se pudo evaluar el acceso esperado de la Identidad; no se autoriza una revocación por falta de cobertura.");
        var permission = calculation.Permissions.FirstOrDefault(x => x.AccessId == technicalPermissionId);
        if (permission is null)
        {
            return false;
        }
        if (permission.ExpectedOrigins.Any(origin =>
                !origin.ParentTechnicalRoleId.HasValue
                && (!origin.AccountId.HasValue || origin.AccountId == accountId)))
        {
            return true;
        }

        var requestedRoles = calculation.Roles
            .Where(x => x.BusinessApplicationId == permission.BusinessApplicationId
                        && x.TechnicalPlatformId == permission.TechnicalPlatformId
                        && x.ExpectedOrigins.Any(origin =>
                            !origin.ParentTechnicalRoleId.HasValue
                            && (!origin.AccountId.HasValue || origin.AccountId == accountId)))
            .Select(x => x.AccessId)
            .Distinct()
            .ToArray();
        foreach (var requestedRoleId in requestedRoles)
        {
            var requestedRole = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == requestedRoleId, cancellationToken);
            if (requestedRole is null)
            {
                continue;
            }
            var plan = await LoadTechnicalRoleExecutionPlanAsync(
                requestedRole,
                TechnicalPermissionOperationTypes.Grant,
                cancellationToken);
            if (plan.Resolution.Targets.Any(x =>
                    x.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                    && x.TargetId == technicalPermissionId))
            {
                return true;
            }
        }
        return false;
    }

    private async Task<bool> IsRoleExpectedForAccountAsync(
        long personId,
        long accountId,
        long technicalRoleId,
        CancellationToken cancellationToken,
        bool ignoreRecipient = false
    )
    {
        var calculation = await _effectiveAccess.CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
        if (calculation is null)
            throw new InvalidOperationException("No se pudo evaluar el acceso esperado de la Identidad; no se autoriza una revocación por falta de cobertura.");
        var targetRole = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == technicalRoleId, cancellationToken);
        if (targetRole is null || targetRole.BusinessApplicationId is not long applicationId || targetRole.ConnectorId is not long connectorId)
        {
            return false;
        }
        if (!ignoreRecipient && !await HasActiveRecipientForTargetAsync(personId, accountId,
            applicationId, connectorId, cancellationToken)) return false;
        var technicalPlatformId = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id == targetRole.ConnectorId)
            .Select(x => x.TechnicalConnection.TechnicalPlatformId)
            .SingleOrDefaultAsync(cancellationToken);
        if (technicalPlatformId <= 0)
        {
            return false;
        }
        var requestedRoles = calculation.Roles
            .Where(x => x.ExpectedOrigins.Any(origin =>
                            !origin.ParentTechnicalRoleId.HasValue
                            && (!origin.AccountId.HasValue || origin.AccountId == accountId)))
            .Select(x => x.AccessId)
            .Distinct()
            .ToArray();
        foreach (var requestedRoleId in requestedRoles)
        {
            var requestedRole = requestedRoleId == targetRole.Id
                ? targetRole
                : await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == requestedRoleId, cancellationToken);
            if (requestedRole is null)
            {
                continue;
            }
            var plan = await LoadTechnicalRoleExecutionPlanAsync(
                requestedRole,
                TechnicalPermissionOperationTypes.Grant,
                cancellationToken);
            if (plan.Resolution.Targets.Any(x =>
                    x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                    && x.TargetId == technicalRoleId))
            {
                return true;
            }
        }
        return false;
    }

    private async Task WritePlatformEvidenceAsync(
        Person person,
        Account account,
        TechnicalRole? role,
        TechnicalPermission? permission,
        Connector connector,
        TechnicalAccessRuntimeCommand? command,
        string operation,
        IReadOnlyDictionary<string, string> payload,
        string renderedCommand,
        PlatformExecutionResult result,
        long accessRemediationTaskId,
        CancellationToken cancellationToken,
        ExecutionQueueEvidenceContext? queueContext = null
    )
    {
        if (result.EvidenceRecorded) return;
        result = RedactSensitiveExecutionResult(result, payload);
        var connection = _db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var dbCommand = connection.CreateCommand();
            dbCommand.CommandText = @"
INSERT INTO sataxis.PlatformAccessChangeEvidence
(ExecutionQueueItemId,AccessRemediationTaskId,ConnectorId,PersonId,AccountId,TechnicalRoleId,TechnicalPermissionId,Operation,PlatformType,Target,CommandHash,RequestJson,ResultJson,VerificationJson,Status,StartedAt,FinishedAt,Error,IsDeleted)
VALUES(@queueItemId,@taskId,@connectorId,@personId,@accountId,@technicalRoleId,@technicalPermissionId,@operation,@platform,@target,@hash,@request,@result,@verification,@status,@startedAt,@finishedAt,@error,0);";
            AddParameter(dbCommand, "@queueItemId", queueContext?.InternalQueueItemId);
            AddParameter(dbCommand, "@startedAt", result.StartedAt);
            AddParameter(dbCommand, "@finishedAt", result.FinishedAt);
            AddParameter(dbCommand, "@taskId", accessRemediationTaskId);
            AddParameter(dbCommand, "@connectorId", connector.Id);
            AddParameter(dbCommand, "@personId", person.Id);
            AddParameter(dbCommand, "@accountId", account.Id);
            AddParameter(dbCommand, "@technicalRoleId", role?.Id);
            AddParameter(dbCommand, "@technicalPermissionId", permission?.Id);
            AddParameter(dbCommand, "@operation", operation);
            AddParameter(dbCommand, "@platform", connector.TechnicalConnection.Type);
            var evidenceTarget = Get(
                payload,
                "resolvedResourceExternalReference",
                "resourceExternalReference",
                "resolvedResourcePath",
                "resourcePath",
                "permissionExternalReference",
                "permissionObjectPath") ?? string.Empty;
            payload.TryGetValue("correlationId", out var correlationId);
            payload.TryGetValue("externalAccountId", out var externalAccountId);
            payload.TryGetValue("externalAccountIdType", out var externalAccountIdType);
            payload.TryGetValue("externalAccountScope", out var externalAccountScope);
            payload.TryGetValue("resolvedAccountName", out var resolvedAccountName);
            var operationFingerprint = JsonSerializer.Serialize(new
            {
                connectorId = connector.Id,
                technicalRoleId = role?.Id,
                technicalPermissionId = permission?.Id,
                technicalAccessResourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId,
                operation,
                effectiveOperation = command,
                renderedCommand
            });
            AddParameter(dbCommand, "@target", evidenceTarget);
            AddParameter(dbCommand, "@hash", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(operationFingerprint))));
            AddParameter(dbCommand, "@request", AuditValueSanitizer.Serialize(new
            {
                accessRemediationTaskId,
                correlationId,
                executionQueueItemId = queueContext?.QueueItemId,
                queueAttempt = queueContext?.Attempt,
                queueCorrelationId = queueContext?.CorrelationId,
                operationAttempt = result.OperationAttempt,
                activity = result.Activity,
                externalMutationPossible = result.ExternalMutationPossible,
                timingScope = result.OperationAttempt.HasValue ? "Intento de plataforma" : "Decisión local",
                result.StartedAt,
                result.FinishedAt,
                operation,
                connector = new { id = connector.PublicId, connector.Code, connector.TechnicalConnection.Type },
                person = new { id = person.PublicId },
                account = new
                {
                    id = account.PublicId,
                    account.Username,
                    externalAccountId,
                    externalAccountIdType,
                    externalAccountScope,
                    resolvedAccountName
                },
                technicalRole = role is null ? null : new { id = role.PublicId, role.Code },
                technicalPermission = permission is null ? null : new { id = permission.PublicId, permission.Code },
                technicalAccessResource = new
                {
                    id = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId,
                    externalReference = Get(payload, "resourceExternalReference"),
                    externalReferenceType = Get(payload, "resourceExternalReferenceType"),
                    externalScope = Get(payload, "resourceExternalScope"),
                    resourcePath = Get(payload, "resourcePath"),
                    resolvedExternalReference = Get(payload, "resolvedResourceExternalReference"),
                    resolvedExternalReferenceType = Get(payload, "resolvedResourceExternalReferenceType"),
                    resolvedResourcePath = Get(payload, "resolvedResourcePath")
                },
                payload,
                renderedCommand = RedactSensitivePayloadValues(renderedCommand, payload),
                effectiveOperationId = command?.Id,
                effectiveOperationCode = command?.Code
            }));
            AddParameter(dbCommand, "@result", JsonSerializer.Serialize(new
            {
                accessRemediationTaskId,
                correlationId,
                executionQueueItemId = queueContext?.QueueItemId,
                queueAttempt = queueContext?.Attempt,
                queueCorrelationId = queueContext?.CorrelationId,
                operationAttempt = result.OperationAttempt,
                activity = result.Activity,
                externalMutationPossible = result.ExternalMutationPossible,
                timingScope = result.OperationAttempt.HasValue ? "Intento de plataforma" : "Decisión local",
                result.StartedAt,
                result.FinishedAt,
                connectorId = connector.Id,
                accountId = account.Id,
                technicalRoleId = role?.Id,
                technicalPermissionId = permission?.Id,
                operation,
                result.Message,
                result.Error,
                result.Executed,
                result.ObservationPerformed,
                retryEvidence = BuildRetryEvidence(result, payload),
                result.TransactionRolledBack,
                result.Retryable,
                externalError = result.ExternalError,
                StructuredOutputJson = RedactSensitivePayloadValues(result.StructuredOutputJson, payload)
            }));
            AddParameter(dbCommand, "@verification", JsonSerializer.Serialize(new
            {
                accessRemediationTaskId,
                correlationId,
                executionQueueItemId = queueContext?.QueueItemId,
                queueAttempt = queueContext?.Attempt,
                queueCorrelationId = queueContext?.CorrelationId,
                operationAttempt = result.OperationAttempt,
                activity = result.Activity,
                externalMutationPossible = result.ExternalMutationPossible,
                timingScope = result.OperationAttempt.HasValue ? "Intento de plataforma" : "Decisión local",
                result.StartedAt,
                result.FinishedAt,
                connectorId = connector.Id,
                accountId = account.Id,
                technicalRoleId = role?.Id,
                technicalPermissionId = permission?.Id,
                operation,
                result.Verified,
                result.Status
            }));
            AddParameter(dbCommand, "@status", result.Status);
            AddParameter(dbCommand, "@error", result.Error ?? string.Empty);
            await dbCommand.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            if (close)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task<bool> IsRoleExpectedByActiveLaborAsync(
        long personId,
        long technicalRoleId,
        long? excludedAssignmentId,
        CancellationToken cancellationToken
    )
    {
        var activeLaborRoleIds = await LoadActiveFormalLaborRoleIdsAsync(
            personId,
            organizationalAssignmentId: null,
            excludedPersonAdditionalLaborRoleAssignmentId: excludedAssignmentId,
            cancellationToken: cancellationToken);
        if (activeLaborRoleIds.Count == 0)
        {
            return false;
        }
        return await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted && activeLaborRoleIds.Contains(x.LaborRoleId) && x.TechnicalRoleId == technicalRoleId, cancellationToken);
    }

    private async Task<bool> IsRoleExpectedByOtherActiveAgileAsync(
        long personId,
        long technicalRoleId,
        long? excludedAssignmentId,
        CancellationToken cancellationToken
    )
    {
        var assignments = await LoadActivePersonAgileRoleAssignmentsForPersonAsync(personId, cancellationToken);
        foreach (var assignment in assignments.Where(x => !excludedAssignmentId.HasValue || x.Id != excludedAssignmentId.Value))
        {
            if ((await LoadRolesExpectedByPersonAgileRoleAssignmentAsync(assignment, cancellationToken)).Any(x => x.Id == technicalRoleId))
            {
                return true;
            }
        }
        return false;
    }

    private async Task<IReadOnlyList<PersonAgileRoleAssignmentRow>> LoadActivePersonAgileRoleAssignmentsForPersonAsync(
        long personId,
        CancellationToken cancellationToken
    )
    {
        var ids = new List<long>();
        var effectiveAt = DateTimeOffset.UtcNow;
        var connection = _db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = @"
IF OBJECT_ID(N'sataxis.PersonAgileRoleAssignment', N'U') IS NOT NULL
SELECT Id
FROM sataxis.PersonAgileRoleAssignment
WHERE PersonId=@personId AND IsDeleted=0 AND Status IN (N'Activo',N'Active',N'Temporal')
  AND (StartDate IS NULL OR StartDate<=@effectiveAt)
  AND (EndDate IS NULL OR EndDate>@effectiveAt);";
            AddParameter(command, "@personId", personId);
            AddParameter(command, "@effectiveAt", effectiveAt);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                ids.Add(Convert.ToInt64(reader.GetValue(0)));
            }
        }
        finally
        {
            if (close)
            {
                await connection.CloseAsync();
            }
        }

        var result = new List<PersonAgileRoleAssignmentRow>();
        foreach (var id in ids)
        {
            var assignment = await LoadPersonAgileRoleAssignmentAsync(id, cancellationToken);
            if (assignment is not null)
            {
                result.Add(assignment);
            }
        }
        return result;
    }

    private async Task<PersonAgileRoleAssignmentRow?> LoadPersonAgileRoleAssignmentAsync(
        long assignmentId,
        CancellationToken cancellationToken
    )
    {
        return await _db.PersonAgileRoleAssignments
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => x.Id == assignmentId && !x.IsDeleted)
            .Select(x => new PersonAgileRoleAssignmentRow
            {
                Id = x.Id,
                PublicId = x.PublicId,
                PersonId = x.PersonId,
                EmployeeNumber = x.EmployeeNumber ?? string.Empty,
                PersonDisplayName = x.PersonDisplayName ?? string.Empty,
                TribeId = x.TribeId,
                TribeCode = x.TribeCode ?? string.Empty,
                TribeName = x.TribeName ?? string.Empty,
                SquadId = x.SquadId,
                SquadCode = x.SquadCode ?? string.Empty,
                SquadName = x.SquadName ?? string.Empty,
                ChapterId = x.ChapterId,
                ChapterCode = x.ChapterCode ?? string.Empty,
                ChapterName = x.ChapterName ?? string.Empty,
                GuildId = x.GuildId,
                GuildCode = x.GuildCode ?? string.Empty,
                GuildName = x.GuildName ?? string.Empty,
                StructureType = x.StructureType,
                AgileRoleId = x.AgileRoleId,
                AgileRoleCode = x.AgileRoleCode ?? string.Empty,
                AgileRoleName = x.AgileRoleName ?? string.Empty
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<Person?> ResolveAgilePersonAsync(
        PersonAgileRoleAssignmentRow assignment,
        CancellationToken cancellationToken
    )
    {
        if (assignment.PersonId.HasValue && assignment.PersonId.Value > 0)
        {
            var byId = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending).FirstOrDefaultAsync(x => x.Id == assignment.PersonId.Value && !x.IsDeleted, cancellationToken);
            if (byId is not null)
            {
                return byId;
            }
        }
        if (!string.IsNullOrWhiteSpace(assignment.EmployeeNumber))
        {
            return await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending).FirstOrDefaultAsync(x => !x.IsDeleted && x.EmployeeNumber == assignment.EmployeeNumber, cancellationToken);
        }
        return null;
    }

    private async Task<List<TechnicalRole>> LoadRolesExpectedByPersonAgileRoleAssignmentAsync(
        PersonAgileRoleAssignmentRow assignment,
        CancellationToken cancellationToken
    )
    {
        var roleIds = new List<long>();
        var effectiveAt = DateTimeOffset.UtcNow;
        var connection = _db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = @"
SELECT DISTINCT TechnicalRoleId
FROM (
    SELECT atr.TechnicalRoleId AS TechnicalRoleId
    FROM sataxis.AgileStructureRoleConfiguration acr
    JOIN sataxis.AgileRole agileRole ON agileRole.Id=acr.AgileRoleId AND agileRole.IsDeleted=0 AND agileRole.Status IN(N'Activo',N'Active')
    JOIN sataxis.AgileStructureRoleTechnicalRole atr ON atr.AgileStructureRoleConfigurationId=acr.Id
    WHERE OBJECT_ID(N'sataxis.AgileStructureRoleConfiguration', N'U') IS NOT NULL
      AND OBJECT_ID(N'sataxis.AgileStructureRoleTechnicalRole', N'U') IS NOT NULL
      AND @agileRoleId IS NOT NULL AND acr.AgileRoleId=@agileRoleId
      AND acr.IsDeleted=0 AND acr.Status=N'Activo'
      AND (acr.ValidFrom IS NULL OR acr.ValidFrom<=@effectiveAt)
      AND (acr.ValidTo IS NULL OR acr.ValidTo>@effectiveAt)
      AND acr.StructureType=@structureType
      AND ((acr.StructureType=N'Tribe' AND @tribeId IS NOT NULL AND acr.StructureId=@tribeId)
        OR (acr.StructureType=N'Squad' AND @squadId IS NOT NULL AND acr.StructureId=@squadId)
        OR (acr.StructureType=N'Chapter' AND @chapterId IS NOT NULL AND acr.StructureId=@chapterId)
        OR (acr.StructureType=N'Guild' AND @guildId IS NOT NULL AND acr.StructureId=@guildId))
) resolved
WHERE TechnicalRoleId IS NOT NULL;";
            AddParameter(command, "@tribeId", assignment.TribeId);
            AddParameter(command, "@squadId", assignment.SquadId);
            AddParameter(command, "@chapterId", assignment.ChapterId);
            AddParameter(command, "@guildId", assignment.GuildId);
            AddParameter(command, "@agileRoleId", assignment.AgileRoleId);
            AddParameter(command, "@structureType", assignment.StructureType);
            AddParameter(command, "@effectiveAt", effectiveAt);
            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(0))
                {
                    roleIds.Add(Convert.ToInt64(reader.GetValue(0)));
                }
            }
        }
        finally
        {
            if (close)
            {
                await connection.CloseAsync();
            }
        }
        roleIds = await ExpandRoleIdsAsync(roleIds, cancellationToken);
        if (roleIds.Count == 0)
        {
            return new List<TechnicalRole>();
        }
        return await _db.TechnicalRoles.IgnoreQueryFilters().Where(x => !x.IsDeleted && roleIds.Contains(x.Id)).OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    private async Task<List<TechnicalPermission>> LoadPermissionsExpectedByPersonAgileRoleAssignmentAsync(
        PersonAgileRoleAssignmentRow assignment,
        CancellationToken cancellationToken
    )
    {
        var permissionIds = new List<long>();
        var effectiveAt = DateTimeOffset.UtcNow;
        var connection = _db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT DISTINCT TechnicalPermissionId
FROM (
    SELECT atp.TechnicalPermissionId AS TechnicalPermissionId FROM sataxis.AgileStructureRoleConfiguration acr
    JOIN sataxis.AgileRole agileRole ON agileRole.Id=acr.AgileRoleId AND agileRole.IsDeleted=0 AND agileRole.Status IN(N'Activo',N'Active')
    JOIN sataxis.AgileStructureRoleTechnicalPermission atp ON atp.AgileStructureRoleConfigurationId=acr.Id
    WHERE OBJECT_ID(N'sataxis.AgileStructureRoleConfiguration', N'U') IS NOT NULL
      AND OBJECT_ID(N'sataxis.AgileStructureRoleTechnicalPermission', N'U') IS NOT NULL
      AND @agileRoleId IS NOT NULL AND acr.AgileRoleId=@agileRoleId
      AND acr.IsDeleted=0 AND acr.Status=N'Activo'
      AND (acr.ValidFrom IS NULL OR acr.ValidFrom<=@effectiveAt)
      AND (acr.ValidTo IS NULL OR acr.ValidTo>@effectiveAt)
      AND acr.StructureType=@structureType
      AND ((acr.StructureType=N'Tribe' AND acr.StructureId=@tribeId)
        OR (acr.StructureType=N'Squad' AND acr.StructureId=@squadId)
        OR (acr.StructureType=N'Chapter' AND acr.StructureId=@chapterId)
        OR (acr.StructureType=N'Guild' AND acr.StructureId=@guildId))
) p WHERE TechnicalPermissionId IS NOT NULL;";
            AddParameter(command, "@tribeId", assignment.TribeId);
            AddParameter(command, "@squadId", assignment.SquadId);
            AddParameter(command, "@chapterId", assignment.ChapterId);
            AddParameter(command, "@guildId", assignment.GuildId);
            AddParameter(command, "@agileRoleId", assignment.AgileRoleId);
            AddParameter(command, "@structureType", assignment.StructureType);
            AddParameter(command, "@effectiveAt", effectiveAt);
            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(0))
            {
                permissionIds.Add(Convert.ToInt64(reader.GetValue(0)));
            }
            }
        }
        finally { if (close)
        {
            await connection.CloseAsync();
        } }
        if (permissionIds.Count == 0)
        {
            return new List<TechnicalPermission>();
        }
        return await _db.TechnicalPermissions.IgnoreQueryFilters().Where(x => !x.IsDeleted && permissionIds.Contains(x.Id)).OrderBy(x => x.Name).ToListAsync(cancellationToken);
    }

    private async Task<bool> IsPermissionExpectedByOtherActiveAgileAsync(
        long personId,
        long technicalPermissionId,
        long? excludedAssignmentId,
        CancellationToken cancellationToken
    )
    {
        var assignments = await LoadActivePersonAgileRoleAssignmentsForPersonAsync(personId, cancellationToken);
        foreach (var assignment in assignments.Where(x => !excludedAssignmentId.HasValue || x.Id != excludedAssignmentId.Value))
        {
            if ((await LoadPermissionsExpectedByPersonAgileRoleAssignmentAsync(assignment, cancellationToken)).Any(x => x.Id == technicalPermissionId))
            {
                return true;
            }
            var roleIds = (await LoadRolesExpectedByPersonAgileRoleAssignmentAsync(assignment, cancellationToken)).Select(x => x.Id).ToArray();
            if (roleIds.Length > 0 && await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
                    .AnyAsync(x => roleIds.Contains(x.TechnicalRoleId) && x.TechnicalPermissionId == technicalPermissionId, cancellationToken))
            {
                return true;
            }
        }
        return false;
    }

    private async Task UpdateAgileDerivedCountersAsync(
        long assignmentId,
        string? status,
        int derived,
        CancellationToken cancellationToken
    )
    {
        var assignment = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == assignmentId, cancellationToken);
        if (assignment is null)
        {
            return;
        }

        if (status is not null) assignment.Status = status;
        assignment.DerivedTechnicalPermissionCount = derived;
        assignment.ExpectedTechnicalPermissionCount = Math.Max(assignment.ExpectedTechnicalPermissionCount, derived);
        assignment.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task MarkPersonAgileRoleAssignmentRemovalStateAsync(
        long assignmentId,
        string? reason,
        bool succeeded,
        string? failure,
        CancellationToken cancellationToken
    )
    {
        var assignment = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == assignmentId, cancellationToken);
        if (assignment is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var normalizedReason = reason?.Trim();
        var normalizedFailure = failure?.Trim();
        assignment.Status = succeeded ? "Removido" : "Baja fallida";
        assignment.RemovalRequestedAt ??= now;
        assignment.RemovalCompletedAt = succeeded ? now : null;
        assignment.RemovalFailedAt = succeeded ? null : now;
        assignment.RemovalReason = string.IsNullOrWhiteSpace(normalizedReason)
            ? assignment.RemovalReason
            : normalizedReason[..Math.Min(normalizedReason.Length, 1000)];
        assignment.RemovalFailure = succeeded || string.IsNullOrWhiteSpace(normalizedFailure)
            ? null
            : normalizedFailure[..Math.Min(normalizedFailure.Length, 2000)];
        if (succeeded)
        {
            assignment.DerivedTechnicalPermissionCount = 0;
            assignment.UnexpectedTechnicalPermissionCount = 0;
            assignment.SoDConflictCount = 0;
            var deletionActor = await ResolveDeletionActorAsync(assignment.ExecutionQueueItemId, cancellationToken);
            MarkPersonAgileRoleAssignmentDeleted(assignment, now, deletionActor);
        }
        assignment.UpdatedAt = now;
    }

    private async Task MarkPersonAgileRoleAssignmentRemovalInProgressAsync(
        long assignmentId,
        string? reason,
        CancellationToken cancellationToken
    )
    {
        var assignment = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == assignmentId, cancellationToken);
        if (assignment is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var normalizedReason = reason?.Trim();
        assignment.Status = "Baja en ejecución";
        assignment.RemovalRequestedAt ??= now;
        assignment.RemovalCompletedAt = null;
        assignment.RemovalFailedAt = null;
        assignment.RemovalFailure = null;
        assignment.RemovalReason = string.IsNullOrWhiteSpace(normalizedReason)
            ? assignment.RemovalReason
            : normalizedReason[..Math.Min(normalizedReason.Length, 1000)];
        assignment.UpdatedAt = now;
    }

    private async Task<long?> ResolveConnectorInternalIdAsync(
        long connectorId,
        CancellationToken cancellationToken
    )
    {
        return await _db.Connectors.AsNoTracking().Where(x => x.Id == connectorId).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
    }

    private static string SelectTemplate(
        TechnicalAccessRuntimeCommand? command,
        string operation,
        Connector connector
    )
    {
        if (command is not null)
        {
            var template = SelectOperationTemplate(command, operation);
            if (!string.IsNullOrWhiteSpace(template))
            {
                return template;
            }
            if (command.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Unavailable, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
        }
        var executor = AccessImpactExecutorSelector.ResolveTechnicalPermission(connector.TechnicalConnection.Type);
        if (executor == AccessImpactExecutorKind.ActiveDirectoryLdap)
        {
            return string.Empty;
        }
        if (executor == AccessImpactExecutorKind.SqlServer)
        {
            return string.Empty;
        }
        return string.Empty;
    }

    private static string SelectOperationTemplate(
        TechnicalAccessRuntimeCommand command,
        string operation
    )
    {
        return NormalizeOperation(operation) switch
        {
            TechnicalPermissionOperationTypes.Query => command.QueryCommandTemplate,
            TechnicalPermissionOperationTypes.Revoke => command.RevokeCommandTemplate,
            TechnicalPermissionOperationTypes.Verify => command.VerificationCommandTemplate,
            TechnicalPermissionOperationTypes.Rollback => command.RollbackCommandTemplate,
            _ => command.GrantCommandTemplate
        };
    }

    private static string RenderTemplate(
        string template,
        IReadOnlyDictionary<string, string> variables
    )
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return string.Empty;
        }
        return TemplateTokenRegex.Replace(template, match => variables.TryGetValue(match.Groups["name"].Value, out var value) ? value : string.Empty);
    }

    private static Dictionary<string, string> ReadConfig(
        string? json
    )
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }
            foreach (var property in document.RootElement.EnumerateObject())
            {
                result[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number => property.Value.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Null => string.Empty,
                    _ => property.Value.GetRawText()
                };
            }
        }
        catch { }
        return result;
    }

    private async Task<IReadOnlyDictionary<string, string>> LoadTechnicalConnectionParameterAsync(
        Connector connector,
        CancellationToken cancellationToken
    )
    {
        using var measurement = CertificationPerformanceSession.Measure("identidad.parametros", connector.PublicId);
        var values = ReadConfig(connector.TechnicalConnection.ConfigurationJson);
        foreach (var pair in ReadConfig(connector.OperationalConfigurationJson))
        {
            if (OdbcConnectorTransport.IsConnectionProperty(connector.TechnicalConnection.Type, pair.Key)) continue;
            values[pair.Key] = pair.Value;
        }
        var rows = await _db.TechnicalConnectionParameters
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            values[row.Key] = row.IsSensitive ? _secrets.Unprotect(row.Value) : row.Value;
        }
        ConnectorLdapSearchConfiguration.Apply(connector, values);
        measurement?.Complete();
        return values;
    }

    private static string? Get(
        IReadOnlyDictionary<string, string> source,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (source.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }
        return null;
    }

    private static bool IsTrue(
        string? value
    )
    {
        return !string.IsNullOrWhiteSpace(value) && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("1", StringComparison.OrdinalIgnoreCase) || value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("si", StringComparison.OrdinalIgnoreCase) || value.Equals("sí", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsRunningAsLocalSystem()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }
        try { return WindowsIdentity.GetCurrent().IsSystem; }
        catch { return false; }
    }

    private static string BuildSqlConnectionString(
        IReadOnlyDictionary<string, string> config
    )
    {
        var explicitConnectionString = Get(config, "connectionString", "sqlConnectionString");
        var server = Get(config, "sqlServer", "sqlServerName", "serverName", "server", "dataSource");
        var database = Get(config, "sqlDatabase", "sqlDatabaseName", "databaseName", "database", "initialCatalog");
        SqlConnectionStringBuilder builder;
        if (!string.IsNullOrWhiteSpace(explicitConnectionString))
        {
            builder = new SqlConnectionStringBuilder(explicitConnectionString);
        }
        else builder = new SqlConnectionStringBuilder();
        if (!string.IsNullOrWhiteSpace(server))
        {
            builder.DataSource = server.Trim();
        }
        if (!string.IsNullOrWhiteSpace(database))
        {
            builder.InitialCatalog = database.Trim();
        }
        if (string.IsNullOrWhiteSpace(builder.DataSource))
        {
            throw new InvalidOperationException("Servidor SQL es obligatorio.");
        }
        if (string.IsNullOrWhiteSpace(builder.InitialCatalog))
        {
            throw new InvalidOperationException("Base de datos SQL es obligatoria.");
        }
        var configuredTimeout = Get(config, "sqlConnectTimeoutSeconds", "connectTimeoutSeconds");
        builder.ConnectTimeout = int.TryParse(configuredTimeout, out var timeoutSeconds)
            ? Math.Clamp(timeoutSeconds, 1, 60)
            : 10;
        builder.IntegratedSecurity = IsTrue(Get(config, "sqlIntegratedSecurity", "integratedSecurity", "trustedConnection")) || string.IsNullOrWhiteSpace(Get(config, "sqlIntegratedSecurity", "integratedSecurity", "trustedConnection"));
        var encrypt = Get(config, "sqlEncrypt", "encrypt");
        if (!string.IsNullOrWhiteSpace(encrypt))
        {
            builder.Encrypt = IsTrue(encrypt);
        }
        var trust = Get(config, "sqlTrustServerCertificate", "trustServerCertificate");
        if (!string.IsNullOrWhiteSpace(trust))
        {
            builder.TrustServerCertificate = IsTrue(trust);
        } else builder.TrustServerCertificate = true;
        if (!builder.IntegratedSecurity)
        {
            var username = Get(config, "username", "credentialUsername", "user", "manualUsername", "sqlUsername");
            var password = Get(config, "password", "credentialPassword", "manualPassword", "sqlPassword");
            if (string.IsNullOrWhiteSpace(username))
            {
                throw new InvalidOperationException("Usuario SQL es obligatorio cuando no se usa seguridad integrada.");
            }
            builder.UserID = username;
            builder.Password = password ?? string.Empty;
        }
        return builder.ConnectionString;
    }

    private static string NormalizeSqlRoleColumn(
        string value
    )
    {
        return string.Equals(value, "ApplicationRoleCode", StringComparison.OrdinalIgnoreCase) ? "RoleCode" : value;
    }

    private static string SafeIdentifier(
        string value,
        string fallback
    )
    {
        var candidate = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        if (candidate.Length > 128 || candidate.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '_')))
        {
            throw new InvalidOperationException($"Identificador SQL inválido: {candidate}");
        }
        return candidate;
    }

    private static TechnicalAccessAssignmentSourceContext JustificationSource(
        string sourceType,
        long sourceId,
        string sourceName,
        string? reason,
        DateTimeOffset? validUntil = null
    )
    {
        return TechnicalAccessAssignmentSourceContext.Justification(
            sourceType,
            sourceId.ToString(),
            sourceName,
            reason ?? string.Empty,
            validUntil);
    }

    private static IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> JustificationSources(
        IEnumerable<EffectiveAccessOrigin> origins,
        string? fallbackReason
    )
    {
        return TechnicalAccessAssignmentSourceMapper.FromEffectiveOrigins(origins, fallbackReason);
    }

    internal static IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> DeserializeAssignmentSources(
        string? snapshotJson
    )
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize<TechnicalAccessAssignmentSourceContext[]>(snapshotJson) ?? [];
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("La tarea contiene una copia inválida de sus fuentes justificantes.", ex);
        }
    }

    private static string NormalizeOperation(
        string operation
    )
    {
        if (operation.Equals(TechnicalPermissionOperationTypes.Query, StringComparison.OrdinalIgnoreCase)
            || operation.Contains("consulta", StringComparison.OrdinalIgnoreCase))
        {
            return TechnicalPermissionOperationTypes.Query;
        }
        if (operation.Contains("revoke", StringComparison.OrdinalIgnoreCase) || operation.Contains("remove", StringComparison.OrdinalIgnoreCase) || operation.Contains("baja", StringComparison.OrdinalIgnoreCase) || operation.Contains("quitar", StringComparison.OrdinalIgnoreCase) || operation.Contains("revocar", StringComparison.OrdinalIgnoreCase))
        {
            return "Revoke";
        }
        if (operation.Equals(TechnicalPermissionOperationTypes.Verify, StringComparison.OrdinalIgnoreCase)
            || operation.Contains("verif", StringComparison.OrdinalIgnoreCase))
        {
            return TechnicalPermissionOperationTypes.Verify;
        }
        if (operation.Equals(TechnicalPermissionOperationTypes.Rollback, StringComparison.OrdinalIgnoreCase)
            || operation.Contains("revers", StringComparison.OrdinalIgnoreCase))
        {
            return TechnicalPermissionOperationTypes.Rollback;
        }
        return TechnicalPermissionOperationTypes.Grant;
    }

    private static string BuildAccessRemediationTaskNumber(
        string idempotencyKey,
        string subjectType,
        long accountId,
        long subjectId,
        long? commandId,
        string operation
    )
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return OperationalNumberGenerator.CreateUnique("REM");
        }

        var operationKey = string.Join(
            '|',
            idempotencyKey.Trim(),
            subjectType,
            accountId,
            subjectId,
            commandId?.ToString() ?? "default",
            NormalizeOperation(operation));
        return OperationalNumberGenerator.CreateDeterministic("REM", operationKey);
    }

    private static string InferOperation(
        string type,
        string recommendedAction,
        string requestAction
    )
    {
        var text = string.Join(" ", type, recommendedAction, requestAction);
        return NormalizeOperation(text);
    }

    private static AccessImpactRequest Normalize(
        AccessImpactRequest? request
    )
    {
        var normalized = request ?? new AccessImpactRequest();
        return string.IsNullOrWhiteSpace(normalized.IdempotencyKey)
            ? normalized with { IdempotencyKey = Guid.NewGuid().ToString("N") }
            : normalized;
    }

    private static string AppendNote(
        string? current,
        string? note
    )
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return current ?? string.Empty;
        }
        if (string.IsNullOrWhiteSpace(current))
        {
            return note.Trim();
        }
        return current + " | " + note.Trim();
    }

    private static AccessImpactResultDto BuildResult(
        bool succeeded,
        string message,
        IReadOnlyList<AccessImpactOperationDto> operations,
        IReadOnlyDictionary<string, object?> details
    )
    {
        return new(succeeded, message, operations, details);
    }

    private static bool HasFailures(
        IEnumerable<AccessImpactOperationDto> operations
    )
    {
        return operations.Any(x => x.Status.Equals("Failed", StringComparison.OrdinalIgnoreCase));
    }

    private static AccessImpactOperationDto Skipped(
        string operation,
        TechnicalRole role,
        Connector? connector,
        Account? account,
        string message
    )
    {
        return new(operation, role.Id, role.Code, role.Name, account?.Id, account?.Username ?? string.Empty, connector?.Id, connector?.Code ?? string.Empty, connector?.TechnicalConnection.Type ?? string.Empty, true, false, false, true, "Skipped", message, string.Empty, null, string.Empty);
    }

    internal static void AddSqlParameters(
        DbCommand command, IReadOnlyDictionary<string, string> payload, string userName,
        string roleCode, string applicationCode)
    {
        ExternalSqlCommand.Bind(command, BuildSqlParameters(payload, userName, roleCode, applicationCode));
        if (command is SqlCommand sql && payload.TryGetValue("externalApplicationIdentifier", out var identifier))
            sql.Parameters.Add(SqlTableApplicationParameter.Create(identifier,
                payload.GetValueOrDefault("applicationIdentifierType") ?? "Text"));
    }

    private static IReadOnlyList<ExternalSqlParameter> BuildSqlParameters(
        IReadOnlyDictionary<string, string> payload,
        string userName,
        string roleCode,
        string applicationCode
    )
    {
        static object TextOrDbNull(
            IReadOnlyDictionary<string, string> values,
            string key
        )
        {
            return values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : DBNull.Value;
        }

        static object GuidOrDbNull(
            IReadOnlyDictionary<string, string> values,
            string key
        )
        {
            return values.TryGetValue(key, out var value) && Guid.TryParse(value, out var parsed) ? parsed : DBNull.Value;
        }

        static object DateOrDbNull(
            IReadOnlyDictionary<string, string> values,
            string key
        )
        {
            return values.TryGetValue(key, out var value) && DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed.ToUniversalTime()
                : DBNull.Value;
        }

        static object LongOrDbNull(
            IReadOnlyDictionary<string, string> values,
            string key
        )
        {
            return values.TryGetValue(key, out var value)
               && long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : DBNull.Value;
        }

        static object BoolOrDbNull(
            IReadOnlyDictionary<string, string> values,
            string key
        )
        {
            if (!values.TryGetValue(key, out var value))
            {
                return DBNull.Value;
            }
            if (value.Equals("Present", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (value.Equals("Absent", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return bool.TryParse(value, out var parsed) ? parsed : DBNull.Value;
        }

        var parameters = new List<ExternalSqlParameter>();
        parameters.Add(new ExternalSqlParameter("@UserName", SqlDbType.NVarChar, userName, 256));
        parameters.Add(new ExternalSqlParameter("@ExternalAccountId", SqlDbType.NVarChar, TextOrDbNull(payload, "externalAccountId"), 512));
        parameters.Add(new ExternalSqlParameter("@ExternalAccountIdType", SqlDbType.NVarChar, TextOrDbNull(payload, "externalAccountIdType"), 128));
        parameters.Add(new ExternalSqlParameter("@ExternalAccountScope", SqlDbType.NVarChar, TextOrDbNull(payload, "externalAccountScope"), 512));
        parameters.Add(new ExternalSqlParameter("@ResolvedAccountName", SqlDbType.NVarChar, TextOrDbNull(payload, "resolvedAccountName"), 256));
        parameters.Add(new ExternalSqlParameter("@RoleCode", SqlDbType.NVarChar, roleCode, 512));
        parameters.Add(new ExternalSqlParameter("@PermissionCode", SqlDbType.NVarChar, TextOrDbNull(payload, "permissionCode"), 256));
        parameters.Add(new ExternalSqlParameter("@ApplicationCode", SqlDbType.NVarChar, applicationCode, 128));
        parameters.Add(new ExternalSqlParameter("@Operation", SqlDbType.NVarChar, TextOrDbNull(payload, "operation"), 32));
        parameters.Add(new ExternalSqlParameter("@TechnicalAccessResourceId", SqlDbType.BigInt, LongOrDbNull(payload, "technicalAccessResourceId")));
        parameters.Add(new ExternalSqlParameter("@ResourceExternalReference", SqlDbType.NVarChar, TextOrDbNull(payload, "resourceExternalReference"), 512));
        parameters.Add(new ExternalSqlParameter("@ResourceExternalReferenceType", SqlDbType.NVarChar, TextOrDbNull(payload, "resourceExternalReferenceType"), 64));
        parameters.Add(new ExternalSqlParameter("@ResourceExternalScope", SqlDbType.NVarChar, SqlCustomAccessIdentity.Normalize(payload.GetValueOrDefault("resourceExternalScope")), 256));
        parameters.Add(new ExternalSqlParameter("@ResourcePath", SqlDbType.NVarChar, TextOrDbNull(payload, "resourcePath"), 2048));
        parameters.Add(new ExternalSqlParameter("@ResolvedResourceExternalReference", SqlDbType.NVarChar, TextOrDbNull(payload, "resolvedResourceExternalReference"), 512));
        parameters.Add(new ExternalSqlParameter("@ResolvedResourceExternalReferenceType", SqlDbType.NVarChar, TextOrDbNull(payload, "resolvedResourceExternalReferenceType"), 64));
        parameters.Add(new ExternalSqlParameter("@ResolvedResourcePath", SqlDbType.NVarChar, TextOrDbNull(payload, "resolvedResourcePath"), 2048));
        parameters.Add(new ExternalSqlParameter("@ExpectedPermissionPresent", SqlDbType.Bit, BoolOrDbNull(payload, "expectedPermissionState")));
        parameters.Add(new ExternalSqlParameter("@UpdatedBy", SqlDbType.NVarChar, "SATAxisWorker", 128));
        parameters.Add(new ExternalSqlParameter("@CorrelationId", SqlDbType.UniqueIdentifier, GuidOrDbNull(payload, "correlationId")));
        parameters.Add(new ExternalSqlParameter("@MechanismActiveValue", SqlDbType.NVarChar, TextOrDbNull(payload, "mechanismActiveValue"), 128));
        parameters.Add(new ExternalSqlParameter("@MechanismRevokedValue", SqlDbType.NVarChar, TextOrDbNull(payload, "mechanismRevokedValue"), 128));
        parameters.Add(new ExternalSqlParameter("@MechanismMinimumAccessReference", SqlDbType.NVarChar, TextOrDbNull(payload, "mechanismMinimumAccessReference"), 512));
        parameters.Add(new ExternalSqlParameter("@PreviousStatus", SqlDbType.NVarChar, TextOrDbNull(payload, "previousStatus"), 32));
        parameters.Add(new ExternalSqlParameter("@PreviousValidFrom", SqlDbType.DateTime2, DateOrDbNull(payload, "previousValidFrom")));
        parameters.Add(new ExternalSqlParameter("@PreviousValidTo", SqlDbType.DateTime2, DateOrDbNull(payload, "previousValidTo")));
        return parameters;
    }

    private static void AddParameter(
        DbCommand command,
        string name,
        object? value
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    private static string EscapeLdapFilter(
        string value
    )
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            builder.Append(ch switch
            {
                '\\' => @"\5c",
                '*' => @"\2a",
                '(' => @"\28",
                ')' => @"\29",
                '\0' => @"\00",
                _ => ch.ToString()
            });
        }
        return builder.ToString();
    }

    private static string? FindUserDnByExternalIdentity(
        LdapConnection connection,
        string baseDn,
        string externalAccountId,
        string externalAccountIdType
    )
    {
        var relation = new AccountTechnicalConnection
        {
            ExternalAccountId = externalAccountId,
            ExternalAccountIdType = externalAccountIdType
        };
        var request = new SearchRequest(
            baseDn,
            BuildActiveDirectoryAccountFilter(relation, string.Empty),
            SearchScope.Subtree,
            "distinguishedName")
        {
            SizeLimit = 2
        };
        var response = (SearchResponse)connection.SendRequest(request);
        return response.Entries.Count == 1 ? response.Entries[0].DistinguishedName : null;
    }

    private async Task<ActiveDirectoryGroupContext> ResolveActiveDirectoryGroupAsync(
        TechnicalAccessResource resource,
        string fallbackName,
        string host,
        int port,
        bool useSsl,
        string domain,
        string? bindUser,
        string? bindPassword,
        string? authenticationType,
        bool trustAllCertificates,
        string baseDn,
        CancellationToken cancellationToken,
        int timeoutSeconds = 30
    )
    {
        var observation = await Task.Run(() =>
        {
            using var connection = ActiveDirectoryLdapConnectionFactory.Open(
                host, port, useSsl, trustAllCertificates, timeoutSeconds, authenticationType, bindUser, bindPassword, domain, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var resolvedExternalReference = NormalizeActiveDirectoryResourceReference(resource.ResolvedExternalReference);
            var resolvedExternalReferenceType = resource.ResolvedExternalReferenceType?.Trim() ?? string.Empty;
            var hasResolvedIdentity = !string.IsNullOrWhiteSpace(resolvedExternalReference);
            if (hasResolvedIdentity
                && !resolvedExternalReferenceType.Contains("sid", StringComparison.OrdinalIgnoreCase)
                && !resolvedExternalReferenceType.Contains("guid", StringComparison.OrdinalIgnoreCase)
                && !resolvedExternalReference.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)
                && !Guid.TryParse(resolvedExternalReference, out _))
            {
                return ActiveDirectoryGroupContext.Failed("La identidad externa resuelta del Recurso Técnico AD no es un SID ni un ObjectGuid válido.");
            }
            var externalReference = hasResolvedIdentity
                ? resolvedExternalReference
                : NormalizeActiveDirectoryResourceReference(resource.ExternalReference);
            var externalReferenceType = hasResolvedIdentity
                ? resolvedExternalReferenceType
                : resource.ExternalReferenceType?.Trim() ?? string.Empty;
            var resourcePath = NormalizeActiveDirectoryResourceReference(resource.ResourcePath);
            SearchRequest request;
            if (!string.IsNullOrWhiteSpace(externalReference)
                && (externalReferenceType.Contains("sid", StringComparison.OrdinalIgnoreCase)
                    || externalReference.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)))
            {
                if (!OperatingSystem.IsWindows())
                {
                    return ActiveDirectoryGroupContext.Failed("La resolución de SID de grupos AD requiere Windows.");
                }
                try
                {
                    var sid = new SecurityIdentifier(externalReference);
                    var bytes = new byte[sid.BinaryLength];
                    sid.GetBinaryForm(bytes, 0);
                    request = new SearchRequest(baseDn,
                        $"(&(objectClass=group)(objectSid={EscapeLdapBinary(bytes)}))",
                        SearchScope.Subtree,
                        "objectGUID", "objectSid", "distinguishedName", "cn", "sAMAccountName")
                    {
                        SizeLimit = 2
                    };
                }
                catch (ArgumentException)
                {
                    return ActiveDirectoryGroupContext.Failed("El ExternalReference del Recurso Técnico declara un SID de grupo AD inválido.");
                }
            }
            else if (!string.IsNullOrWhiteSpace(externalReference)
                     && (externalReferenceType.Contains("guid", StringComparison.OrdinalIgnoreCase)
                         || Guid.TryParse(externalReference, out _)))
            {
                if (!Guid.TryParse(externalReference, out var parsedObjectGuid))
                {
                    return ActiveDirectoryGroupContext.Failed("El ExternalReference del Recurso Técnico declara un ObjectGuid de grupo AD inválido.");
                }
                request = new SearchRequest(baseDn,
                    $"(&(objectClass=group)(objectGUID={EscapeLdapBinary(parsedObjectGuid.ToByteArray())}))",
                    SearchScope.Subtree,
                    "objectGUID", "objectSid", "distinguishedName", "cn", "sAMAccountName")
                {
                    SizeLimit = 2
                };
            }
            else if (externalReference.Contains("DC=", StringComparison.OrdinalIgnoreCase)
                     && externalReference.Contains("CN=", StringComparison.OrdinalIgnoreCase))
            {
                request = new SearchRequest(externalReference, "(objectClass=group)", SearchScope.Base,
                    "objectGUID", "objectSid", "distinguishedName", "cn", "sAMAccountName");
            }
            else if (!string.IsNullOrWhiteSpace(externalReference))
            {
                var clean = EscapeLdapFilter(externalReference);
                var referenceFilter = externalReferenceType.Contains("samaccountname", StringComparison.OrdinalIgnoreCase)
                    ? $"(sAMAccountName={clean})"
                    : $"(|(cn={clean})(sAMAccountName={clean}))";
                request = new SearchRequest(baseDn,
                    $"(&(objectClass=group){referenceFilter})",
                    SearchScope.Subtree,
                    "objectGUID", "objectSid", "distinguishedName", "cn", "sAMAccountName")
                {
                    SizeLimit = 2
                };
            }
            else if (resourcePath.Contains("DC=", StringComparison.OrdinalIgnoreCase)
                     && resourcePath.Contains("CN=", StringComparison.OrdinalIgnoreCase))
            {
                request = new SearchRequest(resourcePath, "(objectClass=group)", SearchScope.Base,
                    "objectGUID", "objectSid", "distinguishedName", "cn", "sAMAccountName");
            }
            else
            {
                var candidateName = !string.IsNullOrWhiteSpace(resourcePath) ? resourcePath : fallbackName;
                if (string.IsNullOrWhiteSpace(candidateName))
                {
                    return ActiveDirectoryGroupContext.Failed("El Recurso Técnico AD no tiene ExternalReference, ResourcePath ni identificador para descubrir el grupo.");
                }
                var clean = EscapeLdapFilter(candidateName);
                request = new SearchRequest(baseDn,
                    $"(&(objectClass=group)(sAMAccountName={clean}))",
                    SearchScope.Subtree,
                    "objectGUID", "objectSid", "distinguishedName", "cn", "sAMAccountName")
                {
                    SizeLimit = 2
                };
            }

            var response = (SearchResponse)connection.SendRequest(request);
            if (response.Entries.Count == 0)
            {
                return ActiveDirectoryGroupContext.Failed("No se encontró el grupo AD del Recurso Técnico. No se buscó otra coincidencia ni se creó un grupo nuevo.");
            }
            if (response.Entries.Count > 1)
            {
                return ActiveDirectoryGroupContext.Failed("La búsqueda del Recurso Técnico devolvió más de un grupo AD; no se modificó ninguna membresía.");
            }
            var entry = response.Entries[0];
            var securityIdentifier = ReadLdapSid(entry, "objectSid");
            if (string.IsNullOrWhiteSpace(securityIdentifier))
            {
                return ActiveDirectoryGroupContext.Failed("El grupo AD encontrado no devolvió objectSid; no se persistió una identidad inestable.");
            }
            var objectGuid = ReadLdapGuid(entry, "objectGUID");
            var name = ReadLdapString(entry, "sAMAccountName")
                       ?? ReadLdapString(entry, "cn")
                       ?? fallbackName;
            return new ActiveDirectoryGroupContext(
                true,
                securityIdentifier,
                objectGuid,
                entry.DistinguishedName,
                name,
                "Grupo AD identificado por SID.");
        }, cancellationToken);

        if (!observation.CanOperate)
        {
            return observation;
        }
        var previousResolvedReference = NormalizeActiveDirectoryResourceReference(resource.ResolvedExternalReference);
        var sameExternalObject = string.IsNullOrWhiteSpace(previousResolvedReference)
                                 || string.Equals(previousResolvedReference, observation.SecurityIdentifier, StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(previousResolvedReference, observation.ObjectGuid, StringComparison.OrdinalIgnoreCase);
        if (!sameExternalObject)
        {
            return ActiveDirectoryGroupContext.Failed("El Recurso Técnico ahora identifica otro grupo AD. No se reemplazó el identificador estable anterior.");
        }

        var securityIdentifier = observation.SecurityIdentifier;
        var objectGuid = observation.ObjectGuid;
        var hasObjectGuid = !string.IsNullOrWhiteSpace(objectGuid);
        var duplicateResource = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.Id != resource.Id
                           && x.TechnicalConnectionId == resource.TechnicalConnectionId
                           && (x.ResolvedExternalReference == securityIdentifier
                               || (hasObjectGuid && x.ResolvedExternalReference == objectGuid)
                               || (x.ResolvedExternalReference == string.Empty
                                   && (x.ExternalReference == securityIdentifier
                                       || (hasObjectGuid && x.ExternalReference == objectGuid)))), cancellationToken);
        if (duplicateResource)
        {
            return ActiveDirectoryGroupContext.Failed("Otro Recurso Técnico de la Conexión ya identifica el mismo grupo AD por SID u ObjectGuid.");
        }

        await TechnicalAccessResourceIdentityPersistence.PersistAsync(
            _db, resource, observation.SecurityIdentifier, "SID", observation.DistinguishedName, cancellationToken);
        return observation;
    }

    private static string NormalizeActiveDirectoryResourceReference(
        string? value
    )
    {
        return (value ?? string.Empty)
            .Replace("AD:GROUPS:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("AD:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private async Task<SqlResourceIdentity> ResolveSqlResourceIdentityAsync(
        Connector connector,
        TechnicalRole? role,
        TechnicalPermission? permission,
        string databaseName,
        CancellationToken cancellationToken
    )
    {
        var technicalAccessResourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId;
        if (!technicalAccessResourceId.HasValue)
        {
            return SqlResourceIdentity.Failed("La operación SQL requiere un Rol o Permiso Técnico con Recurso Técnico identificado.");
        }
        var resource = await _db.TechnicalAccessResources.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == technicalAccessResourceId.Value && !x.IsDeleted, cancellationToken);
        if (resource is null)
        {
            return SqlResourceIdentity.Failed("El Recurso Técnico del acceso SQL no existe o fue eliminado.");
        }
        if (resource.TechnicalConnectionId != connector.TechnicalConnectionId)
        {
            return SqlResourceIdentity.Failed("El Recurso Técnico SQL no pertenece a la Conexión Técnica del Conector.");
        }

        var selectedMechanism = ConnectorAccessMechanisms.Resolve(connector, permission?.AccessMechanismId ?? role?.AccessMechanismId, permission?.Action ?? role?.Action);
        var externalScope = resource.ExternalScope?.Trim() ?? string.Empty;
        var isCustom = (selectedMechanism?.Kind ?? permission?.Action ?? role?.Action) == "SqlCustomCommand";
        var isTable = selectedMechanism?.Kind == "SqlEntitlementTable";
        if (isTable)
        {
            try
            {
                var context = await SqlTableApplicationContext.ResolveAsync(_db, connector.Id,
                    permission?.BusinessApplicationId ?? role?.BusinessApplicationId
                        ?? throw new InvalidOperationException("La operación SQL requiere la Aplicación del destino físico."), selectedMechanism!, cancellationToken);
                if (!SqlCustomAccessIdentity.ScopeEquals(externalScope, context.Scope))
                    return SqlResourceIdentity.Failed("El Recurso Técnico no coincide con el identificador externo configurado para la Aplicación.");
            }
            catch (InvalidOperationException error) { return SqlResourceIdentity.Failed(error.Message); }
        }
        if (!isCustom && !isTable && externalScope.Length > 0)
            return SqlResourceIdentity.Failed("El ámbito del acceso no corresponde al mecanismo SQL.");
        if (selectedMechanism is not null && resource.ExternalReferenceType != selectedMechanism.Kind)
            return SqlResourceIdentity.Failed("El tipo del Recurso Técnico no coincide con el mecanismo SQL seleccionado.");

        var hasResolvedIdentity = !string.IsNullOrWhiteSpace(resource.ResolvedExternalReference);
        var storedResolvedReference = resource.ResolvedExternalReference?.Trim() ?? string.Empty;
        var requestedExternalReference = SqlCustomAccessIdentity.NormalizeReference(resource.ExternalReference);
        string externalReference;
        if (isCustom || (isTable && externalScope.Length > 0))
        {
            externalReference = requestedExternalReference;
            var expectedIdentity = SqlCustomAccessIdentity.Resolve(databaseName, externalReference, externalScope);
            if (hasResolvedIdentity && !storedResolvedReference.Equals(expectedIdentity, StringComparison.Ordinal))
                return SqlResourceIdentity.Failed("La referencia o el ámbito SQL no coincide con su identidad resuelta. No se cambió el destino automáticamente.");
        }
        else if (hasResolvedIdentity && storedResolvedReference.Contains('|'))
        {
            var separator = storedResolvedReference.IndexOf('|');
            var resolvedDatabase = storedResolvedReference[..separator].Trim();
            if (!resolvedDatabase.Equals(databaseName, StringComparison.OrdinalIgnoreCase))
            {
                return SqlResourceIdentity.Failed(
                    $"La identidad SQL resuelta pertenece a la base '{resolvedDatabase}' y el Conector apunta a '{databaseName}'.");
            }
            externalReference = SqlCustomAccessIdentity.NormalizeReference(storedResolvedReference[(separator + 1)..]);
        }
        else
        {
            externalReference = SqlCustomAccessIdentity.NormalizeReference(hasResolvedIdentity
                ? storedResolvedReference
                : resource.ExternalReference);
        }
        if (hasResolvedIdentity
            && !string.IsNullOrWhiteSpace(requestedExternalReference)
            && !requestedExternalReference.Equals(externalReference, StringComparison.OrdinalIgnoreCase))
        {
            return SqlResourceIdentity.Failed(
                "La referencia externa editable del Recurso Técnico SQL no coincide con su identidad resuelta. " +
                "No se cambió el destino de la operación automáticamente.");
        }
        var externalReferenceType = (hasResolvedIdentity
            ? resource.ResolvedExternalReferenceType
            : resource.ExternalReferenceType)?.Trim();
        var requestedExternalReferenceType = resource.ExternalReferenceType?.Trim();
        if (hasResolvedIdentity
            && !string.IsNullOrWhiteSpace(requestedExternalReferenceType)
            && !string.Equals(requestedExternalReferenceType, externalReferenceType, StringComparison.OrdinalIgnoreCase))
        {
            return SqlResourceIdentity.Failed(
                "El tipo de referencia externa editable del Recurso Técnico SQL no coincide con su identidad resuelta.");
        }
        if (string.IsNullOrWhiteSpace(externalReference))
        {
            return SqlResourceIdentity.Failed(
                "El Recurso Técnico SQL debe indicar una referencia externa; no se utilizó el código del Permiso ni del Rol como alternativa.");
        }
        if (string.IsNullOrWhiteSpace(externalReferenceType))
        {
            externalReferenceType = permission?.Action ?? role?.Action ?? resource.ResourceType;
        }
        if (string.IsNullOrWhiteSpace(externalReferenceType))
        {
            return SqlResourceIdentity.Failed("El Recurso Técnico SQL debe indicar el tipo de su referencia externa.");
        }
        if (externalReferenceType.Length > 64)
        {
            return SqlResourceIdentity.Failed("El tipo de referencia externa SQL supera los 64 caracteres admitidos.");
        }
        var resolvedExternalReference = isCustom || (isTable && externalScope.Length > 0)
            ? SqlCustomAccessIdentity.Resolve(databaseName, externalReference, externalScope)
            : databaseName.Trim() + "|" + externalReference;
        if (resolvedExternalReference.Length > 512)
        {
            return SqlResourceIdentity.Failed(
                "La identidad SQL resuelta BaseDeDatos|Clave supera los 512 caracteres admitidos.");
        }

        var duplicateResource = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.Id != resource.Id
                           && x.TechnicalConnectionId == resource.TechnicalConnectionId
                           && x.ResolvedExternalReferenceType == externalReferenceType
                           && x.ResolvedExternalReference == resolvedExternalReference, cancellationToken);
        if (duplicateResource)
        {
            return SqlResourceIdentity.Failed(
                "Otro Recurso Técnico de la Conexión ya utiliza la misma identidad SQL resuelta.");
        }

        var resolvedPath = !string.IsNullOrWhiteSpace(resource.ResolvedResourcePath)
            ? resource.ResolvedResourcePath.Trim()
            : resource.ResourcePath?.Trim() ?? string.Empty;
        if (!string.Equals(resource.ResolvedExternalReference, resolvedExternalReference, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(resource.ResolvedExternalReferenceType, externalReferenceType, StringComparison.OrdinalIgnoreCase))
        {
            await TechnicalAccessResourceIdentityPersistence.PersistAsync(
                _db, resource, resolvedExternalReference, externalReferenceType,
                string.IsNullOrWhiteSpace(resolvedPath) ? null : resolvedPath, cancellationToken);
        }

        return new SqlResourceIdentity(
            true,
            resource.Id,
            externalReference,
            resolvedExternalReference,
            externalReferenceType,
            externalScope,
            resolvedPath,
            "Identidad SQL resuelta desde el Recurso Técnico.");
    }

    private static async Task<SqlPresenceObservation> ExecuteSqlPresenceQueryAsync(
        DbConnection connection,
        DbTransaction? transaction,
        string sql,
        int commandTimeout,
        IReadOnlyDictionary<string, string> payload,
        string userName,
        string roleCode,
        string applicationCode,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        command.CommandTimeout = commandTimeout;
        AddSqlParameters(command, payload, userName, roleCode, applicationCode);
        var result = await SqlAccessPresenceReader.ReadAsync(command, roleCode, cancellationToken);
        return new SqlPresenceObservation(result.RawValue, result.PermissionPresent);
    }

    private static bool ResolveExpectedSqlPermissionState(
        IReadOnlyDictionary<string, string> payload,
        string operation
    )
    {
        if (operation.Equals(TechnicalPermissionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (operation.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (payload.TryGetValue("expectedPermissionState", out var expectedState))
        {
            return !expectedState.Trim().Equals("Absent", StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    private static string BuildSqlOperationEvidenceJson(
        string operation,
        SqlResourceIdentity resource,
        string accountName,
        string applicationCode,
        SqlPresenceObservation observation,
        bool expectedPresent,
        bool transactionRolledBack,
        string? externalApplicationIdentifier = null,
        string? applicationIdentifierType = null,
        string? minimumAccessReference = null,
        bool minimumAccessRetained = false,
        bool? minimumAccessVerified = null,
        string? odbcDestinationFingerprint = null
    )
    {
        return JsonSerializer.Serialize(new
        {
            operation,
            resourceId = resource.ResourceId,
            resourceExternalReference = resource.ExternalReference,
            resolvedResourceExternalReference = resource.ResolvedExternalReference,
            resourceExternalReferenceType = resource.ExternalReferenceType,
            resourceExternalScope = resource.ExternalScope,
            resourcePath = resource.ResourcePath,
            accountName,
            applicationCode,
            externalApplicationIdentifier,
            applicationIdentifierType,
            actualValue = observation.RawValue,
            permissionPresent = observation.PermissionPresent,
            expectedPresent,
            minimumAccessReference,
            minimumAccessRetained,
            minimumAccessVerified,
            odbcDestinationFingerprint,
            transactionRolledBack
        });
    }

    private static bool SqlResourceScopeMatchesDatabase(
        string externalScope,
        string databaseName
    )
    {
        return externalScope.Equals(databaseName, StringComparison.OrdinalIgnoreCase)
           || externalScope.EndsWith("/" + databaseName, StringComparison.OrdinalIgnoreCase)
           || externalScope.EndsWith("\\" + databaseName, StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindGroupDnByExternalIdentity(
        LdapConnection connection,
        string baseDn,
        string externalReference,
        string externalReferenceType
    )
    {
        SearchRequest request;
        if (externalReferenceType.Contains("sid", StringComparison.OrdinalIgnoreCase)
            && OperatingSystem.IsWindows())
        {
            try
            {
                var sid = new SecurityIdentifier(externalReference);
                var bytes = new byte[sid.BinaryLength];
                sid.GetBinaryForm(bytes, 0);
                request = new SearchRequest(baseDn,
                    $"(&(objectClass=group)(objectSid={EscapeLdapBinary(bytes)}))",
                    SearchScope.Subtree,
                    "distinguishedName")
                {
                    SizeLimit = 2
                };
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
        else if (externalReferenceType.Contains("guid", StringComparison.OrdinalIgnoreCase)
                 && Guid.TryParse(externalReference, out var objectGuid))
        {
            request = new SearchRequest(baseDn,
                $"(&(objectClass=group)(objectGUID={EscapeLdapBinary(objectGuid.ToByteArray())}))",
                SearchScope.Subtree,
                "distinguishedName")
            {
                SizeLimit = 2
            };
        }
        else return null;

        var response = (SearchResponse)connection.SendRequest(request);
        return response.Entries.Count == 1 ? response.Entries[0].DistinguishedName : null;
    }

    private static bool IsDirectMember(
        LdapConnection connection,
        string groupDn,
        string userDn
    )
    {
        var request = new SearchRequest(
            groupDn,
            $"(&(objectClass=group)(member={EscapeLdapFilter(userDn)}))",
            SearchScope.Base,
            "distinguishedName");
        var response = (SearchResponse)connection.SendRequest(request);
        return response.Entries.Count == 1;
    }

    private static string? EmptyToNull(
        string? value
    )
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static PlatformExecutionResult RedactSensitiveExecutionResult(
        PlatformExecutionResult result,
        IReadOnlyDictionary<string, string> payload
    )
    {
        return result with
        {
            Message = RedactSensitivePayloadValues(result.Message, payload),
            Error = RedactSensitivePayloadValues(result.Error, payload)
        };
    }

    private static string RedactSensitivePayloadValues(
        string? value,
        IReadOnlyDictionary<string, string> payload
    )
    {
        var sanitized = value ?? string.Empty;
        foreach (var item in payload)
        {
            if (item.Value.Length < 3
                || !SensitivePayloadKeyFragments.Any(fragment => item.Key.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            sanitized = sanitized.Replace(item.Value, "[REDACTED]", StringComparison.Ordinal);
        }
        return sanitized;
    }

    private static string ReadResolutionEvidenceValue(
        string? json,
        string name
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return string.Empty;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            return JsonString(document.RootElement, name) ?? string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private static string BuildActiveDirectoryAccountFilter(
        AccountTechnicalConnection relation,
        string username
    )
    {
        if (!string.IsNullOrWhiteSpace(relation.ExternalAccountId))
        {
            if ((relation.ExternalAccountIdType ?? string.Empty).Contains("guid", StringComparison.OrdinalIgnoreCase)
                && Guid.TryParse(relation.ExternalAccountId, out var objectGuid))
            {
                return $"(&(objectCategory=person)(objectClass=user)(objectGUID={EscapeLdapBinary(objectGuid.ToByteArray())}))";
            }
            if ((relation.ExternalAccountIdType ?? string.Empty).Contains("sid", StringComparison.OrdinalIgnoreCase)
                && OperatingSystem.IsWindows())
            {
                try
                {
                    var sid = new SecurityIdentifier(relation.ExternalAccountId);
                    var bytes = new byte[sid.BinaryLength];
                    sid.GetBinaryForm(bytes, 0);
                    return $"(&(objectCategory=person)(objectClass=user)(objectSid={EscapeLdapBinary(bytes)}))";
                }
                catch (ArgumentException)
                {
                    return "(&(objectCategory=person)(objectClass=user)(objectGUID=__invalid_external_identifier__))";
                }
            }
            var externalName = EscapeLdapFilter(relation.ExternalAccountId);
            return $"(&(objectCategory=person)(objectClass=user)(|(sAMAccountName={externalName})(userPrincipalName={externalName})))";
        }
        var clean = EscapeLdapFilter(username);
        return $"(&(objectCategory=person)(objectClass=user)(|(sAMAccountName={clean})(userPrincipalName={clean})))";
    }

    private static string EscapeLdapBinary(
        IEnumerable<byte> bytes
    )
    {
        return string.Concat(bytes.Select(value => $"\\{value:X2}"));
    }

    private static string? ReadLdapString(
        SearchResultEntry entry,
        string attributeName
    )
    {
        if (!entry.Attributes.Contains(attributeName) || entry.Attributes[attributeName].Count == 0)
        {
            return null;
        }
        var value = entry.Attributes[attributeName][0];
        return value switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            _ => Convert.ToString(value)
        };
    }

    private static string ReadLdapGuid(
        SearchResultEntry entry,
        string attributeName
    )
    {
        if (!entry.Attributes.Contains(attributeName) || entry.Attributes[attributeName].Count == 0)
        {
            return string.Empty;
        }
        return entry.Attributes[attributeName][0] is byte[] bytes && bytes.Length == 16
            ? new Guid(bytes).ToString("D")
            : string.Empty;
    }

    private static string ReadLdapSid(
        SearchResultEntry entry,
        string attributeName
    )
    {
        if (!entry.Attributes.Contains(attributeName) || entry.Attributes[attributeName].Count == 0)
        {
            return string.Empty;
        }
        try
        {
            if (entry.Attributes[attributeName][0] is not byte[] bytes)
            {
                return string.Empty;
            }
            return OperatingSystem.IsWindows()
                ? new SecurityIdentifier(bytes, 0).Value
                : Convert.ToHexString(bytes);
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }

    private static IReadOnlyList<ExternalSqlParameter> BuildResolutionSqlParameters(
        Account account,
        AccountTechnicalConnection relation,
        IReadOnlyDictionary<string, string> payload
    )
    {
        static object TextOrDbNull(
            string? value
        )
        {
            return string.IsNullOrWhiteSpace(value) ? DBNull.Value : value;
        }
        var parameters = new List<ExternalSqlParameter>();
        parameters.Add(new ExternalSqlParameter("@AccountId", SqlDbType.BigInt, account.Id));
        parameters.Add(new ExternalSqlParameter("@ExternalAccountId", SqlDbType.NVarChar, TextOrDbNull(relation.ExternalAccountId), 512));
        parameters.Add(new ExternalSqlParameter("@ExternalAccountIdType", SqlDbType.NVarChar, TextOrDbNull(relation.ExternalAccountIdType), 128));
        parameters.Add(new ExternalSqlParameter("@ExternalAccountScope", SqlDbType.NVarChar, TextOrDbNull(relation.ExternalScope), 512));
        parameters.Add(new ExternalSqlParameter("@UserName", SqlDbType.NVarChar, account.Username, 256));
        parameters.Add(new ExternalSqlParameter("@Domain", SqlDbType.NVarChar, TextOrDbNull(account.Domain), 256));
        parameters.Add(new ExternalSqlParameter("@ApplicationCode", SqlDbType.NVarChar, TextOrDbNull(payload.GetValueOrDefault("applicationCode")), 128));
        return parameters;
    }

    private static bool HasUniqueColumn(DbDataReader reader, string name)
        => Enumerable.Range(0, reader.FieldCount).Count(index =>
            reader.GetName(index).Equals(name, StringComparison.OrdinalIgnoreCase)) == 1;

    private static string? ReadOptionalString(
        DbDataReader reader,
        string name
    )
    {
        var ordinal = -1;
        for (var index = 0; index < reader.FieldCount; index++)
        {
            if (!string.Equals(reader.GetName(index), name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            ordinal = index;
            break;
        }
        return ordinal < 0 || reader.IsDBNull(ordinal) ? null : Convert.ToString(reader.GetValue(ordinal));
    }

    private static ExternalAccountObservation ParseExternalAccountResolutionJson(
        string json,
        bool shouldLookupByExternalId
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return ExternalAccountObservation.TechnicalError("El script de resolución no devolvió JSON.");
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            IReadOnlyList<JsonElement> matches;
            if (root.ValueKind == JsonValueKind.Array)
            {
                matches = root.EnumerateArray().Select(x => x.Clone()).Take(2).ToArray();
            }
            else if (root.ValueKind == JsonValueKind.Object
                     && TryGetJsonProperty(root, "matches", out var matchesElement)
                     && matchesElement.ValueKind == JsonValueKind.Array)
            {
                matches = matchesElement.EnumerateArray().Select(x => x.Clone()).Take(2).ToArray();
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                var explicitStatus = JsonString(root, "resolutionStatus");
                if (string.Equals(explicitStatus, AccountTechnicalConnectionResolutionStatuses.NotFound, StringComparison.OrdinalIgnoreCase))
                {
                    return ExternalAccountObservation.NotFound(shouldLookupByExternalId);
                }
                if (string.Equals(explicitStatus, AccountTechnicalConnectionResolutionStatuses.TechnicalError, StringComparison.OrdinalIgnoreCase))
                {
                    return ExternalAccountObservation.TechnicalError(JsonString(root, "message") ?? "El script informó un error técnico.");
                }
                matches = new[] { root.Clone() };
            }
            else return ExternalAccountObservation.TechnicalError("El script debe devolver un objeto JSON o una lista JSON.");

            if (matches.Count == 0)
            {
                return ExternalAccountObservation.NotFound(shouldLookupByExternalId);
            }
            if (matches.Count > 1)
            {
                return ExternalAccountObservation.Conflict("El script de resolución devolvió más de una Cuenta.");
            }
            var match = matches[0];
            return new ExternalAccountObservation(
                1,
                JsonString(match, "externalAccountId") ?? string.Empty,
                JsonString(match, "externalAccountIdType") ?? string.Empty,
                JsonString(match, "externalAccountScope") ?? string.Empty,
                JsonString(match, "resolvedAccountName") ?? string.Empty,
                JsonString(match, "externalAccountStatus") ?? string.Empty,
                JsonString(match, "resolutionStatus") ?? string.Empty,
                JsonString(match, "distinguishedName"),
                json,
                "Identidad externa resuelta por script estructurado.");
        }
        catch (JsonException ex)
        {
            return ExternalAccountObservation.TechnicalError($"El script devolvió JSON inválido: {ex.Message}");
        }
    }

    private static bool TryGetJsonProperty(
        JsonElement element,
        string name,
        out JsonElement value
    )
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            value = property.Value;
            return true;
        }
        value = default;
        return false;
    }

    private static string? JsonString(
        JsonElement element,
        string name
    )
    {
        if (!TryGetJsonProperty(element, name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
    }

    private static long ReadLong(
        DbDataReader reader,
        string name
    )
    {
        return Convert.ToInt64(reader[name]);
    }
    private static long? ReadNullableLong(
        DbDataReader reader,
        string name
    )
    {
        return reader[name] == DBNull.Value ? null : Convert.ToInt64(reader[name]);
    }
    private static Guid ReadGuid(
        DbDataReader reader,
        string name
    )
    {
        return reader[name] == DBNull.Value ? Guid.Empty : (Guid)reader[name];
    }
    private static string ReadString(
        DbDataReader reader,
        string name
    )
    {
        return reader[name] == DBNull.Value ? string.Empty : Convert.ToString(reader[name]) ?? string.Empty;
    }

    private sealed record SqlPermissionState(
        string Status,
        string ValidFrom,
        string ValidTo
    )
    {
        public static SqlPermissionState Absent { get; } = new("Absent", string.Empty, string.Empty);
    }

    private sealed record SqlResourceIdentity(
        bool CanOperate,
        long ResourceId,
        string ExternalReference,
        string ResolvedExternalReference,
        string ExternalReferenceType,
        string ExternalScope,
        string ResourcePath,
        string Message
    )
    {
        public static SqlResourceIdentity Failed(
            string message
        )
        {
            return new(
            false,
            0,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            message);
        }
    }

    private sealed record SqlPresenceObservation(
        string RawValue,
        bool PermissionPresent
    );

    private sealed record ExternalAccountContext(
        bool CanOperate,
        string ExternalAccountId,
        string ExternalAccountIdType,
        string ExternalAccountScope,
        string ResolvedAccountName,
        string ExternalAccountStatus,
        string ResolutionStatus,
        string DistinguishedName,
        string Message,
        string? ConfirmedAbsenceEvidence = null,
        string? FreshObservationStatus = null
    )
    {
        public string OdbcDestination { get; init; } = string.Empty;
        public bool TransientFailure { get; init; }
        public static ExternalAccountContext Pending(
            string message
        )
        {
            return new(
            false,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            AccountTechnicalConnectionResolutionStatuses.PendingResolution,
            string.Empty,
            message);
        }
    }

    private sealed record ActiveDirectoryGroupContext(
        bool CanOperate,
        string SecurityIdentifier,
        string ObjectGuid,
        string DistinguishedName,
        string Name,
        string Message
    )
    {
        public static ActiveDirectoryGroupContext Failed(
            string message
        )
        {
            return new(
            false,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            message);
        }
    }

    private sealed record ExternalAccountObservation(
        int MatchCount,
        string ExternalAccountId,
        string ExternalAccountIdType,
        string ExternalAccountScope,
        string ResolvedAccountName,
        string ExternalAccountStatus,
        string ResolutionStatus,
        string? DistinguishedName,
        string EvidenceJson,
        string Message,
        string AlternativeExternalAccountId = "",
        bool CanReplaceExistingExternalIdentifier = false,
        string? ConfirmedAbsenceEvidence = null
    )
    {
        public bool OdbcDestinationMismatch { get; init; }
        public bool TransientFailure { get; init; }
        public ExternalOperationErrorDiagnostic? ExternalError { get; init; }
        public string StandardError { get; init; } = "";
        public string StandardOutput { get; init; } = "";
        public int? ExitCode { get; init; }
        public bool TimedOut { get; init; }

        public static ExternalAccountObservation NotFound(
            bool hadExternalIdentifier
        )
        {
            return new(
            0,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            AccountTechnicalConnectionResolutionStatuses.NotFound,
            null,
            JsonSerializer.Serialize(new { matchCount = 0, lookup = hadExternalIdentifier ? "ExternalAccountId" : "Name" }),
            hadExternalIdentifier
                ? "No se encontró el objeto previamente vinculado por su identificador externo. No se buscó, reasoció ni creó otro objeto automáticamente."
                : "No se encontró la Cuenta externa por los datos permitidos en la definición. SATAxis no creará la Cuenta física.");
        }

        public static ExternalAccountObservation Conflict(
            string message
        )
        {
            return new(
            2,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            AccountTechnicalConnectionResolutionStatuses.Conflict,
            null,
            JsonSerializer.Serialize(new { matchCount = 2, message }),
            message);
        }

        public static ExternalAccountObservation TechnicalError(
            string message,
            string? technicalDetail = null
        )
        {
            return new(
            -1,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            AccountTechnicalConnectionResolutionStatuses.TechnicalError,
            null,
            JsonSerializer.Serialize(new { message, technicalError = technicalDetail ?? message }),
            message);
        }
    }

    internal sealed record PlatformExecutionResult(
        bool Executed,
        bool Verified,
        string Status,
        string Message,
        string Error,
        string StructuredOutputJson = ""
    )
    {
        public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
        public DateTimeOffset? FinishedAt { get; init; }
        public int? OperationAttempt { get; init; }
        public string Activity { get; init; } = "Decisión local; no es una ejecución de plataforma";
        public bool ExternalMutationPossible { get; init; }
        // Una lectura productiva puede no ejecutar ninguna modificación externa.
        public bool ObservationPerformed { get; init; }
        public bool RequestedAccessRetained { get; init; }
        public bool EvidenceRecorded { get; init; }
        public bool Retryable { get; init; }
        public bool DeferRetryToWorker { get; init; }
        public bool RollbackCoversOperation { get; init; }
        public bool IdempotentReplaySafe { get; init; }
        public bool? TransactionRolledBack { get; init; }
        public ExternalOperationErrorDiagnostic? ExternalError { get; init; }
        public string StandardError { get; init; } = "";
        public string StandardOutput { get; init; } = "";
        public int? ExitCode { get; init; }
        public bool TimedOut { get; init; }

        public static PlatformExecutionResult DryRun(
            string command,
            string message
        )
        {
            return new(false, false, "DryRunCompleted", string.IsNullOrWhiteSpace(command) ? message : message + " Comando: " + command, string.Empty);
        }
        public static PlatformExecutionResult Success(
            string message,
            string structuredOutputJson = ""
        )
        {
            return new(true, true, "Executed", message, string.Empty, structuredOutputJson);
        }
        public static PlatformExecutionResult VerificationFailed(
            string error,
            string structuredOutputJson = ""
        )
        {
            return new(true, false, "VerificationFailed", error, error, structuredOutputJson);
        }
        public static PlatformExecutionResult Failed(
            string error,
            string structuredOutputJson = ""
        )
        {
            return new(true, false, "Failed", error, error, structuredOutputJson);
        }
    }

    private sealed class PersonAgileRoleAssignmentRow
    {
        public long Id { get; set; }
        public Guid PublicId { get; set; }
        public long? PersonId { get; set; }
        public string EmployeeNumber { get; set; } = string.Empty;
        public string PersonDisplayName { get; set; } = string.Empty;
        public long? TribeId { get; set; }
        public string TribeCode { get; set; } = string.Empty;
        public string TribeName { get; set; } = string.Empty;
        public long? SquadId { get; set; }
        public string SquadCode { get; set; } = string.Empty;
        public string SquadName { get; set; } = string.Empty;
    public long? ChapterId { get; set; }
    public string ChapterCode { get; set; } = string.Empty;
    public string ChapterName { get; set; } = string.Empty;
    public long? GuildId { get; set; }
    public string GuildCode { get; set; } = string.Empty;
    public string GuildName { get; set; } = string.Empty;
    public string StructureType { get; set; } = string.Empty;
        public long? AgileRoleId { get; set; }
        public string AgileRoleCode { get; set; } = string.Empty;
        public string AgileRoleName { get; set; } = string.Empty;
    }
}
