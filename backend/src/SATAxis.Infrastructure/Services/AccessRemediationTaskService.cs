
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services.Sap;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessRemediationTaskService : IAccessRemediationTaskService
{
    private static readonly HashSet<string> NonExecutableDeviationTypes = new(StringComparer.Ordinal)
    {
        AccessDeviationTypes.UnknownExternalAccess,
        AccessDeviationTypes.UnknownExternalUser,
        AccessDeviationTypes.MatrixMismatch,
        AccessDeviationTypes.ManualReviewRequired,
        AccessDeviationTypes.MissingRecipientAccount,
        AccessDeviationTypes.AmbiguousRecipientAccount
    };

    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAccessImpactService _impact;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly IExecutionQueueService? _executionQueue;
    private readonly IAccessGovernancePolicyService _governancePolicies;
    private readonly AutomaticAccessRemediationDispatcher _automaticRemediation;
    private readonly IAccessChangeTaskApplicationService? _changeTasks;
    private readonly IConfigurationSecretProtector? _secrets;

    public AccessRemediationTaskService(
        SataxisDbContext db,
        IAuditWriter audit,
        IAccessImpactService impact,
        ICurrentSysUserService currentSysUser,
        IExecutionQueueService? executionQueue = null,
        IAccessGovernancePolicyService? governancePolicies = null,
        IAccessChangeTaskApplicationService? changeTasks = null,
        IConfigurationSecretProtector? secrets = null
    )
    {
        _db = db;
        _audit = audit;
        _impact = impact;
        _currentSysUser = currentSysUser;
        _executionQueue = executionQueue;
        _governancePolicies = governancePolicies ?? new AccessGovernancePolicyService(db);
        _automaticRemediation = new AutomaticAccessRemediationDispatcher(db, audit, executionQueue);
        _changeTasks = changeTasks;
        _secrets = secrets;
    }

    public async Task<AccessRemediationTask> CreateAsync(
        CreateAccessRemediationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var result = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            // Serializar solicitudes concurrentes antes de consultar/reutilizar el expediente.
            // No se consulta SAP ni se despacha al Worker dentro de esta transacción.
            if (_db.Database.IsSqlServer())
                await _db.Database.ExecuteSqlInterpolatedAsync(
                    $"DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource=N'SATAxis:AccessRemediationCreate', @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=10000; IF @r < 0 THROW 51000, N'No se pudo reservar la creación de la tarea de remediación.', 1;", ct);
            return await CreateCoreAsync(request, ct);
        }, cancellationToken);
        await _automaticRemediation.TryQueueAsync(result.Task, "AccessRemediationTask", cancellationToken,
            shouldResolveUndecided: result.Created);
        return result.Task;
    }

    public async Task<AccessRemediationTask> PreviewCreationAsync(CreateAccessRemediationRequest request, CancellationToken cancellationToken = default)
        => (await CreateCoreAsync(request, cancellationToken, previewOnly: true)).Task;

    private async Task<(AccessRemediationTask Task, bool Created)> CreateCoreAsync(
        CreateAccessRemediationRequest request, CancellationToken cancellationToken, bool previewOnly = false)
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
        OperationReasonRules.NormalizeAndValidate(request.Justification, OperationReasonMode.Optional);
        var deviationId = await PublicEntityIdResolver.ResolveIdAsync<AccessDeviation>(_db, request.AccessDeviationId, cancellationToken);
        var campaignId = await PublicEntityIdResolver.ResolveHistoricalCampaignIdAsync(_db, request.CertificationCampaignId, cancellationToken);
        var itemId = await PublicEntityIdResolver.ResolveIdAsync<CertificationItem>(_db, request.CertificationItemId, cancellationToken);
        var responsibleId = await PublicEntityIdResolver.ResolveIdAsync<SysUser>(_db, request.ResponsibleSysUserPublicId, cancellationToken);
        EnsureResolved(request.AccessDeviationId, deviationId, "Desvío de Acceso");
        EnsureResolved(request.CertificationCampaignId, campaignId, "Campaña de Certificación");
        EnsureResolved(request.CertificationItemId, itemId, "Ítem de Certificación");
        EnsureResolved(request.ResponsibleSysUserPublicId, responsibleId, "Usuario del Sistema responsable");

        var item = itemId.HasValue
            ? await _db.CertificationItems.IgnoreQueryFilters()
                .FirstAsync(x => x.Id == itemId.Value && !x.IsDeleted, cancellationToken)
            : null;
        var itemDeviationId = itemId.HasValue
            ? await _db.AccessDeviations.IgnoreQueryFilters()
                .Where(x => x.CertificationItemId == itemId.Value && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        if (itemDeviationId.HasValue)
        {
            if (deviationId.HasValue && deviationId.Value != itemDeviationId.Value)
            {
                throw new InvalidOperationException("El Ítem de Certificación y el Desvío seleccionados no pertenecen al mismo hallazgo.");
            }
            deviationId = itemDeviationId;
        }
        var deviation = deviationId.HasValue
            ? await _db.AccessDeviations.IgnoreQueryFilters()
                .FirstAsync(x => x.Id == deviationId.Value && !x.IsDeleted, cancellationToken)
            : null;

        itemId = MergeOriginValue(itemId, deviation?.CertificationItemId, "Ítem de Certificación");
        if (item is null && itemId.HasValue)
        {
            item = await _db.CertificationItems.IgnoreQueryFilters()
                .FirstAsync(x => x.Id == itemId.Value && !x.IsDeleted, cancellationToken);
        }

        if (item is not null && CertificationAccessEvaluationEvidenceReader.ReadEvaluationReasonCode(
                item.AccessEvaluationEvidenceJson) == CertificationEvaluationReasonCodes.ExternalAccountAbsent)
        {
            throw new InvalidOperationException(
                "Cuenta externa ausente. Primero debe resolverse la Cuenta y realizarse una nueva certificación; "
                + "no corresponde crear ni reutilizar una tarea de acceso desde este resultado.");
        }

        campaignId = MergeOriginValue(campaignId, deviation?.CertificationCampaignId, "Campaña de Certificación");

        if (item is not null)
        {
            campaignId = MergeOriginValue(campaignId, item.CertificationCampaignId, "Campaña de Certificación");
        }

        var observedTarget = new AccessRemediationTask();
        HydrateTaskFromOrigin(observedTarget, deviation, item);
        if (NormalizeRemediationOperation(request.RemediationType, request.RecommendedAction, deviation?.DeviationType)
                == TechnicalPermissionOperationTypes.Revoke
            && await SapRoleObservedAccess.HasInheritedOnlyOriginAsync(_db, observedTarget, item, deviation, cancellationToken))
            throw new InvalidOperationException(SapRoleObservedAccess.ReviewInheritance);

        if (deviation is not null && await ManualBusinessActionService.OpenDecisions(_db, deviation).AnyAsync(cancellationToken))
            throw new InvalidOperationException("El hallazgo tiene una resolución pendiente. Finalícela antes de registrar la remediación.");
        var continuity = await AccessDeviationRemediationQuery.ReadAsync(_db, deviation, itemId, cancellationToken);
        if (continuity.BlocksDecision && continuity.Task is not null) return (continuity.Task, false);
        if (deviation?.Status is AccessDeviationStatuses.Closed or AccessDeviationStatuses.Remediated
            or AccessDeviationStatuses.AcceptedRisk or AccessDeviationStatuses.FalsePositive)
            throw new InvalidOperationException("El hallazgo ya está resuelto. Una nueva tarea requiere una detección vigente.");

        var task = new AccessRemediationTask
        {
            TaskNumber = OperationalNumberGenerator.CreateUnique("REM"),
            AccessDeviationId = deviationId,
            CertificationCampaignId = campaignId,
            CertificationItemId = itemId,
            RemediationType = FirstNonEmpty(request.RemediationType, deviation?.DeviationType, "ManualReview"),
            RecommendedAction = FirstNonEmpty(request.RecommendedAction, deviation?.RecommendedAction, "Revisar y resolver el hallazgo."),
            ResponsibleSysUserId = responsibleId ?? deviation?.AssignedSysUserId,
            DueDate = request.DueDate ?? deviation?.DueDate,
            Justification = request.Justification?.Trim() ?? string.Empty,
            IsAutomatic = request.IsAutomatic,
            IsDryRunOnly = true,
            Status = AccessRemediationStatuses.Created
        };
        HydrateTaskFromOrigin(task, deviation, item);
        if (task.TechnicalRoleId.HasValue && task.TechnicalPermissionId.HasValue)
        {
            throw new InvalidOperationException("Una tarea debe remediar un único objetivo físico: Rol Técnico o Permiso Técnico, no ambos.");
        }
        if (task.IsAutomatic && deviation is not null && NonExecutableDeviationTypes.Contains(deviation.DeviationType))
        {
            throw new InvalidOperationException("Este tipo de desvío requiere una decisión o cambio gobernado del modelo y no puede ejecutarse como remediación automática de plataforma.");
        }
        if (task.IsAutomatic && !task.TechnicalRoleId.HasValue && !task.TechnicalPermissionId.HasValue)
        {
            throw new InvalidOperationException("La remediación automática debe identificar un Rol Técnico o Permiso Técnico físico exacto.");
        }

        if (task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue)
        {
            await PrepareTechnicalTaskAsync(task, deviation, item, previewOnly, cancellationToken);
        }

        task.AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken);
        if (previewOnly) return (task, true);
        task.ApprovalOriginExecutionQueueItemId = request.InternalOriginExecutionQueueItemId;
        var reasonContext = request.InternalOriginExecutionQueueItemId is long originId
            ? await OperationReasonContextStorage.FromOriginAsync(_db, originId, task.Justification, task.RequiresJustification, cancellationToken)
            : _currentSysUser?.SysUserPublicId is Guid requester
                ? new OperationReasonContext(task.Justification.Length > 0 ? "HumanCaptured" : "Absent",
                    "Human", requester, task.Justification.Length > 0 ? "Human" : "None",
                    task.Justification.Length > 0 ? requester : null, null, task.RequiresJustification)
                : null;
        if (reasonContext is not null) task.OperationReasonContextJson = OperationReasonContextStorage.Write(reasonContext);
        _db.AccessRemediationTasks.Add(task);
        if (deviation is not null)
        {
            deviation.Status = AccessDeviationStatuses.PendingRemediation;
        }
        await _db.SaveChangesAsync(cancellationToken);
        await AccessRemediationTaskOriginRecorder.RecordAsync(_db, task, request.InternalOriginExecutionQueueItemId, cancellationToken);
        await _audit.WriteAsync("RemediationCreated", nameof(AccessRemediationTask), task.PublicId, newValues: task, cancellationToken: cancellationToken);
        return (task, true);
    }

    private sealed record MatrixTaskOrigin(
        SecurityMatrixRow Row,
        SecurityMatrixVersion Version,
        SecurityMatrix Matrix
    );

    private static void EnsureResolved(
        Guid? requestedPublicId,
        long? resolvedId,
        string label
    )
    {
        if (requestedPublicId.HasValue && requestedPublicId.Value != Guid.Empty && !resolvedId.HasValue)
        {
            throw new InvalidOperationException($"No se encontró {label}.");
        }
    }

    private static string FirstNonEmpty(
        params string?[] values
    )
    {
        return values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? string.Empty;
    }

    private static long? MergeOriginValue(
        long? current,
        long? incoming,
        string label
    )
    {
        if (current.HasValue && incoming.HasValue && current.Value != incoming.Value)
        {
            throw new InvalidOperationException($"Los orígenes de la remediación no coinciden en {label}.");
        }
        return current ?? incoming;
    }

    private static void HydrateTaskFromOrigin(
        AccessRemediationTask task,
        AccessDeviation? deviation,
        CertificationItem? item
    )
    {
        task.PersonId = MergeOriginValue(deviation?.PersonId, item?.PersonId, "Identidad");
        task.AccountId = MergeOriginValue(deviation?.AccountId, item?.AccountId, "Cuenta");
        task.TechnicalPlatformId = MergeOriginValue(deviation?.TechnicalPlatformId, item?.TechnicalPlatformId, "Plataforma Técnica");
        task.BusinessApplicationId = MergeOriginValue(deviation?.BusinessApplicationId, item?.BusinessApplicationId, "Aplicación");
        task.TechnicalRoleId = MergeOriginValue(deviation?.TechnicalRoleId, item?.TechnicalRoleId, "Rol Técnico");
        task.TechnicalPermissionId = MergeOriginValue(deviation?.TechnicalPermissionId, item?.TechnicalPermissionId, "Permiso Técnico");
    }

    private async Task PrepareTechnicalTaskAsync(
        AccessRemediationTask task,
        AccessDeviation? deviation,
        CertificationItem? item,
        bool previewOnly,
        CancellationToken cancellationToken
    )
    {
        var operation = NormalizeRemediationOperation(task.RemediationType, task.RecommendedAction, deviation?.DeviationType);
        var matrixOrigin = await ResolveMatrixOriginAsync(task, deviation, cancellationToken);
        var requestedRoleIds = ReadRequestedRoleIds(item, matrixOrigin, task.TechnicalRoleId);
        TechnicalRoleResolution? resolution = null;
        TechnicalRoleResolvedTarget? resolvedTarget = null;
        Connector connector;
        TechnicalAccessRuntimeCommand? command;
        TechnicalAccessRuntimeCommand? queryCommand;
        TechnicalAccessRuntimeCommand? verificationCommand;
        TechnicalAccessRuntimeCommand? rollbackCommand;
        EffectiveAccessGovernancePolicyDto policy;

        if (task.TechnicalRoleId.HasValue)
        {
            var role = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == task.TechnicalRoleId.Value && !x.IsDeleted, cancellationToken)
                ?? throw new InvalidOperationException("El Rol Técnico de la remediación no existe o fue eliminado.");
            task.BusinessApplicationId = MergeOriginValue(task.BusinessApplicationId, role.BusinessApplicationId, "Aplicación");
            task.ConnectorId = role.ConnectorId;
            if (task.IsAutomatic
                && (TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode) != TechnicalRoleMaterializationModes.PlatformEntitlement
                    || !role.TechnicalAccessResourceId.HasValue))
            {
                throw new InvalidOperationException("El Rol Técnico seleccionado es un contenedor lógico y no puede remediarse como acceso físico directo.");
            }

            connector = await LoadActiveConnectorAsync(role.ConnectorId
                ?? throw new InvalidOperationException("La remediación requiere un destino físico, no un contenedor lógico."), cancellationToken);
            var roleTechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId;
            task.TechnicalPlatformId = MergeOriginValue(task.TechnicalPlatformId, roleTechnicalPlatformId, "Plataforma Técnica");
            resolution = await ResolveRoleExecutionAsync(
                requestedRoleIds.Count > 0 ? requestedRoleIds : [role.Id],
                role.BusinessApplicationId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Aplicación."),
                roleTechnicalPlatformId,
                operation,
                cancellationToken);
            resolvedTarget = resolution.Targets.FirstOrDefault(x =>
                x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole && x.TargetId == role.Id);
            if (task.IsAutomatic && resolvedTarget is null)
            {
                throw new InvalidOperationException("El Rol Técnico ya no forma parte de los objetivos físicos resueltos por el acceso que originó la remediación.");
            }

            var roleOperations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.TechnicalRoleId == role.Id)
                .ToListAsync(cancellationToken);
            var connectorOperations = await LoadConnectorOperationsAsync(
                connector.Id,
                cancellationToken);
            command = AccessImpactService.BuildRuntimeCommand(role, roleOperations, operation, connector, connectorOperations);
            queryCommand = AccessImpactService.BuildRuntimeCommand(role, roleOperations, TechnicalPermissionOperationTypes.Query, connector, connectorOperations);
            verificationCommand = AccessImpactService.BuildRuntimeCommand(role, roleOperations, TechnicalPermissionOperationTypes.Verify, connector, connectorOperations);
            rollbackCommand = AccessImpactService.BuildRuntimeCommand(role, roleOperations, TechnicalPermissionOperationTypes.Rollback, connector, connectorOperations);
            policy = await ResolveRolePolicyAsync(role.Id, resolution, operation, cancellationToken);
        }
        else
        {
            var permission = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == task.TechnicalPermissionId!.Value && !x.IsDeleted, cancellationToken)
                ?? throw new InvalidOperationException("El Permiso Técnico de la remediación no existe o fue eliminado.");
            var resource = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == permission.TechnicalAccessResourceId && !x.IsDeleted, cancellationToken)
                ?? throw new InvalidOperationException("El recurso del Permiso Técnico no existe o fue eliminado.");
            task.BusinessApplicationId = MergeOriginValue(task.BusinessApplicationId, permission.BusinessApplicationId, "Aplicación");
            task.ConnectorId = permission.ConnectorId;
            connector = await LoadActiveConnectorAsync(permission.ConnectorId, cancellationToken);
            if (connector.TechnicalConnectionId != resource.TechnicalConnectionId)
            {
                throw new InvalidOperationException("El Conector y el recurso del Permiso Técnico no pertenecen a la misma Conexión Técnica.");
            }
            task.TechnicalPlatformId = MergeOriginValue(task.TechnicalPlatformId,
                connector.TechnicalConnection.TechnicalPlatformId, "Plataforma Técnica");

            if (requestedRoleIds.Count > 0)
            {
                resolution = await ResolveRoleExecutionAsync(
                    requestedRoleIds,
                    permission.BusinessApplicationId,
                    connector.TechnicalConnection.TechnicalPlatformId,
                    operation,
                    cancellationToken);
                resolvedTarget = resolution.Targets.FirstOrDefault(x =>
                    x.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission && x.TargetId == permission.Id);
                if (task.IsAutomatic && resolvedTarget is null)
                {
                    throw new InvalidOperationException("El Permiso Técnico ya no forma parte de los objetivos físicos resueltos por el Rol que originó la remediación.");
                }
            }

            var permissionOperations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.TechnicalPermissionId == permission.Id)
                .ToListAsync(cancellationToken);
            var connectorOperations = await LoadConnectorOperationsAsync(
                connector.Id,
                cancellationToken);
            command = AccessImpactService.BuildRuntimeCommand(permission, permissionOperations, operation, connector, connectorOperations);
            queryCommand = AccessImpactService.BuildRuntimeCommand(permission, permissionOperations, TechnicalPermissionOperationTypes.Query, connector, connectorOperations);
            verificationCommand = AccessImpactService.BuildRuntimeCommand(permission, permissionOperations, TechnicalPermissionOperationTypes.Verify, connector, connectorOperations);
            rollbackCommand = AccessImpactService.BuildRuntimeCommand(permission, permissionOperations, TechnicalPermissionOperationTypes.Rollback, connector, connectorOperations);
            policy = await _governancePolicies.ResolveForTechnicalPermissionAsync(permission.Id, operation, cancellationToken);

        }

        await ResolveTaskRoutingAsync(task, connector, operation, cancellationToken);
        var requiresIndependentVerification = AccessImpactService.RequiresIndependentPermissionVerification(connector);
        var productiveQuery = !requiresIndependentVerification || IsProductiveAutomaticCommand(
            connector,
            queryCommand,
            TechnicalPermissionOperationTypes.Query);
        var productiveVerification = !requiresIndependentVerification || IsProductiveAutomaticCommand(
            connector,
            verificationCommand,
            TechnicalPermissionOperationTypes.Verify);
        var productiveOperation = IsProductiveAutomaticCommand(connector, command, operation);
        var hasProductiveAutomation = productiveOperation
                                      && productiveQuery
                                      && productiveVerification
                                      && connector.SupportsRemediation
                                      && !connector.ReadOnlyMode;
        var operationSnapshot = resolution is not null && resolvedTarget is not null && command is not null
            ? AccessImpactService.BuildResolvedRoleEffectiveOperationSnapshot(
                command,
                operation,
                requiresIndependentVerification && productiveQuery ? queryCommand : null,
                verificationCommand,
                rollbackCommand,
                requiresIndependentVerification,
                resolution,
                resolvedTarget)
            : AccessImpactService.BuildEffectiveOperationSnapshot(
                command,
                operation,
                requiresIndependentVerification && productiveQuery ? queryCommand : null,
                verificationCommand,
                rollbackCommand,
                requiresIndependentVerification);
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> sources = operation == TechnicalPermissionOperationTypes.Grant
            ? await LoadGrantSourcesAsync(task, matrixOrigin, resolution, resolvedTarget, cancellationToken)
            : [];
        if (task.IsAutomatic
            && operation == TechnicalPermissionOperationTypes.Grant
            && sources.Count == 0)
        {
            throw new InvalidOperationException("La asignación automática requiere una fuente justificante vigente; el Desvío o Ítem no aporta una autorización activa.");
        }

        if (task.IsAutomatic && hasProductiveAutomation && !previewOnly)
            operationSnapshot = await OdbcOperationDestination.FreezeAsync(_db, _secrets, connector, operationSnapshot, cancellationToken);
        task.EffectiveOperationHash = operationSnapshot.Hash;
        task.EffectiveOperationSnapshotJson = operationSnapshot.Json;
        task.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(sources);
        task.EffectiveGovernancePolicyName = policy.EffectivePolicyName;
        task.GovernancePolicyIds = string.Join(",", policy.PolicyIds);
        task.RequiresJustification = policy.RequiresJustification;
        task.RequiredApprovalCount = policy.RequiredApprovalCount;
            task.ApprovalLevelsForNewWorkflow = policy.ApprovalLevels?.ToList();
        task.RequiresEvidence = policy.RequiresEvidence;
        task.IsDryRunOnly = !hasProductiveAutomation;
        task.Status = policy.RequiredApprovalCount > 0
            ? AccessRemediationStatuses.PendingApproval
            : policy.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification)
                ? AccessRemediationStatuses.Created
                : task.IsAutomatic && hasProductiveAutomation
                    ? AccessRemediationStatuses.PendingExecution
                    : task.IsAutomatic
                        ? AccessRemediationStatuses.Created
                        : AccessRemediationStatuses.Approved;
    }

    internal static string NormalizeRemediationOperation(
        params string?[] values
    )
    {
        var operation = string.Join(' ', values.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (operation.Contains("revoke", StringComparison.OrdinalIgnoreCase)
            || operation.Contains("remove", StringComparison.OrdinalIgnoreCase)
            || operation.Contains("revocar", StringComparison.OrdinalIgnoreCase)
            || operation.Contains("quitar", StringComparison.OrdinalIgnoreCase)
            || operation.Contains("baja", StringComparison.OrdinalIgnoreCase)
            || operation.Contains(AccessDeviationTypes.UnauthorizedAccess, StringComparison.OrdinalIgnoreCase)
            || operation.Contains(AccessDeviationTypes.SoDViolation, StringComparison.OrdinalIgnoreCase))
        {
            return TechnicalPermissionOperationTypes.Revoke;
        }
        return TechnicalPermissionOperationTypes.Grant;
    }

    private async Task<MatrixTaskOrigin?> ResolveMatrixOriginAsync(
        AccessRemediationTask task,
        AccessDeviation? deviation,
        CancellationToken cancellationToken
    )
    {
        if (deviation?.AccessReconciliationRunId is not long reconciliationRunId)
        {
            return null;
        }
        var rowId = await _db.AccessReconciliationResults.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccessReconciliationRunId == reconciliationRunId
                        && x.AccountId == task.AccountId
                        && (task.TechnicalRoleId.HasValue && x.TechnicalRoleId == task.TechnicalRoleId
                            || task.TechnicalPermissionId.HasValue && x.TechnicalPermissionId == task.TechnicalPermissionId)
                        && x.SecurityMatrixRowId.HasValue)
            .OrderByDescending(x => x.Id)
            .Select(x => x.SecurityMatrixRowId)
            .FirstOrDefaultAsync(cancellationToken);
        if (!rowId.HasValue)
        {
            return null;
        }
        var row = await _db.SecurityMatrixRows.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == rowId.Value && !x.IsDeleted, cancellationToken);
        if (row is null)
        {
            return null;
        }
        var version = await _db.SecurityMatrixVersions.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == row.SecurityMatrixVersionId && !x.IsDeleted, cancellationToken);
        if (version is null)
        {
            return null;
        }
        var matrix = await _db.SecurityMatrices.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == version.SecurityMatrixId && !x.IsDeleted, cancellationToken);
        return matrix is null ? null : new MatrixTaskOrigin(row, version, matrix);
    }

    private static IReadOnlyList<long> ReadRequestedRoleIds(
        CertificationItem? item,
        MatrixTaskOrigin? matrixOrigin,
        long? technicalRoleId
    )
    {
        var roleIds = new HashSet<long>();
        if (matrixOrigin?.Row.TechnicalRoleId is long matrixRoleId)
        {
            roleIds.Add(matrixRoleId);
        }
        if (item is not null && !string.IsNullOrWhiteSpace(item.TechnicalRoleResolutionSnapshotJson))
        {
            try
            {
                var targetKind = item.TechnicalRoleId.HasValue
                    ? TechnicalRoleResolvedKinds.TechnicalRole
                    : TechnicalRoleResolvedKinds.TechnicalPermission;
                var targetId = item.TechnicalRoleId ?? item.TechnicalPermissionId;
                foreach (var snapshot in JsonSerializer.Deserialize<CertificationTechnicalRoleResolutionSnapshot[]>(
                             item.TechnicalRoleResolutionSnapshotJson) ?? [])
                {
                    if (targetId.HasValue
                        && snapshot.TargetKind == targetKind
                        && snapshot.TargetId == targetId.Value)
                    {
                        roleIds.Add(snapshot.RootTechnicalRoleId);
                    }
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException("El Ítem de Certificación contiene una resolución de Roles Técnicos inválida.", ex);
            }
        }
        if (roleIds.Count == 0 && technicalRoleId.HasValue)
        {
            roleIds.Add(technicalRoleId.Value);
        }
        return roleIds.Where(x => x > 0).OrderBy(x => x).ToArray();
    }

    private async Task<TechnicalRoleResolution> ResolveRoleExecutionAsync(
        IReadOnlyCollection<long> requestedRoleIds,
        long businessApplicationId,
        long technicalPlatformId,
        string operation,
        CancellationToken cancellationToken
    )
    {
        return await new PolicyAccessReconciliationScopeMaterializer(_db).ResolveRolesAsync(
            requestedRoleIds, businessApplicationId, technicalPlatformId, operation, cancellationToken, strict: true)
            ?? throw new InvalidOperationException("El Rol Técnico no aporta destinos dentro del alcance de la tarea.");
    }

    private async Task<EffectiveAccessGovernancePolicyDto> ResolveRolePolicyAsync(
        long technicalRoleId,
        TechnicalRoleResolution resolution,
        string operation,
        CancellationToken cancellationToken
    )
    {
        return await _governancePolicies.ResolveForTechnicalRoleAsync(technicalRoleId, operation, cancellationToken);
    }

    private async Task<Connector> LoadActiveConnectorAsync(
        long connectorId,
        CancellationToken cancellationToken
    )
    {
        return await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
               .FirstOrDefaultAsync(x => !x.IsDeleted
                                         && x.Id == connectorId
                                         && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"), cancellationToken)
           ?? throw new InvalidOperationException("El Conector del objetivo técnico no existe o no está activo.");
    }

    private Task<List<ConnectorOperationConfiguration>> LoadConnectorOperationsAsync(
        long connectorId,
        CancellationToken cancellationToken
    )
    {
        return _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorId == connectorId)
            .ToListAsync(cancellationToken);
    }

    private async Task ResolveTaskRoutingAsync(
        AccessRemediationTask task,
        Connector connector,
        string operation,
        CancellationToken cancellationToken
    )
    {
        if (!task.AccountId.HasValue)
        {
            if (task.IsAutomatic)
            {
                throw new InvalidOperationException("La remediación automática no identifica la Cuenta destinataria.");
            }
            return;
        }
        var account = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == task.AccountId.Value && !x.IsDeleted, cancellationToken)
            ?? throw new InvalidOperationException("La Cuenta de la remediación no existe o fue eliminada.");
        if (task.IsAutomatic
            && account.Status != ""
            && account.Status != "Active"
            && account.Status != "Activo")
        {
            throw new InvalidOperationException("La Cuenta destinataria de la remediación automática no está activa.");
        }
        task.PersonId = MergeOriginValue(task.PersonId, account.PersonId, "Identidad");
        if (task.IsAutomatic && !account.PersonId.HasValue)
        {
            throw new InvalidOperationException("La Cuenta destinataria no tiene una Identidad asociada.");
        }
        if (task.TechnicalPlatformId.HasValue && account.TechnicalPlatformId != task.TechnicalPlatformId.Value)
        {
            throw new InvalidOperationException("La Cuenta destinataria no pertenece a la Plataforma Técnica del objetivo.");
        }
        if (connector.TechnicalConnection.TechnicalPlatformId != task.TechnicalPlatformId)
        {
            throw new InvalidOperationException("El Conector no pertenece a la Plataforma Técnica del objetivo.");
        }

        task.ApplicationConnectorAccountRecipientId = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountTechnicalConnection.AccountId == account.Id
                        && x.AccountTechnicalConnection.ConnectorId == connector.Id
                        && x.BusinessApplicationConnector.BusinessApplicationId == task.BusinessApplicationId
                        && x.BusinessApplicationConnector.ConnectorId == connector.Id
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .OrderBy(x => x.Id)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var connectorEnabledForApplication = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.BusinessApplicationId == task.BusinessApplicationId
                           && x.ConnectorId == connector.Id, cancellationToken);
        task.AccountTechnicalConnectionId = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountId == account.Id
                        && x.ConnectorId == connector.Id)
            .OrderBy(x => x.Id)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!task.IsAutomatic)
        {
            return;
        }
        if (!task.ApplicationConnectorAccountRecipientId.HasValue
            && (operation != TechnicalPermissionOperationTypes.Revoke
                || !await ObservedAccessRevocationAuthority.IsValidAsync(_db, task, cancellationToken)))
        {
            throw new InvalidOperationException("La Cuenta no tiene un receptor activo ni un hallazgo observado e identidad verificada que autoricen esta revocación.");
        }
        if (!connectorEnabledForApplication)
        {
            throw new InvalidOperationException("El Conector del objetivo no está habilitado para la Aplicación.");
        }
        if (!task.AccountTechnicalConnectionId.HasValue)
        {
            throw new InvalidOperationException("La Cuenta destinataria no tiene una identidad activa resuelta para el Conector.");
        }
    }

    private static bool IsProductiveAutomaticCommand(
        Connector connector,
        AccessImpactService.TechnicalAccessRuntimeCommand? command,
        string operation
    )
    {
        return command is not null
           && (command.ExecutionMode.Equals(TechnicalPermissionExecutionModes.Automatic, StringComparison.OrdinalIgnoreCase)
               || command.ExecutionMode.Equals(TechnicalPermissionExecutionModes.InheritConnector, StringComparison.OrdinalIgnoreCase))
           && AccessImpactService.HasProductivePermissionImplementation(connector, command, operation);
    }

    private async Task<IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>> LoadGrantSourcesAsync(
        AccessRemediationTask task,
        MatrixTaskOrigin? matrixOrigin,
        TechnicalRoleResolution? resolution,
        TechnicalRoleResolvedTarget? resolvedTarget,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var sources = new List<TechnicalAccessAssignmentSourceContext>();
        if (task.AccountId.HasValue && task.TechnicalRoleId.HasValue)
        {
            var persisted = await (
                from source in _db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters()
                join assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                    on source.AccountTechnicalRoleAssignmentId equals assignment.Id
                where !source.IsDeleted && !assignment.IsDeleted
                      && assignment.AccountId == task.AccountId.Value
                      && assignment.TechnicalRoleId == task.TechnicalRoleId.Value
                      && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                      && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
                      && source.ClosedAt == null
                      && source.ValidFrom <= now
                      && (!source.ValidUntil.HasValue || source.ValidUntil > now)
                select source).ToListAsync(cancellationToken);
            sources.AddRange(persisted.Select(ToSourceContext));
        }
        else if (task.AccountId.HasValue && task.TechnicalPermissionId.HasValue)
        {
            var persisted = await (
                from source in _db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
                join assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                    on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
                where !source.IsDeleted && !assignment.IsDeleted
                      && assignment.AccountId == task.AccountId.Value
                      && assignment.TechnicalPermissionId == task.TechnicalPermissionId.Value
                      && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                      && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
                      && source.ClosedAt == null
                      && source.ValidFrom <= now
                      && (!source.ValidUntil.HasValue || source.ValidUntil > now)
                select source).ToListAsync(cancellationToken);
            sources.AddRange(persisted.Select(ToSourceContext));
        }

        // Un faltante puede no tener aún una asignación persistida. La autorización
        // se obtiene del modelo vigente usando el mismo plan físico del receptor.
        var currentModelSources = await new ApplicationConnectorAccountRecipientAccessService(
            _db, new EffectiveAccessCalculationService(_db), _governancePolicies, _audit)
            .LoadCurrentModelGrantSourcesAsync(task, cancellationToken);
        sources.RemoveAll(x => TechnicalAccessAssignmentStateService.IsModelManagedSourceType(x.SourceType));
        sources.AddRange(currentModelSources);

        if (sources.Count == 0
            && matrixOrigin is not null
            && matrixOrigin.Version.Status == SecurityMatrixVersionStatuses.Published
            && (matrixOrigin.Row.ExpectedAccessType == "Allowed" || matrixOrigin.Row.ExpectedAccessType == "Required")
            && (matrixOrigin.Row.Status == "" || matrixOrigin.Row.Status == "Active" || matrixOrigin.Row.Status == "Activo")
            && (!matrixOrigin.Row.ValidFrom.HasValue || matrixOrigin.Row.ValidFrom <= now)
            && (!matrixOrigin.Row.ValidTo.HasValue || matrixOrigin.Row.ValidTo > now))
        {
            sources.Add(TechnicalAccessAssignmentSourceContext.Justification(
                TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow,
                matrixOrigin.Row.Id.ToString(),
                $"Matriz {matrixOrigin.Matrix.Name}, versión {matrixOrigin.Version.VersionNumber}, fila {matrixOrigin.Row.RowNumber}",
                task.Justification,
                matrixOrigin.Row.ValidTo,
                sourceRouteKey: $"matrix:{matrixOrigin.Matrix.Id}:connector:{task.ConnectorId}:version:{matrixOrigin.Version.Id}:row:{matrixOrigin.Row.Id}",
                requestedTechnicalRoleId: matrixOrigin.Row.TechnicalRoleId));
        }

        var singleRootRoleId = resolution?.RequestedRoleIds.Count == 1
            ? resolution.RequestedRoleIds[0]
            : (long?)null;
        return sources
            .GroupBy(x => $"{x.SourceType}|{x.SourceReference}|{x.SourceRouteKey}", StringComparer.Ordinal)
            .Select(x => x.First())
            .Select(source =>
            {
                if (resolution is null || resolvedTarget is null)
                {
                    return source;
                }
                var requestedRoleId = source.RequestedTechnicalRoleId ?? singleRootRoleId;
                var paths = requestedRoleId.HasValue
                    ? resolvedTarget.Paths.Where(path => path.Count > 0 && path[0].TechnicalRoleId == requestedRoleId.Value).ToArray()
                    : resolvedTarget.Paths;
                return source with
                {
                    RequestedTechnicalRoleId = requestedRoleId,
                    ResolutionFingerprint = string.IsNullOrWhiteSpace(source.ResolutionFingerprint)
                        ? resolution.ResolutionFingerprint
                        : source.ResolutionFingerprint,
                    ResolutionPathsJson = string.IsNullOrWhiteSpace(source.ResolutionPathsJson)
                        ? JsonSerializer.Serialize(paths)
                        : source.ResolutionPathsJson
                };
            })
            .ToArray();
    }

    private static TechnicalAccessAssignmentSourceContext ToSourceContext(
        AccountTechnicalRoleAssignmentSource source
    )
    {
        return TechnicalAccessAssignmentSourceContext.Justification(
            source.SourceType,
            source.SourceReference,
            source.SourceName,
            source.Reason,
            source.ValidUntil,
            source.CorrelationId,
            source.EvidenceReference,
            source.SourceRouteKey,
            source.RequestedTechnicalRoleId,
            source.ResolutionFingerprint,
            source.ResolutionPathsJson);
    }

    private static TechnicalAccessAssignmentSourceContext ToSourceContext(
        AccountTechnicalPermissionAssignmentSource source
    )
    {
        return TechnicalAccessAssignmentSourceContext.Justification(
            source.SourceType,
            source.SourceReference,
            source.SourceName,
            source.Reason,
            source.ValidUntil,
            source.CorrelationId,
            source.EvidenceReference,
            source.SourceRouteKey,
            source.RequestedTechnicalRoleId,
            source.ResolutionFingerprint,
            source.ResolutionPathsJson);
    }

    public async Task<AccessRemediationTask?> AssignAsync(
        Guid id,
        Guid responsibleSysUserId,
        CancellationToken cancellationToken = default
    ) => await AssignAsync(id, responsibleSysUserId, null, cancellationToken);

    public async Task<AccessRemediationTask?> AssignAsync(Guid id, Guid responsibleSysUserId,
        string? operationReason, CancellationToken cancellationToken = default)
    {
        var taskId = await ResolvePublicTaskIdAsync(id, cancellationToken);
        if (!taskId.HasValue)
        {
            return null;
        }
        var responsibleId = await PublicEntityIdResolver.ResolveIdAsync<SysUser>(_db, responsibleSysUserId, cancellationToken);
        if (!responsibleId.HasValue)
        {
            throw new InvalidOperationException("Debe seleccionar un Usuario del Sistema activo como responsable.");
        }
        return await AssignByInternalIdAsync(taskId.Value, responsibleId.Value, operationReason, cancellationToken);
    }

    public async Task<AccessRemediationTask?> ApproveAsync(
        Guid id,
        string comment,
        CancellationToken cancellationToken = default,
        Guid? workflowId = null,
        int? expectedLevel = null,
        Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null
    )
    {
        return await ResolvePublicTaskIdAsync(id, cancellationToken) is { } taskId
            ? await ApproveByInternalIdAsync(taskId, comment, cancellationToken, workflowId, expectedLevel, obligationId, cycleId, rowVersion)
            : null;
    }

    public async Task<AccessRemediationTask?> RejectAsync(
        Guid id,
        string comment,
        CancellationToken cancellationToken = default,
        Guid? workflowId = null,
        int? expectedLevel = null,
        Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null
    )
    {
        return await ResolvePublicTaskIdAsync(id, cancellationToken) is { } taskId
            ? await RejectByInternalIdAsync(taskId, comment, cancellationToken, workflowId, expectedLevel, obligationId, cycleId, rowVersion)
            : null;
    }

    public async Task<AccessRemediationTask?> ReopenAsync(
        Guid id,
        string comment,
        CancellationToken cancellationToken = default
    )
    {
        return await ResolvePublicTaskIdAsync(id, cancellationToken) is { } taskId
            ? await ReopenByInternalIdAsync(taskId, comment, cancellationToken)
            : null;
    }

    public async Task<AccessRemediationTask?> CompleteManualAsync(
        Guid id,
        AccessRemediationManualCompletionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return await ResolvePublicTaskIdAsync(id, cancellationToken) is { } taskId
            ? await CompleteManualByInternalIdAsync(taskId, request, cancellationToken)
            : null;
    }

    public async Task<AccessRemediationTask?> VerifyAsync(
        Guid id,
        AccessRemediationVerificationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return await ResolvePublicTaskIdAsync(id, cancellationToken) is { } taskId
            ? await VerifyByInternalIdAsync(taskId, request, cancellationToken)
            : null;
    }

    public async Task<AccessRemediationTask?> RegisterExceptionAsync(
        Guid id,
        AccessRemediationExceptionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return await ResolvePublicTaskIdAsync(id, cancellationToken) is { } taskId
            ? await RegisterExceptionByInternalIdAsync(taskId, request, cancellationToken)
            : null;
    }

    public async Task<ExecutionQueueItemDto?> QueueAsync(
        Guid id,
        QueueAccessRemediationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return await ResolvePublicTaskIdAsync(id, cancellationToken) is { } taskId
            ? await QueueCoreAsync(taskId, request, cancellationToken)
            : null;
    }

    public Task<AccessRemediationTask?> SupplyOperationReasonAsync(Guid id, SupplyOperationReasonRequest request,
        CancellationToken cancellationToken = default)
    {
        return SataxisEfTransaction.ExecuteAsync<AccessRemediationTask?>(_db, async ct =>
        {
            var task = await _db.AccessRemediationTasks.SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            if (task is null) return null;
            await _db.Entry(task).ReloadAsync(ct);
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), task.RowVersion);
            var context = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
            if (!AccessRemediationReasonPending.IsPending(task, context))
                throw new InvalidOperationException("La tarea no está esperando un Motivo para iniciar su aprobación.");
            if (!(await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, ct)).ExecuteAccess)
                throw new UnauthorizedAccessException("No tiene permiso para registrar el Motivo de esta tarea.");
            await RequireNoActiveProcessingAsync(task, ct);
            if (_currentSysUser.SysUserPublicId is not Guid author)
                throw new InvalidOperationException("No se pudo identificar al usuario que establece el Motivo.");
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, OperationReasonMode.Required)!;
            var previousContext = context!;
            context = previousContext with { Origin = "HumanProvidedLater", AuthorKind = "Human", AuthorUserId = author };
            task.OperationReasonContextJson = OperationReasonContextStorage.Write(context);
            task.Justification = reason;
            task.Status = AccessRemediationStatuses.PendingApproval;
            task.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await _audit.WriteOperationReasonAsync("RemediationReasonProvided", nameof(AccessRemediationTask), task.PublicId,
                new { Context = previousContext with { DeferredApprovalLevels = null } },
                new { Context = context with { DeferredApprovalLevels = null } }, reason,
                context with { DeferredApprovalLevels = null }, ct, module: "IAM", category: "Gobierno de accesos",
                message: "Se registró el Motivo de la operación derivada y se inició su aprobación.");
            return task;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<AccessRemediationBulkQueueResultDto> ApplyAsync(
        ApplyAccessRemediationTasksRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (_executionQueue is null)
        {
            throw new InvalidOperationException("El servicio de cola del Worker no está disponible.");
        }

        var ids = request.Ids?.ToArray() ?? Array.Empty<Guid>();
        if (ids.Length == 0)
        {
            throw new InvalidOperationException("Debe seleccionar al menos una tarea de acceso.");
        }
        if (ids.Any(id => id == Guid.Empty))
        {
            throw new InvalidOperationException("Todas las tareas seleccionadas deben tener un identificador público válido.");
        }
        if (ids.Distinct().Count() != ids.Length)
        {
            throw new InvalidOperationException("La selección contiene tareas repetidas.");
        }
        if (ids.Length > 200)
        {
            throw new InvalidOperationException("Sólo se pueden aplicar hasta 200 tareas por lote.");
        }

        return await SataxisEfTransaction.ExecuteAsync(
            _db,
            async ct =>
            {
                var permissions = await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, ct);
                if (!permissions.DispatchAccess && !permissions.RetryAccessDispatch)
                    throw new UnauthorizedAccessException("No tiene permiso para despachar tareas de acceso.");
                var mode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
                var operationReason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, mode);
                var tasks = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                    .Where(task => !task.IsDeleted && ids.Contains(task.PublicId))
                    .ToListAsync(ct);
                if (tasks.Count != ids.Length)
                {
                    throw new InvalidOperationException(
                        "Una o más tareas seleccionadas no existen o fueron eliminadas. No se aplicó ninguna tarea.");
                }

                var tasksByPublicId = tasks.ToDictionary(task => task.PublicId);
                var candidates = new List<AccessRemediationQueueCandidate>(ids.Length);
                foreach (var id in ids)
                {
                    var task = tasksByPublicId[id];
                    try
                    {
                        candidates.Add(await ValidateQueueCandidateAsync(task, operationReason, permissions, ct));
                    }
                    catch (InvalidOperationException exception)
                    {
                        throw new InvalidOperationException(
                            $"La tarea {task.TaskNumber} no puede aplicarse: {exception.Message}", exception);
                    }
                }

                var queuedItems = new List<ExecutionQueueItemDto>(candidates.Count);
                foreach (var candidate in candidates)
                {
                    queuedItems.Add(await EnqueueValidatedCandidateAsync(candidate, mode == OperationReasonMode.Required, ct));
                }

                return new AccessRemediationBulkQueueResultDto(queuedItems.Count, queuedItems);
            },
            cancellationToken,
            IsolationLevel.Serializable);
    }

    private async Task EnsureRequesterCanDecideAsync(
        AccessRemediationTask task,
        CancellationToken cancellationToken
    )
    {
        if (!_currentSysUser.SysUserId.HasValue)
        {
            throw new InvalidOperationException("No se pudo identificar al Usuario del Sistema que decide la tarea.");
        }
        var requester = await AccessRemediationRequesterResolver.ForTaskAsync(_db, task, cancellationToken);
        if (!requester.HasValue || requester.Value != _currentSysUser.SysUserId.Value)
        {
            return;
        }

        if (!task.AllowRequesterSelfApproval)
        {
            throw new InvalidOperationException("La persona solicitante no puede aprobar ni rechazar su propia solicitud.");
        }
    }

    private Task<long?> ResolvePublicTaskIdAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return PublicEntityIdResolver.ResolveIdAsync<AccessRemediationTask>(_db, id, cancellationToken);
    }

    public async Task<AccessRemediationTask?> AssignByInternalIdAsync(
        long id,
        long responsibleSysUserId,
        CancellationToken cancellationToken = default
    ) => await AssignByInternalIdAsync(id, responsibleSysUserId, null, cancellationToken);

    private Task<AccessRemediationTask?> AssignByInternalIdAsync(long id, long responsibleSysUserId,
        string? operationReason, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync<AccessRemediationTask?>(_db, async ct =>
    {
        var task = await ResolveTaskAsync(id, ct);
        if (task is null)
        {
            return null;
        }
        EnsureStatus(task, "asignar responsable", AccessRemediationStatuses.Created, AccessRemediationStatuses.PendingApproval, AccessRemediationStatuses.Approved);
        await RequireNoActiveProcessingAsync(task, ct);
        if (responsibleSysUserId <= 0 || !await _db.SysUsers.AsNoTracking().AnyAsync(x => x.Id == responsibleSysUserId && !x.IsDeleted && x.IsActive, ct))
        {
            throw new InvalidOperationException("Debe seleccionar un Usuario del Sistema activo como responsable.");
        }
        var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonMode);
        var previousResponsibleSysUserId = task.ResponsibleSysUserId;
        task.ResponsibleSysUserId = responsibleSysUserId;
        task.Status = task.ApprovalCount >= task.RequiredApprovalCount
            ? AccessRemediationStatuses.Approved
            : AccessRemediationStatuses.PendingApproval;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteCapturedOperationReasonAsync("RemediationResponsibleAssigned", nameof(AccessRemediationTask), task.PublicId,
            oldValues: new { ResponsibleSysUserId = previousResponsibleSysUserId },
            newValues: new { task.ResponsibleSysUserId, task.Status }, justification: reason ?? string.Empty,
            required: reasonMode == OperationReasonMode.Required, cancellationToken: ct,
            module: "Gobierno de acceso", category: "Tareas pendientes");
        return task;
    }, cancellationToken, IsolationLevel.Serializable);

    public async Task<AccessRemediationTask?> ApproveByInternalIdAsync(
        long id,
        string comment,
        CancellationToken cancellationToken = default,
        Guid? workflowId = null,
        int? expectedLevel = null,
        Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null
    )
    {
        var task = await ResolveTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return null;
        }
        EnsureStatus(task, "aprobar", AccessRemediationStatuses.Created, AccessRemediationStatuses.PendingApproval);
        await RequireNoActiveProcessingAsync(task, cancellationToken);
        if (!_currentSysUser.SysUserPublicId.HasValue)
        {
            throw new InvalidOperationException("No se pudo identificar al Usuario del Sistema que aprueba la tarea.");
        }
        await EnsureRequesterCanDecideAsync(task, cancellationToken);

        var normalizedComment = comment.Trim();
        if (task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification))
        {
            throw new InvalidOperationException("Primero debe registrarse el Motivo de la operación; el comentario de aprobación es independiente.");
        }

        var approverSysUserId = await _db.SysUsers.AsNoTracking()
            .Where(user => !user.IsDeleted
                           && user.IsActive
                           && user.PublicId == _currentSysUser.SysUserPublicId.Value)
            .Select(user => (long?)user.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!approverSysUserId.HasValue)
        {
            throw new InvalidOperationException("El Usuario del Sistema que intenta aprobar no está activo.");
        }

        var workflow = await new ApprovalWorkflowService(_db, _currentSysUser).DecideAsync("Access", task.PublicId, _currentSysUser, true, normalizedComment, cancellationToken, workflowId, expectedLevel, obligationId, cycleId, rowVersion);

        var alreadyApproved = workflow.Resolution is null && await _db.AccessRemediationApprovals.IgnoreQueryFilters()
            .AnyAsync(approval => !approval.IsDeleted
                                  && approval.AccessRemediationTaskId == task.Id
                                  && approval.ApproverSysUserId == approverSysUserId.Value, cancellationToken);
        if (!alreadyApproved)
        {
            _db.AccessRemediationApprovals.Add(new AccessRemediationApproval
            {
                AccessRemediationTaskId = task.Id,
                ApproverSysUserId = approverSysUserId.Value,
                ObligationId = obligationId,
                CycleId = workflow.ReportCycleId,
                Comment = normalizedComment,
                ApprovedAt = DateTimeOffset.UtcNow
            });
        }

        var storedApprovalCount = await _db.AccessRemediationApprovals.IgnoreQueryFilters()
            .CountAsync(approval => !approval.IsDeleted && approval.AccessRemediationTaskId == task.Id, cancellationToken);
        task.ApprovalCount = storedApprovalCount + (alreadyApproved ? 0 : 1);
        task.Status = workflow.Status == "Approved"
            ? AccessRemediationStatuses.Approved
            : AccessRemediationStatuses.PendingApproval;
        task.Comment = string.IsNullOrWhiteSpace(normalizedComment)
            ? task.Comment
            : string.IsNullOrWhiteSpace(task.Comment) ? normalizedComment : $"{task.Comment}\n{normalizedComment}";
        await SaveApprovalChangesAsync(cancellationToken);
        await _audit.WriteAsync(
            "RemediationApprovalRegistered",
            nameof(AccessRemediationTask),
            task.PublicId,
            newValues: new { task.ApprovalCount, task.RequiredApprovalCount, approverSysUserId },
            justification: comment,
            cancellationToken: cancellationToken);
        await _automaticRemediation.TryQueueAsync(
            task,
            "AccessRemediationTaskApproval",
            cancellationToken,
            shouldResolveUndecided: true);
        return task;
    }

    private async Task SaveApprovalChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.GetBaseException() is SqlException sql
            && sql.Errors.Cast<SqlError>().Any(IsDuplicateApproval))
        {
            // SQL Server puede detectar la decisión duplicada antes de verificar RowVersion.
            throw new DbUpdateConcurrencyException("El estado de la aprobación cambió. Actualice la solicitud antes de decidir.", error);
        }
    }

    private static bool IsDuplicateApproval(SqlError error) => (error.Number is 2601 or 2627)
        && (error.Message.Contains("'IX_AccessRemediationApproval_AccessRemediationTaskId_ObligationId'", StringComparison.Ordinal)
            || error.Message.Contains("'IX_AccessRemediationApproval_AccessRemediationTaskId_ApproverSysUserId'", StringComparison.Ordinal)
            || error.Message.Contains("'IX_ApprovalWorkflowDecision_ApprovalWorkflowId_ObligationId'", StringComparison.Ordinal)
            || error.Message.Contains("'IX_ApprovalWorkflowDecision_ApprovalWorkflowId_Level'", StringComparison.Ordinal)
            || error.Message.Contains("'IX_ApprovalWorkflowDecision_ApprovalWorkflowId_SysUserId'", StringComparison.Ordinal));

    public async Task<AccessRemediationTask?> RejectByInternalIdAsync(
        long id,
        string comment,
        CancellationToken cancellationToken = default,
        Guid? workflowId = null,
        int? expectedLevel = null,
        Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null
    )
    {
        var task = await ResolveTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return null;
        }
        EnsureStatus(task, "rechazar", AccessRemediationStatuses.Created, AccessRemediationStatuses.PendingApproval);
        await RequireNoActiveProcessingAsync(task, cancellationToken);
        if (string.IsNullOrWhiteSpace(comment))
        {
            throw new InvalidOperationException("Debe indicar el motivo del rechazo.");
        }
        await EnsureRequesterCanDecideAsync(task, cancellationToken);
        await new ApprovalWorkflowService(_db, _currentSysUser).DecideAsync("Access", task.PublicId, _currentSysUser, false, comment, cancellationToken, workflowId, expectedLevel, obligationId, cycleId, rowVersion);
        return await ChangeAsync(task, AccessRemediationStatuses.Rejected, comment.Trim(), cancellationToken);
    }

    public async Task<AccessRemediationTask?> ReopenByInternalIdAsync(
        long id,
        string comment,
        CancellationToken cancellationToken = default
    )
    {
        var task = await ResolveTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return null;
        }
        EnsureStatus(task, "reabrir", AccessRemediationStatuses.Rejected, AccessRemediationStatuses.Cancelled);
        await RequireNoActiveProcessingAsync(task, cancellationToken);
        if (string.IsNullOrWhiteSpace(comment))
        {
            throw new InvalidOperationException("Debe indicar el motivo de la reapertura.");
        }
        await ChangeAsync(task, AccessRemediationStatuses.Created, comment.Trim(), cancellationToken);
        await _automaticRemediation.TryQueueAsync(task, "AccessRemediationTaskReopened", cancellationToken,
            shouldResolveUndecided: true);
        return task;
    }

public async Task<AccessRemediationTask?> RegisterExceptionByInternalIdAsync(
        long id,
        AccessRemediationExceptionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync<AccessRemediationTask?>(_db, async ct =>
        {
            var reason = request.Justification?.Trim() ?? string.Empty;
            if (reason.Length < 10)
            {
                throw new ArgumentException("La excepción requiere una justificación de al menos 10 caracteres.", nameof(request));
            }

            var task = await ResolveTaskAsync(id, ct);
            if (task is null)
            {
                return null;
            }
            EnsureStatus(task, "registrar una excepción", AccessRemediationStatuses.Created, AccessRemediationStatuses.PendingApproval, AccessRemediationStatuses.Approved, AccessRemediationStatuses.Failed);
            await RequireNoActiveProcessingAsync(task, ct);
            await new AccessPolicyExceptionImpactService(_db).ValidateRemediationsAsync([task], ct);
            if (!task.AccessDeviationId.HasValue && !task.CertificationItemId.HasValue)
            {
                throw new InvalidOperationException("Sólo puede registrarse una excepción sobre una tarea originada por un desvío o una certificación.");
            }
            var now = DateTimeOffset.UtcNow;
            var expiresAt = request.ExpiresAt ?? now.AddDays(30);
            if (expiresAt <= now)
            {
                throw new ArgumentException("La fecha de vencimiento de la excepción debe ser futura.", nameof(request));
            }

            var existing = await _db.AccessPolicyExceptions
                .FirstOrDefaultAsync(x => !x.IsDeleted
                                          && x.Status == "Active"
                                          && x.ApprovedBySysUserId.HasValue
                                          && x.ExpiresAt > now
                                          && x.CertificationItemId == task.CertificationItemId
                                          && x.AccessDeviationId == task.AccessDeviationId, ct);
            var proposal = new AccessPolicyException
            {
                CertificationCampaignId = task.CertificationCampaignId,
                CertificationItemId = task.CertificationItemId,
                AccessDeviationId = task.AccessDeviationId,
                Justification = reason,
                ExpiresAt = expiresAt,
                ApprovedBySysUserId = null,
                Status = "PendingApproval",
                RowVersion = existing?.RowVersion ?? []
            };
            var changeTasks = _changeTasks ?? new AccessChangeTaskApplicationService(_db, _currentSysUser);
            var lifecycle = new AccessPolicyExceptionLifecycleService(_db, changeTasks, _audit);
            var requested = await lifecycle.RequestChangeAsync(
                existing?.PublicId,
                proposal,
                new AccessPolicyExceptionChangeContext(
                    "AccessRemediationTask",
                    [task.Id],
                    task.AccessDeviationId.HasValue ? [task.AccessDeviationId.Value] : [],
                    $"EXC-{task.TaskNumber}-{now:yyyyMMddHHmmss}"),
                ct);
            if ((int)requested.Status >= 400)
            {
                throw new InvalidOperationException(ReadUseCaseMessage(
                    requested.Value,
                    "No se pudo registrar la solicitud gobernada de excepción temporal."));
            }
            await _audit.WriteCapturedOperationReasonAsync(
                "RemediationExceptionRequested",
                nameof(AccessRemediationTask),
                task.PublicId,
                newValues: new { task.TaskNumber, ExpiresAt = expiresAt, ExceptionRequest = requested.Value },
                justification: reason,
                required: true,
                cancellationToken: ct,
                module: "RMD",
                category: "Remediacion",
                severity: "I",
                eventType: "ExceptionRequested");
            return task;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<IReadOnlyList<AccessRemediationOperationalRow>> ListOperationalAsync(
        AccessRemediationOperationalFilter filter,
        CancellationToken cancellationToken = default
    )
    {
        var query = await BuildOperationalQueryAsync(filter, cancellationToken);
        var tasks = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Take(Math.Clamp(filter.Take, 1, 5000)).ToListAsync(cancellationToken);
        return await ProjectOperationalRowsAsync(tasks, includeQueueCapabilities: true, cancellationToken);
    }

    public async Task<AccessRemediationOperationalRow?> GetOperationalAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var tasks = await _db.AccessRemediationTasks.AsNoTracking()
            .Where(x => !x.IsDeleted && x.PublicId == id).ToListAsync(cancellationToken);
        var row = (await ProjectOperationalRowsAsync(tasks, includeQueueCapabilities: true, cancellationToken)).SingleOrDefault();
        if (row is null) return null;
        var workflow = await _db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(
            x => x.SourceType == "Access" && x.SourceId == id && x.IsCurrent, cancellationToken);
        var userId = _currentSysUser is null ? null : _currentSysUser.SysUserId ?? await _db.SysUsers.AsNoTracking()
            .Where(x => x.PublicId == _currentSysUser.SysUserPublicId).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancellationToken);
        var changeContext = await NotificationContextQuery.ForAccessAsync(_db, tasks.Single(), cancellationToken,
            await new NotificationAccessPolicy(_db, _currentSysUser).RolesAsync(userId ?? 0, cancellationToken), includeTaskActors: true);
        var actorIds = row.Approvals.Select(x => x.ApproverSysUserId)
            .Append(row.ResponsibleSysUserId ?? Guid.Empty).Where(id => id != Guid.Empty);
        var actors = (await ReportUserPresentation.ReadAsync(_db, publicIds: actorIds, ct: cancellationToken))
            .ToDictionary(x => x.Id);
        var responsible = actors.GetValueOrDefault(row.ResponsibleSysUserId ?? Guid.Empty);
        return row with
        {
            ChangeContext = changeContext,
            ResponsiblePersonName = responsible?.PersonName,
            ResponsibleAccountDisplayName = responsible?.AccountDisplayName,
            Approvals = row.Approvals.Select(approval =>
            {
                var approver = actors.GetValueOrDefault(approval.ApproverSysUserId);
                return approval with
                {
                    ApproverPersonName = approver?.PersonName,
                    ApproverAccountDisplayName = approver?.AccountDisplayName,
                };
            }).ToArray(),
            OperationReasonInitiator = row.OperationReasonInitiator ?? changeContext.OperationReasonInitiator,
            OperationReasonAuthor = row.OperationReasonAuthor ?? changeContext.OperationReasonAuthor,
            ApprovalFlow = workflow is null ? null : await ApprovalFlowQuery.ReadAsync(_db, workflow, userId ?? 0, cancellationToken),
            PreviousApprovalCycles = await ApprovalFlowQuery.ReadPreviousCyclesAsync(_db, "Access", id, cancellationToken),
        };
    }

    public async Task<AccessRemediationOperationalPage> ListOperationalPageAsync(
        AccessRemediationOperationalFilter filter, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = await BuildOperationalQueryAsync(filter, cancellationToken);
        var counts = await query.GroupBy(_ => 1).Select(group => new
        {
            Total = group.Count(),
            Pending = group.Count(x => x.Status == AccessRemediationStatuses.Created || x.Status == AccessRemediationStatuses.PendingApproval),
            Approved = group.Count(x => x.Status == AccessRemediationStatuses.Approved),
            Scheduled = group.Count(x => x.Status == AccessRemediationStatuses.PendingExecution || x.Status == AccessRemediationStatuses.Running
                || x.Status == AccessRemediationStatuses.Executed || x.Status == AccessRemediationStatuses.VerificationPending),
            Failed = group.Count(x => x.Status == AccessRemediationStatuses.Failed),
            Verified = group.Count(x => x.Status == AccessRemediationStatuses.Verified)
        }).SingleOrDefaultAsync(cancellationToken);
        var total = counts?.Total ?? 0;
        pageSize = Math.Clamp(pageSize, 1, 250);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
        var persons = from task in query
            join item in _db.CertificationItems.AsNoTracking().Where(item => !item.IsDeleted)
                on task.CertificationItemId equals (long?)item.Id into sourceItems
            from item in sourceItems.DefaultIfEmpty()
            select task.PersonId ?? (item == null ? null : item.PersonId);
        var totals = new AccessRemediationOperationalTotals(
            await persons.Where(x => x.HasValue).Distinct().CountAsync(cancellationToken),
            counts?.Pending ?? 0, counts?.Approved ?? 0, counts?.Scheduled ?? 0, counts?.Failed ?? 0, counts?.Verified ?? 0);
        var descending = string.Equals(filter.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var ordered = filter.SortBy?.ToLowerInvariant() switch
        {
            "createdat" => descending
                ? query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
            "duedate" => descending
                ? query.OrderBy(x => x.DueDate == null).ThenByDescending(x => x.DueDate).ThenBy(x => x.Id)
                : query.OrderBy(x => x.DueDate == null).ThenBy(x => x.DueDate).ThenBy(x => x.Id),
            "executedat" => descending
                ? query.OrderBy(x => x.ExecutedAt == null).ThenByDescending(x => x.ExecutedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.ExecutedAt == null).ThenBy(x => x.ExecutedAt).ThenBy(x => x.Id),
            "verifiedat" => descending
                ? query.OrderBy(x => x.VerifiedAt == null).ThenByDescending(x => x.VerifiedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.VerifiedAt == null).ThenBy(x => x.VerifiedAt).ThenBy(x => x.Id),
            _ => query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
        };
        IQueryable<AccessRemediationTask> sortedQuery = ordered;
        if (filter.SortBy?.ToLowerInvariant() is "personaccount" or "person")
        {
            // Mismas fuentes y nombres visibles que ProjectOperationalRowsAsync, incluidos los ítems de certificación.
            var namedRows = from task in query
                join item in _db.CertificationItems on task.CertificationItemId equals (long?)item.Id into sourceItems
                from item in sourceItems.DefaultIfEmpty()
                join person in _db.Persons on (task.PersonId ?? (item == null ? null : item.PersonId)) equals (long?)person.Id into people
                from person in people.DefaultIfEmpty()
                join account in _db.Accounts on (task.AccountId ?? (item == null ? null : item.AccountId)) equals (long?)account.Id into accounts
                from account in accounts.DefaultIfEmpty()
                select new { Task = task, PersonName = person == null ? "" : (person.FirstName + " " + person.LastName).Trim(),
                    AccountName = account == null ? "" : account.Username };
            sortedQuery = (descending
                ? namedRows.OrderBy(x => x.PersonName == "").ThenByDescending(x => x.PersonName)
                    .ThenBy(x => x.AccountName == "").ThenByDescending(x => x.AccountName).ThenBy(x => x.Task.Id)
                : namedRows.OrderBy(x => x.PersonName == "").ThenBy(x => x.PersonName)
                    .ThenBy(x => x.AccountName == "").ThenBy(x => x.AccountName).ThenBy(x => x.Task.Id))
                .Select(x => x.Task);
        }
        if (filter.SortBy?.ToLowerInvariant() is "applicationaccess" or "application")
        {
            var names = from task in query
                join item in _db.CertificationItems on task.CertificationItemId equals (long?)item.Id into sourceItems
                from item in sourceItems.DefaultIfEmpty()
                join application in _db.BusinessApplications on (task.BusinessApplicationId ?? (item == null ? null : item.BusinessApplicationId)) equals (long?)application.Id into applications
                from application in applications.DefaultIfEmpty()
                join permission in _db.TechnicalPermissions on (task.TechnicalPermissionId ?? (item == null ? null : item.TechnicalPermissionId)) equals (long?)permission.Id into permissions
                from permission in permissions.DefaultIfEmpty()
                join role in _db.TechnicalRoles on (task.TechnicalRoleId ?? (item == null ? null : item.TechnicalRoleId)) equals (long?)role.Id into roles
                from role in roles.DefaultIfEmpty()
                select new { Task = task, ApplicationName = application == null ? "" : application.Name,
                    PermissionName = permission == null ? "" : permission.Name, RoleName = role == null ? "" : role.Name };
            var namedRows = names.Select(row => new { row.Task, row.ApplicationName, AccessName = row.PermissionName != "" ? row.PermissionName : row.RoleName });
            sortedQuery = (descending
                ? namedRows.OrderBy(x => x.ApplicationName == "").ThenByDescending(x => x.ApplicationName)
                    .ThenBy(x => x.AccessName == "").ThenByDescending(x => x.AccessName).ThenBy(x => x.Task.Id)
                : namedRows.OrderBy(x => x.ApplicationName == "").ThenBy(x => x.ApplicationName)
                    .ThenBy(x => x.AccessName == "").ThenBy(x => x.AccessName).ThenBy(x => x.Task.Id))
                .Select(x => x.Task);
        }
        if (string.Equals(filter.SortBy, "remediationType", StringComparison.OrdinalIgnoreCase))
        {
            sortedQuery = (descending
                ? query.OrderBy(x => x.RemediationType == null || x.RemediationType == "")
                    .ThenByDescending(AccessTaskOperationLabels.AccessSortLabel).ThenBy(x => x.Id)
                : query.OrderBy(x => x.RemediationType == null || x.RemediationType == "")
                    .ThenBy(AccessTaskOperationLabels.AccessSortLabel).ThenBy(x => x.Id));
        }
        if (string.Equals(filter.SortBy, "status", StringComparison.OrdinalIgnoreCase))
        {
            var namedRows = query.Select(task => new
            {
                Task = task,
                Label = task.Status == "Created" ? "Solicitada"
                    : task.Status == "PendingApproval" ? "Pendiente de aprobación"
                    : task.Status == "Approved" ? "Aprobada"
                    : task.Status == "PendingExecution" ? "Pendiente de ejecución"
                    : task.Status == "Queued" ? "En cola"
                    : task.Status == "Scheduled" ? "Programada"
                    : task.Status == "Paused" ? "En pausa"
                    : task.Status == "Retry" ? "En reintento"
                    : task.Status == "Completed" ? "Finalizada"
                    : task.Status == "Running" ? "En ejecución"
                    : task.Status == "Executed" ? "Ejecutada"
                    : task.Status == "VerificationPending" ? "Pendiente de verificación"
                    : task.Status == "Verified" ? "Verificada"
                    : task.Status == "Closed" ? "Cerrada"
                    : task.Status == "Failed" ? "Fallida"
                    : task.Status == "Cancelled" ? "Cancelada"
                    : task.Status == "Rejected" ? "Rechazada"
                    : task.Status == "Deleted" ? "Eliminada"
                    : task.Status
            });
            sortedQuery = (descending
                ? namedRows.OrderBy(x => x.Task.Status == null || x.Task.Status == "").ThenByDescending(x => x.Label).ThenBy(x => x.Task.Id)
                : namedRows.OrderBy(x => x.Task.Status == null || x.Task.Status == "").ThenBy(x => x.Label).ThenBy(x => x.Task.Id))
                .Select(x => x.Task);
        }
        if (string.Equals(filter.SortBy, "executionProgressPercent", StringComparison.OrdinalIgnoreCase))
        {
            var latest = AccessRemediationProcessingQuery.AllTasks(_db)
                .Where(item => item.JobType != ExecutionQueueTypes.AccessRemediationObservation)
                .GroupBy(item => item.EntityId).Select(group => new { TaskId = group.Key, Id = group.Max(item => item.Id) });
            var progressRows = from task in query
                join last in latest on (long?)task.Id equals last.TaskId into latestItems
                from last in latestItems.DefaultIfEmpty()
                join execution in ExecutionQueueDependencyQuery.ReadCommitted(_db) on last.Id equals execution.Id into executions
                from execution in executions.DefaultIfEmpty()
                select new { Task = task, Progress = execution == null ? 0 : execution.ProgressPercent };
            sortedQuery = (descending ? progressRows.OrderByDescending(row => row.Progress).ThenBy(row => row.Task.Id)
                : progressRows.OrderBy(row => row.Progress).ThenBy(row => row.Task.Id)).Select(row => row.Task);
        }
        var pageIds = await sortedQuery.Skip((page - 1) * pageSize).Take(pageSize).Select(task => task.Id).ToArrayAsync(cancellationToken);
        var pageTasks = await _db.AccessRemediationTasks.AsNoTracking().Where(task => pageIds.Contains(task.Id))
            .ToDictionaryAsync(task => task.Id, cancellationToken);
        var tasks = pageIds.Where(pageTasks.ContainsKey).Select(id => pageTasks[id]).ToArray();
        return new AccessRemediationOperationalPage(
            await ProjectOperationalRowsAsync(tasks, includeQueueCapabilities: true, cancellationToken),
            total,
            page,
            pageSize,
            totals);
    }

    private async Task<IQueryable<AccessRemediationTask>> BuildOperationalQueryAsync(
        AccessRemediationOperationalFilter filter, CancellationToken cancellationToken)
    {
        var query = _db.AccessRemediationTasks.AsNoTracking().Where(x => !x.IsDeleted);
        if (filter.AccessDeviationId.HasValue)
        {
            var deviationPublicId = filter.AccessDeviationId.Value;
            var deviation = await _db.AccessDeviations.AsNoTracking()
                .SingleOrDefaultAsync(d => d.PublicId == deviationPublicId && !d.IsDeleted, cancellationToken);
            query = deviation is null ? query.Where(_ => false)
                : AccessDeviationRemediationQuery.Related(_db, deviation, deviation.CertificationItemId).AsNoTracking();
        }
        if (filter.From.HasValue)
        {
            query = query.Where(x => x.CreatedAt >= filter.From.Value);
        }
        if (filter.To.HasValue)
        {
            query = query.Where(x => x.CreatedAt <= filter.To.Value);
        }

        var statuses = (filter.Status ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (statuses.Length > 0)
        {
            var activeQueueStatuses = new[] { "Queued", "Scheduled", "Running", "Retry", "Paused" };
            var requestedQueueStatuses = statuses.Intersect(activeQueueStatuses).ToArray();
            var requestedBusinessStatuses = statuses.Except(activeQueueStatuses).ToArray();

            query = query.Where(task =>
                requestedQueueStatuses.Contains(
                    _db.ExecutionQueueItems.AsNoTracking()
                        .Where(item => !item.IsDeleted
                                       && item.JobType == ExecutionQueueTypes.AccessRemediationExecution
                                       && item.EntityType == nameof(AccessRemediationTask)
                                       && item.EntityId == task.Id)
                        .OrderByDescending(item => item.Id)
                        .Select(item => item.Status)
                        .FirstOrDefault()!)
                || (requestedBusinessStatuses.Contains(task.Status)
                    && !activeQueueStatuses.Contains(
                        _db.ExecutionQueueItems.AsNoTracking()
                            .Where(item => !item.IsDeleted
                                           && item.JobType == ExecutionQueueTypes.AccessRemediationExecution
                                           && item.EntityType == nameof(AccessRemediationTask)
                                           && item.EntityId == task.Id)
                            .OrderByDescending(item => item.Id)
                            .Select(item => item.Status)
                            .FirstOrDefault()!)));
        }

        if (!string.IsNullOrWhiteSpace(filter.RemediationType))
        {
            var trimmedType = filter.RemediationType.Trim();
            query = query.Where(x => x.RemediationType == trimmedType);
        }

        if (filter.PersonId.HasValue)
        {
            var personGuid = filter.PersonId.Value;
            query = query.Where(x => x.PersonId.HasValue && _db.Persons.Any(p => !p.IsDeleted && p.Id == x.PersonId.Value && p.PublicId == personGuid));
        }

        var search = filter.Search?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var publicIdSearch = Guid.TryParse(search, out var publicId);
            if (_db.Database.IsSqlServer())
            {
                query = query.Where(x =>
                    (publicIdSearch && x.PublicId == publicId)
                    || EF.Functions.Collate(x.TaskNumber, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.RemediationType, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.RecommendedAction, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.Status, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.ResultSummary, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.ErrorMessage, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || (x.CertificationCampaignId.HasValue && _db.CertificationCampaigns.IgnoreQueryFilters().Any(campaign =>
                        campaign.Id == x.CertificationCampaignId.Value
                        && (EF.Functions.Collate(campaign.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(campaign.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || (publicIdSearch && campaign.PublicId == publicId))))
                    || (x.PersonId.HasValue && _db.Persons.Any(person =>
                        !person.IsDeleted
                        && person.Id == x.PersonId.Value
                        && (EF.Functions.Collate(person.FirstName, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(person.LastName, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(person.FirstName + " " + person.LastName, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(person.LastName + " " + person.FirstName, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search))))
                    || (x.AccountId.HasValue && _db.Accounts.Any(account =>
                        !account.IsDeleted
                        && account.Id == x.AccountId.Value
                        && EF.Functions.Collate(account.Username, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)))
                    || (x.BusinessApplicationId.HasValue && _db.BusinessApplications.Any(application =>
                        !application.IsDeleted
                        && application.Id == x.BusinessApplicationId.Value
                        && (EF.Functions.Collate(application.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(application.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search))))
                    || (x.TechnicalRoleId.HasValue && _db.TechnicalRoles.Any(role =>
                        !role.IsDeleted
                        && role.Id == x.TechnicalRoleId.Value
                        && (EF.Functions.Collate(role.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(role.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search))))
                    || (x.TechnicalPermissionId.HasValue && _db.TechnicalPermissions.Any(permission =>
                        !permission.IsDeleted
                        && permission.Id == x.TechnicalPermissionId.Value
                        && (EF.Functions.Collate(permission.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(permission.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)))));
            }
            else
            {
                query = query.Where(x =>
                    (publicIdSearch && x.PublicId == publicId)
                    || x.TaskNumber.Contains(search)
                    || x.RemediationType.Contains(search)
                    || x.RecommendedAction.Contains(search)
                    || x.Status.Contains(search)
                    || x.ResultSummary.Contains(search)
                    || x.ErrorMessage.Contains(search)
                    || (x.CertificationCampaignId.HasValue && _db.CertificationCampaigns.IgnoreQueryFilters().Any(campaign =>
                        campaign.Id == x.CertificationCampaignId.Value
                        && (campaign.Name.Contains(search) || campaign.Code.Contains(search)
                            || (publicIdSearch && campaign.PublicId == publicId))))
                    || (x.PersonId.HasValue && _db.Persons.Any(person =>
                        !person.IsDeleted && person.Id == x.PersonId.Value
                        && (person.FirstName.Contains(search) || person.LastName.Contains(search)
                            || (person.FirstName + " " + person.LastName).Contains(search)
                            || (person.LastName + " " + person.FirstName).Contains(search))))
                    || (x.AccountId.HasValue && _db.Accounts.Any(account =>
                        !account.IsDeleted && account.Id == x.AccountId.Value && account.Username.Contains(search)))
                    || (x.BusinessApplicationId.HasValue && _db.BusinessApplications.Any(application =>
                        !application.IsDeleted && application.Id == x.BusinessApplicationId.Value
                        && (application.Code.Contains(search) || application.Name.Contains(search))))
                    || (x.TechnicalRoleId.HasValue && _db.TechnicalRoles.Any(role =>
                        !role.IsDeleted && role.Id == x.TechnicalRoleId.Value
                        && (role.Code.Contains(search) || role.Name.Contains(search))))
                    || (x.TechnicalPermissionId.HasValue && _db.TechnicalPermissions.Any(permission =>
                        !permission.IsDeleted && permission.Id == x.TechnicalPermissionId.Value
                        && (permission.Code.Contains(search) || permission.Name.Contains(search)))));
            }
        }

        long? campaignInternalId = null;
        if (filter.CertificationCampaignId.HasValue)
        {
            campaignInternalId = await PublicEntityIdResolver.ResolveHistoricalCampaignIdAsync(
                _db,
                filter.CertificationCampaignId,
                cancellationToken
            );

            if (!campaignInternalId.HasValue)
            {
                return query.Where(x => false);
            }

            query = query.Where(x => x.CertificationCampaignId == campaignInternalId.Value);
        }

        long? runInternalId = null;
        if (filter.RunId.HasValue)
        {
            runInternalId = await PublicEntityIdResolver.ResolveIdAsync<CertificationCampaignRun>(
                _db,
                filter.RunId,
                cancellationToken
            );

            if (!runInternalId.HasValue)
            {
                return query.Where(x => false);
            }

            var runItemIds = _db.CertificationItems.AsNoTracking()
                .Where(x => !x.IsDeleted && x.CertificationCampaignRunId == runInternalId.Value)
                .Select(x => x.Id);
            query = query.Where(x => x.CertificationItemId.HasValue && runItemIds.Contains(x.CertificationItemId.Value));
        }

        return query;
    }

    private async Task<IReadOnlyList<AccessRemediationOperationalRow>> ProjectOperationalRowsAsync(
        IReadOnlyList<AccessRemediationTask> tasks,
        bool includeQueueCapabilities,
        CancellationToken cancellationToken)
    {
        if (tasks.Count == 0)
        {
            return Array.Empty<AccessRemediationOperationalRow>();
        }

        var actionPermissions = await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, cancellationToken);
        var taskIds = tasks.Select(x => x.Id).ToArray();
        var sapAttempts = await _db.Set<SapRoleWriteAttempt>().AsNoTracking()
            .Where(x => taskIds.Contains(x.AccessRemediationTaskId)).ToDictionaryAsync(x => x.AccessRemediationTaskId, cancellationToken);
        var approvalEntities = await _db.AccessRemediationApprovals.AsNoTracking()
            .Where(x => !x.IsDeleted && taskIds.Contains(x.AccessRemediationTaskId))
            .OrderBy(x => x.ApprovedAt)
            .ToListAsync(cancellationToken);
        var sysUserIds = tasks.Where(x => x.ResponsibleSysUserId.HasValue).Select(x => x.ResponsibleSysUserId!.Value)
            .Concat(approvalEntities.Select(x => x.ApproverSysUserId)).Distinct().ToArray();
        var sysUsers = await _db.SysUsers.AsNoTracking().Where(x => sysUserIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Username }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var approvalsByTask = approvalEntities.GroupBy(x => x.AccessRemediationTaskId).ToDictionary(
            group => group.Key,
            group => (IReadOnlyList<AccessRemediationApprovalOperationalRow>)group.Select(approval =>
            {
                sysUsers.TryGetValue(approval.ApproverSysUserId, out var approver);
                return new AccessRemediationApprovalOperationalRow(
                    approver?.PublicId ?? Guid.Empty,
                    approver?.Username ?? "Usuario no disponible",
                    approval.Comment,
                    approval.ApprovedAt);
            }).ToArray());
        var executionQueueItems = await AccessRemediationProcessingQuery.ForTasks(_db, taskIds).AsNoTracking()
            .OrderByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        var latestExecutionByTask = executionQueueItems.Where(x => x.JobType != ExecutionQueueTypes.AccessRemediationObservation)
            .GroupBy(x => x.EntityId!.Value).ToDictionary(x => x.Key, x => x.First());
        var closedExecutionIds = latestExecutionByTask.Values.Where(item => item.ResultJson.Contains(AdministrativeClosureMetadata.PropertyName,
            StringComparison.Ordinal)).Select(item => item.Id).ToArray();
        var closedExecutions = (await GovernedOperationSummaryQuery.ForTasksAsync(_db, closedExecutionIds, false, cancellationToken))
            .Where(snapshot => snapshot.Summary.AdministrativeClosure is not null)
            .ToDictionary(snapshot => snapshot.Task.Id, snapshot => snapshot.Summary.AdministrativeClosure);
        var latestObservationByTask = executionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.AccessRemediationObservation)
            .GroupBy(x => x.EntityId!.Value).ToDictionary(x => x.Key, x => x.First());
        var activeTaskIds = executionQueueItems.Where(IsActiveProcessing).Select(x => x.EntityId!.Value).ToHashSet();
        var writeHistoryTaskIds = (await ExecutionQueueDependencyQuery.ReadCommittedForEntities(_db,
                nameof(AccessRemediationTask), taskIds).IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue && taskIds.Contains(x.EntityId.Value)
                && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || x.JobType == ExecutionQueueTypes.GrantPermission || x.JobType == ExecutionQueueTypes.RevokePermission))
            .Select(x => x.EntityId!.Value).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var executedTaskIds = executionQueueItems.Where(x => x.StartedAt.HasValue || x.Attempts > 0).Select(x => x.EntityId!.Value).ToHashSet();
        var observationTargets = await AccessRemediationObservationTarget.ValidateAsync(_db,
            tasks.Where(x => x.Status == AccessRemediationStatuses.Failed && !x.IsDryRunOnly && !activeTaskIds.Contains(x.Id)).ToArray(), cancellationToken);

        var campaignIds = tasks.Where(x => x.CertificationCampaignId.HasValue).Select(x => x.CertificationCampaignId!.Value).Distinct().ToArray();
        var itemIds = tasks.Where(x => x.CertificationItemId.HasValue).Select(x => x.CertificationItemId!.Value).Distinct().ToArray();
        var deviationIds = tasks.Where(x => x.AccessDeviationId.HasValue).Select(x => x.AccessDeviationId!.Value).Distinct().ToArray();
        var items = await _db.CertificationItems.AsNoTracking().Where(x => itemIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.CertificationCampaignId, x.CertificationCampaignRunId, x.PersonId, x.AccountId,
                x.BusinessApplicationId, x.TechnicalRoleId, x.TechnicalPermissionId, x.Criticality })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var campaigns = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters().Where(x => campaignIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Name }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var runIds = items.Values.Select(x => x.CertificationCampaignRunId).Distinct().ToArray();
        var runs = await _db.CertificationCampaignRuns.AsNoTracking().Where(x => runIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.RunNumber }).ToDictionaryAsync(x => x.Id, cancellationToken);

        var personIds = tasks.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value)
            .Concat(items.Values.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value)).Distinct().ToArray();
        var accountIds = tasks.Where(x => x.AccountId.HasValue).Select(x => x.AccountId!.Value)
            .Concat(items.Values.Where(x => x.AccountId.HasValue).Select(x => x.AccountId!.Value)).Distinct().ToArray();
        var businessApplicationIds = tasks.Where(x => x.BusinessApplicationId.HasValue).Select(x => x.BusinessApplicationId!.Value)
            .Concat(items.Values.Where(x => x.BusinessApplicationId.HasValue).Select(x => x.BusinessApplicationId!.Value)).Distinct().ToArray();
        var roleIds = tasks.Where(x => x.TechnicalRoleId.HasValue).Select(x => x.TechnicalRoleId!.Value)
            .Concat(items.Values.Where(x => x.TechnicalRoleId.HasValue).Select(x => x.TechnicalRoleId!.Value)).Distinct().ToArray();
        var permissionIds = tasks.Where(x => x.TechnicalPermissionId.HasValue).Select(x => x.TechnicalPermissionId!.Value)
            .Concat(items.Values.Where(x => x.TechnicalPermissionId.HasValue).Select(x => x.TechnicalPermissionId!.Value)).Distinct().ToArray();

        var persons = await _db.Persons.AsNoTracking().Where(x => personIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.FirstName, x.LastName }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking().Where(x => accountIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Username }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var applications = await _db.BusinessApplications.AsNoTracking().Where(x => businessApplicationIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Name }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().Where(x => roleIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Name }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().Where(x => permissionIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Name }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var accessDeviations = await _db.AccessDeviations.AsNoTracking().Where(x => deviationIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Severity }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var reasonContexts = tasks.ToDictionary(x => x.Id, x => OperationReasonContextStorage.Read(x.OperationReasonContextJson));
        var reasonUserIds = reasonContexts.Values.Where(x => x is not null)
            .SelectMany(x => new[] { x!.InitiatorUserId, x.AuthorUserId }).Where(x => x.HasValue)
            .Select(x => x!.Value).Distinct().ToArray();
        var reasonUsers = await _db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(x => reasonUserIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, x => x.Username, cancellationToken);
        string? ReasonActor(string? kind, Guid? id) => kind switch
        {
            "System" => "SATAxis",
            "Human" when id.HasValue => reasonUsers.GetValueOrDefault(id.Value) ?? "Usuario no disponible",
            _ => null
        };

        // El mismo preflight que protege ApplyBulkAsync se proyecta como capacidad de la fila.
        // Se calcula sólo para tareas que, por estado y despacho, serían ejecutables; así la
        // tabla no ofrece una acción individual o masiva que el backend rechazará al confirmar.
        var manualBlockReasons = new Dictionary<long, string>();
        var queueBlockReasons = new Dictionary<long, string>();
        var synchronizationDependencies = await AccessSynchronizationDependencyQuery.ForTasksAsync(_db,
            tasks.Select(task => task.Id).ToArray(), cancellationToken);
        if (includeQueueCapabilities)
        {
            var changedQueryDestinations = await AccessSynchronizationDependencyQuery.ChangedQueryDestinationsAsync(_db,
                tasks.Select(task => task.Id).ToArray(), cancellationToken);
            var packagePreflight = new TechnicalRolePackagePreflightService(_db);
            foreach (var task in tasks)
            {
                latestExecutionByTask.TryGetValue(task.Id, out var latestExecution);
                var hasActiveExecution = activeTaskIds.Contains(task.Id);
                var workerDispatch = WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson);
                var dispatchEligible = task.Status == AccessRemediationStatuses.Failed
                    || workerDispatch is null
                    || workerDispatch.Mode.Equals(WorkerDispatchModes.Manual, StringComparison.OrdinalIgnoreCase)
                    || workerDispatch.CanRetry;
                var isQueueCandidate = task.IsAutomatic
                    && !hasActiveExecution
                    && task.Status is (AccessRemediationStatuses.Approved
                        or AccessRemediationStatuses.PendingExecution
                        or AccessRemediationStatuses.Failed)
                    && task.ApprovalCount >= task.RequiredApprovalCount
                    && dispatchEligible;
                var manualCandidate = !task.IsAutomatic && !hasActiveExecution
                    && task.ApprovalCount >= task.RequiredApprovalCount
                    && (task.Status is (AccessRemediationStatuses.Approved or AccessRemediationStatuses.PendingExecution)
                        || task.Status == AccessRemediationStatuses.Created && task.RequiredApprovalCount == 0);
                if (!isQueueCandidate && !manualCandidate) continue;

                if (isQueueCandidate && changedQueryDestinations.GetValueOrDefault(task.Id) is { } changedDestination)
                {
                    queueBlockReasons[task.Id] = changedDestination;
                    continue;
                }

                if (isQueueCandidate && AccessSynchronizationDependencyQuery.RetryBlockReason(
                    AccessSynchronizationDependencyQuery.ForExecution(synchronizationDependencies.GetValueOrDefault(task.Id) ?? [],
                        latestExecution?.ParentExecutionQueueItemId)) is { } synchronizationBlock)
                {
                    queueBlockReasons[task.Id] = synchronizationBlock;
                    continue;
                }

                IReadOnlyList<string> issues;
                try
                {
                    issues = await packagePreflight.ValidateTaskAsync(task, manualCandidate, cancellationToken);
                }
                catch (InvalidOperationException error)
                {
                    (manualCandidate ? manualBlockReasons : queueBlockReasons)[task.Id] =
                        "No se pudo validar el alcance de la tarea: " + ExecutionQueuePublicSerialization.SanitizeText(error.Message);
                    continue;
                }
                if (issues.Count > 0)
                {
                    (manualCandidate ? manualBlockReasons : queueBlockReasons)[task.Id] = "El contenedor está bloqueado: " + string.Join(" ", issues);
                }
            }
        }

        var canDecideApproval = new HashSet<Guid>();
        var actorId = _currentSysUser is null ? null : _currentSysUser.SysUserId ?? await _db.SysUsers.Where(user => user.PublicId == _currentSysUser.SysUserPublicId)
            .Select(user => (long?)user.Id).SingleOrDefaultAsync(cancellationToken);
        if (actorId.HasValue)
            foreach (var pending in tasks.Where(task => task.Status is "Created" or "PendingApproval"))
                if (await new ApprovalWorkflowService(_db, _currentSysUser).CanDecideAsync("Access", pending.PublicId, actorId.Value, cancellationToken)) canDecideApproval.Add(pending.PublicId);
        var pendingOperations = await IndependentAccessOperationSummaryQuery.LoadAsync(_db, nameof(AccessRemediationTask),
            tasks.ToDictionary(task => task.Id, _ => (IReadOnlyList<GovernedOperationSummaryDto>)[]), cancellationToken);
        return tasks.Select(task =>
        {
            items.TryGetValue(task.CertificationItemId ?? 0, out var item);
            campaigns.TryGetValue(task.CertificationCampaignId ?? item?.CertificationCampaignId ?? 0, out var campaign);
            runs.TryGetValue(item?.CertificationCampaignRunId ?? 0, out var run);
            var personId = task.PersonId ?? item?.PersonId;
            var accountId = task.AccountId ?? item?.AccountId;
            var businessApplicationId = task.BusinessApplicationId ?? item?.BusinessApplicationId;
            var technicalRoleId = task.TechnicalRoleId ?? item?.TechnicalRoleId;
            var technicalPermissionId = task.TechnicalPermissionId ?? item?.TechnicalPermissionId;
            persons.TryGetValue(personId ?? 0, out var person);
            accounts.TryGetValue(accountId ?? 0, out var account);
            applications.TryGetValue(businessApplicationId ?? 0, out var application);
            roles.TryGetValue(technicalRoleId ?? 0, out var role);
            permissions.TryGetValue(technicalPermissionId ?? 0, out var permission);
            accessDeviations.TryGetValue(task.AccessDeviationId ?? 0, out var deviation);
            sysUsers.TryGetValue(task.ResponsibleSysUserId ?? 0, out var responsible);
            latestExecutionByTask.TryGetValue(task.Id, out var executionQueueItem);
            latestObservationByTask.TryGetValue(task.Id, out var observation);
            sapAttempts.TryGetValue(task.Id, out var sapAttempt);
            approvalsByTask.TryGetValue(task.Id, out var approvalHistory);
            var workerDispatch = WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson);
            var row = new AccessRemediationOperationalRow(
                task.PublicId, task.TaskNumber, task.RemediationType, task.Status, task.RecommendedAction,
                campaign?.PublicId, campaign?.Name ?? string.Empty, run?.PublicId, run?.RunNumber ?? string.Empty,
                item?.PublicId, deviation?.PublicId, person?.PublicId, person is null ? string.Empty : $"{person.FirstName} {person.LastName}".Trim(),
                account?.PublicId, account?.Username ?? string.Empty, application?.PublicId, application?.Name ?? string.Empty,
                role?.PublicId, role?.Name ?? string.Empty, permission?.PublicId, permission?.Name ?? string.Empty,
                deviation?.Severity ?? string.Empty, item?.Criticality ?? string.Empty,
                task.CreatedAt, task.DueDate, task.ExecutedAt, task.VerifiedAt, task.ResultSummary, task.EvidenceReference, task.Comment, task.ErrorMessage,
                task.IsAutomatic, task.IsDryRunOnly, task.RequiredApprovalCount, task.ApprovalCount,
                responsible?.PublicId, responsible?.Username ?? string.Empty, task.EffectiveGovernancePolicyName,
                task.RequiresJustification, task.Justification, task.RequiresEvidence,
                executionQueueItem?.PublicId, executionQueueItem?.Status ?? string.Empty, executionQueueItem?.ProgressPercent ?? 0,
                executionQueueItem?.ProgressMessage ?? string.Empty, executionQueueItem?.ErrorMessage ?? string.Empty,
                workerDispatch,
                approvalHistory ?? Array.Empty<AccessRemediationApprovalOperationalRow>(),
                AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(task.Status, task.ResultSummary, task.IsDryRunOnly, task.RemediationType),
                CanObserve: task.Status == AccessRemediationStatuses.Failed && !task.IsDryRunOnly
                    && task.AccountId.HasValue && task.BusinessApplicationId.HasValue && task.ConnectorId.HasValue
                    && task.TechnicalRoleId.HasValue != task.TechnicalPermissionId.HasValue,
                Observation: observation is null ? null : new(observation.PublicId, observation.Status,
                    observation.StartedAt, observation.FinishedAt,
                    observation.ResultJson, observation.ErrorMessage),
                QueueBlockReason: queueBlockReasons.GetValueOrDefault(task.Id),
                SapRecovery: sapAttempt is null ? null : new(sapAttempt.PublicId, sapAttempt.ResolvedAt))
                { CanDecideApproval = canDecideApproval.Contains(task.PublicId), RowVersion = task.RowVersion,
                    OperationReasonContext = reasonContexts[task.Id] is { } context
                        ? context with { DeferredApprovalLevels = null, DeferredApprovalResolution = null, ApprovalReevaluations = null } : null,
                    OperationReasonInitiator = ReasonActor(reasonContexts[task.Id]?.InitiatorKind, reasonContexts[task.Id]?.InitiatorUserId),
                    OperationReasonAuthor = ReasonActor(reasonContexts[task.Id]?.AuthorKind, reasonContexts[task.Id]?.AuthorUserId) };
            return row with { PendingOperations = pendingOperations.GetValueOrDefault(task.Id) ?? [],
                AdministrativeClosure = task.Status == AccessRemediationStatuses.Failed && executionQueueItem is not null
                    ? closedExecutions.GetValueOrDefault(executionQueueItem.Id) : null,
                SynchronizationPrerequisites = actionPermissions.CanReadChangeTasks
                    ? AccessSynchronizationDependencyQuery.ToPublic(AccessSynchronizationDependencyQuery.ForExecution(
                        synchronizationDependencies.GetValueOrDefault(task.Id) ?? [], executionQueueItem?.ParentExecutionQueueItemId)) : [],
                CanSupplyOperationReason = actionPermissions.ExecuteAccess && !activeTaskIds.Contains(task.Id)
                    && AccessRemediationReasonPending.IsPending(task, reasonContexts[task.Id]),
                CanResolveManualFailure = ManualFailureRecoveryPolicy.IsCandidate(task) && sapAttempt is null
                    && !writeHistoryTaskIds.Contains(task.Id),
                ActionCapabilities = AccessRemediationActionPolicy.Evaluate(row, actionPermissions,
                manualBlockReasons.GetValueOrDefault(task.Id),
                activeTaskIds.Contains(task.Id), executedTaskIds.Contains(task.Id),
                observationTargets.GetValueOrDefault(task.Id)?.BlockReason,
                sapAttempt is not null && observationTargets.GetValueOrDefault(task.Id)?.Fingerprint != sapAttempt.TargetFingerprint
                    ? "El objetivo del envío SAP cambió; no puede resolverse con esta confirmación." : null) };
        }).ToArray();
    }

    public async Task<AccessRemediationTask?> CompleteManualByInternalIdAsync(
        long id,
        AccessRemediationManualCompletionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var task = await ResolveTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return null;
        }
        EnsureStatus(task, "registrar la ejecución manual", AccessRemediationStatuses.Created,
            AccessRemediationStatuses.Approved, AccessRemediationStatuses.PendingExecution);
        if (task.Status == AccessRemediationStatuses.Created && task.RequiredApprovalCount != 0)
            throw new InvalidOperationException("La ejecución manual todavía requiere la aprobación de la tarea.");
        await RequireNoActiveProcessingAsync(task, cancellationToken);

        var packageIssues = await new TechnicalRolePackagePreflightService(_db).ValidateTaskAsync(task, true, cancellationToken);
        if (packageIssues.Count > 0)
            throw new InvalidOperationException("El contenedor está bloqueado: " + string.Join(" ", packageIssues));
        if (task.IsAutomatic)
        {
            throw new InvalidOperationException("La tarea está configurada para ejecución automática mediante el Worker.");
        }
        if (task.RequiredApprovalCount > task.ApprovalCount)
        {
            throw new InvalidOperationException($"La tarea requiere {task.RequiredApprovalCount} aprobación(es) y sólo tiene {task.ApprovalCount}.");
        }
        if (task.RequiresEvidence && string.IsNullOrWhiteSpace(request.EvidenceReference))
        {
            throw new InvalidOperationException("La política efectiva requiere una referencia de evidencia para completar la tarea.");
        }
        if (string.IsNullOrWhiteSpace(request.ResultSummary))
        {
            throw new InvalidOperationException("Debe indicar el resultado de la ejecución manual.");
        }
        if (string.IsNullOrWhiteSpace(request.Comment))
        {
            throw new InvalidOperationException("Debe indicar un comentario de ejecución manual.");
        }
        if (task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification))
        {
            throw new InvalidOperationException("Primero debe registrarse el Motivo de la operación; el comentario de ejecución es independiente.");
        }
        task.Status = AccessRemediationStatuses.VerificationPending;
        task.ResultSummary = request.ResultSummary.Trim();
        task.Comment = request.Comment.Trim();
        task.EvidenceReference = request.EvidenceReference?.Trim() ?? string.Empty;
        task.ExecutedAt = DateTimeOffset.UtcNow;
        await MarkLinkedRecordsAsync(task, isVerified: false, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("RemediationManualCompleted", nameof(AccessRemediationTask), task.PublicId, newValues: task, justification: request.Comment, cancellationToken: cancellationToken);
        return task;
    }

    public async Task<AccessRemediationTask?> VerifyByInternalIdAsync(
        long id,
        AccessRemediationVerificationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var task = await ResolveTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return null;
        }
        EnsureStatus(task, "verificar", AccessRemediationStatuses.VerificationPending);
        await RequireNoActiveProcessingAsync(task, cancellationToken);
        if (string.IsNullOrWhiteSpace(request.Comment))
        {
            throw new InvalidOperationException("Debe indicar el resultado de la verificación.");
        }
        var verifierSysUserId = await RequireCurrentActiveSysUserIdAsync(cancellationToken);
        task.Status = request.Verified ? AccessRemediationStatuses.Verified : AccessRemediationStatuses.Failed;
        task.Comment = request.Comment.Trim();
        task.VerifiedAt = DateTimeOffset.UtcNow;
        task.VerifierSysUserId = verifierSysUserId;
        await MarkLinkedRecordsAsync(task, request.Verified, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("RemediationVerified", nameof(AccessRemediationTask), task.PublicId, newValues: task, justification: request.Comment, cancellationToken: cancellationToken);
        return task;
    }

    private async Task<ExecutionQueueItemDto?> QueueCoreAsync(
        long id,
        QueueAccessRemediationRequest request,
        CancellationToken cancellationToken
    )
    {
        var task = await ResolveTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return null;
        }
        if (_executionQueue is null)
        {
            throw new InvalidOperationException("El servicio de cola del Worker no está disponible.");
        }
        return await SataxisEfTransaction.ExecuteAsync<ExecutionQueueItemDto?>(
            _db,
            async ct =>
            {
                await _db.Entry(task).ReloadAsync(ct);
                var permissions = await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, ct);
                if (!permissions.DispatchAccess && !permissions.RetryAccessDispatch)
                    throw new UnauthorizedAccessException("No tiene permiso para despachar tareas de acceso.");
                var mode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
                var operationReason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, mode);
                var candidate = await ValidateQueueCandidateAsync(task, operationReason, permissions, ct);
                return await EnqueueValidatedCandidateAsync(candidate, mode == OperationReasonMode.Required, ct);
            },
            cancellationToken,
            IsolationLevel.Serializable);
    }

    private async Task<AccessRemediationQueueCandidate> ValidateQueueCandidateAsync(
        AccessRemediationTask task,
        string? operationReason,
        GovernedOperationPermissions permissions,
        CancellationToken cancellationToken
    )
    {
        if (task.IsDeleted) throw new InvalidOperationException("La operación fue eliminada y no puede enviarse al Worker.");
        var dispatchDecision = WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson);
        var tracksWorkerDispatch = dispatchDecision is not null || task.TechnicalPermissionId.HasValue || task.TechnicalRoleId.HasValue;
        var manualDispatch = dispatchDecision?.Mode.Equals(
            WorkerDispatchModes.AutomaticAfterApproval, StringComparison.OrdinalIgnoreCase) != true;
        if (!permissions.CanQueueAccess(task.Status, manualDispatch))
            throw new UnauthorizedAccessException("No tiene permiso para despachar o reintentar esta tarea de acceso.");
        var automaticDispatchRetry = !manualDispatch && task.Status != AccessRemediationStatuses.Failed;
        if (automaticDispatchRetry && dispatchDecision!.CanRetry != true)
        {
            throw new InvalidOperationException(
                "La tarea automática no tiene un despacho fallido o bloqueado que pueda revisarse.");
        }
        if (automaticDispatchRetry && task.IsDryRunOnly)
            throw new InvalidOperationException("La tarea es una simulación y no admite reintentar el despacho automático.");

        EnsureStatus(task, "enviar al Worker", AccessRemediationStatuses.Approved,
            AccessRemediationStatuses.PendingExecution, AccessRemediationStatuses.Failed);
        var retryBlockReason = AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(
            task.Status, task.ResultSummary, task.IsDryRunOnly, task.RemediationType);
        if (retryBlockReason is not null)
        {
            throw new InvalidOperationException(retryBlockReason);
        }
        if (!task.IsAutomatic)
        {
            throw new InvalidOperationException("La tarea requiere registrar una ejecución manual.");
        }
        if (task.RequiredApprovalCount > task.ApprovalCount)
        {
            throw new InvalidOperationException(
                $"La tarea requiere {task.RequiredApprovalCount} aprobación(es) y sólo tiene {task.ApprovalCount}.");
        }
        if (task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification))
        {
            throw new InvalidOperationException(
                "La política efectiva requiere una justificación antes de enviar la tarea al Worker.");
        }

        await RequireNoActiveProcessingAsync(task, cancellationToken);

        var changedDestinations = await AccessSynchronizationDependencyQuery.ChangedQueryDestinationsAsync(_db, [task.Id], cancellationToken);
        if (changedDestinations.GetValueOrDefault(task.Id) is { } changedDestination)
            throw new InvalidOperationException(changedDestination);
        var dependencies = await AccessSynchronizationDependencyQuery.ForTasksAsync(_db, [task.Id], cancellationToken);
        var latestParent = await AccessRemediationProcessingQuery.ForTasks(_db, [task.Id]).AsNoTracking()
            .Where(item => item.JobType != ExecutionQueueTypes.AccessRemediationObservation)
            .OrderByDescending(item => item.Id).Select(item => item.ParentExecutionQueueItemId).FirstOrDefaultAsync(cancellationToken);
        var allDependencies = dependencies.GetValueOrDefault(task.Id) ?? [];
        var synchronizationOriginId = latestParent.HasValue && allDependencies.Any(row => row.OriginId == latestParent.Value && row.ExplicitOrigin)
            ? latestParent : null;
        if (AccessSynchronizationDependencyQuery.RetryBlockReason(AccessSynchronizationDependencyQuery.ForExecution(allDependencies, synchronizationOriginId)) is { } block)
            throw new InvalidOperationException(block);

        var packageIssues = await new TechnicalRolePackagePreflightService(_db).ValidateTaskAsync(task, false, cancellationToken);
        if (packageIssues.Count > 0)
            throw new InvalidOperationException("El contenedor está bloqueado: " + string.Join(" ", packageIssues));
        return new AccessRemediationQueueCandidate(task, tracksWorkerDispatch, automaticDispatchRetry, operationReason, synchronizationOriginId);
    }

    private async Task<ExecutionQueueItemDto> EnqueueValidatedCandidateAsync(
        AccessRemediationQueueCandidate candidate,
        bool reasonRequired,
        CancellationToken cancellationToken
    )
    {
        var task = candidate.Task;
        var origins = await (from origin in _db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            join item in ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters() on origin.ExecutionQueueItemId equals item.Id
            where !origin.IsDeleted && !item.IsDeleted && origin.AccessRemediationTaskId == task.Id
            select new { item.Id, item.Status }).Distinct().ToArrayAsync(cancellationToken);
        var parentId = origins.Length == 1 && origins[0].Status == ExecutionQueueStatuses.Completed ? (long?)origins[0].Id : null;
        if (candidate.SynchronizationOriginId.HasValue)
        {
            if (!origins.Any(origin => origin.Id == candidate.SynchronizationOriginId.Value && origin.Status == ExecutionQueueStatuses.Completed))
                throw new InvalidOperationException("La sincronización de origen todavía no permite despachar esta tarea.");
            parentId = candidate.SynchronizationOriginId;
        }
        var queueItem = await _executionQueue!.EnqueueAsync(new EnqueueExecutionRequest(
            ExecutionQueueTypes.AccessRemediationExecution,
            PayloadJson: JsonSerializer.Serialize(new
            {
                accessRemediationTaskId = task.Id,
                isDryRun = task.IsDryRunOnly,
                manualRetry = true,
                dispatchReason = candidate.OperationReason
            }),
            Priority: "High",
            RequestSource: "AccessRemediationTask",
            EntityType: nameof(AccessRemediationTask),
            InternalEntityId: task.Id, InternalParentExecutionQueueItemId: parentId), cancellationToken);
        task.Status = AccessRemediationStatuses.PendingExecution;
        task.ErrorMessage = string.Empty;
        var queuedDecision = candidate.TracksWorkerDispatch
            ? WorkerDispatchMetadata.Create(
                WorkerDispatchGroups.TechnicalAccessChange,
                candidate.AutomaticDispatchRetry
                    ? WorkerDispatchModes.AutomaticAfterApproval
                    : WorkerDispatchModes.Manual,
                WorkerDispatchStatuses.Queued,
                string.Empty,
                task.EffectiveGovernancePolicyName,
                task.ApprovalCount,
                task.RequiredApprovalCount)
            : null;
        if (queuedDecision is not null)
        {
            task.WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(queuedDecision);
        }
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteCapturedOperationReasonAsync(
            "RemediationQueued",
            nameof(AccessRemediationTask),
            task.PublicId,
            newValues: new
            {
                ExecutionQueueItemId = queueItem.Id,
                task.Status,
                task.IsDryRunOnly,
                WorkerDispatch = queuedDecision
            },
            justification: candidate.OperationReason ?? string.Empty,
            required: reasonRequired,
            cancellationToken: cancellationToken);
        return queueItem;
    }

    private sealed record AccessRemediationQueueCandidate(
        AccessRemediationTask Task,
        bool TracksWorkerDispatch,
        bool AutomaticDispatchRetry,
        string? OperationReason,
        long? SynchronizationOriginId
    );

    public async Task<AutomatedRemediationResultDto?> ExecuteAutomatedByInternalIdAsync(
        long id,
        AutomatedRemediationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var platformResult = await _impact.ExecuteAccessRemediationTaskByInternalIdAsync(id, request, cancellationToken);
        if (platformResult is not null)
        {
            return platformResult;
        }

        var task = await ResolveTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return null;
        }
        var execution = new AutomatedRemediationRun
        {
            AccessRemediationTaskId = task.Id,
            ConnectorId = await PublicEntityIdResolver.ResolveIdAsync<Connector>(_db, request.ConnectorId, cancellationToken),
            IsDryRun = request.IsDryRun,
            Operation = string.IsNullOrWhiteSpace(request.Operation) ? task.RecommendedAction : request.Operation,
            RequestPayloadJson = request.RequestPayloadJson,
            Status = request.IsDryRun ? "DryRunCompleted" : "Executed",
            ExecutedAt = DateTimeOffset.UtcNow,
            ResultJson = CompactJsonSerializer.Serialize(new { request.IsDryRun, operation = string.IsNullOrWhiteSpace(request.Operation) ? task.RecommendedAction : request.Operation, task.TaskNumber })
        };
        _db.AutomatedRemediationRuns.Add(execution);

        if (request.IsDryRun)
        {
            task.Status = AccessRemediationStatuses.PendingExecution;
            task.ResultSummary = "Dry-run correcto. La acción puede ejecutarse.";
        }
        else
        {
            task.Status = AccessRemediationStatuses.Verified;
            task.ExecutedAt = DateTimeOffset.UtcNow;
            task.VerifiedAt = DateTimeOffset.UtcNow;
            task.ResultSummary = "Remediación ejecutada y verificada contra la plataforma conectada.";
            task.EvidenceReference = $"AUTO-{task.TaskNumber}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
            await MarkLinkedRecordsAsync(task, isVerified: true, cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("AutomatedRemediationExecuted", nameof(AccessRemediationTask), task.PublicId, newValues: task, cancellationToken: cancellationToken);
        return new AutomatedRemediationResultDto(execution.Id, execution.IsDryRun, execution.Status, execution.ResultJson, execution.ErrorMessage);
    }


    private async Task MarkLinkedRecordsAsync(
        AccessRemediationTask task,
        bool isVerified,
        CancellationToken cancellationToken
    )
    {
        if (task.AccessDeviationId.HasValue)
        {
            var deviation = await _db.AccessDeviations.FirstOrDefaultAsync(x => x.Id == task.AccessDeviationId.Value, cancellationToken);
            if (deviation is not null)
            {
                deviation.Status = isVerified ? AccessDeviationStatuses.Remediated : AccessDeviationStatuses.PendingRemediation;
                if (isVerified) deviation.SourceEvidenceAt = task.VerifiedAt ?? task.ExecutedAt ?? DateTimeOffset.UtcNow;
                deviation.ResolutionNotes = string.IsNullOrWhiteSpace(task.Comment) ? task.ResultSummary : task.Comment;
            }
        }
    }

    private Task<AccessRemediationTask?> ResolveTaskAsync(
        long id,
        CancellationToken cancellationToken
    )
    {
        return _db.AccessRemediationTasks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    private async Task<long> RequireCurrentActiveSysUserIdAsync(
        CancellationToken cancellationToken
    )
    {
        if (_currentSysUser.SysUserPublicId is null)
        {
            throw new UnauthorizedAccessException("Se requiere un Usuario del Sistema autenticado y activo para verificar la remediación.");
        }

        var sysUserId = await _db.SysUsers.AsNoTracking()
            .Where(x => x.PublicId == _currentSysUser.SysUserPublicId.Value && x.IsActive)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return sysUserId
            ?? throw new UnauthorizedAccessException("Se requiere un Usuario del Sistema autenticado y activo para verificar la remediación.");
    }

    private static void EnsureStatus(
        AccessRemediationTask task,
        string action,
        params string[] allowedStatuses
    )
    {
        if (!allowedStatuses.Contains(task.Status, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"No se puede {action} una tarea en estado '{task.Status}'.");
        }
    }

    private static string ReadUseCaseMessage(object? value, string fallback)
    {
        if (value is null)
        {
            return fallback;
        }
        try
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(value));
            foreach (var name in new[] { "message", "error" })
            {
                if (document.RootElement.TryGetProperty(name, out var property)
                    && property.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(property.GetString()))
                {
                    return property.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
        }
        return fallback;
    }

    private async Task<AccessRemediationTask?> ChangeAsync(
        AccessRemediationTask task,
        string status,
        string comment,
        CancellationToken cancellationToken
    )
    {
        if (status is AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Created)
        {
            if (status == AccessRemediationStatuses.Created)
            {
                var previousFlow = await _db.ApprovalWorkflows.SingleOrDefaultAsync(flow => flow.SourceType == "Access" && flow.SourceId == task.PublicId && flow.IsCurrent, cancellationToken);
                if (previousFlow is not null) task.ApprovalLevelsForNewWorkflow = previousFlow.Levels.ToList();
                await ApprovalWorkflowPersistence.SupersedeAsync(_db, "Access", task.PublicId, cancellationToken);
            }
            var approvals = await _db.AccessRemediationApprovals
                .Where(approval => approval.AccessRemediationTaskId == task.Id)
                .ToListAsync(cancellationToken);
            var invalidatedAt = DateTimeOffset.UtcNow;
            foreach (var approval in approvals)
            {
                approval.IsDeleted = true;
                approval.UpdatedAt = invalidatedAt;
            }
            task.ApprovalCount = 0;
            task.WorkerDispatchMetadataJson = "{}";
        }
        task.Status = status == AccessRemediationStatuses.Created && task.RequiredApprovalCount == 0
            && (!task.RequiresJustification || !string.IsNullOrWhiteSpace(task.Justification))
                ? AccessRemediationStatuses.Approved : status;
        task.Comment = comment;
        await SaveApprovalChangesAsync(cancellationToken);
        await _audit.WriteAsync(
            status == AccessRemediationStatuses.Rejected ? "RemediationRejected" : "RemediationReopened",
            nameof(AccessRemediationTask),
            task.PublicId,
            newValues: new { task.Status, task.ApprovalCount },
            justification: comment,
            cancellationToken: cancellationToken);
        return task;
    }

    public async Task<PagedResult<AccessRemediationEventDto>> ListEventsAsync(
        Guid id,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    )
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.AuditLogs.AsNoTracking().Where(x =>
            !x.IsDeleted
            && x.TargetEntityType == nameof(AccessRemediationTask)
            && x.TargetEntityPublicId == id);

        var total = await query.CountAsync(cancellationToken);
        var logs = await query.OrderByDescending(x => x.Timestamp).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var contexts = logs.ToDictionary(x => x.Id, x => OperationReasonContextStorage.Read(x.OperationReasonContextJson));
        var actorIds = contexts.Values.Where(x => x is not null)
            .SelectMany(x => new[] { x!.InitiatorUserId, x.AuthorUserId })
            .Concat(logs.Select(x => x.SysUserPublicId)).Where(x => x.HasValue)
            .Select(x => x!.Value).Distinct().ToArray();
        var users = (await ReportUserPresentation.ReadAsync(_db, publicIds: actorIds, ct: cancellationToken))
            .ToDictionary(x => x.Id);
        string? Actor(string? kind, Guid? id) => kind switch
        {
            "System" => "SATAxis",
            "Human" when id.HasValue => users.GetValueOrDefault(id.Value)?.Username ?? "Usuario no disponible",
            _ => null
        };
        var items = logs.Select(x =>
        {
            var context = contexts[x.Id];
            var actor = users.GetValueOrDefault(x.SysUserPublicId ?? Guid.Empty);
            var author = context?.AuthorKind == "Human" ? users.GetValueOrDefault(context.AuthorUserId ?? Guid.Empty) : null;
            var initiator = context?.InitiatorKind == "Human" ? users.GetValueOrDefault(context.InitiatorUserId ?? Guid.Empty) : null;
            return new AccessRemediationEventDto(x.Id, x.Timestamp, x.Action, x.Username,
                !string.IsNullOrWhiteSpace(x.Justification) ? x.Justification : x.NewValuesJson, x.Result, x.EventCode)
            {
                ActorPersonName = actor?.PersonName,
                ActorAccountDisplayName = actor?.AccountDisplayName,
                OperationReason = context is null ? null : x.Justification,
                OperationReasonOrigin = context?.Origin,
                OperationReasonAuthor = Actor(context?.AuthorKind, context?.AuthorUserId),
                OperationReasonInitiator = Actor(context?.InitiatorKind, context?.InitiatorUserId),
                OperationReasonAuthorPersonName = author?.PersonName,
                OperationReasonInitiatorPersonName = initiator?.PersonName,
                OperationReasonAuthorAccountDisplayName = author?.AccountDisplayName,
                OperationReasonInitiatorAccountDisplayName = initiator?.AccountDisplayName,
            };
        }).ToList();

        return new PagedResult<AccessRemediationEventDto>(items, total, page, pageSize);
    }
}
